using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Text;
using System.Windows.Forms;

namespace KissDesktop
{
    /// <summary>
    /// 翻译浮窗：无边框、置顶、**显示时不抢焦点**，靠近光标，20 秒后自动收起。
    /// 底部不再有复制/朗读按钮；发音只放在「英/美音标」药丸里。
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
        private readonly PhoneticPill _ukPill;
        private readonly PhoneticPill _usPill;
        private readonly Label _explain;
        private readonly Label _translation;
        private readonly Timer _hideTimer = new Timer();

        private string _sourceText = "";
        private string _resultText = "";
        private bool _layingOut;
        private bool _hasBeenActivated;
        // 窗体隐藏时 Control.Visible 永远返回 false（父窗口不可见），
        // 不能用它做布局判断，用显式标志。
        private bool _showSource;
        private bool _showPhonetic;
        private bool _showExplain;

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
            ClientSize = new Size(S(DesignWidth), S(100));

            _header = MakeLabel("kiss-desktop", 8f, Theme.Secondary);
            _source = MakeLabel("", 9f, Theme.Secondary);
            _ukPill = new PhoneticPill();
            _usPill = new PhoneticPill();
            _explain = MakeLabel("", 8.5f, Theme.Secondary);
            _translation = MakeLabel("", 11.5f, Theme.Text);

            _settingsButton = MakeButton("设置", 8f, false);
            _closeButton = MakeButton("×", 12f, false);

            _header.Visible = true;
            _settingsButton.Visible = true;
            _closeButton.Visible = true;

            _settingsButton.Click += delegate
            {
                SpeechService.Stop();
                ResetPills();
                Hide();
                if (_openSettings != null) _openSettings();
            };
            _closeButton.Click += delegate
            {
                SpeechService.Stop();
                ResetPills();
                Hide();
            };

            _hideTimer.Interval = AutoHideMs;
            _hideTimer.Tick += OnHideTimerTick;

            Controls.Add(_header);
            Controls.Add(_source);
            Controls.Add(_ukPill);
            Controls.Add(_usPill);
            Controls.Add(_explain);
            Controls.Add(_translation);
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
            if (!Visible)
            {
                SpeechService.Stop();
                ResetPills();
            }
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
            ResetPills();
            HidePills();

            _sourceText = source ?? "";
            _resultText = translation ?? "";
            _source.Text = TextUtil.Truncate(_sourceText, 4000);
            _showSource = _source.Text.Length > 0;
            _source.Visible = _showSource;

            SetTranslationText(translation, error, loading);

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
            LayoutContent();
            if (!Visible) Show();
            ResetHideTimer();
            Log.Write("浮窗更新译文 resultLen=" + _resultText.Length + " error="
                      + (string.IsNullOrEmpty(error) ? "no" : "yes"));
        }

        public void UpdateDictionary(DictResult dict)
        {
            HidePills();
            if (dict != null)
            {
                string word = string.IsNullOrEmpty(dict.Word) ? _sourceText : dict.Word;

                if (!string.IsNullOrEmpty(dict.UkPhone))
                {
                    _ukPill.SetContent(word, "uk", "英 /" + dict.UkPhone + "/");
                    _ukPill.Visible = true;
                }
                if (!string.IsNullOrEmpty(dict.UsPhone))
                {
                    _usPill.SetContent(word, "us", "美 /" + dict.UsPhone + "/");
                    _usPill.Visible = true;
                }

                StringBuilder explainText = new StringBuilder();
                if (dict.Explains != null)
                {
                    for (int i = 0; i < dict.Explains.Count; i++)
                    {
                        string item = TextUtil.StripExplanationDashes(dict.Explains[i]);
                        if (string.IsNullOrEmpty(item)) continue;
                        if (explainText.Length > 0) explainText.Append("；");
                        explainText.Append(item);
                    }
                }
                _explain.Text = TextUtil.StripExplanationDashes(explainText.ToString());
                _showExplain = _explain.Text.Length > 0;
                _explain.Visible = _showExplain;
            }

            _showPhonetic = _ukPill.Visible || _usPill.Visible;
            if (Visible)
            {
                LayoutContent();
                ResetHideTimer();
            }
        }

        private void HidePills()
        {
            _ukPill.Visible = false;
            _usPill.Visible = false;
            _showPhonetic = false;
            _explain.Text = "";
            _showExplain = false;
            _explain.Visible = false;
        }

        private void ResetPills()
        {
            if (_ukPill != null) _ukPill.ResetPlaying();
            if (_usPill != null) _usPill.ResetPlaying();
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
                    int pillH = S(26);
                    int gap = S(8);
                    int rowY = y;
                    int x = pad;
                    if (_ukPill.Visible)
                    {
                        _ukPill.SetBounds(x, rowY, _ukPill.Width, pillH);
                        x += _ukPill.Width + gap;
                    }
                    if (_usPill.Visible)
                    {
                        if (x + _usPill.Width > pad + inner)
                        {
                            x = pad;
                            rowY += pillH + S(6);
                        }
                        _usPill.SetBounds(x, rowY, _usPill.Width, pillH);
                    }
                    y = rowY + pillH + S(8);
                }

                if (_showExplain)
                {
                    int h = Math.Min(Measure(_explain.Text, _explain.Font, inner), S(48));
                    _explain.SetBounds(pad, y, inner, h);
                    y += h + S(6);
                }

                int translationHeight = Measure(_translation.Text, _translation.Font, inner);
                translationHeight = Math.Min(Math.Max(translationHeight, S(24)), S(330));
                _translation.SetBounds(pad, y, inner, translationHeight);
                y += translationHeight + S(8);

                y += pad - S(4);

                int maxHeight = Screen.FromPoint(Cursor.Position).WorkingArea.Height - S(40);
                int height = Math.Min(Math.Max(y, S(80)), Math.Max(S(80), maxHeight));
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

        // ── 自动收起 ──────────────────────────────────────────────────────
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
