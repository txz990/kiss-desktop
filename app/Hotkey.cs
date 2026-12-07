using System;
using System.Collections.Generic;
using System.Windows.Forms;
using System.Web.Script.Serialization;

namespace KissDesktop
{
    /// <summary>
    /// 取词热键。用 RegisterHotKey 注册（独占按键，前台程序收不到），
    /// 因此不会出现「Alt+D 同时被浏览器当成地址栏快捷键」的问题。
    /// </summary>
    public sealed class Hotkey
    {
        public bool Ctrl { get; set; }
        public bool Alt { get; set; }
        public bool Shift { get; set; }
        /// <summary>WinForms Keys 值（同时就是 RegisterHotKey 需要的虚拟键码）</summary>
        public int Key { get; set; }

        public Hotkey()
        {
            Alt = true;
            Key = (int)Keys.D;
        }

        public Hotkey(bool ctrl, bool alt, bool shift, int key)
        {
            Ctrl = ctrl;
            Alt = alt;
            Shift = shift;
            Key = key;
        }

        [ScriptIgnore]
        public uint Modifiers
        {
            get
            {
                uint m = 0;
                if (Ctrl) m |= NativeMethods.MOD_CONTROL;
                if (Alt) m |= NativeMethods.MOD_ALT;
                if (Shift) m |= NativeMethods.MOD_SHIFT;
                return m;
            }
        }

        [ScriptIgnore]
        public string Display
        {
            get
            {
                List<string> parts = new List<string>();
                if (Ctrl) parts.Add("Ctrl");
                if (Alt) parts.Add("Alt");
                if (Shift) parts.Add("Shift");
                parts.Add(KeyName(Key));
                return string.Join(" + ", parts.ToArray());
            }
        }

        public Hotkey Clone()
        {
            return new Hotkey(Ctrl, Alt, Shift, Key);
        }

        public override string ToString()
        {
            return Display;
        }

        public bool Validate(out string error)
        {
            error = null;
            if (Key == 0 || IsModifierKey((Keys)Key))
            {
                error = "请按一个主键（字母、数字、F1–F12、空格等）";
                return false;
            }
            if (!Ctrl && !Alt && !Shift)
            {
                error = "至少要带一个修饰键（Ctrl / Alt / Shift），否则打字会一直被拦截";
                return false;
            }
            if (IsShellReserved(this))
            {
                error = "这个组合键被系统占用（如 Alt+Tab / Alt+F4 / Ctrl+Esc），请换一个";
                return false;
            }
            return true;
        }

        public bool Register(IntPtr hwnd, int id)
        {
            return NativeMethods.RegisterHotKey(hwnd, id, Modifiers, (uint)Key);
        }

        public void Unregister(IntPtr hwnd, int id)
        {
            try
            {
                NativeMethods.UnregisterHotKey(hwnd, id);
            }
            catch
            {
            }
        }

        public static bool IsModifierKey(Keys key)
        {
            return key == Keys.ControlKey || key == Keys.LControlKey || key == Keys.RControlKey
                || key == Keys.Menu || key == Keys.LMenu || key == Keys.RMenu
                || key == Keys.ShiftKey || key == Keys.LShiftKey || key == Keys.RShiftKey
                || key == Keys.LWin || key == Keys.RWin
                || key == Keys.CapsLock || key == Keys.NumLock || key == Keys.Scroll;
        }

        private static bool IsShellReserved(Hotkey hk)
        {
            Keys k = (Keys)hk.Key;
            if (hk.Alt && !hk.Ctrl && !hk.Shift)
            {
                if (k == Keys.Tab || k == Keys.Escape || k == Keys.F4 || k == Keys.Space
                    || k == Keys.PrintScreen)
                    return true;
            }
            if (hk.Alt && hk.Shift && !hk.Ctrl && k == Keys.Tab) return true;
            if (hk.Ctrl && !hk.Alt && !hk.Shift)
            {
                if (k == Keys.Escape) return true;
            }
            if (hk.Ctrl && hk.Shift && !hk.Alt && k == Keys.Escape) return true;
            if (hk.Ctrl && hk.Alt && !hk.Shift && k == Keys.Delete) return true;
            return false;
        }

