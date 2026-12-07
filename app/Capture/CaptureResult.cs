using System;

namespace KissDesktop
{
    public sealed class CaptureResult
    {
        public string Text { get; set; }
        public string Method { get; set; }
        public string Error { get; set; }
        public int ElapsedMs { get; set; }
        public bool ElevatedBlocked { get; set; }
        public string WindowClass { get; set; }
        public uint ProcessId { get; set; }

        public bool Ok
        {
            get { return !string.IsNullOrEmpty(Text); }
        }

        public static CaptureResult Success(string text, string method, int elapsedMs)
        {
            return new CaptureResult { Text = text, Method = method, ElapsedMs = elapsedMs };
        }

        public static CaptureResult Failure(string error, string method, int elapsedMs)
        {
            return new CaptureResult { Error = error, Method = method, ElapsedMs = elapsedMs };
        }

        /// <summary>供 --capture-test 写结果文件用；换行替换掉，保证一行一条。</summary>
        public string ToTestLine()
        {
            if (Ok)
            {
                return "OK|" + (Method ?? "") + "|" + ElapsedMs + "ms|"
                       + (Text ?? "").Replace("\r", " ").Replace("\n", " ");
            }
            return "FAIL|" + (Method ?? "") + "|" + ElapsedMs + "ms|"
                   + (Error ?? "").Replace("\r", " ").Replace("\n", " ");
        }
    }
}
