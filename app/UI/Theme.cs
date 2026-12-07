using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.Windows.Forms;

namespace KissDesktop
{
    internal static class Theme
    {
        public static readonly Color Teal = Color.FromArgb(15, 110, 86);
        public static readonly Color TealLight = Color.FromArgb(232, 243, 239);
        public static readonly Color Text = Color.FromArgb(26, 26, 26);
        public static readonly Color Secondary = Color.FromArgb(95, 107, 102);
        public static readonly Color Border = Color.FromArgb(207, 224, 217);
        public static readonly Color Error = Color.FromArgb(192, 54, 44);

        private static readonly Dictionary<string, Font> FontCache = new Dictionary<string, Font>();
        private static readonly object FontLock = new object();

        /// <summary>
        /// 字体缓存：设置页控件很多，每次开窗都 new Font 会累积 GDI 对象和内存。
        /// 缓存后所有控件共享同一批字体（WinForms 控件不会 Dispose 传入的 Font）。
        /// </summary>
        public static Font UiFont(float size, FontStyle style)
        {
            string key = size.ToString("0.##", CultureInfo.InvariantCulture) + "|" + ((int)style);
            lock (FontLock)
            {
                Font cached;
                if (FontCache.TryGetValue(key, out cached)) return cached;
                Font font;
                try
                {
                    font = new Font("Microsoft YaHei UI", size, style);
                }
                catch
                {
                    font = new Font("Segoe UI", size, style);
                }
                FontCache[key] = font;
                return font;
            }
        }

        private static float _scale;

        /// <summary>
        /// 系统 DPI 缩放（150% → 1.5）。不要用 Control.DeviceDpi：
        /// 窗体句柄还没创建时它返回 96，会把布局算成 100% 的大小。
        /// </summary>
        public static float Scale
        {
            get
            {
                if (_scale > 0) return _scale;
                try
                {
                    uint dpi = NativeMethods.GetDpiForSystem();
                    _scale = dpi >= 96 ? dpi / 96f : 1f;
                }
                catch
                {
                    _scale = 1f;
                }
                return _scale;
            }
        }

        public static GraphicsPath RoundedRect(Rectangle bounds, int radius)
        {
            int d = radius * 2;
            GraphicsPath path = new GraphicsPath();
            if (radius <= 0)
            {
                path.AddRectangle(bounds);
                return path;
            }
            path.AddArc(bounds.Left, bounds.Top, d, d, 180, 90);
            path.AddArc(bounds.Right - d, bounds.Top, d, d, 270, 90);
            path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
            path.AddArc(bounds.Left, bounds.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    internal static class TextUtil
    {
        public static string Truncate(string text, int max)
        {
            if (text == null) return "";
            if (text.Length <= max) return text;
            return text.Substring(0, max) + "…";
        }
    }

    /// <summary>
    /// 运行时绘制的托盘/程序图标（青绿圆角方块 + 白色「译」）。
    /// 不依赖外部资源文件，打包永远只有一个 exe。
    /// </summary>
    public sealed class AppIcon : IDisposable
    {
        private Bitmap _bitmap;
        private IntPtr _handle;
        public Icon Icon { get; private set; }

        public AppIcon(int size)
        {
            _bitmap = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(_bitmap))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.Clear(Color.Transparent);
                Rectangle rect = new Rectangle(1, 1, size - 2, size - 2);
                using (GraphicsPath path = Theme.RoundedRect(rect, Math.Max(4, size / 5)))
                using (SolidBrush brush = new SolidBrush(Theme.Teal))
                    g.FillPath(brush, path);

                using (Font font = new Font("Microsoft YaHei", Math.Max(8f, size * 0.52f),
                           FontStyle.Bold, GraphicsUnit.Pixel))
                using (StringFormat format = new StringFormat())
                {
                    format.Alignment = StringAlignment.Center;
                    format.LineAlignment = StringAlignment.Center;
                    using (SolidBrush white = new SolidBrush(Color.White))
                        g.DrawString("译", font, white, new RectangleF(0, 0, size, size), format);
                }
            }

            _handle = _bitmap.GetHicon();
            Icon = Icon.FromHandle(_handle);
        }

        public void Dispose()
        {
            if (_handle != IntPtr.Zero)
            {
                NativeMethods.DestroyIcon(_handle);
                _handle = IntPtr.Zero;
            }
            if (Icon != null)
            {
                Icon.Dispose();
                Icon = null;
            }
            if (_bitmap != null)
            {
                _bitmap.Dispose();
                _bitmap = null;
            }
        }
    }
}
