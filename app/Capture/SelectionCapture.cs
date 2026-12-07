using System;
using System.Diagnostics;

namespace KissDesktop
{
    /// <summary>
    /// 取词总调度：UIA → Win32 消息 → 模拟复制。
    /// 前两层都不碰剪贴板、不模拟按键，所以绝大多数现代程序/输入框都能干净地取到。
    /// </summary>
    internal static class SelectionCapture
    {
        public static CaptureResult Capture()
        {
            Stopwatch watch = Stopwatch.StartNew();
            IntPtr foreground = NativeMethods.GetForegroundWindow();
            if (foreground == IntPtr.Zero)
                return Failure("没有前台窗口", watch);

            uint pid;
            uint threadId = NativeMethods.GetWindowThreadProcessId(foreground, out pid);
            if (pid == (uint)Process.GetCurrentProcess().Id)
                return Failure("请先把焦点切回要翻译的程序", watch);

            string cls = NativeMethods.GetClassName(foreground);

            bool selfElevated = Elevation.IsSelfElevated();
            bool targetElevated = Elevation.IsProcessElevated(pid);
            bool elevatedBlocked = targetElevated && !selfElevated;

            bool responding = NativeMethods.IsWindowResponding(foreground, 80);

            if (responding)
            {
                string uia = UiaReader.TryRead();
                if (!string.IsNullOrEmpty(uia))
                    return Success(uia, "UIA", cls, pid, watch);
            }

            string win32 = Win32TextReader.TryRead(threadId);
            if (!string.IsNullOrEmpty(win32))
                return Success(win32, "Win32", cls, pid, watch);

            // 密码框：绝不走剪贴板兜底，避免把密码复制出来
            if (UiaReader.IsFocusedPassword() || Win32TextReader.IsFocusedPassword(threadId))
            {
                CaptureResult password = Failure("这是密码输入框，已跳过取词。", watch);
                password.WindowClass = cls;
                password.ProcessId = pid;
                return password;
            }

            CopyChord chord;
            if (IsTerminal(cls, out chord))
            {
                string terminal = ClipboardGrab.TryCopyAndRead(chord);
                if (!string.IsNullOrEmpty(terminal))
                    return Success(terminal, "Terminal", cls, pid, watch);
            }
            else
            {
                string clipboard = ClipboardGrab.TryCopyAndRead(CopyChord.CtrlC);
                if (!string.IsNullOrEmpty(clipboard))
                    return Success(clipboard, "Clipboard", cls, pid, watch);
            }

            string error;
            if (elevatedBlocked)
            {
                error = "目标程序以管理员身份运行，本程序无法向它发送复制命令。"
                        + "请以管理员身份运行本程序，或先按 Ctrl+C 复制，再从托盘菜单选择「翻译剪贴板」。";
            }
            else if (!responding)
            {
                error = "目标程序没有响应，取词超时。请稍后再试。";
            }
            else
            {
                error = "没有取到选中文字。这个程序可能不支持自动取词，或选区已取消。"
                        + "可先按 Ctrl+C 复制，再从托盘菜单选择「翻译剪贴板」。";
            }

            CaptureResult result = Failure(error, watch);
            result.ElevatedBlocked = elevatedBlocked;
            result.WindowClass = cls;
            result.ProcessId = pid;
            return result;
        }

        private static CaptureResult Success(string text, string method, string cls, uint pid, Stopwatch watch)
        {
            CaptureResult result = CaptureResult.Success(text, method, (int)watch.ElapsedMilliseconds);
            result.WindowClass = cls;
            result.ProcessId = pid;
            return result;
        }

        private static CaptureResult Failure(string error, Stopwatch watch)
        {
            return CaptureResult.Failure(error, "None", (int)watch.ElapsedMilliseconds);
        }

        private static bool IsTerminal(string cls, out CopyChord chord)
        {
            chord = CopyChord.CtrlShiftC;
            if (string.IsNullOrEmpty(cls)) return false;

            // Windows Terminal / conhost / mintty 的复制快捷键都是 Ctrl+Shift+C。
            // conhost 绝对不能发 Ctrl+C —— 那会给前台控制台程序发一个中断信号。
            if (cls.IndexOf("CASCADIA", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (cls.IndexOf("ConsoleWindowClass", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (cls.IndexOf("mintty", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (cls.IndexOf("PuTTY", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                chord = CopyChord.CtrlInsert;
                return true;
            }
            return false;
        }
    }
}
