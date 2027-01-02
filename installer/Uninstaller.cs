using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Management;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

namespace BainianSetup
{
    /// <summary>全套卸载程序：停止服务、移除快捷方式与卸载信息，可选同时删除八门学科与学习数据。</summary>
    static class UninstallProgram
    {
        [STAThread]
        static int Main(string[] args)
        {
            bool silent = false;
            bool all = false;
            foreach (string raw in args)
            {
                string a = (raw ?? "").Trim().ToLowerInvariant();
                if (a == "--silent" || a == "/s" || a == "/silent") silent = true;
                if (a == "--all" || a == "/all") all = true;
            }
            string dir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
            string suiteFile = Path.Combine(dir, ".bainian-suite.json");
            string subjectsRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BainianNixi");
            List<string> subjectKeys = new List<string>();
            try
            {
                if (File.Exists(suiteFile))
                {
                    JavaScriptSerializer js = new JavaScriptSerializer();
                    Dictionary<string, object> info = js.Deserialize<Dictionary<string, object>>(File.ReadAllText(suiteFile, Encoding.UTF8));
                    object v;
                    if (info != null && info.TryGetValue("subjectsRoot", out v) && v != null)
                    {
                        string s = Convert.ToString(v).Trim();
                        if (s.Length > 0) subjectsRoot = s.TrimEnd('\\');
                    }
                    object subsObj;
                    if (info != null && info.TryGetValue("subjects", out subsObj) && subsObj != null && !(subsObj is string))
                    {
                        System.Collections.IEnumerable seq = subsObj as System.Collections.IEnumerable;
                        if (seq != null)
                        {
                            foreach (object o in seq)
                            {
                                Dictionary<string, object> sd = o as Dictionary<string, object>;
                                if (sd != null && sd.TryGetValue("key", out v) && v != null) subjectKeys.Add(Convert.ToString(v));
                            }
                        }
                    }
                }
            }
            catch { }

            if (!silent)
            {
                DialogResult r = MessageBox.Show(
                    "卸载「高考百日逆袭 · 学习启动器（全套）」\n\n" +
                    "是：卸载启动器，并删除八门学科网站与学习数据\n" +
                    "否：仅卸载启动器，保留学科网站与学习数据\n" +
                    "取消：暂不卸载",
                    "卸载高考百日逆袭", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                if (r == DialogResult.Cancel) return 0;
                all = (r == DialogResult.Yes);
            }

            try
            {
                StopServices(subjectsRoot, subjectKeys);
                KillLauncher(dir);
                RemoveShortcuts();
                RemoveRegistry();
                if (all)
                {
                    foreach (string key in subjectKeys)
                    {
                        if (key.IndexOfAny(new char[] { '\\', '/', ':', '*' }) >= 0) continue;
                        string target = Path.GetFullPath(Path.Combine(subjectsRoot, key));
                        string rootFull = Path.GetFullPath(subjectsRoot).TrimEnd('\\') + "\\";
                        if (target.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase) && Directory.Exists(target)) DeleteDir(target);
                    }
                    try
                    {
                        if (Directory.Exists(subjectsRoot) && Directory.GetFileSystemEntries(subjectsRoot).Length == 0) Directory.Delete(subjectsRoot, false);
                    }
                    catch { }
                    try
                    {
                        string appData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BainianNixiLauncher");
                        if (Directory.Exists(appData) && !appData.StartsWith(dir, StringComparison.OrdinalIgnoreCase)) DeleteDir(appData);
                    }
                    catch { }
                }
                DeleteLauncherDir(dir);
                if (!silent)
                {
                    MessageBox.Show("卸载完成。" + (all ? "\n\n启动器、学科网站与学习数据已全部移除。" : "\n\n启动器已移除，学科网站与学习数据已保留。"), "高考百日逆袭", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                return 0;
            }
            catch (Exception ex)
            {
                if (!silent) MessageBox.Show("卸载过程中出现问题：" + ex.Message + "\n请关闭相关程序后重试，或手动删除目录：\n" + dir, "高考百日逆袭", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return 1;
            }
        }

        private static void StopServices(string subjectsRoot, List<string> keys)
        {
            try
            {
                string rootPrefix = Path.GetFullPath(subjectsRoot).TrimEnd('\\').Replace('/', '\\').ToLowerInvariant() + "\\";
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher("SELECT ProcessId, CommandLine FROM Win32_Process WHERE Name='node.exe'"))
                {
                    foreach (ManagementBaseObject mo in searcher.Get())
                    {
                        string cmd = (Convert.ToString(mo["CommandLine"]) ?? "").Replace('/', '\\').ToLowerInvariant();
                        if (cmd.IndexOf(rootPrefix, StringComparison.Ordinal) >= 0 && cmd.IndexOf("\\server", StringComparison.Ordinal) >= 0)
                        {
                            try
                            {
                                int pid = Convert.ToInt32(mo["ProcessId"]);
                                using (Process p = Process.GetProcessById(pid))
                                {
                                    if (string.Equals(p.ProcessName, "node", StringComparison.OrdinalIgnoreCase))
                                    {
                                        p.Kill();
                                        p.WaitForExit(2500);
                                    }
                                }
                            }
                            catch { }
                        }
                    }
                }
            }
            catch { }
        }

        private static void KillLauncher(string dir)
        {
            try
            {
                string dirFull = Path.GetFullPath(dir).TrimEnd('\\') + "\\";
                foreach (Process p in Process.GetProcessesByName("百日逆袭启动器"))
                {
                    try
                    {
                        string path = p.MainModule.FileName;
                        if (!string.IsNullOrEmpty(path) && path.StartsWith(dirFull, StringComparison.OrdinalIgnoreCase))
                        {
                            p.Kill();
                            p.WaitForExit(2000);
                        }
                    }
                    catch { }
                }
            }
            catch { }
        }

        private static void RemoveShortcuts()
        {
            try
            {
                string desktop = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "高考百日逆袭启动器.lnk");
                if (File.Exists(desktop)) File.Delete(desktop);
            }
            catch { }
            try
            {
                string sm = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "高考百日逆袭");
                if (Directory.Exists(sm)) Directory.Delete(sm, true);
            }
            catch { }
        }

