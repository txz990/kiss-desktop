using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace KissDesktop
{
    /// <summary>
    /// 应用主上下文：托盘、全局热键、取词线程、翻译与浮窗的生命周期。
    /// </summary>
    public sealed class AppContext : ApplicationContext
    {
        private const int HotkeyId = 1;
        private const int TestHotkeyId = 2;
        private const int CaptureTimeoutMs = 2600;

        private AppConfig _config;
        private readonly Control _marshaler;
        private readonly MessageWindow _messageWindow;
        private readonly AppIcon _icon;

        private NotifyIcon _tray;
        private ToolStripMenuItem _autoLaunchItem;
        private PopupForm _popup;
        private SettingsForm _settings;

        private Hotkey _registeredHotkey;
        private bool _capturing;
        private int _generation;
        private System.Threading.Timer _watchdog;
        private readonly System.Windows.Forms.Timer _trimTimer;
        private CancellationTokenSource _translationCts;
        private bool _exiting;

        public AppContext()
        {
            _config = Config.Load();

            _marshaler = new Control();
            _marshaler.CreateControl();

            _icon = new AppIcon(32);
            _messageWindow = new MessageWindow(OnHotkey, OpenSettings, OnTaskbarCreated);

            CreateTray();
            RegisterStartupHotkey();

            // 空闲时定期把工作集还给系统：后台常驻不应长期占着几十 MB 已用页。
            _trimTimer = new System.Windows.Forms.Timer();
            _trimTimer.Interval = 60000;
            _trimTimer.Tick += delegate { TrimMemoryIfIdle(); };
            _trimTimer.Start();

            try
            {
                Autostart.Set(_config.AutoLaunch);
            }
            catch (Exception ex)
            {
                Log.Error("同步开机自启动失败", ex);
            }

            Log.Write("启动 kiss-desktop，热键 " + _config.Hotkey.Display);
        }

        // ── 热键 ──────────────────────────────────────────────────────────
        private void RegisterStartupHotkey()
        {
            if (TryRegister(_config.Hotkey)) return;

            Log.Write("启动热键注册失败: " + _config.Hotkey.Display);
            Hotkey fallback = new Hotkey();
            if (!SameHotkey(_config.Hotkey, fallback) && TryRegister(fallback))
            {
                _config.Hotkey = fallback;
                Config.Save(_config);
                UpdateTrayText();
                ShowBalloon("热键被占用", "原热键不可用，已改用 Alt+D。可在设置中更换。");
                return;
            }
            ShowBalloon("热键注册失败", "请在设置里换一个组合键。");
        }

        private bool TryRegister(Hotkey hotkey)
        {
            if (hotkey == null) return false;
            if (hotkey.Register(_messageWindow.Handle, HotkeyId))
            {
                _registeredHotkey = hotkey.Clone();
                return true;
            }
            return false;
        }

        private void SuspendHotkey()
        {
            if (_registeredHotkey == null) return;
            _registeredHotkey.Unregister(_messageWindow.Handle, HotkeyId);
            _registeredHotkey = null;
        }

        private void ResumeHotkey()
        {
            if (_exiting || _registeredHotkey != null) return;

            if (TryRegister(_config.Hotkey))
            {
                UpdateTrayText();
                return;
            }

            Log.Write("恢复热键失败: " + _config.Hotkey.Display);
            Hotkey fallback = new Hotkey();
            if (TryRegister(fallback))
            {
                _config.Hotkey = fallback;
                Config.Save(_config);
                UpdateTrayText();
                ShowBalloon("热键被占用", "原热键不可用，已改用 Alt+D。");
            }
            else
            {
                ShowBalloon("热键注册失败", "请在设置里换一个组合键。");
            }
        }

        /// <summary>设置页用：临时注册一下，确认没有被别的程序占用。</summary>
        private bool TestHotkey(Hotkey hotkey)
        {
            if (hotkey == null) return false;
            if (_registeredHotkey != null) SuspendHotkey();
            bool ok = hotkey.Register(_messageWindow.Handle, TestHotkeyId);
            if (ok) NativeMethods.UnregisterHotKey(_messageWindow.Handle, TestHotkeyId);
            return ok;
        }

        private void OnHotkey()
        {
            if (_exiting || _capturing) return;
            BeginCapture();
        }

        // ── 取词 ──────────────────────────────────────────────────────────
        private void BeginCapture()
        {
            HidePopup();
            SpeechService.Stop();
            CancelTranslation();

            int generation = ++_generation;
            _capturing = true;

            DisposeWatchdog();
            _watchdog = new System.Threading.Timer(delegate
            {
                Post(delegate { OnCaptureTimeout(generation); });
            }, null, CaptureTimeoutMs, Timeout.Infinite);

            try
            {
                Thread thread = new Thread(delegate()
                {
                    CaptureResult result;
                    try
                    {
                        result = SelectionCapture.Capture();
                    }
                    catch (Exception ex)
                    {
                        result = CaptureResult.Failure("取词异常：" + ex.Message, "Exception", 0);
                    }
                    Post(delegate { OnCaptureDone(generation, result); });
                });
                thread.SetApartmentState(ApartmentState.STA);
                thread.IsBackground = true;
                thread.Start();
            }
            catch (Exception ex)
            {
                _capturing = false;
                DisposeWatchdog();
                Log.Error("启动取词线程失败", ex);
                ShowBalloon("取词失败", ex.Message);
            }
        }

        private void OnCaptureDone(int generation, CaptureResult result)
        {
            if (generation != _generation) return;

            _capturing = false;
            DisposeWatchdog();

            if (result == null)
            {
                ShowBalloon("取词失败", "没有拿到结果。");
                return;
            }

            if (result.Ok)
            {
                Log.Write("取词 " + result.Method + " " + result.ElapsedMs + "ms class="
                          + result.WindowClass + " len=" + result.Text.Length);
                ShowAndTranslate(result.Text, generation);
            }
            else
            {
                Log.Write("取词失败 " + result.ElapsedMs + "ms class=" + result.WindowClass
                          + " error=" + result.Error);
                ShowBalloon("没有取到文字", result.Error);
            }
        }

        private void OnCaptureTimeout(int generation)
        {
            if (generation != _generation || !_capturing) return;
            _capturing = false;
            _generation++;
            DisposeWatchdog();
            Log.Write("取词超时");
            ShowBalloon("取词超时", "目标程序可能没有响应，请稍后再试。");
        }

        private void DisposeWatchdog()
        {
            if (_watchdog == null) return;
            try
            {
                _watchdog.Dispose();
            }
            catch
            {
            }
            _watchdog = null;
        }

        // ── 翻译 / 浮窗 ───────────────────────────────────────────────────
        private async void ShowAndTranslate(string source, int generation)
        {
            try
            {
                CancelTranslation();
                _translationCts = new CancellationTokenSource();
                CancellationToken token = _translationCts.Token;

                EnsurePopup();
                string displaySource = TextUtil.Truncate(source, 4000);

                if (DictionaryLookup.IsLookupable(source))
                {
                    Task<DictResult> dictTask = DictionaryLookup.LookupAsync(source, token);
                    Task continuation = dictTask.ContinueWith(delegate(Task<DictResult> task)
                    {
                        if (task.Status != TaskStatus.RanToCompletion || task.Result == null) return;
                        DictResult dict = task.Result;
                        Post(delegate
                        {
                            if (generation == _generation && _popup != null) _popup.UpdateDictionary(dict);
                        });
                    });
                }

                Task<TranslationResult> translationTask =
                    Translator.TranslateAsync(source, _config, token);
                Task finished = await Task.WhenAny(translationTask, Task.Delay(220));

                if (generation != _generation) return;

                bool autoSpoke = false;
                if (finished == translationTask)
                {
                    TranslationResult result = await translationTask;
                    if (generation != _generation) return;
                    _popup.ShowContent(displaySource, result.Text, result.Error, false);
                }
                else
                {
                    _popup.ShowContent(displaySource, "", null, true);
                    if (_config.AutoSpeak)
                    {
                        AutoSpeak(source);
                        autoSpoke = true;
                    }
                    TranslationResult result = await translationTask;
                    if (generation != _generation) return;
                    _popup.UpdateTranslation(result.Text, result.Error);
                }

                if (!autoSpoke && _config.AutoSpeak) AutoSpeak(source);
            }
            catch (Exception ex)
            {
                Log.Error("显示翻译失败", ex);
                if (generation == _generation) ShowBalloon("翻译失败", ex.Message);
            }
        }

        private void AutoSpeak(string source)
        {
            if (string.IsNullOrEmpty(source)) return;
            SpeechService.Speak(source, SpeechService.GuessLang(source, "en-US"), null);
        }

        private void EnsurePopup()
        {
            if (_popup == null || _popup.IsDisposed)
                _popup = new PopupForm(_icon.Icon, OpenSettings);
        }

        private void HidePopup()
        {
            if (_popup != null && !_popup.IsDisposed) _popup.Hide();
        }

        private void CancelTranslation()
        {
            if (_translationCts == null) return;
            try
            {
                _translationCts.Cancel();
            }
            catch
            {
            }
            try
            {
                _translationCts.Dispose();
            }
            catch
            {
            }
            _translationCts = null;
        }

        private void TranslateClipboard()
        {
            string text = "";
            try
            {
                text = Clipboard.GetText(TextDataFormat.UnicodeText);
            }
            catch
            {
            }
            if (string.IsNullOrEmpty(text) || text.Trim().Length == 0)
            {
                ShowBalloon("翻译剪贴板", "剪贴板里没有文本。");
                return;
            }

            HidePopup();
            SpeechService.Stop();
            CancelTranslation();
            DisposeWatchdog();
            _capturing = false;
            int generation = ++_generation;
            ShowAndTranslate(text.Trim(), generation);
        }

        // ── 设置 ──────────────────────────────────────────────────────────
        private void OpenSettings()
        {
            if (_exiting) return;
            if (_settings != null && !_settings.IsDisposed)
            {
                _settings.Activate();
                _settings.BringToFront();
                return;
            }

            SuspendHotkey();
            try
            {
                _settings = new SettingsForm(_config, TestHotkey, SaveConfigFromSettings);
                _settings.SetIcon(_icon.Icon);
                _settings.FormClosed += delegate
                {
                    _settings = null;
                    ResumeHotkey();
                    // 设置页控件多，关闭后回收一次托管堆，再把工作集还给系统
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    GC.Collect();
                    TrimMemoryIfIdle();
                };
                _settings.Show();
                _settings.Activate();
            }
            catch (Exception ex)
            {
                Log.Error("打开设置失败", ex);
                if (_settings != null)
                {
                    try
                    {
                        _settings.Dispose();
                    }
                    catch
                    {
                    }
                    _settings = null;
                }
                ResumeHotkey();
                MessageBox.Show("打开设置页失败：" + ex.Message, "kiss-desktop",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void SaveConfigFromSettings(AppConfig config)
        {
            _config = config;
            Config.Save(_config);
            Autostart.Set(_config.AutoLaunch);
            if (_autoLaunchItem != null) _autoLaunchItem.Checked = _config.AutoLaunch;
            UpdateTrayText();
            Log.Write("设置已保存，热键 " + _config.Hotkey.Display + "，引擎 " + _config.Engine.Type);
        }

        // ── 托盘 ──────────────────────────────────────────────────────────
        private void CreateTray()
        {
            if (_tray != null)
            {
                try
                {
                    _tray.Visible = false;
                    _tray.Dispose();
                }
                catch
                {
                }
                _tray = null;
            }

            _tray = new NotifyIcon();
            _tray.Icon = _icon.Icon;
            _tray.Text = TrayText();
            _tray.Visible = true;

            ContextMenuStrip menu = new ContextMenuStrip();
            ToolStripMenuItem settingsItem = new ToolStripMenuItem("设置");
            settingsItem.Click += delegate { OpenSettings(); };
            ToolStripMenuItem clipboardItem = new ToolStripMenuItem("翻译剪贴板");
            clipboardItem.Click += delegate { TranslateClipboard(); };

            _autoLaunchItem = new ToolStripMenuItem("开机自动启动");
            _autoLaunchItem.Checked = _config.AutoLaunch;
            _autoLaunchItem.Click += delegate { ToggleAutoLaunch(); };

            ToolStripMenuItem exitItem = new ToolStripMenuItem("退出");
            exitItem.Click += delegate { Exit(); };

            menu.Items.Add(settingsItem);
            menu.Items.Add(clipboardItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(_autoLaunchItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(exitItem);

            _tray.ContextMenuStrip = menu;
            _tray.DoubleClick += delegate { OpenSettings(); };
        }

        private void ToggleAutoLaunch()
        {
            _config.AutoLaunch = !_config.AutoLaunch;
            Autostart.Set(_config.AutoLaunch);
            Config.Save(_config);
            if (_autoLaunchItem != null) _autoLaunchItem.Checked = _config.AutoLaunch;
        }

        private string TrayText()
        {
            string text = "kiss-desktop 划词翻译（" + _config.Hotkey.Display + "）";
            if (text.Length > 63) text = text.Substring(0, 63);
            return text;
        }

        private void UpdateTrayText()
        {
            if (_tray != null) _tray.Text = TrayText();
        }

        private void OnTaskbarCreated()
        {
            CreateTray();
        }

        private void ShowBalloon(string title, string message)
        {
            if (_tray == null) return;
            try
            {
                _tray.BalloonTipTitle = title ?? "kiss-desktop";
                _tray.BalloonTipText = TextUtil.Truncate(message ?? "", 240);
                _tray.ShowBalloonTip(3000);
            }
            catch
            {
            }
        }

        /// <summary>没有浮窗、没有设置页、没有取词/翻译时才回收工作集。</summary>
        private void TrimMemoryIfIdle()
        {
            if (_exiting || _capturing || _settings != null) return;
            if (_popup != null && _popup.Visible) return;
            try
            {
                NativeMethods.EmptyWorkingSet(NativeMethods.GetCurrentProcess());
            }
            catch
            {
            }
        }

        // ── 线程 ──────────────────────────────────────────────────────────
        private void Post(Action action)
        {
            if (action == null || _exiting) return;
            try
            {
                if (_marshaler != null && _marshaler.IsHandleCreated)
                    _marshaler.BeginInvoke(action);
                else
                    action();
            }
            catch (Exception ex)
            {
                Log.Error("投递 UI 任务失败", ex);
            }
        }

        private static bool SameHotkey(Hotkey a, Hotkey b)
        {
            if (a == null || b == null) return a == b;
            return a.Ctrl == b.Ctrl && a.Alt == b.Alt && a.Shift == b.Shift && a.Key == b.Key;
        }

        // ── 退出 ──────────────────────────────────────────────────────────
        private void Exit()
        {
            if (_exiting) return;
            _exiting = true;

            SuspendHotkey();
            CancelTranslation();
            DisposeWatchdog();
            SpeechService.Stop();
            if (_trimTimer != null)
            {
                try
                {
                    _trimTimer.Stop();
                    _trimTimer.Dispose();
                }
                catch
                {
                }
            }

            try
            {
                if (_popup != null)
                {
                    _popup.Close();
                    _popup.Dispose();
                    _popup = null;
                }
            }
            catch
            {
            }
            try
            {
                if (_settings != null)
                {
                    _settings.Close();
                    _settings.Dispose();
                    _settings = null;
                }
            }
            catch
            {
            }
            try
            {
                if (_tray != null)
                {
                    _tray.Visible = false;
                    _tray.Dispose();
                    _tray = null;
                }
            }
            catch
            {
            }
            try
            {
                _messageWindow.Dispose();
            }
            catch
            {
            }
            try
            {
                _marshaler.Dispose();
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
            Log.Write("退出");
            ExitThread();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !_exiting)
            {
                _exiting = true;
                SuspendHotkey();
                if (_trimTimer != null)
                {
                    try
                    {
                        _trimTimer.Stop();
                        _trimTimer.Dispose();
                    }
                    catch
                    {
                    }
                }
                try
                {
                    if (_tray != null)
                    {
                        _tray.Visible = false;
                        _tray.Dispose();
                    }
                }
                catch
                {
                }
                try
                {
                    _messageWindow.Dispose();
                }
                catch
                {
                }
                try
                {
                    _marshaler.Dispose();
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
}
