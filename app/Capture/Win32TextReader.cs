using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace KissDesktop
{
    /// <summary>
    /// 第二优先：经典 Win32 文本控件（Edit / RichEdit / 大量老程序和对话框输入框）。
    /// 这类控件不实现 UIA TextPattern，但都支持 EM_GETSEL / WM_GETTEXT，
    /// 通过消息直接读选区，不碰剪贴板、不模拟按键。
    /// </summary>
    internal static class Win32TextReader
    {
        private const int MaxTextChars = 500000;
        private const uint Timeout = 150;

        public static bool IsFocusedPassword(uint threadId)
        {
            try
            {
                NativeMethods.GUITHREADINFO info = new NativeMethods.GUITHREADINFO();
                info.cbSize = Marshal.SizeOf(typeof(NativeMethods.GUITHREADINFO));
                if (!NativeMethods.GetGUIThreadInfo(threadId, ref info)) return false;
                return info.hwndFocus != IntPtr.Zero && IsPassword(info.hwndFocus);
            }
            catch
            {
                return false;
            }
        }

        public static string TryRead(uint threadId)
        {
            try
            {
                NativeMethods.GUITHREADINFO info = new NativeMethods.GUITHREADINFO();
                info.cbSize = Marshal.SizeOf(typeof(NativeMethods.GUITHREADINFO));
                if (!NativeMethods.GetGUIThreadInfo(threadId, ref info)) return null;

                IntPtr focus = info.hwndFocus;
                if (focus == IntPtr.Zero) return null;

                uint pid;
                NativeMethods.GetWindowThreadProcessId(focus, out pid);
                if (pid == (uint)Process.GetCurrentProcess().Id) return null;

                if (IsPassword(focus)) return null;

                string cls = NativeMethods.GetClassName(focus);
                int start;
                int end;
                if (!GetSelection(focus, cls, out start, out end)) return null;
                if (end <= start) return null;

                string text = GetSelectedText(focus, start, end);
                if (string.IsNullOrEmpty(text)) return null;
                text = text.Trim();
                return text.Length == 0 ? null : text;
            }
            catch (Exception ex)
            {
                Log.Write("Win32 取词失败: " + ex.GetType().Name);
                return null;
            }
        }

        private static bool IsPassword(IntPtr hwnd)
        {
            try
            {
                long style = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_STYLE).ToInt64();
                return (style & NativeMethods.ES_PASSWORD) != 0;
            }
            catch
            {
                return true; // 判断不了就当密码框，避免泄露
            }
        }

        private static bool GetSelection(IntPtr hwnd, string cls, out int start, out int end)
        {
            start = 0;
            end = 0;

            bool rich = cls.IndexOf("RichEdit", StringComparison.OrdinalIgnoreCase) >= 0;
            if (rich && GetRichEditSelection(hwnd, out start, out end)) return end > start;

            IntPtr result;
            IntPtr ok = NativeMethods.SendMessageTimeout(
                hwnd, NativeMethods.EM_GETSEL, IntPtr.Zero, IntPtr.Zero,
                NativeMethods.SMTO_ABORTIFHUNG | NativeMethods.SMTO_BLOCK, Timeout, out result);
            if (ok == IntPtr.Zero) return false;

            long packed = result.ToInt64();
            start = (int)(packed & 0xFFFF);
            end = (int)((packed >> 16) & 0xFFFF);
            return end > start;
        }

        private static bool GetRichEditSelection(IntPtr hwnd, out int start, out int end)
        {
            start = 0;
            end = 0;
            IntPtr buffer = Marshal.AllocHGlobal(8);
            try
            {
                Marshal.WriteInt32(buffer, 0, 0);
                Marshal.WriteInt32(buffer, 4, 0);
                IntPtr result;
                IntPtr ok = NativeMethods.SendMessageTimeout(
                    hwnd, NativeMethods.EM_EXGETSEL, IntPtr.Zero, buffer,
                    NativeMethods.SMTO_ABORTIFHUNG | NativeMethods.SMTO_BLOCK, Timeout, out result);
                if (ok == IntPtr.Zero) return false;
                start = Marshal.ReadInt32(buffer, 0);
                end = Marshal.ReadInt32(buffer, 4);
                return end > start;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        private static string GetSelectedText(IntPtr hwnd, int start, int end)
        {
            int length = end - start;
            if (length <= 0) return null;

            // EM_GETSELTEXT 只复制选区，是最省事、最准确的方式
            long bytes = ((long)length + 2) * 2;
            if (bytes > 0 && bytes <= 4 * 1024 * 1024)
            {
                IntPtr buffer = Marshal.AllocHGlobal((int)bytes);
                try
                {
                    Marshal.WriteInt16(buffer, 0);
                    IntPtr result;
                    IntPtr ok = NativeMethods.SendMessageTimeout(
                        hwnd, NativeMethods.EM_GETSELTEXT, IntPtr.Zero, buffer,
                        NativeMethods.SMTO_ABORTIFHUNG | NativeMethods.SMTO_BLOCK, Timeout, out result);
                    if (ok != IntPtr.Zero && result.ToInt64() > 0)
                    {
                        string selected = Marshal.PtrToStringUni(buffer);
                        if (!string.IsNullOrEmpty(selected)) return selected;
                    }
                }
                catch
                {
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }
            }

            // 兜底：取全文后按选区切片（部分 RichEdit 不支持 EM_GETSELTEXT）
            string full = GetFullText(hwnd);
            if (string.IsNullOrEmpty(full)) return null;
            int from = Math.Max(0, Math.Min(start, full.Length));
            int to = Math.Max(from, Math.Min(end, full.Length));
            return full.Substring(from, to - from);
        }

        private static string GetFullText(IntPtr hwnd)
        {
            IntPtr result;
            IntPtr ok = NativeMethods.SendMessageTimeout(
                hwnd, NativeMethods.WM_GETTEXTLENGTH, IntPtr.Zero, IntPtr.Zero,
                NativeMethods.SMTO_ABORTIFHUNG | NativeMethods.SMTO_BLOCK, Timeout, out result);
            if (ok == IntPtr.Zero) return null;

            long length = result.ToInt64();
            if (length <= 0 || length > MaxTextChars) return null;

            int count = (int)length + 1;
            IntPtr buffer = Marshal.AllocHGlobal(count * 2);
            try
            {
                Marshal.WriteInt16(buffer, 0);
                IntPtr copied;
                IntPtr ok2 = NativeMethods.SendMessageTimeout(
                    hwnd, NativeMethods.WM_GETTEXT, new IntPtr(count), buffer,
                    NativeMethods.SMTO_ABORTIFHUNG | NativeMethods.SMTO_BLOCK, Timeout, out copied);
                if (ok2 == IntPtr.Zero) return null;
                return Marshal.PtrToStringUni(buffer);
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
    }
}
