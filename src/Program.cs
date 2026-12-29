using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("高考百日逆袭 · 学习启动器")]
[assembly: AssemblyDescription("高考百日逆袭学习启动器：一键安装部署、启动/停止本地学科网站并打开学习")]
[assembly: AssemblyCompany("乐呵")]
[assembly: AssemblyProduct("高考百日逆袭 · 学习启动器")]
[assembly: AssemblyVersion("1.1.1.0")]
[assembly: AssemblyFileVersion("1.1.1.0")]

namespace BainianLauncher
{
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            if (args != null && args.Length > 0)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    if (args[i] == "--version")
                    {
                        return 0;
                    }
                    if (args[i] == "--status")
                    {
                        string outPath = i + 1 < args.Length && !args[i + 1].StartsWith("--")
                            ? args[i + 1]
                            : Path.Combine(AppEnv.AppDataDir, "status-report.json");
                        return CliTools.StatusReport(outPath);
                    }
                    if (args[i] == "--updatecheck")
                    {
                        string outPath = i + 1 < args.Length && !args[i + 1].StartsWith("--")
                            ? args[i + 1]
                            : Path.Combine(AppEnv.AppDataDir, "updatecheck-report.json");
                        return CliTools.UpdateCheckReport(outPath);
                    }
                    if (args[i] == "--updateapply")
                    {
                        string key = i + 1 < args.Length && !args[i + 1].StartsWith("--") ? args[i + 1] : "";
                        string outPath = i + 2 < args.Length && !args[i + 2].StartsWith("--")
                            ? args[i + 2]
                            : Path.Combine(AppEnv.AppDataDir, "updateapply-report.json");
                        return CliTools.UpdateApply(key, outPath);
                    }
                    if (args[i] == "--selftest")
                    {
                        string report = i + 1 < args.Length && !args[i + 1].StartsWith("--")
                            ? args[i + 1]
                            : Path.Combine(AppEnv.AppDataDir, "selftest-report.json");
                        bool keep = false;
                        bool cleanupOnly = false;
                        foreach (string a in args)
                        {
                            if (a == "--keep") keep = true;
                            if (a == "--cleanup") cleanupOnly = true;
                        }
                        return SelfTest.Run(report, keep, cleanupOnly);
                    }
                }
            }

            bool createdNew;
            using (Mutex mutex = new Mutex(true, "Local\\BainianNixiLauncher_SingleInstance", out createdNew))
            {
                if (!createdNew)
                {
                    ActivateExisting();
                    return 0;
                }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                LauncherCore core = new LauncherCore();
                core.StartBackgroundMonitor();
                MainForm form = new MainForm(core);
                Application.Run(form);
                core.StopMonitor();
            }
            return 0;
        }

        private static void ActivateExisting()
        {
            try
            {
                Process cur = Process.GetCurrentProcess();
                Process[] procs = Process.GetProcessesByName(cur.ProcessName);
                foreach (Process p in procs)
                {
                    if (p.Id == cur.Id) continue;
                    if (p.MainWindowHandle != IntPtr.Zero)
                    {
                        NativeMethods.BringToFront(p.MainWindowHandle);
                        break;
                    }
                }
            }
            catch
            {
            }
        }
    }
}
