using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Forms;

namespace KissDesktop
{
    /// <summary>
    /// 命令行自检：配置、热键注册、UIA、翻译接口、内存。
    /// 结果同时写到文件（GUI 程序的控制台输出不一定可见）。
    /// </summary>
    internal static class SelfTest
    {
        public static void Run(string outPath)
        {
            StringBuilder sb = new StringBuilder();
            try
            {
                sb.AppendLine("version=" + typeof(SelfTest).Assembly.GetName().Version);
                sb.AppendLine("config=" + Config.FilePath);
                AppConfig cfg = Config.Load();
                sb.AppendLine("hotkey=" + cfg.Hotkey.Display);
                sb.AppendLine("engine=" + cfg.Engine.Type);
                sb.AppendLine("target=" + cfg.TargetLang);

                bool hotkeyOk = false;
                try
                {
                    MessageWindow window = new MessageWindow(null, null, null);
                    Hotkey test = new Hotkey(false, true, true, (int)Keys.F10);
                    hotkeyOk = test.Register(window.Handle, 99);
                    if (hotkeyOk) NativeMethods.UnregisterHotKey(window.Handle, 99);
                    window.Dispose();
                }
                catch (Exception ex)
                {
                    sb.AppendLine("hotkey-error=" + ex.GetType().Name + ": " + ex.Message);
                }
                sb.AppendLine("hotkey-register=" + (hotkeyOk ? "OK" : "FAIL"));

                try
                {
                    AutomationElement element = AutomationElement.FocusedElement;
                    if (element == null)
                    {
                        sb.AppendLine("uia-focus=(null)");
                    }
                    else
                    {
                        string name = "";
                        string type = "";
                        try { name = element.Current.Name; } catch { }
                        try { type = element.Current.ControlType.ProgrammaticName; } catch { }
                        sb.AppendLine("uia-focus=" + type + "|" + name);
                    }
                }
                catch (Exception ex)
                {
                    sb.AppendLine("uia-focus=FAIL|" + ex.GetType().Name);
                }

                IntPtr foreground = NativeMethods.GetForegroundWindow();
                sb.AppendLine("foreground-class=" + NativeMethods.GetClassName(foreground));

                try
                {
                    using (CancellationTokenSource cts =
                           new CancellationTokenSource(TimeSpan.FromSeconds(20)))
                    {
                        TranslationResult result = Translator
                            .TranslateAsync("Hello world", cfg, cts.Token)
                            .GetAwaiter().GetResult();
                        if (!string.IsNullOrEmpty(result.Error))
                            sb.AppendLine("translate=FAIL|" + result.Error);
                        else
                            sb.AppendLine("translate=OK|" + result.Text
                                .Replace("\r", " ").Replace("\n", " "));
                    }
                }
                catch (Exception ex)
                {
                    sb.AppendLine("translate=EXCEPTION|" + ex.Message);
                }

                Process process = Process.GetCurrentProcess();
                sb.AppendLine("memory-private-mb=" + (process.PrivateMemorySize64 / 1024 / 1024));
                sb.AppendLine("memory-ws-mb=" + (process.WorkingSet64 / 1024 / 1024));
            }
            catch (Exception ex)
            {
                sb.AppendLine("selftest=FAIL|" + ex.Message);
            }

            string text = sb.ToString();
            try
            {
                File.WriteAllText(outPath, text, new UTF8Encoding(false));
            }
            catch
            {
            }
            try
            {
                Console.WriteLine(text);
            }
            catch
            {
            }
        }
    }
}
