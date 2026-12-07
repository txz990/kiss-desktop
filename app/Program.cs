using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace KissDesktop
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            try
            {
                NativeMethods.SetProcessDPIAware();
            }
            catch
            {
            }

            if (HasFlag(args, "--capture-test"))
            {
                CaptureTest.Run(GetOutPath(args, Path.Combine(Path.GetTempPath(), "kiss-desktop-capture.txt")));
                return;
            }

            if (HasFlag(args, "--selftest"))
            {
                SelfTest.Run(GetOutPath(args, Path.Combine(Path.GetTempPath(), "kiss-desktop-selftest.txt")));
                return;
            }

            if (HasFlag(args, "--demo-popup"))
            {
                RunDemoPopup();
                return;
            }

            bool created;
            Mutex mutex = new Mutex(true, "Local\\kiss-desktop-single", out created);
            if (!created)
            {
                // 已有实例：广播一个消息让它把设置页拉出来，本进程直接退出
                uint message = NativeMethods.RegisterWindowMessage("kiss-desktop-open-settings");
                if (message != 0)
                {
                    NativeMethods.PostMessage(
                        new IntPtr(NativeMethods.HWND_BROADCAST), message, IntPtr.Zero, IntPtr.Zero);
                }
                Thread.Sleep(120);
                return;
            }

            try
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs e)
                {
                    Log.Error("UI 线程异常", e.Exception);
                };
                AppDomain.CurrentDomain.UnhandledException += delegate(object sender, UnhandledExceptionEventArgs e)
                {
                    Log.Error("未处理异常", e.ExceptionObject as Exception);
                };

                using (AppContext context = new AppContext())
                {
                    Application.Run(context);
                }
            }
            finally
            {
                if (created)
                {
                    try
                    {
                        mutex.ReleaseMutex();
                    }
                    catch
                    {
                    }
                }
                mutex.Dispose();
            }
        }

        private static void RunDemoPopup()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            AppIcon icon = new AppIcon(32);
            PopupForm form = new PopupForm(icon.Icon, delegate
            {
                MessageBox.Show("设置按钮可用", "kiss-desktop", MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            });
            using (DemoContext context = new DemoContext(form, icon))
            {
                Application.Run(context);
            }
        }

        private sealed class DemoContext : ApplicationContext
        {
            private readonly AppIcon _icon;
            private readonly System.Windows.Forms.Timer _timer;

            public DemoContext(PopupForm form, AppIcon icon)
            {
                _icon = icon;
                form.FormClosed += delegate { ExitThread(); };
                form.ShowContent("hello", "你好", null, false);
                DictResult demoDict = new DictResult();
                demoDict.Word = "hello";
                demoDict.UkPhone = "hə'ləʊ";
                demoDict.UsPhone = "hə'loʊ";
                demoDict.Explains.Add("-n. 招呼，问候；（Hello）（法、印、美、俄）埃洛（人名）");
                demoDict.Explains.Add("-v. 说（或大声说）「喂」；打招呼");
                form.UpdateDictionary(demoDict);
                _timer = new System.Windows.Forms.Timer();
                _timer.Interval = 120000;
                _timer.Tick += delegate { _timer.Stop(); form.Close(); };
                _timer.Start();
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    try
                    {
                        _timer.Stop();
                        _timer.Dispose();
                    }
                    catch
                    {
                    }
                    try
                    {
                        _icon.Dispose();
                    }
                    catch
                    {
                    }
                }
                base.Dispose(disposing);
            }
        }

        private static bool HasFlag(string[] args, string flag)
        {
            if (args == null) return false;
            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        private static string GetOutPath(string[] args, string fallback)
        {
            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    if (args[i] != null && args[i].StartsWith("--out:", StringComparison.OrdinalIgnoreCase))
                        return args[i].Substring("--out:".Length);
                }
            }
            return fallback;
        }
    }
}
