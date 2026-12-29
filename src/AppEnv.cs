using System;
using System.IO;
using System.Text;

namespace BainianLauncher
{
    /// <summary>启动器运行环境：路径、日志与字节格式化。</summary>
    public static class AppEnv
    {
        private static readonly object LogGate = new object();

        /// <summary>启动器 exe 所在目录。</summary>
        public static string ExeDir
        {
            get { return AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\'); }
        }

        /// <summary>启动器数据目录：%LOCALAPPDATA%\BainianNixiLauncher。</summary>
        public static string AppDataDir
        {
            get
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BainianNixiLauncher");
            }
        }

        public static string ConfigFile { get { return Path.Combine(AppDataDir, "config.json"); } }
        public static string LogFile { get { return Path.Combine(AppDataDir, "launcher.log"); } }

        /// <summary>学科统一安装根目录。</summary>
        public static string DefaultInstallRoot
        {
            get
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BainianNixi");
            }
        }

        /// <summary>默认离线安装源目录（随启动器分发）。</summary>
        public static string DefaultSourceDir
        {
            get { return Path.Combine(ExeDir, "源"); }
        }

        /// <summary>随启动器分发的 Node.js 运行时。</summary>
        public static string RuntimeNode
        {
            get { return Path.Combine(ExeDir, "runtime", "node.exe"); }
        }

        public static void EnsureDir(string dir)
        {
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
        }

        public static void Log(string format, params object[] args)
        {
            try
            {
                EnsureDir(AppDataDir);
                string msg = args != null && args.Length > 0 ? string.Format(format, args) : format;
                lock (LogGate)
                {
                    File.AppendAllText(LogFile, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " " + msg + "\r\n", Encoding.UTF8);
                }
            }
            catch
            {
                // 日志失败不影响主流程
            }
        }

        public static string FormatBytes(long bytes)
        {
            if (bytes < 0) bytes = 0;
            if (bytes < 1024) return bytes + " B";
            if (bytes < 1024 * 1024) return (bytes / 1024.0).ToString("0.0") + " KB";
            if (bytes < 1024L * 1024 * 1024) return (bytes / 1024.0 / 1024.0).ToString("0.00") + " MB";
            return (bytes / 1024.0 / 1024.0 / 1024.0).ToString("0.00") + " GB";
        }

        public static string ExpandPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return path;
            return Environment.ExpandEnvironmentVariables(path.Trim());
        }
    }
}
