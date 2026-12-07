using System;
using System.IO;
using System.Text;

namespace KissDesktop
{
    /// <summary>
    /// 极简文件日志。打包后的 GUI 程序看不到控制台，出问题时这里就是唯一证据。
    /// 只记录「方法 / 耗时 / 错误」，绝不记录用户选中的文字或 API Key。
    /// </summary>
    internal static class Log
    {
        private static readonly object Sync = new object();
        private static string _path;

        public static string DirectoryPath
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "kiss-desktop");
            }
        }

        public static string FilePath
        {
            get
            {
                if (_path == null) _path = Path.Combine(DirectoryPath, "app.log");
                return _path;
            }
        }

        public static void Write(string message)
        {
            try
            {
                lock (Sync)
                {
                    Directory.CreateDirectory(DirectoryPath);
                    string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " " + message
                                  + Environment.NewLine;
                    File.AppendAllText(FilePath, line, new UTF8Encoding(false));
                    TrimIfNeeded();
                }
            }
            catch
            {
                // 日志失败绝不影响功能
            }
        }

        public static void Error(string context, Exception ex)
        {
            if (ex == null)
            {
                Write("ERROR " + context);
                return;
            }
            string message = ex.GetType().Name + ": " + ex.Message;
            Exception inner = ex.InnerException;
            int depth = 0;
            while (inner != null && depth < 3)
            {
                message += " <- " + inner.GetType().Name + ": " + inner.Message;
                inner = inner.InnerException;
                depth++;
            }
            Write("ERROR " + context + ": " + message);
        }

        private static void TrimIfNeeded()
        {
            FileInfo fi = new FileInfo(FilePath);
            if (!fi.Exists || fi.Length < 512 * 1024) return;
            string[] lines = File.ReadAllLines(FilePath, Encoding.UTF8);
            int keep = Math.Min(lines.Length, 800);
            string[] tail = new string[keep];
            Array.Copy(lines, lines.Length - keep, tail, 0, keep);
            File.WriteAllText(FilePath, string.Join(Environment.NewLine, tail) + Environment.NewLine,
                new UTF8Encoding(false));
        }
    }
}
