using System;
using System.IO;
using System.Text;

namespace KissDesktop
{
    /// <summary>命令行取词诊断：读取当前前台窗口的选中文字，写到文件并退出。</summary>
    internal static class CaptureTest
    {
        public static void Run(string outPath)
        {
            string line;
            try
            {
                CaptureResult result = SelectionCapture.Capture();
                line = result.ToTestLine();
            }
            catch (Exception ex)
            {
                line = "FAIL|Exception|0ms|" + ex.Message;
            }

            try
            {
                File.WriteAllText(outPath, line, new UTF8Encoding(false));
            }
            catch
            {
            }
            try
            {
                Console.WriteLine(line);
            }
            catch
            {
            }
        }
    }
}
