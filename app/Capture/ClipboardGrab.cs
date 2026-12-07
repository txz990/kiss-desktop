using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace KissDesktop
{
    internal enum CopyChord
    {
        CtrlC,
        CtrlShiftC,
        CtrlInsert
    }

    /// <summary>
    /// 第三优先：模拟复制 + 读剪贴板。仅在前两层都拿不到文字时使用。
    ///
    /// 这里最关键的改进是**用剪贴板序列号判断复制是否发生**，而不是比较文本：
    ///   - 用户选中的文字恰好和剪贴板里原来的一样时，旧实现会误判为「没拿到」；
    ///   - Word/Excel 的延迟渲染会晚几百毫秒才写入，序列号能准确等到它。
    /// 复制完成后会还原用户原来的剪贴板（若期间剪贴板又被别的程序改写则放弃还原）。
    /// </summary>
    internal static class ClipboardGrab
    {
        private const int WaitReleaseMs = 300;
        private const int WaitCopyMs = 1200;
        private const int PollMs = 12;

        public static string TryCopyAndRead(CopyChord chord)
        {
            try
            {
                uint before = NativeMethods.GetClipboardSequenceNumber();

                IDataObject snapshot = null;
                try
                {
                    IDataObject source = Clipboard.GetDataObject();
                    snapshot = Clone(source);
                }
                catch
                {
                }
                string previousText = SafeReadText();

                WaitForModifiersReleased();

                SendChord(chord);

                uint changedSequence = 0;
                Stopwatch sw = Stopwatch.StartNew();
                while (sw.ElapsedMilliseconds < WaitCopyMs)
                {
                    uint seq = NativeMethods.GetClipboardSequenceNumber();
                    if (seq != before)
                    {
                        changedSequence = seq;
                        break;
                    }
                    Thread.Sleep(PollMs);
                }

                string text = null;
                if (changedSequence != 0)
                {
                    // 延迟渲染：序列号变了，但文本可能还没就绪
                    Stopwatch sw2 = Stopwatch.StartNew();
                    while (sw2.ElapsedMilliseconds < WaitCopyMs)
                    {
                        text = SafeReadText();
                        if (!string.IsNullOrEmpty(text)) break;
                        Thread.Sleep(20);
                    }
                }

                // 只在剪贴板仍是「我们刚刚复制出来的那份」时还原，避免覆盖别的新内容
                if (changedSequence != 0)
                {
                    uint now = NativeMethods.GetClipboardSequenceNumber();
                    if (now == changedSequence)
                        Restore(snapshot, previousText);
                }

                if (string.IsNullOrEmpty(text)) return null;
                text = text.Trim();
                return text.Length == 0 ? null : text;
            }
            catch (Exception ex)
            {
                Log.Write("剪贴板取词失败: " + ex.GetType().Name);
                return null;
            }
        }

        private static string SafeReadText()
        {
            for (int i = 0; i < 2; i++)
            {
                try
                {
                    string text = Clipboard.GetText(TextDataFormat.UnicodeText);
                    if (!string.IsNullOrEmpty(text)) return text;
                }
                catch (ExternalException)
                {
                    Thread.Sleep(15);
                }
                catch
                {
                    return "";
                }
            }
            try
            {
                return Clipboard.GetText();
            }
            catch
            {
                return "";
            }
        }

        private static IDataObject Clone(IDataObject source)
        {
            if (source == null) return null;
            try
            {
                DataObject copy = new DataObject();
                string[] formats = source.GetFormats();
                if (formats == null) return null;
                bool any = false;
                for (int i = 0; i < formats.Length; i++)
                {
                    try
                    {
                        object data = source.GetData(formats[i]);
                        if (data == null) continue;
                        copy.SetData(formats[i], data);
                        any = true;
                    }
                    catch
                    {
                    }
                }
                return any ? copy : null;
            }
            catch
            {
                return null;
            }
        }

        private static void Restore(IDataObject snapshot, string previousText)
        {
            for (int i = 0; i < 3; i++)
            {
                try
                {
                    if (snapshot != null)
                    {
                        Clipboard.SetDataObject(snapshot, true);
                        return;
                    }
                }
                catch
                {
                    Thread.Sleep(20);
                }
            }
            try
            {
                if (!string.IsNullOrEmpty(previousText)) Clipboard.SetText(previousText);
                else Clipboard.Clear();
            }
            catch
            {
            }
        }

        private static bool AnyModifierHeld()
        {
            return (NativeMethods.GetAsyncKeyState(NativeMethods.VK_CONTROL) & 0x8000) != 0
                || (NativeMethods.GetAsyncKeyState(NativeMethods.VK_MENU) & 0x8000) != 0
                || (NativeMethods.GetAsyncKeyState(NativeMethods.VK_SHIFT) & 0x8000) != 0
                || (NativeMethods.GetAsyncKeyState(NativeMethods.VK_LWIN) & 0x8000) != 0
                || (NativeMethods.GetAsyncKeyState(NativeMethods.VK_RWIN) & 0x8000) != 0;
        }

        private static void WaitForModifiersReleased()
        {
            Stopwatch sw = Stopwatch.StartNew();
            while (AnyModifierHeld() && sw.ElapsedMilliseconds < WaitReleaseMs)
            {
                Thread.Sleep(10);
            }
            if (AnyModifierHeld())
            {
                // 用户长按热键不松：强制抬起，否则 Ctrl+C 会变成 Ctrl+Alt+C
                List<NativeMethods.INPUT> inputs = new List<NativeMethods.INPUT>();
                inputs.Add(MakeKey(NativeMethods.VK_CONTROL, true));
                inputs.Add(MakeKey(NativeMethods.VK_MENU, true));
                inputs.Add(MakeKey(NativeMethods.VK_SHIFT, true));
                inputs.Add(MakeKey(NativeMethods.VK_LWIN, true));
                inputs.Add(MakeKey(NativeMethods.VK_RWIN, true));
                Send(inputs);
            }
            Thread.Sleep(20);
        }

        private static void SendChord(CopyChord chord)
        {
            bool shift = chord == CopyChord.CtrlShiftC;
            int vk = chord == CopyChord.CtrlInsert ? NativeMethods.VK_INSERT : NativeMethods.VK_C;

            List<NativeMethods.INPUT> inputs = new List<NativeMethods.INPUT>();
            inputs.Add(MakeKey(NativeMethods.VK_CONTROL, false));
            if (shift) inputs.Add(MakeKey(NativeMethods.VK_SHIFT, false));
            inputs.Add(MakeKey(vk, false));
            inputs.Add(MakeKey(vk, true));
            if (shift) inputs.Add(MakeKey(NativeMethods.VK_SHIFT, true));
            inputs.Add(MakeKey(NativeMethods.VK_CONTROL, true));

            Send(inputs);
        }

        private static NativeMethods.INPUT MakeKey(int virtualKey, bool keyUp)
        {
            NativeMethods.INPUT input = new NativeMethods.INPUT();
            input.type = NativeMethods.INPUT_KEYBOARD;
            input.u.ki.wVk = (ushort)virtualKey;
            input.u.ki.wScan = 0;
            input.u.ki.dwFlags = keyUp ? NativeMethods.KEYEVENTF_KEYUP : 0;
            input.u.ki.time = 0;
            input.u.ki.dwExtraInfo = IntPtr.Zero;
            return input;
        }

        private static void Send(List<NativeMethods.INPUT> inputs)
        {
            if (inputs == null || inputs.Count == 0) return;
            uint sent = NativeMethods.SendInput(
                (uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf(typeof(NativeMethods.INPUT)));
            if (sent == 0)
                Log.Write("SendInput 失败，错误码 " + Marshal.GetLastWin32Error());
        }
    }
}
