using System;
using System.Text;
using System.Windows.Automation;
using System.Windows.Automation.Text;

namespace KissDesktop
{
    /// <summary>
    /// 第一优先的取词方式：UI Automation 的 TextPattern。
    /// 浏览器（Chrome/Edge/Electron）、Office、UWP 等现代应用都实现了它；
    /// 它不修改剪贴板、不模拟按键，速度也最快。
    /// 经典 Win32 Edit 控件不支持 TextPattern，会落到 Win32TextReader。
    /// </summary>
    internal static class UiaReader
    {
        public static bool IsFocusedPassword()
        {
            try
            {
                AutomationElement element = AutomationElement.FocusedElement;
                return element != null && element.Current.IsPassword;
            }
            catch
            {
                return false;
            }
        }

        public static string TryRead()
        {
            try
            {
                AutomationElement element = AutomationElement.FocusedElement;
                if (element == null) return null;

                try
                {
                    if (element.Current.IsPassword) return null;
                }
                catch
                {
                }

                object patternObject;
                if (!element.TryGetCurrentPattern(TextPattern.Pattern, out patternObject)) return null;
                TextPattern pattern = patternObject as TextPattern;
                if (pattern == null) return null;

                TextPatternRange[] ranges = pattern.GetSelection();
                if (ranges == null || ranges.Length == 0) return null;

                StringBuilder sb = new StringBuilder();
                for (int i = 0; i < ranges.Length; i++)
                {
                    string piece = null;
                    try
                    {
                        piece = ranges[i].GetText(-1);
                    }
                    catch
                    {
                    }
                    if (string.IsNullOrEmpty(piece)) continue;
                    if (sb.Length > 0) sb.Append('\n');
                    sb.Append(piece);
                    if (sb.Length > 100000) break;
                }

                string text = sb.ToString().Trim();
                return text.Length == 0 ? null : text;
            }
            catch (Exception ex)
            {
                // ElementNotAvailable / COM 异常都很常见，静默降级到下一层
                Log.Write("UIA 不可用: " + ex.GetType().Name);
                return null;
            }
        }
    }
}
