using System;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;
using Microsoft.Win32;

namespace KissDesktop
{
    /// <summary>当前用户的开机自启动（HKCU Run 键，不需要管理员权限）。</summary>
    internal static class Autostart
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ValueName = "kiss-desktop";

        public static void Set(bool enabled)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKey, true))
                {
                    if (key == null) return;
                    if (enabled)
                    {
                        string exe = Application.ExecutablePath;
                        if (string.IsNullOrEmpty(exe))
                            exe = Process.GetCurrentProcess().MainModule.FileName;
                        key.SetValue(ValueName, "\"" + exe + "\" --launched");
                    }
                    else
                    {
                        key.DeleteValue(ValueName, false);
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Error("设置开机自启动失败", ex);
            }
        }
    }
}
