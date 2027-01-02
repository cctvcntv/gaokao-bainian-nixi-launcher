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
[assembly: AssemblyVersion("1.2.1.0")]
[assembly: AssemblyFileVersion("1.2.1.0")]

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
                    if (args[i] == "--selfupdate-apply")
                    {
                        int pid = 0;
                        string target = null;
                        string relaunch = null;
                        if (i + 1 < args.Length) int.TryParse(args[i + 1], out pid);
                        if (i + 2 < args.Length && !args[i + 2].StartsWith("--")) target = args[i + 2];
                        for (int j = 0; j < args.Length - 1; j++)
                        {
                            if (args[j] == "--relaunch") relaunch = args[j + 1];
                        }
                        return SelfUpdateApply(pid, target, relaunch);
                    }
                    if (args[i] == "--selfcheck")
                    {
                        string outPath = i + 1 < args.Length && !args[i + 1].StartsWith("--")
                            ? args[i + 1]
                            : Path.Combine(AppEnv.AppDataDir, "selfcheck-report.json");
                        return CliTools.SelfCheckReport(outPath);
                    }
                    if (args[i] == "--selfupdate")
                    {
                        string outPath = i + 1 < args.Length && !args[i + 1].StartsWith("--")
                            ? args[i + 1]
                            : Path.Combine(AppEnv.AppDataDir, "selfupdate-report.json");
                        bool relaunch = true;
                        for (int j = 0; j < args.Length; j++)
                        {
                            if (args[j] == "--no-relaunch") relaunch = false;
                        }
                        return CliTools.SelfUpdateReport(outPath, relaunch);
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

            string updatedTo = "";
            if (args != null)
            {
                for (int i = 0; i < args.Length - 1; i++)
                {
                    if (args[i] == "--updated-to") updatedTo = args[i + 1];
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
                // 启动时顺带清理上次自更新遗留的临时副本（被占用的文件跳过，下次启动再清）
                try
                {
                    string selfTmp = Path.Combine(Path.GetTempPath(), "BainianNixiSelfUpdate");
                    if (Directory.Exists(selfTmp))
                    {
                        foreach (string f in Directory.GetFiles(selfTmp))
                        {
                            try { File.Delete(f); } catch { }
                        }
                    }
                }
                catch { }
                LauncherCore core = new LauncherCore();
                core.StartBackgroundMonitor();
                if (updatedTo.Length > 0)
                {
                    core.AddToast("ok", "学习启动器已更新到 v" + updatedTo);
                    AppEnv.Log("LAUNCHER_UPDATED to=" + updatedTo);
                }
                MainForm form = new MainForm(core);
                Application.Run(form);
                core.StopMonitor();
            }
            return 0;
        }

        /// <summary>更新助手模式（由新版启动器 exe 在临时目录运行）：等待旧启动器退出后自替换并可选重启。</summary>
        private static int SelfUpdateApply(int oldPid, string targetExe, string relaunchArgs)
        {
            try
            {
                if (string.IsNullOrEmpty(targetExe)) return 2;
                string self = Process.GetCurrentProcess().MainModule.FileName;
                if (oldPid > 0)
                {
                    try
                    {
                        Process old = Process.GetProcessById(oldPid);
                        old.WaitForExit(30000);
                    }
                    catch { }
                }
                Thread.Sleep(400);
                bool copied = false;
                Exception last = null;
                for (int i = 0; i < 40 && !copied; i++)
                {
                    try
                    {
                        File.Copy(self, targetExe, true);
                        copied = true;
                    }
                    catch (Exception ex)
                    {
                        last = ex;
                        Thread.Sleep(250);
                    }
                }
                if (!copied)
                {
                    AppEnv.Log("SELFUPDATE_APPLY_FAIL target={0} err={1}", targetExe, last != null ? last.Message : "unknown");
                    return 3;
                }
                AppEnv.Log("SELFUPDATE_APPLIED target={0}", targetExe);
                if (!string.IsNullOrEmpty(relaunchArgs))
                {
                    try
                    {
                        ProcessStartInfo psi = new ProcessStartInfo(targetExe, relaunchArgs);
                        psi.UseShellExecute = false;
                        psi.WorkingDirectory = Path.GetDirectoryName(targetExe);
                        Process.Start(psi);
                    }
                    catch (Exception ex)
                    {
                        AppEnv.Log("SELFUPDATE_RELAUNCH_FAIL: " + ex.Message);
                    }
                }
                return 0;
            }
            catch (Exception ex)
            {
                try { AppEnv.Log("SELFUPDATE_APPLY_EX: " + ex.Message); } catch { }
                return 1;
            }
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
