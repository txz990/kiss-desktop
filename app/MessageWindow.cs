using System;
using System.Windows.Forms;

namespace KissDesktop
{
    /// <summary>
    /// 隐藏的顶层窗口：接收全局热键 WM_HOTKEY、第二实例的广播，以及 Explorer 重启通知。
    /// 不用 HWND_MESSAGE（消息窗口收不到 HWND_BROADCAST），只用「没有 WS_VISIBLE 的顶层窗口」。
    /// </summary>
    internal sealed class MessageWindow : NativeWindow, IDisposable
    {
        private readonly Action _onHotkey;
        private readonly Action _onOpenSettings;
        private readonly Action _onTaskbarCreated;
        private readonly uint _openSettingsMessage;
        private readonly uint _taskbarCreatedMessage;

        public MessageWindow(Action onHotkey, Action onOpenSettings, Action onTaskbarCreated)
        {
            _onHotkey = onHotkey;
            _onOpenSettings = onOpenSettings;
            _onTaskbarCreated = onTaskbarCreated;
            _openSettingsMessage = NativeMethods.RegisterWindowMessage("kiss-desktop-open-settings");
            _taskbarCreatedMessage = NativeMethods.RegisterWindowMessage("TaskbarCreated");

            CreateParams cp = new CreateParams();
            cp.Caption = "kiss-desktop-message";
            cp.Style = 0; // 不设置 WS_VISIBLE：窗口存在但不可见
            cp.ExStyle = NativeMethods.WS_EX_TOOLWINDOW;
            CreateHandle(cp);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == NativeMethods.WM_HOTKEY)
            {
                if (_onHotkey != null) _onHotkey();
                return;
            }
            if (_openSettingsMessage != 0 && (uint)m.Msg == _openSettingsMessage)
            {
                if (_onOpenSettings != null) _onOpenSettings();
                return;
            }
            if (_taskbarCreatedMessage != 0 && (uint)m.Msg == _taskbarCreatedMessage)
            {
                if (_onTaskbarCreated != null) _onTaskbarCreated();
                return;
            }
            base.WndProc(ref m);
        }

        public void Dispose()
        {
            try
            {
                if (Handle != IntPtr.Zero) DestroyHandle();
            }
            catch
            {
            }
        }
    }
}
