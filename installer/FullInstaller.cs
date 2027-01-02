using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Management;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;
using BainianLauncher;

namespace BainianSetup
{
    public class InstallOptions
    {
        public string Dir = "";
        public string SubjectsRoot = "";
        public bool Silent;
        public bool Preinstall = true;
        public bool CreateDesktop = true;
        public bool CreateStartMenu = true;
        public bool Launch;
        public string LogFile = "";
        public string ProgressFile = "";
    }

    public class SubjectInfo
    {
        public string Key = "";
        public string Name = "";
        public string Version = "";
        public string File = "";
        public string PackageName = "";
        public string Sha256 = "";
        public long Size;
    }

    public interface IInstallProgress
    {
        void Stage(int step, int state, string detail);
        void Subject(int index, int state, int percent, string detail);
        void Overall(int percent, string stage, string detail);
    }

    public class NullProgress : IInstallProgress
    {
        public void Stage(int step, int state, string detail) { }
        public void Subject(int index, int state, int percent, string detail) { }
        public void Overall(int percent, string stage, string detail) { }
    }

    /// <summary>全套安装引擎：释放启动器/Node 运行时/8 门学科离线包，可选预装八门学科并保留学习数据。</summary>
    public static class InstallerEngine
    {
        public const string SuiteVersion = "1.2.1";
        public const string SuiteName = "高考百日逆袭 · 全套安装程序";
        public const string LauncherExeName = "百日逆袭启动器.exe";
        public const string UninstallerName = "卸载.exe";
        public const string PayloadResource = "payload.zip";

        public static readonly string[] Keys = { "chinese", "math", "english", "physics", "chemistry", "biology", "history", "geography" };
        public static readonly string[] Names = { "语文", "数学", "英语", "物理", "化学", "生物", "历史", "地理" };
        public static readonly string[] Shorts = { "语", "数", "英", "物", "化", "生", "史", "地" };
        public static readonly string[] Color1 = { "#F97316", "#3B82F6", "#8B5CF6", "#0EA5E9", "#10B981", "#65A30D", "#D97706", "#14B8A6" };
        public static readonly string[] Color2 = { "#FDBA74", "#93C5FD", "#C4B5FD", "#7DD3FC", "#6EE7B7", "#BEF264", "#FCD34D", "#5EEAD4" };

