using System;
using System.Runtime.InteropServices;

namespace KissDesktop
{
    /// <summary>
    /// 判断目标程序是否以管理员权限运行。UIPI 会阻止普通进程向高完整性窗口发送输入，
    /// 这是「某些程序怎么都取不到词」的最常见原因，需要在提示里明确告诉用户。
    /// </summary>
    internal static class Elevation
    {
        public static bool IsSelfElevated()
        {
            return IsElevated(NativeMethods.GetCurrentProcess());
        }

        public static bool IsProcessElevated(uint pid)
        {
            if (pid == 0) return false;
            IntPtr process = NativeMethods.OpenProcess(
                NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (process == IntPtr.Zero)
            {
                // 打不开通常就是权限不足（目标权限更高）
                return Marshal.GetLastWin32Error() == NativeMethods.ERROR_ACCESS_DENIED;
            }
            try
            {
                return IsElevated(process);
            }
            finally
            {
                NativeMethods.CloseHandle(process);
            }
        }

        private static bool IsElevated(IntPtr process)
        {
            IntPtr token;
            if (!NativeMethods.OpenProcessToken(process, NativeMethods.TOKEN_QUERY, out token))
                return false;
            try
            {
                NativeMethods.TOKEN_ELEVATION elevation;
                int returned;
                if (!NativeMethods.GetTokenInformation(
                        token, NativeMethods.TokenElevation, out elevation,
                        Marshal.SizeOf(typeof(NativeMethods.TOKEN_ELEVATION)), out returned))
                    return false;
                return elevation.TokenIsElevated != 0;
            }
            finally
            {
                NativeMethods.CloseHandle(token);
            }
        }
    }
}
