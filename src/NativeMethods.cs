using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace BainianLauncher
{
    /// <summary>本机进程与窗口相关 Win32 调用。</summary>
    internal static class NativeMethods
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct STARTUPINFO
        {
            public int cb;
            public string lpReserved;
            public string lpDesktop;
            public string lpTitle;
            public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
            public short wShowWindow, cbReserved2;
            public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PROCESS_INFORMATION
        {
            public IntPtr hProcess;
            public IntPtr hThread;
            public int dwProcessId;
            public int dwThreadId;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SECURITY_ATTRIBUTES
        {
            public int nLength;
            public IntPtr lpSecurityDescriptor;
            public bool bInheritHandle;
        }

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool CreateProcess(string lpApplicationName, StringBuilder lpCommandLine, IntPtr lpProcessAttributes,
            IntPtr lpThreadAttributes, bool bInheritHandles, uint dwCreationFlags, IntPtr lpEnvironment, string lpCurrentDirectory,
            ref STARTUPINFO lpStartupInfo, out PROCESS_INFORMATION lpProcessInformation);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateFile(string lpFileName, uint dwDesiredAccess, uint dwShareMode,
            ref SECURITY_ATTRIBUTES lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr hObject);

        [DllImport("user32.dll")]
        private static extern bool ReleaseCapture();

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        public static extern int GetSystemMetrics(int nIndex);

        private const uint GENERIC_READ = 0x80000000;
        private const uint FILE_APPEND_DATA = 0x0004;
        private const uint SYNCHRONIZE = 0x00100000;
        private const uint FILE_SHARE_READ = 0x1;
        private const uint FILE_SHARE_WRITE = 0x2;
        private const uint OPEN_EXISTING = 3;
        private const uint OPEN_ALWAYS = 4;
        private const uint FILE_ATTRIBUTE_NORMAL = 0x80;
        private const int STARTF_USESTDHANDLES = 0x100;
        private const uint CREATE_NO_WINDOW = 0x08000000;
        private static readonly IntPtr InvalidHandle = new IntPtr(-1);

        /// <summary>
        /// 以隐藏窗口方式启动后台进程，并把 stdout/stderr 直接写入日志文件。
        /// 子进程持有独立文件句柄，启动器退出后服务仍可继续运行与写日志。
        /// </summary>
        public static int SpawnWithLog(string exePath, string arguments, string workDir, int port, string logFile)
        {
            SECURITY_ATTRIBUTES sa = new SECURITY_ATTRIBUTES();
            sa.nLength = Marshal.SizeOf(typeof(SECURITY_ATTRIBUTES));
            sa.bInheritHandle = true;

            IntPtr hNul = CreateFile("NUL", GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE, ref sa, OPEN_EXISTING, 0, IntPtr.Zero);
            IntPtr hLog = CreateFile(logFile, FILE_APPEND_DATA | SYNCHRONIZE, FILE_SHARE_READ | FILE_SHARE_WRITE, ref sa, OPEN_ALWAYS, FILE_ATTRIBUTE_NORMAL, IntPtr.Zero);
            if (hNul == InvalidHandle || hLog == InvalidHandle)
            {
                int err = Marshal.GetLastWin32Error();
                if (hNul != InvalidHandle) CloseHandle(hNul);
                if (hLog != InvalidHandle) CloseHandle(hLog);
                throw new Win32Exception(err, "无法打开服务日志文件");
            }

            string oldPort = Environment.GetEnvironmentVariable("PORT", EnvironmentVariableTarget.Process);
            string oldSkip = Environment.GetEnvironmentVariable("NODE_SKIP_PLATFORM_CHECK", EnvironmentVariableTarget.Process);
            try
            {
                Environment.SetEnvironmentVariable("PORT", port.ToString(), EnvironmentVariableTarget.Process);
                // 跳过 Node.js 的 Windows 8.1 版本检查，配合 node.exe 导入补丁在 Windows 7 上运行
                Environment.SetEnvironmentVariable("NODE_SKIP_PLATFORM_CHECK", "1", EnvironmentVariableTarget.Process);

                STARTUPINFO si = new STARTUPINFO();
                si.cb = Marshal.SizeOf(typeof(STARTUPINFO));
                si.dwFlags = STARTF_USESTDHANDLES;
                si.hStdInput = hNul;
                si.hStdOutput = hLog;
                si.hStdError = hLog;

                StringBuilder cmd = new StringBuilder();
                cmd.Append('"').Append(exePath).Append('"');
                if (!string.IsNullOrEmpty(arguments)) cmd.Append(' ').Append(arguments);

                PROCESS_INFORMATION pi;
                bool ok = CreateProcess(exePath, cmd, IntPtr.Zero, IntPtr.Zero, true, CREATE_NO_WINDOW, IntPtr.Zero,
                    workDir, ref si, out pi);
                if (!ok)
                {
                    int err = Marshal.GetLastWin32Error();
                    throw new Win32Exception(err, "启动本地服务进程失败");
                }
                CloseHandle(pi.hThread);
                CloseHandle(pi.hProcess);
                return pi.dwProcessId;
            }
            finally
            {
                CloseHandle(hLog);
                CloseHandle(hNul);
                Environment.SetEnvironmentVariable("PORT", oldPort, EnvironmentVariableTarget.Process);
                Environment.SetEnvironmentVariable("NODE_SKIP_PLATFORM_CHECK", oldSkip, EnvironmentVariableTarget.Process);
            }
        }

        public static void BeginWindowDrag(IntPtr handle)
        {
            try
            {
                ReleaseCapture();
                SendMessage(handle, 0xA1, new IntPtr(2), IntPtr.Zero);
            }
            catch
            {
            }
        }

        public static void BringToFront(IntPtr handle)
        {
            try
            {
                ShowWindow(handle, 9);
                SetForegroundWindow(handle);
            }
            catch
            {
            }
        }
    }
}
