using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace KissDesktop
{
    /// <summary>
    /// 翻译浮窗：无边框、置顶、**显示时不抢焦点**，靠近光标，20 秒后自动收起。
    /// 用原生 WinForms 绘制，不加载浏览器/React，内存只有 Electron 的零头。
    /// </summary>
    public sealed class PopupForm : Form
    {
        private const int DesignWidth = 420;
        private const int AutoHideMs = 20000;

        private readonly Action _openSettings;
        private readonly Label _header;
        private readonly Button _settingsButton;
        private readonly Button _closeButton;
        private readonly Label _source;
        private readonly Label _phonetic;
        private readonly Label _explain;
        private readonly Label _translation;
        private readonly Button _copyButton;
        private readonly Button _speakSourceButton;
        private readonly Button _speakResultButton;
        private readonly Timer _hideTimer = new Timer();
        private readonly Timer _copyTimer = new Timer();

        private string _sourceText = "";
        private string _resultText = "";
        private bool _layingOut;
        private bool _hasBeenActivated;
        private bool _speakingSource;
        private bool _speakingResult;
        // 注意：窗体隐藏时 Control.Visible 永远返回 false（父窗口不可见），
        // 不能用它做布局判断，否则高度会算成最小、译文被裁掉。用这组显式标志。
        private bool _showSource;
        private bool _showPhonetic;
        private bool _showExplain;
        private bool _showTranslation;
        private bool _showButtons;

        public PopupForm(Icon icon, Action openSettings)
        {
            _openSettings = openSettings;

            Text = "kiss-desktop";
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.White;
            DoubleBuffered = true;
            AutoScaleMode = AutoScaleMode.None;
            Font = Theme.UiFont(9f, FontStyle.Regular);
            Icon = icon;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint
                     | ControlStyles.UserPaint, true);
            ClientSize = new Size(S(DesignWidth), S(120));

            _header = MakeLabel("kiss-desktop", 8f, Theme.Secondary);
            _source = MakeLabel("", 9f, Theme.Secondary);
            _phonetic = MakeLabel("", 9f, Theme.Teal);
            _explain = MakeLabel("", 8.5f, Theme.Secondary);
            _translation = MakeLabel("", 11.5f, Theme.Text);

            _settingsButton = MakeButton("设置", 8f, false);
            _closeButton = MakeButton("×", 12f, false);
            _copyButton = MakeButton("复制译文", 8.5f, true);
            _speakSourceButton = MakeButton("朗读原文", 8.5f, true);
            _speakResultButton = MakeButton("朗读译文", 8.5f, true);

            // 顶部栏是固定显示的（MakeLabel/MakeButton 默认隐藏，这里显式打开）
            _header.Visible = true;
            _settingsButton.Visible = true;
            _closeButton.Visible = true;

            _settingsButton.Click += delegate
            {
                Hide();
                if (_openSettings != null) _openSettings();
            };
            _closeButton.Click += delegate { Hide(); };
            _copyButton.Click += delegate { CopyResult(); };
            _speakSourceButton.Click += delegate { ToggleSpeak(true); };
            _speakResultButton.Click += delegate { ToggleSpeak(false); };

            _hideTimer.Interval = AutoHideMs;
            _hideTimer.Tick += OnHideTimerTick;
            _copyTimer.Interval = 1200;
            _copyTimer.Tick += delegate
            {
                _copyTimer.Stop();
                _copyButton.Text = "复制译文";
            };

            Controls.Add(_header);
            Controls.Add(_source);
            Controls.Add(_phonetic);
            Controls.Add(_explain);
            Controls.Add(_translation);
            Controls.Add(_copyButton);
            Controls.Add(_speakSourceButton);
            Controls.Add(_speakResultButton);
            Controls.Add(_settingsButton);
            Controls.Add(_closeButton);
        }

        protected override bool ShowWithoutActivation
        {
            get { return true; }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE;
                cp.ClassStyle |= NativeMethods.CS_DROPSHADOW;
                return cp;
            }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (Width <= 0 || Height <= 0) return;
            Region old = Region;
            using (GraphicsPath path = Theme.RoundedRect(
                       new Rectangle(0, 0, Width, Height), S(8)))
            {
                Region = new Region(path);
            }
            if (old != null) old.Dispose();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (SolidBrush top = new SolidBrush(Theme.Teal))
                e.Graphics.FillRectangle(top, 0, 0, Width, S(3));
            using (Pen border = new Pen(Theme.Border))
                e.Graphics.DrawRectangle(border, 0, 0, Width - 1, Height - 1);
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            Log.Write("浮窗 visible=" + Visible);
        }

        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            _hasBeenActivated = true;
            Log.Write("浮窗 activated");
        }

        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            Log.Write("浮窗 deactivate");
            // 只有用户点过浮窗（获得过焦点）后，点别处才收起；
            // 首次「无焦点显示」不能因为 Deactivate 立刻消失。
            if (_hasBeenActivated && Visible)
            {
                _hasBeenActivated = false;
                Hide();
            }
        }

        // ── 内容 ──────────────────────────────────────────────────────────
        public void ShowContent(string source, string translation, string error, bool loading)
        {
            SpeechService.Stop();
            ResetSpeaking();

            _sourceText = source ?? "";
            _resultText = translation ?? "";
            _source.Text = TextUtil.Truncate(_sourceText, 4000);
            _showSource = _source.Text.Length > 0;
            _source.Visible = _showSource;
            _phonetic.Text = "";
            _showPhonetic = false;
            _phonetic.Visible = false;
            _explain.Text = "";
            _showExplain = false;
            _explain.Visible = false;

            SetTranslationText(translation, error, loading);
            _showTranslation = _translation.Text.Length > 0;
            _showButtons = !loading && string.IsNullOrEmpty(error) && _resultText.Length > 0;
            _copyButton.Visible = _showButtons;
            _speakResultButton.Visible = _showButtons;
            _speakSourceButton.Visible = _showSource;

            LayoutContent();
            if (!Visible) Show();
            ResetHideTimer();
            Log.Write("浮窗显示内容 loading=" + loading + " resultLen=" + _resultText.Length
                      + " bounds=" + Bounds.X + "," + Bounds.Y + " " + Bounds.Width + "x" + Bounds.Height);
        }

        public void UpdateTranslation(string translation, string error)
        {
            _resultText = translation ?? "";
            SetTranslationText(translation, error, false);
            _showTranslation = _translation.Text.Length > 0;
            _showButtons = string.IsNullOrEmpty(error) && _resultText.Length > 0;
            _copyButton.Visible = _showButtons;
            _speakResultButton.Visible = _showButtons;
            _speakSourceButton.Visible = _showSource;
            LayoutContent();
            if (!Visible) Show();
            ResetHideTimer();
            Log.Write("浮窗更新译文 resultLen=" + _resultText.Length + " error=" + (string.IsNullOrEmpty(error) ? "no" : "yes"));
        }

        public void UpdateDictionary(DictResult dict)
        {
            if (dict == null)
            {
                _phonetic.Text = "";
                _showPhonetic = false;
                _phonetic.Visible = false;
                _explain.Text = "";
                _showExplain = false;
                _explain.Visible = false;
            }
            else
            {
                _phonetic.Text = dict.PhoneticLine;
                _showPhonetic = _phonetic.Text.Length > 0;
                _phonetic.Visible = _showPhonetic;
                _explain.Text = dict.Explains != null && dict.Explains.Count > 0
                    ? dict.Explains[0] : "";
                _showExplain = _explain.Text.Length > 0;
                _explain.Visible = _showExplain;
            }
            if (Visible) LayoutContent();
        }

        private void SetTranslationText(string translation, string error, bool loading)
        {
            if (!string.IsNullOrEmpty(error))
            {
                _translation.Text = "翻译失败：" + error;
                _translation.ForeColor = Theme.Error;
            }
            else if (loading)
            {
                _translation.Text = "翻译中…";
                _translation.ForeColor = Theme.Secondary;
            }
            else
            {
                _translation.Text = translation ?? "";
                _translation.ForeColor = Theme.Text;
            }
            _translation.Visible = _translation.Text.Length > 0;
        }

        // ── 布局 ──────────────────────────────────────────────────────────
        private void LayoutContent()
        {
            if (_layingOut) return;
            _layingOut = true;
            try
            {
                int pad = S(14);
                int width = S(DesignWidth);
                int inner = width - pad * 2;
                int y = pad;

                _header.SetBounds(pad, y, inner - S(76), S(20));
                _closeButton.SetBounds(width - pad - S(24), y - S(3), S(24), S(24));
                _settingsButton.SetBounds(width - pad - S(24) - S(4) - S(40), y - S(3), S(40), S(24));
                y += S(22);

                if (_showSource)
                {
                    int h = Math.Min(Measure(_source.Text, _source.Font, inner), S(110));
                    _source.SetBounds(pad, y, inner, h);
                    y += h + S(8);
                }
                if (_showPhonetic)
                {
                    int h = Math.Min(Measure(_phonetic.Text, _phonetic.Font, inner), S(22));
                    _phonetic.SetBounds(pad, y, inner, h);
                    y += h + S(2);
                }
                if (_showExplain)
                {
                    int h = Math.Min(Measure(_explain.Text, _explain.Font, inner), S(20));
                    _explain.SetBounds(pad, y, inner, h);
                    y += h + S(4);
                }

                int translationHeight = Measure(_translation.Text, _translation.Font, inner);
                translationHeight = Math.Min(Math.Max(translationHeight, S(24)), S(330));
                _translation.SetBounds(pad, y, inner, translationHeight);
                y += translationHeight + S(8);

                bool anyButton = _showButtons || _showSource;
                if (anyButton)
                {
                    int x = pad;
                    int h = S(24);
                    if (_showButtons)
                    {
                        _copyButton.SetBounds(x, y, S(76), h);
                        x += S(80);
                    }
                    if (_showButtons)
                    {
                        _speakResultButton.SetBounds(x, y, S(76), h);
                        x += S(80);
                    }
                    if (_showSource)
                    {
                        _speakSourceButton.SetBounds(x, y, S(76), h);
                    }
                    y += h;
                }
                y += pad;

                int maxHeight = Screen.FromPoint(Cursor.Position).WorkingArea.Height - S(40);
                int height = Math.Min(Math.Max(y, S(92)), Math.Max(S(92), maxHeight));
                ClientSize = new Size(width, height);
                PositionNearCursor();
            }
            finally
            {
                _layingOut = false;
            }
        }

        private int Measure(string text, Font font, int width)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            Size size = TextRenderer.MeasureText(
                text, font, new Size(width, int.MaxValue),
                TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl
                | TextFormatFlags.NoPadding);
            return size.Height + S(2);
        }

        private void PositionNearCursor()
        {
            NativeMethods.POINT point;
            if (!NativeMethods.GetCursorPos(out point)) return;

            Screen screen = Screen.FromPoint(new Point(point.X, point.Y));
            Rectangle area = screen.WorkingArea;

            int x = point.X + S(12);
            if (x + Width > area.Right) x = point.X - Width - S(12);
            int y = point.Y + S(18);
            if (y + Height > area.Bottom) y = point.Y - Height - S(12);

            x = Math.Max(area.Left + S(4), Math.Min(x, area.Right - Width - S(4)));
            y = Math.Max(area.Top + S(4), Math.Min(y, area.Bottom - Height - S(4)));
            Location = new Point(x, y);
            Log.Write("浮窗定位 cursor=" + point.X + "," + point.Y + " -> " + x + "," + y
                      + " size=" + Width + "x" + Height + " work=" + area);
        }

        // ── 交互 ──────────────────────────────────────────────────────────
        private void CopyResult()
        {
            if (string.IsNullOrEmpty(_resultText)) return;
            try
            {
                Clipboard.SetText(_resultText);
                _copyButton.Text = "已复制";
                _copyTimer.Stop();
                _copyTimer.Start();
            }
            catch
            {
            }
        }

        private void ToggleSpeak(bool source)
        {
            bool alreadySource = _speakingSource;
            bool alreadyResult = _speakingResult;
            SpeechService.Stop();
            ResetSpeaking();

            if ((source && alreadySource) || (!source && alreadyResult))
            {
                ResetHideTimer();
                return;
            }

            string text = source ? _sourceText : _resultText;
            if (string.IsNullOrEmpty(text)) return;

            if (source) _speakingSource = true;
            else _speakingResult = true;
            UpdateSpeakButtons();

            string lang = SpeechService.GuessLang(text, source ? "en-US" : "zh-CN");
            SpeechService.Speak(text, lang, delegate
            {
                if (IsDisposed) return;
                ResetSpeaking();
            });
            ResetHideTimer();
        }

        private void ResetSpeaking()
        {
            _speakingSource = false;
            _speakingResult = false;
            UpdateSpeakButtons();
        }

        private void UpdateSpeakButtons()
        {
            _speakSourceButton.Text = _speakingSource ? "停止" : "朗读原文";
            _speakResultButton.Text = _speakingResult ? "停止" : "朗读译文";
            _speakSourceButton.ForeColor = _speakingSource ? Theme.Error : Theme.Teal;
            _speakResultButton.ForeColor = _speakingResult ? Theme.Error : Theme.Teal;
        }

        private void ResetHideTimer()
        {
            _hideTimer.Stop();
            _hideTimer.Interval = AutoHideMs;
            _hideTimer.Start();
        }

        private void OnHideTimerTick(object sender, EventArgs e)
        {
            if (Bounds.Contains(Cursor.Position))
            {
                ResetHideTimer();
                return;
            }
            _hideTimer.Stop();
            Hide();
        }

        // ── 控件工厂 ──────────────────────────────────────────────────────
        private Label MakeLabel(string text, float size, Color color)
        {
            Label label = new Label();
            label.Text = text;
            label.AutoSize = false;
            label.UseMnemonic = false;
            label.BackColor = Color.Transparent;
            label.ForeColor = color;
            label.Font = Theme.UiFont(size, FontStyle.Regular);
            label.Visible = false;
            return label;
        }

        private Button MakeButton(string text, float size, bool small)
        {
            Button button = new Button();
            button.Text = text;
            button.AutoSize = false;
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderSize = 0;
            button.FlatAppearance.MouseOverBackColor = Theme.TealLight;
            button.FlatAppearance.MouseDownBackColor = Color.FromArgb(214, 233, 226);
            button.BackColor = Color.White;
            button.ForeColor = Theme.Teal;
            button.Font = Theme.UiFont(size, small ? FontStyle.Regular : FontStyle.Bold);
            button.TabStop = false;
            button.Cursor = Cursors.Hand;
            button.UseVisualStyleBackColor = false;
            button.Visible = false;
            return button;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                try
                {
                    _hideTimer.Stop();
                    _hideTimer.Dispose();
                }
                catch
                {
                }
                try
                {
                    _copyTimer.Stop();
                    _copyTimer.Dispose();
                }
                catch
                {
                }
                SpeechService.Stop();
            }
            base.Dispose(disposing);
        }

        private int S(int px)
        {
            return (int)Math.Round(px * Theme.Scale);
        }
    }
}