        public static string DefaultInstallDir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "BainianNixiLauncher"); }
        }

        /// <summary>与启动器保持一致：读取 config.json 的 installRoot；不存在则 %LOCALAPPDATA%\BainianNixi。</summary>
        public static string DefaultSubjectsRoot
        {
            get
            {
                try
                {
                    string cfg = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BainianNixiLauncher", "config.json");
                    if (File.Exists(cfg))
                    {
                        JavaScriptSerializer js = new JavaScriptSerializer();
                        Dictionary<string, object> d = js.Deserialize<Dictionary<string, object>>(File.ReadAllText(cfg, Encoding.UTF8));
                        object v;
                        if (d != null && d.TryGetValue("installRoot", out v) && v != null)
                        {
                            string s = Convert.ToString(v).Trim();
                            if (s.Length > 0) return Path.GetFullPath(Environment.ExpandEnvironmentVariables(s)).TrimEnd('\\');
                        }
                    }
                }
                catch { }
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BainianNixi");
            }
        }

        public static string FormatMB(long bytes)
        {
            if (bytes < 1024 * 1024) return (bytes / 1024.0).ToString("0.0") + " KB";
            return (bytes / 1024.0 / 1024.0).ToString("0.0") + " MB";
        }

        public static bool Install(InstallOptions o, IInstallProgress ui, out string error)
        {
            error = null;
            if (ui == null) ui = new NullProgress();
            string tempRoot = Path.Combine(Path.GetTempPath(), "bn-suite-setup-" + Guid.NewGuid().ToString("N"));
            string tempZip = Path.Combine(tempRoot, "payload.zip");
            _progressFile = o.ProgressFile ?? "";
            _logFile = o.LogFile ?? "";
            _lastProgressWrite = DateTime.MinValue;
            try
            {
                Log("INSTALL_BEGIN dir=" + o.Dir + " subjectsRoot=" + o.SubjectsRoot + " preinstall=" + o.Preinstall);
                ui.Stage(0, 1, "检查安装目录…");
                Report(ui, 0, "正在准备安装环境…", "校验安装包与目标目录");
                if (string.IsNullOrWhiteSpace(o.Dir)) throw new Exception("安装路径不能为空");
                string targetDir = Path.GetFullPath(o.Dir.Trim()).TrimEnd('\\');
                if (targetDir.Length <= 3 || string.Equals(targetDir, Path.GetPathRoot(targetDir), StringComparison.OrdinalIgnoreCase)) throw new Exception("安装路径无效");
                if (targetDir.IndexOfAny(Path.GetInvalidPathChars()) >= 0) throw new Exception("安装路径包含非法字符");
                Directory.CreateDirectory(tempRoot);

                using (Stream res = Assembly.GetExecutingAssembly().GetManifestResourceStream(PayloadResource))
                {
                    if (res == null) throw new Exception("安装包缺少 payload 资源");
                    using (FileStream fs = new FileStream(tempZip, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        byte[] buf = new byte[65536];
                        int n;
                        while ((n = res.Read(buf, 0, buf.Length)) > 0) fs.Write(buf, 0, n);
                    }
                }
                Dictionary<string, SubjectInfo> manifest = ReadManifestFromPayload(tempZip);
                List<SubjectInfo> subjects = new List<SubjectInfo>();
                List<int> orderIdx = new List<int>();
                for (int i = 0; i < Keys.Length; i++)
                {
                    SubjectInfo si;
                    if (manifest.TryGetValue(Keys[i], out si))
                    {
                        subjects.Add(si);
                        orderIdx.Add(i);
                    }
                }
                if (subjects.Count == 0) throw new Exception("安装包内的学科清单为空");

                string subjectsRoot = (o.SubjectsRoot ?? "").Trim().Length > 0
                    ? Path.GetFullPath(o.SubjectsRoot.Trim()).TrimEnd('\\')
                    : DefaultSubjectsRoot;
                if (subjectsRoot.Length <= 3 || string.Equals(subjectsRoot, Path.GetPathRoot(subjectsRoot), StringComparison.OrdinalIgnoreCase)) throw new Exception("学科安装目录无效");

                Directory.CreateDirectory(targetDir);
                KillLauncherInDir(targetDir);
                // 升级安装前先停止占用启动器运行时/学科目录的服务，避免覆盖文件时被占用
                StopSubjectServices(targetDir, subjectsRoot);

                long step1Total = 0;
                long step2Total = 0;
                using (ZipArchive pz = ZipFile.OpenRead(tempZip))
                {
                    foreach (ZipArchiveEntry e in pz.Entries)
                    {
                        string rel = e.FullName.Replace('\\', '/');
                        if (rel.EndsWith("/")) continue;
                        if (rel.StartsWith("launcher/源/")) step2Total += e.Length;
                        else step1Total += e.Length;
                    }
                }
                long freeTarget = 0;
                try { freeTarget = new DriveInfo(Path.GetPathRoot(targetDir)).AvailableFreeSpace; }
                catch { }
                long needEstimate = step1Total + step2Total + (o.Preinstall ? subjects.Count * 25L * 1024 * 1024 : 0) + 10L * 1024 * 1024;
                if (freeTarget > 0 && freeTarget < needEstimate)
                {
                    throw new Exception("磁盘空间不足：安装约需 " + FormatMB(needEstimate) + "，目标磁盘可用 " + FormatMB(freeTarget));
                }
                Report(ui, 1, "正在准备安装环境…", "待释放文件约 " + FormatMB(step1Total + step2Total) + " · 无需联网");
                ui.Stage(0, 2, "安装环境就绪");

                // ---------- 1) 释放启动器与 Node.js 运行环境 ----------
                ui.Stage(1, 1, "正在释放启动器与 Node.js 运行环境…");
                long done1 = 0;
                string dirFull = targetDir + "\\";
                using (ZipArchive pz = ZipFile.OpenRead(tempZip))
                {
                    foreach (ZipArchiveEntry e in pz.Entries)
                    {
                        string rel = e.FullName.Replace('\\', '/').TrimStart('/');
                        if (rel.Length == 0 || rel.EndsWith("/") || rel.StartsWith("launcher/源/")) continue;
                        string target;
                        if (rel.StartsWith("launcher/")) target = Path.Combine(targetDir, rel.Substring("launcher/".Length).Replace('/', '\\'));
                        else if (rel.StartsWith("uninstaller/")) target = Path.Combine(targetDir, rel.Substring("uninstaller/".Length).Replace('/', '\\'));
                        else continue;
                        string tfull = Path.GetFullPath(target);
                        if (!tfull.StartsWith(dirFull, StringComparison.OrdinalIgnoreCase)) throw new Exception("安装包包含非法路径：" + rel);
                        string parent = Path.GetDirectoryName(tfull);
                        if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                        if (File.Exists(tfull))
                        {
                            try { File.SetAttributes(tfull, FileAttributes.Normal); } catch { }
                        }
                        string fname = Path.GetFileName(tfull);
                        using (Stream es = e.Open())
                        using (FileStream fs = new FileStream(tfull, FileMode.Create, FileAccess.Write, FileShare.None))
                        {
                            byte[] buf = new byte[65536];
                            int n;
                            while ((n = es.Read(buf, 0, buf.Length)) > 0)
                            {
                                fs.Write(buf, 0, n);
                                done1 += n;
                                double r = step1Total > 0 ? (double)done1 / step1Total : 1.0;
                                Report(ui, 2 + (int)(r * 26), "正在释放启动器与运行环境…", fname + " · " + FormatMB(done1) + " / " + FormatMB(step1Total));
                            }
                        }
                        try { File.SetLastWriteTime(tfull, e.LastWriteTime.DateTime); } catch { }
                    }
                }
                string launcherExe = Path.Combine(targetDir, LauncherExeName);
                string uninstallerExe = Path.Combine(targetDir, UninstallerName);
                if (!File.Exists(launcherExe) || !File.Exists(Path.Combine(targetDir, "runtime", "node.exe"))) throw new Exception("释放运行环境失败：关键文件缺失");
                ui.Stage(1, 2, "已释放启动器与 Node.js 运行环境（" + FormatMB(step1Total) + "）");

                // ---------- 2) 释放学科离线安装包 ----------
                ui.Stage(2, 1, "正在释放学科离线安装包…");
                string srcDir = Path.Combine(targetDir, "源");
                Directory.CreateDirectory(srcDir);
                string srcFull = Path.GetFullPath(srcDir).TrimEnd('\\') + "\\";
                long done2 = 0;
                using (ZipArchive pz = ZipFile.OpenRead(tempZip))
                {
                    foreach (ZipArchiveEntry e in pz.Entries)
                    {
                        string rel = e.FullName.Replace('\\', '/').TrimStart('/');
                        if (!rel.StartsWith("launcher/源/") || rel.EndsWith("/")) continue;
                        string name = rel.Substring("launcher/源/".Length);
                        if (name.IndexOf('/') >= 0) continue;
                        string dest = Path.GetFullPath(Path.Combine(srcDir, name));
                        if (!dest.StartsWith(srcFull, StringComparison.OrdinalIgnoreCase)) throw new Exception("安装包包含非法路径：" + rel);
                        if (File.Exists(dest))
                        {
                            try { File.SetAttributes(dest, FileAttributes.Normal); } catch { }
                        }
                        using (Stream es = e.Open())
                        using (FileStream fs = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.None))
                        {
                            byte[] buf = new byte[65536];
                            int n;
                            while ((n = es.Read(buf, 0, buf.Length)) > 0)
                            {
                                fs.Write(buf, 0, n);
                                done2 += n;
                                double r = step2Total > 0 ? (double)done2 / step2Total : 1.0;
                                Report(ui, 28 + (int)(r * 18), "正在释放学科离线安装包…", name + " · " + FormatMB(done2) + " / " + FormatMB(step2Total));
                            }
                        }
                    }
                }
                ui.Stage(2, 2, "已释放 " + subjects.Count + " 门学科离线安装包");

                // ---------- 3) 部署学科网站 ----------
                if (o.Preinstall)
                {
                    ui.Stage(3, 1, "正在部署学科网站…");
                    Directory.CreateDirectory(subjectsRoot);
                    long totalSubj = 0;
                    Dictionary<string, long> subjBytes = new Dictionary<string, long>();
                    foreach (SubjectInfo si in subjects)
                    {
                        string zip = Path.Combine(srcDir, si.File);
                        if (!File.Exists(zip)) throw new Exception("缺少学科安装包：" + si.File);
                        long bytes = 0;
                        using (ZipArchive z = ZipFile.OpenRead(zip))
                        {
                            foreach (ZipArchiveEntry e in z.Entries)
                            {
                                if (!e.FullName.EndsWith("/")) bytes += e.Length;
                            }
                        }
                        subjBytes[si.Key] = bytes;
                        totalSubj += bytes;
                    }
                    long done3 = 0;
                    for (int k = 0; k < subjects.Count; k++)
                    {
                        SubjectInfo si = subjects[k];
                        int oi = orderIdx[k];
                        ui.Subject(oi, 1, 0, "准备部署…");
                        string zip = Path.Combine(srcDir, si.File);
                        string target = Path.Combine(subjectsRoot, si.Key);
                        string staging = Path.Combine(subjectsRoot, ".setup-" + si.Key + "-" + Guid.NewGuid().ToString("N"));
                        bool moved = false;
                        string backup = null;
                        try
                        {
                            long subTotal = subjBytes[si.Key];
                            long subDone = 0;
                            int totalFiles = 0;
                            using (ZipArchive z = ZipFile.OpenRead(zip))
                            {
                                foreach (ZipArchiveEntry e in z.Entries)
                                {
                                    if (!e.FullName.EndsWith("/")) totalFiles++;
                                }
                                string stageFull = Path.GetFullPath(staging).TrimEnd('\\') + "\\";
                                Directory.CreateDirectory(staging);
                                int idx = 0;
                                foreach (ZipArchiveEntry e in z.Entries)
                                {
                                    string rel = e.FullName.Replace('\\', '/').TrimStart('/');
                                    if (rel.Length == 0 || rel.EndsWith("/")) continue;
                                    if (rel.IndexOf(':') >= 0 || ("/" + rel + "/").IndexOf("/../", StringComparison.Ordinal) >= 0) throw new Exception("安装包包含非法路径：" + rel);
                                    string dest = Path.GetFullPath(Path.Combine(staging, rel.Replace('/', '\\')));
                                    if (!dest.StartsWith(stageFull, StringComparison.OrdinalIgnoreCase)) throw new Exception("安装包包含非法路径：" + rel);
                                    string parent = Path.GetDirectoryName(dest);
                                    if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                                    using (Stream es = e.Open())
                                    using (FileStream fs = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.None))
                                    {
                                        byte[] buf = new byte[65536];
                                        int n;
                                        while ((n = es.Read(buf, 0, buf.Length)) > 0)
                                        {
                                            fs.Write(buf, 0, n);
                                            subDone += n;
                                            done3 += n;
                                            if (totalFiles > 0)
                                            {
                                                int sp = subTotal > 0 ? (int)(subDone * 100 / subTotal) : 0;
                                                if (sp > 99) sp = 99;
                                                double ratio = totalSubj > 0 ? (double)done3 / totalSubj : 1.0;
                                                Report(ui, 46 + (int)(ratio * 46), "正在部署 " + si.Name + " …", "已部署 " + idx + "/" + totalFiles + " 个文件 · " + FormatMB(done3) + " / " + FormatMB(totalSubj));
                                                ui.Subject(oi, 1, sp, "部署中 " + sp + "%");
                                            }
                                        }
                                    }
                                    idx++;
                                    try { File.SetLastWriteTime(dest, e.LastWriteTime.DateTime); } catch { }
                                }
                            }
                            string pkgFile = Path.Combine(staging, "package.json");
                            if (!File.Exists(pkgFile)) throw new Exception("安装包不完整（缺少 package.json）");
                            string pkgTxt = File.ReadAllText(pkgFile, Encoding.UTF8);
                            if (pkgTxt.IndexOf("\"" + si.PackageName + "\"", StringComparison.OrdinalIgnoreCase) < 0) throw new Exception("安装包与学科不匹配：" + si.Name);
                            Directory.CreateDirectory(Path.Combine(staging, "data"));
                            Directory.CreateDirectory(Path.Combine(staging, "data", "uploads"));
                            if (Directory.Exists(target))
                            {
                                PreserveDataFiles(target, staging);
                                backup = target + ".old-" + DateTime.Now.ToString("yyyyMMddHHmmssfff");
                                MoveDir(target, backup);
                            }
                            MoveDir(staging, target);
                            moved = true;
                            if (backup != null) DeleteDir(backup);
                            WriteMarker(target, si);
                            ui.Subject(oi, 2, 100, "已部署 v" + si.Version);
                        }
                        catch (Exception ex)
                        {
                            ui.Subject(oi, 4, 0, "失败");
                            try
                            {
                                if (moved && Directory.Exists(target)) DeleteDir(target);
                                if (backup != null && !Directory.Exists(target) && Directory.Exists(backup)) MoveDir(backup, target);
                            }
                            catch { }
                            throw new Exception("部署 " + si.Name + " 失败：" + ex.Message);
                        }
                        finally
                        {
                            try { if (Directory.Exists(staging)) DeleteDir(staging); } catch { }
                        }
                    }
                    ui.Stage(3, 2, "已部署 " + subjects.Count + " 门学科网站（保留原有学习数据）");
                }
                else
                {
                    for (int i = 0; i < Keys.Length; i++) ui.Subject(i, 3, 0, "稍后在启动器中安装");
                    ui.Stage(3, 3, "已跳过（未勾选预装全部学科）");
                    Report(ui, 90, "已跳过学科预装", "可在启动器内一键安装各学科网站");
                }

                // ---------- 4) 快捷方式与卸载信息 ----------
                ui.Stage(4, 1, "正在创建快捷方式与写入卸载信息…");
                Report(ui, 92, "正在创建快捷方式…", "桌面与开始菜单");
                try
                {
                    if (o.CreateDesktop)
                    {
                        string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                        CreateShortcut(Path.Combine(desktop, "高考百日逆袭启动器.lnk"), launcherExe, targetDir, "高考百日逆袭 · 学习启动器（八大学科）", launcherExe + ",0");
                    }
                    if (o.CreateStartMenu)
                    {
                        string sm = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "高考百日逆袭");
                        Directory.CreateDirectory(sm);
                        CreateShortcut(Path.Combine(sm, "学习启动器.lnk"), launcherExe, targetDir, "高考百日逆袭 · 学习启动器", launcherExe + ",0");
                        CreateShortcut(Path.Combine(sm, "卸载全套.lnk"), uninstallerExe, targetDir, "卸载高考百日逆袭全套", uninstallerExe + ",0");
                    }
                }
                catch (Exception ex)
                {
                    Log("SHORTCUT_WARN " + ex.Message);
                }
                Report(ui, 95, "正在写入卸载信息…", "注册表 HKCU 卸载项");
                try
                {
                    using (RegistryKey key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\BainianNixiLauncher"))
                    {
                        key.SetValue("DisplayName", "高考百日逆袭 · 学习启动器（全套）");
                        key.SetValue("DisplayVersion", SuiteVersion);
                        key.SetValue("Publisher", "乐呵");
                        key.SetValue("InstallLocation", targetDir);
                        key.SetValue("DisplayIcon", launcherExe + ",0");
                        key.SetValue("UninstallString", "\"" + uninstallerExe + "\"");
                        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                        long size = 0;
                        try
                        {
                            foreach (string f in Directory.GetFiles(targetDir, "*", SearchOption.AllDirectories)) size += new FileInfo(f).Length;
                            if (o.Preinstall && Directory.Exists(subjectsRoot))
                            {
                                foreach (SubjectInfo si in subjects)
                                {
                                    string d = Path.Combine(subjectsRoot, si.Key);
                                    if (Directory.Exists(d))
                                    {
                                        foreach (string f in Directory.GetFiles(d, "*", SearchOption.AllDirectories)) size += new FileInfo(f).Length;
                                    }
                                }
                            }
                        }
                        catch { }
                        key.SetValue("EstimatedSize", (int)Math.Min(int.MaxValue, size / 1024), RegistryValueKind.DWord);
                    }
                }
                catch (Exception ex)
                {
                    Log("REG_WARN " + ex.Message);
                }
                try
                {
                    Dictionary<string, object> info = new Dictionary<string, object>();
                    info["version"] = SuiteVersion;
                    info["installedAt"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                    info["launcherDir"] = targetDir;
                    info["subjectsRoot"] = subjectsRoot;
                    info["preinstalled"] = o.Preinstall;
                    List<object> sl = new List<object>();
                    foreach (SubjectInfo si in subjects)
                    {
                        Dictionary<string, object> sd = new Dictionary<string, object>();
                        sd["key"] = si.Key;
                        sd["name"] = si.Name;
                        sd["version"] = si.Version;
                        sl.Add(sd);
                    }
                    info["subjects"] = sl;
                    JavaScriptSerializer js = new JavaScriptSerializer();
                    File.WriteAllText(Path.Combine(targetDir, ".bainian-suite.json"), js.Serialize(info), Encoding.UTF8);
                }
                catch { }
                ui.Stage(4, 2, "快捷方式与卸载信息已写入");
                Report(ui, 100, "安装完成", "已安装 " + subjects.Count + " 门学科与启动器，全部离线就绪");
                Log("INSTALL_OK dir=" + targetDir + " subjectsRoot=" + subjectsRoot);
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                Log("INSTALL_FAIL " + ex.Message);
                return false;
            }
            finally
            {
                try { if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true); } catch { }
            }
        }

        // ------------------------------------------------------------------ 辅助

        private static string _logFile = "";
        private static string _progressFile = "";
        private static DateTime _lastProgressWrite = DateTime.MinValue;
        private static readonly object _ioGate = new object();

        public static void Log(string msg)
        {
            try
            {
                if (string.IsNullOrEmpty(_logFile)) return;
                lock (_ioGate)
                {
                    string dir = Path.GetDirectoryName(_logFile);
                    if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                    File.AppendAllText(_logFile, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " " + msg + "\r\n", Encoding.UTF8);
                }
            }
            catch { }
        }

        private static void Report(IInstallProgress ui, int percent, string stage, string detail)
        {
            if (percent < 0) percent = 0;
            if (percent > 100) percent = 100;
            try { ui.Overall(percent, stage ?? "", detail ?? ""); } catch { }
            if (string.IsNullOrEmpty(_progressFile)) return;
            DateTime now = DateTime.UtcNow;
            if (percent < 100 && (now - _lastProgressWrite).TotalMilliseconds < 120) return;
            _lastProgressWrite = now;
            try
            {
                lock (_ioGate)
                {
                    string dir = Path.GetDirectoryName(_progressFile);
                    if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                    Dictionary<string, object> d = new Dictionary<string, object>();
                    d["percent"] = percent;
                    d["stage"] = stage ?? "";
                    d["detail"] = detail ?? "";
                    d["at"] = DateTime.Now.ToString("HH:mm:ss");
                    JavaScriptSerializer js = new JavaScriptSerializer();
                    File.WriteAllText(_progressFile, js.Serialize(d), Encoding.UTF8);
                }
            }
            catch { }
        }

        private static Dictionary<string, SubjectInfo> ReadManifestFromPayload(string payloadZip)
        {
            Dictionary<string, SubjectInfo> map = new Dictionary<string, SubjectInfo>(StringComparer.OrdinalIgnoreCase);
            using (ZipArchive pz = ZipFile.OpenRead(payloadZip))
            {
                ZipArchiveEntry mf = null;
                foreach (ZipArchiveEntry e in pz.Entries)
                {
                    string rel = e.FullName.Replace('\\', '/').TrimStart('/');
                    if (rel == "launcher/源/manifest.json") { mf = e; break; }
                }
                if (mf == null) throw new Exception("安装包内缺少学科清单 manifest.json");
                string json;
                using (StreamReader sr = new StreamReader(mf.Open(), Encoding.UTF8)) json = sr.ReadToEnd();
                JavaScriptSerializer js = new JavaScriptSerializer();
                Dictionary<string, object> root = js.Deserialize<Dictionary<string, object>>(json);
                object subsObj;
                if (root == null || !root.TryGetValue("subjects", out subsObj) || subsObj == null) throw new Exception("学科清单格式不正确");
                Dictionary<string, object> subs = subsObj as Dictionary<string, object>;
                if (subs == null) throw new Exception("学科清单格式不正确");
                foreach (KeyValuePair<string, object> kv in subs)
                {
                    Dictionary<string, object> e = kv.Value as Dictionary<string, object>;
                    if (e == null) continue;
                    SubjectInfo si = new SubjectInfo();
                    si.Key = kv.Key;
                    si.Name = GetStr(e, "name");
                    si.Version = GetStr(e, "version");
                    si.File = GetStr(e, "file");
                    si.PackageName = GetStr(e, "packageName");
                    si.Sha256 = GetStr(e, "sha256");
                    object sz;
                    if (e.TryGetValue("size", out sz) && sz != null) long.TryParse(Convert.ToString(sz), out si.Size);
                    if (si.File.Length > 0 && si.PackageName.Length > 0) map[kv.Key] = si;
                }
            }
            return map;
        }

        private static string GetStr(Dictionary<string, object> d, string key)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v) && v != null) return Convert.ToString(v);
            return "";
        }

        /// <summary>停止正在使用启动器运行时或学科目录的本产品 node.exe 服务进程（不影响系统其他 Node 程序）。</summary>
        private static void StopSubjectServices(string launcherDir, string subjectsRoot)
        {
            try
            {
                string launcherFull = Path.GetFullPath(launcherDir).TrimEnd('\\') + "\\";
                string subjectsFull = Path.GetFullPath(subjectsRoot).TrimEnd('\\') + "\\";
                string runtimeNode = Path.GetFullPath(Path.Combine(launcherDir, "runtime", "node.exe"));
                int killed = 0;
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher("SELECT ProcessId, ExecutablePath, CommandLine FROM Win32_Process WHERE Name='node.exe'"))
                {
                    foreach (ManagementBaseObject mo in searcher.Get())
                    {
                        try
                        {
                            string exePath = (Convert.ToString(mo["ExecutablePath"]) ?? "").Replace('/', '\\');
                            string cmd = (Convert.ToString(mo["CommandLine"]) ?? "").Replace('/', '\\');
                            bool ours = false;
                            if (exePath.Length > 0 && exePath.StartsWith(subjectsFull, StringComparison.OrdinalIgnoreCase)) ours = true;
                            else if (exePath.Length > 0 && exePath.StartsWith(launcherFull, StringComparison.OrdinalIgnoreCase)) ours = true;
                            else if (exePath.Length > 0 && string.Equals(exePath, runtimeNode, StringComparison.OrdinalIgnoreCase)) ours = true;
                            if (!ours && cmd.IndexOf(subjectsFull, StringComparison.OrdinalIgnoreCase) >= 0) ours = true;
                            if (!ours) continue;
                            int pid = Convert.ToInt32(mo["ProcessId"]);
                            using (Process p = Process.GetProcessById(pid))
                            {
                                p.Kill();
                                p.WaitForExit(2500);
                                killed++;
                                Log("STOP_SUBJECT_SERVICE pid=" + pid);
                            }
                        }
                        catch { }
                    }
                }
                if (killed > 0) Thread.Sleep(400);
            }
            catch (Exception ex)
            {
                Log("STOP_SUBJECT_WARN " + ex.Message);
            }
        }

        private static void KillLauncherInDir(string targetDir)
        {
            try
            {
                string dirFull = Path.GetFullPath(targetDir).TrimEnd('\\') + "\\";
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

        private static void PreserveDataFiles(string oldTarget, string stagingNew)
        {
            string oldData = Path.Combine(oldTarget, "data");
            if (!Directory.Exists(oldData)) return;
            string newData = Path.Combine(stagingNew, "data");
            Directory.CreateDirectory(newData);
            foreach (string name in new string[] { "app.db", "app.db-wal", "app.db-shm" })
            {
                string src = Path.Combine(oldData, name);
                if (!File.Exists(src)) continue;
                try { File.Copy(src, Path.Combine(newData, name), true); }
                catch (Exception ex) { throw new Exception("保留学习数据失败（" + name + "）：" + ex.Message); }
            }
            string upSrc = Path.Combine(oldData, "uploads");
            if (Directory.Exists(upSrc)) CopyDir(upSrc, Path.Combine(newData, "uploads"));
            string bkSrc = Path.Combine(oldData, "backups");
            if (Directory.Exists(bkSrc)) CopyDir(bkSrc, Path.Combine(newData, "backups"));
        }

        private static void CopyDir(string src, string dst)
        {
            Directory.CreateDirectory(dst);
            foreach (string f in Directory.GetFiles(src))
            {
                try { File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), true); }
                catch (Exception ex) { throw new Exception("保留学习数据失败（" + Path.GetFileName(f) + "）：" + ex.Message); }
            }
            foreach (string d in Directory.GetDirectories(src))
            {
                CopyDir(d, Path.Combine(dst, Path.GetFileName(d)));
            }
        }

        public static void MoveDir(string src, string dst)
        {
            Exception last = null;
            for (int i = 0; i < 15; i++)
            {
                try
                {
                    Directory.Move(src, dst);
                    return;
                }
                catch (IOException ex) { last = ex; }
                catch (UnauthorizedAccessException ex) { last = ex; }
                Thread.Sleep(120);
            }
            throw last ?? new IOException("目录移动失败：" + src);
        }

        public static void DeleteDir(string dir)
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
                Thread.Sleep(120);
            }
        }

        private static void WriteMarker(string target, SubjectInfo si)
        {
            try
            {
                Dictionary<string, object> m = new Dictionary<string, object>();
                m["key"] = si.Key;
                m["name"] = si.Name;
                m["version"] = si.Version;
                m["packageName"] = si.PackageName;
                m["installedAt"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                m["source"] = "full-installer";
                m["file"] = si.File;
                m["sha256"] = si.Sha256;
                JavaScriptSerializer js = new JavaScriptSerializer();
                File.WriteAllText(Path.Combine(target, ".bainian-app.json"), js.Serialize(m), Encoding.UTF8);
            }
            catch { }
        }

        private static void CreateShortcut(string lnk, string target, string workDir, string desc, string icon)
        {
            try
            {
                string parent = Path.GetDirectoryName(lnk);
                if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                Type shellType = Type.GetTypeFromProgID("WScript.Shell");
                if (shellType == null) return;
                object shell = Activator.CreateInstance(shellType);
                object sc = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnk });
                Type t = sc.GetType();
                t.InvokeMember("TargetPath", BindingFlags.SetProperty, null, sc, new object[] { target });
                t.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, sc, new object[] { workDir });
                t.InvokeMember("Description", BindingFlags.SetProperty, null, sc, new object[] { desc });
                t.InvokeMember("IconLocation", BindingFlags.SetProperty, null, sc, new object[] { icon });
                t.InvokeMember("Save", BindingFlags.InvokeMethod, null, sc, null);
                try { System.Runtime.InteropServices.Marshal.ReleaseComObject(sc); } catch { }
                try { System.Runtime.InteropServices.Marshal.ReleaseComObject(shell); } catch { }
            }
            catch { }
        }
    }

    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            bool silent = false;
            InstallOptions o = new InstallOptions();
            o.Dir = InstallerEngine.DefaultInstallDir;
            o.SubjectsRoot = InstallerEngine.DefaultSubjectsRoot;
            o.Preinstall = true;
            o.CreateDesktop = true;
            o.CreateStartMenu = true;
            o.Launch = false;
            for (int i = 0; i < args.Length; i++)
            {
                string a = (args[i] ?? "").Trim();
                if (a == "--silent" || a == "/S" || a == "/silent") silent = true;
                else if (a == "--no-shortcuts") { o.CreateDesktop = false; o.CreateStartMenu = false; }
                else if (a == "--no-desktop") o.CreateDesktop = false;
                else if (a == "--no-startmenu") o.CreateStartMenu = false;
                else if (a == "--no-preinstall") o.Preinstall = false;
                else if (a == "--no-launch") o.Launch = false;
                else if (a == "--launch") o.Launch = true;
                else if (a == "--dir" && i + 1 < args.Length) o.Dir = args[++i];
                else if (a.StartsWith("--dir=", StringComparison.OrdinalIgnoreCase)) o.Dir = a.Substring(6);
                else if (a == "--subjects-dir" && i + 1 < args.Length) o.SubjectsRoot = args[++i];
                else if (a.StartsWith("--subjects-dir=", StringComparison.OrdinalIgnoreCase)) o.SubjectsRoot = a.Substring(15);
                else if (a == "--log" && i + 1 < args.Length) o.LogFile = args[++i];
                else if (a == "--progress" && i + 1 < args.Length) o.ProgressFile = args[++i];
            }
            if (silent)
            {
                o.Silent = true;
                string err;
                bool ok = InstallerEngine.Install(o, new NullProgress(), out err);
                InstallerEngine.Log("SILENT_EXIT " + (ok ? "OK" : "FAIL " + (err ?? "")));
                if (ok && o.Launch)
                {
                    try { Process.Start(new ProcessStartInfo(Path.Combine(Path.GetFullPath(o.Dir), InstallerEngine.LauncherExeName)) { WorkingDirectory = Path.GetFullPath(o.Dir), UseShellExecute = true }); } catch { }
                }
                return ok ? 0 : 1;
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new InstallerForm(o));
            return 0;
        }
    }
}
