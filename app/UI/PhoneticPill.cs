using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace KissDesktop
{
    /// <summary>
    /// 音标药丸：浅青底、圆角，内容是「英 /hə'ləʊ/ 🔊」或「美 /hə'loʊ/ 🔊」。
    /// 点击整颗药丸用对应口音朗读；参考百度翻译的交互，替代底部朗读按钮。
    /// </summary>
    public sealed class PhoneticPill : Control
    {
        private string _label = "";
        private string _word = "";
        private string _accent = "uk";
        private bool _playing;
        private bool _hover;

        public PhoneticPill()
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.AllPaintingInWmPaint
                     | ControlStyles.UserPaint
                     | ControlStyles.ResizeRedraw, true);
            BackColor = Color.White;
            ForeColor = Theme.Teal;
            Font = Theme.UiFont(9f, FontStyle.Regular);
            Cursor = Cursors.Hand;
            Visible = false;
            Height = S(26);
        }

        public void SetContent(string word, string accent, string label)
        {
            _word = word ?? "";
            _accent = string.IsNullOrEmpty(accent) ? "uk" : accent;
            _label = label ?? "";
            Width = MeasureWidth();
            Invalidate();
        }

        public void ResetPlaying()
        {
            _playing = false;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;

            Rectangle rect = new Rectangle(0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1));
            Color background = _playing
                ? Color.FromArgb(206, 230, 221)
                : (_hover ? Color.FromArgb(220, 238, 232) : Theme.TealLight);
            using (GraphicsPath path = Theme.RoundedRect(rect, S(13)))
            using (SolidBrush brush = new SolidBrush(background))
                e.Graphics.FillPath(brush, path);

            int pad = S(10);
            int icon = S(14);
            Rectangle textRect = new Rectangle(pad, 0, Math.Max(1, Width - pad - icon - S(6)), Height);
            TextRenderer.DrawText(
                e.Graphics, _label, Font, textRect, Theme.Teal,
                TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter);

            DrawSpeaker(e.Graphics, Width - pad - icon, (Height - icon) / 2, icon, Theme.Teal);
        }

        private void DrawSpeaker(Graphics g, int x, int y, int size, Color color)
        {
            using (SolidBrush brush = new SolidBrush(color))
            using (Pen pen = new Pen(color, Math.Max(1f, size * 0.08f)))
            {
                int bodyW = Math.Max(2, size * 4 / 14);
                int bodyH = Math.Max(3, size * 5 / 14);
                int bx = x;
                int by = y + (size - bodyH) / 2;
                g.FillRectangle(brush, bx, by, bodyW, bodyH);

                Point[] cone = new Point[]
                {
                    new Point(bx + bodyW, by),
                    new Point(x + size * 9 / 14, y),
                    new Point(x + size * 9 / 14, y + size),
                    new Point(bx + bodyW, by + bodyH)
                };
                g.FillPolygon(brush, cone);

                g.DrawArc(pen, x + size * 7 / 14, y + size * 3 / 14,
                          size * 4 / 14, size * 8 / 14, -50, 100);
                g.DrawArc(pen, x + size * 10 / 14, y + size / 14,
                          size * 6 / 14, size * 12 / 14, -50, 100);
            }
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            _hover = true;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _hover = false;
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left) return;

            if (_playing)
            {
                SpeechService.Stop();
                _playing = false;
                Invalidate();
                return;
            }

            // 切换口音时，另一颗药丸的播放状态要复位
            if (Parent != null)
            {
                for (int i = 0; i < Parent.Controls.Count; i++)
                {
                    PhoneticPill other = Parent.Controls[i] as PhoneticPill;
                    if (other != null && other != this) other.ResetPlaying();
                }
            }

            SpeechService.Stop();
            _playing = true;
            Invalidate();
            string lang = _accent == "uk" ? "en-GB" : "en-US";
            SpeechService.Speak(_word, lang, delegate
            {
                if (IsDisposed) return;
                _playing = false;
                Invalidate();
            });
        }

        private int MeasureWidth()
        {
            Size size = TextRenderer.MeasureText(
                _label, Font, new Size(2000, Height),
                TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
            return Math.Max(S(64), size.Width + S(40));
        }

        private int S(int px)
        {
            return (int)Math.Round(px * Theme.Scale);
        }
    }
}