        /// <summary>从设置页的 KeyDown 事件生成热键；纯修饰键返回 null。</summary>
        public static Hotkey FromKeyEvent(KeyEventArgs e)
        {
            if (e == null) return null;
            Keys key = e.KeyCode & Keys.KeyCode;
            if (key == Keys.None || IsModifierKey(key)) return null;
            return new Hotkey(e.Control, e.Alt, e.Shift, (int)key);
        }

        public static string KeyName(int key)
        {
            Keys k = (Keys)key;
            if ((key >= 0x41 && key <= 0x5A) || (key >= 0x30 && key <= 0x39))
                return ((char)key).ToString();
            if (key >= (int)Keys.F1 && key <= (int)Keys.F24)
                return "F" + (key - (int)Keys.F1 + 1);
            switch (k)
            {
                case Keys.Space: return "Space";
                case Keys.Enter: return "Enter";
                case Keys.Tab: return "Tab";
                case Keys.Escape: return "Esc";
                case Keys.Back: return "Backspace";
                case Keys.Delete: return "Delete";
                case Keys.Insert: return "Insert";
                case Keys.Home: return "Home";
                case Keys.End: return "End";
                case Keys.PageUp: return "PageUp";
                case Keys.PageDown: return "PageDown";
                case Keys.Up: return "Up";
                case Keys.Down: return "Down";
                case Keys.Left: return "Left";
                case Keys.Right: return "Right";
                case Keys.PrintScreen: return "PrintScreen";
                case Keys.Pause: return "Pause";
                case Keys.OemMinus: return "-";
                case Keys.Oemplus: return "=";
                case Keys.OemOpenBrackets: return "[";
                case Keys.OemCloseBrackets: return "]";
                case Keys.OemPipe: return "\\";
                case Keys.OemSemicolon: return ";";
                case Keys.OemQuotes: return "'";
                case Keys.Oemtilde: return "`";
                case Keys.Oemcomma: return ",";
                case Keys.OemPeriod: return ".";
                case Keys.OemQuestion: return "/";
            }
            return k.ToString();
        }

        /// <summary>
        /// 旧 Electron 版存的是 uiohook 扫描码（PS/2 set-1），迁移时转成 Keys。
        /// 未知键回退到 D。
        /// </summary>
        public static int ScanCodeToKey(int scan)
        {
            switch (scan)
            {
                case 30: return (int)Keys.A; case 48: return (int)Keys.B;
                case 46: return (int)Keys.C; case 32: return (int)Keys.D;
                case 18: return (int)Keys.E; case 33: return (int)Keys.F;
                case 34: return (int)Keys.G; case 35: return (int)Keys.H;
                case 23: return (int)Keys.I; case 36: return (int)Keys.J;
                case 37: return (int)Keys.K; case 38: return (int)Keys.L;
                case 50: return (int)Keys.M; case 49: return (int)Keys.N;
                case 24: return (int)Keys.O; case 25: return (int)Keys.P;
                case 16: return (int)Keys.Q; case 19: return (int)Keys.R;
                case 31: return (int)Keys.S; case 20: return (int)Keys.T;
                case 22: return (int)Keys.U; case 47: return (int)Keys.V;
                case 17: return (int)Keys.W; case 45: return (int)Keys.X;
                case 21: return (int)Keys.Y; case 44: return (int)Keys.Z;
                case 2: return (int)Keys.D1; case 3: return (int)Keys.D2;
                case 4: return (int)Keys.D3; case 5: return (int)Keys.D4;
                case 6: return (int)Keys.D5; case 7: return (int)Keys.D6;
                case 8: return (int)Keys.D7; case 9: return (int)Keys.D8;
                case 10: return (int)Keys.D9; case 11: return (int)Keys.D0;
                case 59: return (int)Keys.F1; case 60: return (int)Keys.F2;
                case 61: return (int)Keys.F3; case 62: return (int)Keys.F4;
                case 63: return (int)Keys.F5; case 64: return (int)Keys.F6;
                case 65: return (int)Keys.F7; case 66: return (int)Keys.F8;
                case 67: return (int)Keys.F9; case 68: return (int)Keys.F10;
                case 87: return (int)Keys.F11; case 88: return (int)Keys.F12;
                case 57: return (int)Keys.Space; case 28: return (int)Keys.Enter;
                case 15: return (int)Keys.Tab; case 1: return (int)Keys.Escape;
                case 14: return (int)Keys.Back;
            }
            return (int)Keys.D;
        }
    }
}