        private static void RemoveRegistry()
        {
            try { Registry.CurrentUser.DeleteSubKeyTree(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\BainianNixiLauncher", false); } catch { }
        }

        private static void DeleteLauncherDir(string dir)
        {
            try
            {
                foreach (string f in Directory.GetFiles(dir))
                {
                    string name = Path.GetFileName(f);
                    if (string.Equals(name, "卸载.exe", StringComparison.OrdinalIgnoreCase)) continue;
                    try { File.SetAttributes(f, FileAttributes.Normal); File.Delete(f); } catch { }
                }
                foreach (string d in Directory.GetDirectories(dir))
                {
                    DeleteDir(d);
                }
                // 延迟删除自身与目录；工作目录必须离开待删目录，否则 cmd 自身占用目录导致 rmdir 失败
                string cmdArgs = "/c ping 127.0.0.1 -n 3 >nul & rmdir /s /q \"" + dir + "\"";
                ProcessStartInfo psi = new ProcessStartInfo("cmd.exe", cmdArgs);
                psi.CreateNoWindow = true;
                psi.UseShellExecute = false;
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                psi.WorkingDirectory = Path.GetTempPath();
                Process.Start(psi);
            }
            catch { }
        }

        private static void DeleteDir(string dir)
        {
            for (int i = 0; i < 15; i++)
            {
                try
                {
                    if (!Directory.Exists(dir)) return;
                    Directory.Delete(dir, true);
                    return;
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                Thread.Sleep(150);
            }
        }
    }
}
