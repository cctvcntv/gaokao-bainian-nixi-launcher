using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Management;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace BainianLauncher
{
    /// <summary>启动器核心：安装源解析、离线包安装部署、本地服务探测与启停、配置持久化。</summary>
    public class LauncherCore
    {
        public readonly object Gate = new object();
        public AppConfig Config { get; private set; }
        public List<SubjectRuntime> Subjects { get; private set; }
        public string InstallRoot { get; private set; }
        public string LocalSourceDir { get; private set; }
        public string HttpBase { get; private set; }

        private SourceManifest _localManifest;
        private SourceManifest _httpManifest;
        private bool _httpManifestLoaded;
        private readonly Queue<ToastMsg> _toasts = new Queue<ToastMsg>();
        private readonly object _toastGate = new object();
        private readonly object _spawnGate = new object();
        private readonly HashSet<int> _reservedPorts = new HashSet<int>();
        private readonly object _detectGate = new object();
        private volatile bool _stopMonitor;
        private bool _monitorStarted;

        private static readonly JavaScriptSerializer Json = new JavaScriptSerializer();

        public LauncherCore()
        {
            Config = AppConfig.Load();
            Subjects = new List<SubjectRuntime>();
            foreach (SubjectDef d in SubjectCatalog.Create())
            {
                SubjectRuntime rt = new SubjectRuntime();
                rt.Def = d;
                rt.Status = SubjectStatus.NotInstalled;
                rt.Stage = "";
                rt.SizeText = "";
                rt.SourceOrigin = "";
                rt.InstallDir = "";
                rt.InstalledVersion = "";
                Subjects.Add(rt);
            }
            ApplyConfigPaths();
            RefreshSources();
            lock (_detectGate)
            {
                foreach (SubjectRuntime rt in Subjects) DetectInstalledOnly(rt);
            }
        }

        // ------------------------------------------------------------------ 配置

        private void ApplyConfigPaths()
        {
            InstallRoot = string.IsNullOrWhiteSpace(Config.InstallRoot) ? AppEnv.DefaultInstallRoot : AppEnv.ExpandPath(Config.InstallRoot);
            InstallRoot = InstallRoot.TrimEnd('\\');
            LocalSourceDir = string.IsNullOrWhiteSpace(Config.SourceDir) ? AppEnv.DefaultSourceDir : AppEnv.ExpandPath(Config.SourceDir);
            LocalSourceDir = LocalSourceDir.TrimEnd('\\');
            HttpBase = NormalizeHttpBase(Config.HttpSource);
        }

        public static string NormalizeHttpBase(string raw)
        {
            string s = (raw ?? "").Trim();
            if (s.Length == 0) return "";
            if (!s.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !s.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) s = "http://" + s;
            if (!s.EndsWith("/") && !s.EndsWith("manifest.json", StringComparison.OrdinalIgnoreCase)) s += "/";
            return s;
        }

        public static bool IsValidPort(int port)
        {
            return port >= 1024 && port <= 65535;
        }

        /// <summary>学科首选端口：优先使用用户在配置中覆盖的端口，否则使用学科默认端口。</summary>
        public int GetPreferredPort(SubjectDef def)
        {
            int p;
            if (Config != null && Config.Ports != null && def != null && Config.Ports.TryGetValue(def.Key, out p) && IsValidPort(p)) return p;
            return def != null && def.Ports != null && def.Ports.Length > 0 ? def.Ports[0] : 8787;
        }

        /// <summary>启动/探测候选端口：首选端口 → 兼容端口（仅未覆盖时）→ 首选端口 +100..+140 备用端口。</summary>
        public List<int> GetCandidatePorts(SubjectDef def)
        {
            List<int> list = new List<int>();
            if (def == null) return list;
            int preferred = GetPreferredPort(def);
            list.Add(preferred);
            int defaultPort = def.Ports != null && def.Ports.Length > 0 ? def.Ports[0] : 8787;
            bool overridden = preferred != defaultPort;
            if (!overridden && def.Ports != null)
            {
                foreach (int p in def.Ports)
                {
                    if (!list.Contains(p)) list.Add(p);
                }
            }
            int fallbackEnd = Math.Min(65535, preferred + 140);
            for (int p = preferred + 100; p <= fallbackEnd; p++)
            {
                if (!list.Contains(p)) list.Add(p);
            }
            return list;
        }

        public void SaveConfig(string sourceDir, string httpSource, bool checkUpdatesOnStartup, Dictionary<string, int> portOverrides)
        {
            Config.SourceDir = (sourceDir ?? "").Trim();
            Config.HttpSource = (httpSource ?? "").Trim();
            Config.CheckUpdatesOnStartup = checkUpdatesOnStartup;
            Config.Ports = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (portOverrides != null)
            {
                foreach (KeyValuePair<string, int> kv in portOverrides)
                {
                    if (IsValidPort(kv.Value)) Config.Ports[kv.Key] = kv.Value;
                }
            }
            Config.Save();
            ApplyConfigPaths();
            _httpManifest = null;
            _httpManifestLoaded = false;
            RefreshSources();
            lock (Gate)
            {
                foreach (SubjectRuntime rt in Subjects)
                {
                    if (!rt.Installed && !rt.IsTransient)
                    {
                        rt.Status = rt.SourceAvailable ? SubjectStatus.NotInstalled : SubjectStatus.NotAvailable;
                    }
                }
            }
            if (HttpBase.Length > 0)
            {
                Thread t = new Thread(delegate() { LoadHttpManifest(); });
                t.IsBackground = true;
                t.Name = "bn-http-manifest";
                t.Start();
            }
            AppEnv.Log("配置已更新：来源目录={0}，HTTP源={1}，自定义端口数={2}", LocalSourceDir, HttpBase, Config.Ports.Count);
        }

        // ------------------------------------------------------------------ 安装源

        public void RefreshSources()
        {
            try
            {
                string mf = Path.Combine(LocalSourceDir, "manifest.json");
                _localManifest = File.Exists(mf) ? ParseManifest(File.ReadAllText(mf, Encoding.UTF8)) : null;
            }
            catch (Exception ex)
            {
                _localManifest = null;
                AppEnv.Log("读取本地安装源清单失败：" + ex.Message);
            }

            foreach (SubjectRuntime rt in Subjects)
            {
                SourceEntry entry = null;
                string origin = "";
                SourceEntry e;
                if (HttpBase.Length > 0 && _httpManifest != null && _httpManifest.Subjects.TryGetValue(rt.Def.Key, out e))
                {
                    entry = e;
                    origin = "http";
                }
                else if (_localManifest != null && _localManifest.Subjects.TryGetValue(rt.Def.Key, out e))
                {
                    if (File.Exists(Path.Combine(LocalSourceDir, e.File)))
                    {
                        entry = e;
                        origin = "local";
                    }
                }
                rt.Source = entry;
                rt.SourceOrigin = origin;
                rt.SourceAvailable = entry != null;
                if (!rt.Installed && !rt.IsTransient)
                {
                    SubjectStatus ns = entry != null ? SubjectStatus.NotInstalled : SubjectStatus.NotAvailable;
                    if (rt.Status == SubjectStatus.NotInstalled || rt.Status == SubjectStatus.NotAvailable) rt.Status = ns;
                }
            }
        }

        public void LoadHttpManifest()
        {
            _httpManifest = null;
            _httpManifestLoaded = false;
            if (HttpBase.Length == 0)
            {
                RefreshSources();
                return;
            }
            try
            {
                string url = ManifestUrl(HttpBase);
                HttpWebRequest req = CreateRequest(url, 8000);
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    _httpManifest = ParseManifest(sr.ReadToEnd());
                }
                _httpManifestLoaded = true;
                AppEnv.Log("HTTP 安装源清单已加载：{0}（{1} 门学科）", url, _httpManifest.Subjects.Count);
            }
            catch (Exception ex)
            {
                _httpManifest = null;
                AppEnv.Log("HTTP 安装源清单获取失败（将回退本地离线包）：" + ex.Message);
            }
            RefreshSources();
        }

        public static string ManifestUrl(string baseUrl)
        {
            string s = baseUrl;
            if (s.EndsWith("manifest.json", StringComparison.OrdinalIgnoreCase)) return s;
            if (!s.EndsWith("/")) s += "/";
            return s + "manifest.json";
        }

        private static string CombineUrl(string baseUrl, string file)
        {
            string s = baseUrl;
            int idx = s.IndexOf("manifest.json", StringComparison.OrdinalIgnoreCase);
            if (idx >= 0) s = s.Substring(0, idx);
            if (!s.EndsWith("/")) s += "/";
            return s + Uri.EscapeUriString(file);
        }

        public static SourceManifest ParseManifest(string json)
        {
            SourceManifest m = new SourceManifest();
            Dictionary<string, object> root = Json.Deserialize<Dictionary<string, object>>(json);
            object subsObj;
            if (root == null || !root.TryGetValue("subjects", out subsObj) || subsObj == null) return m;
            Dictionary<string, object> subs = subsObj as Dictionary<string, object>;
            if (subs == null) return m;
            foreach (KeyValuePair<string, object> kv in subs)
            {
                Dictionary<string, object> e = kv.Value as Dictionary<string, object>;
                if (e == null) continue;
                SourceEntry se = new SourceEntry();
                se.Name = AppConfig.GetString(e, "name");
                se.PackageName = AppConfig.GetString(e, "packageName");
                se.Version = AppConfig.GetString(e, "version");
                se.File = AppConfig.GetString(e, "file");
                se.Sha256 = AppConfig.GetString(e, "sha256");
                object sizeObj;
                if (e.TryGetValue("size", out sizeObj) && sizeObj != null)
                {
                    long sz;
                    if (long.TryParse(Convert.ToString(sizeObj), out sz)) se.Size = sz;
                }
                if (!string.IsNullOrEmpty(se.File)) m.Subjects[kv.Key] = se;
            }
            return m;
        }

        public string SourceSummary
        {
            get
            {
                int n = 0;
                foreach (SubjectRuntime rt in Subjects) if (rt.SourceAvailable) n++;
                string kind = "本地离线包";
                if (HttpBase.Length > 0 && _httpManifestLoaded) kind = "HTTP 源";
                else if (HttpBase.Length > 0) kind = "本地离线包（HTTP 源未连通）";
                if (n == 0) return "安装源：" + kind + " · 未找到可用安装包";
                return "安装源：" + kind + " · " + n + " 门学科可安装";
            }
        }

        // ------------------------------------------------------------------ 安装检测

        public static bool IsValidInstall(string dir, SubjectDef def)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return false;
            if (!File.Exists(Path.Combine(dir, "server", "index.js"))) return false;
            if (!File.Exists(Path.Combine(dir, "dist", "index.html"))) return false;
            string pkg = Path.Combine(dir, "package.json");
            if (!File.Exists(pkg)) return false;
            try
            {
                string txt = File.ReadAllText(pkg, Encoding.UTF8);
                return txt.IndexOf("\"" + def.PackageName + "\"", StringComparison.OrdinalIgnoreCase) >= 0;
            }
            catch
            {
                return false;
            }
        }

        public bool FindInstalled(SubjectRuntime rt, out string dir, out string version)
        {
            dir = null;
            version = "";
            List<string> candidates = new List<string>();
            candidates.Add(Path.Combine(InstallRoot, rt.Def.Key));
            string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (rt.Def.LegacyDirs != null)
            {
                foreach (string legacy in rt.Def.LegacyDirs) candidates.Add(Path.Combine(localApp, legacy));
            }
            foreach (string c in candidates)
            {
                if (IsValidInstall(c, rt.Def))
                {
                    dir = c;
                    version = ReadPackageVersion(c);
                    return true;
                }
            }
            return false;
        }

        public static string ReadPackageVersion(string dir)
        {
            try
            {
                string txt = File.ReadAllText(Path.Combine(dir, "package.json"), Encoding.UTF8);
                int i = txt.IndexOf("\"version\"", StringComparison.Ordinal);
                if (i < 0) return "";
                int q1 = txt.IndexOf('"', i + 9);
                if (q1 < 0) return "";
                int q2 = txt.IndexOf('"', q1 + 1);
                if (q2 < 0) return "";
                return txt.Substring(q1 + 1, q2 - q1 - 1).Trim();
            }
            catch
            {
                return "";
            }
        }

        private void DetectInstalledOnly(SubjectRuntime rt)
        {
            string dir;
            string ver;
            bool ok = FindInstalled(rt, out dir, out ver);
            rt.Installed = ok;
            rt.InstallDir = ok ? dir : "";
            rt.InstalledVersion = ver;
            if (ok)
            {
                if (rt.Status == SubjectStatus.NotInstalled || rt.Status == SubjectStatus.NotAvailable) rt.Status = SubjectStatus.Stopped;
            }
            else
            {
                rt.Status = rt.SourceAvailable ? SubjectStatus.NotInstalled : SubjectStatus.NotAvailable;
            }
        }

        // ------------------------------------------------------------------ 后台监测

        public void StartBackgroundMonitor()
        {
            if (_monitorStarted) return;
            _monitorStarted = true;
            Thread t = new Thread(MonitorLoop);
            t.IsBackground = true;
            t.Name = "bn-monitor";
            t.Start();
        }

        public void StopMonitor()
        {
            _stopMonitor = true;
        }

        private void MonitorLoop()
        {
            try
            {
                DetectAllOnce();
            }
            catch (Exception ex)
            {
                AppEnv.Log("首次状态探测异常：" + ex.Message);
            }
            if (HttpBase.Length > 0) LoadHttpManifest();
            while (!_stopMonitor)
            {
                try
                {
                    DetectAllOnce();
                }
                catch (Exception ex)
                {
                    AppEnv.Log("状态监测异常：" + ex.Message);
                }
                for (int i = 0; i < 18 && !_stopMonitor; i++) Thread.Sleep(100);
            }
        }

        public void DetectAllOnce()
        {
            lock (_detectGate)
            {
                foreach (SubjectRuntime rt in Subjects)
                {
                    if (rt.IsTransient) continue;
                    string dir;
                    string ver;
                    bool ok = FindInstalled(rt, out dir, out ver);
                    rt.Installed = ok;
                    rt.InstallDir = ok ? dir : "";
                    rt.InstalledVersion = ver;
                    if (!ok)
                    {
                        rt.ActivePort = 0;
                        SubjectStatus ns = rt.SourceAvailable ? SubjectStatus.NotInstalled : SubjectStatus.NotAvailable;
                        if (rt.Status != ns && !rt.IsTransient) rt.Status = ns;
                        continue;
                    }
                    int port;
                    bool running = ProbeRunning(rt, out port);
                    rt.ActivePort = running ? port : 0;
                    SubjectStatus next = running ? SubjectStatus.Running : SubjectStatus.Stopped;
                    if (rt.Status != next && !rt.IsTransient)
                    {
                        if (rt.Initialized && rt.Status == SubjectStatus.Running && next == SubjectStatus.Stopped)
                        {
                            AddToast("warn", rt.Def.Name + " 服务已停止");
                        }
                        rt.Status = next;
                    }
                    rt.Initialized = true;
                }
            }
        }

        // ------------------------------------------------------------------ HTTP / 探测工具

        private static int _tlsReady;

        private static HttpWebRequest CreateRequest(string url, int timeoutMs)
        {
            if (Interlocked.Exchange(ref _tlsReady, 1) == 0)
            {
                try
                {
                    ServicePointManager.SecurityProtocol = (SecurityProtocolType)(768 | 3072);
                    ServicePointManager.Expect100Continue = false;
                }
                catch { }
            }
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.Proxy = null;
            req.KeepAlive = false;
            req.UserAgent = "BainianNixiLauncher/1.0";
            req.Timeout = timeoutMs;
            req.ReadWriteTimeout = timeoutMs;
            req.AllowAutoRedirect = true;
            return req;
        }

        /// <summary>探测端口上是否为指定学科的本地网站（以首页标题关键字识别）。</summary>
        public static bool HttpMatch(string keyword, int port, int timeoutMs)
        {
            if (port <= 0) return false;
            try
            {
                HttpWebRequest req = CreateRequest("http://127.0.0.1:" + port + "/", timeoutMs);
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                {
                    if ((int)resp.StatusCode != 200) return false;
                    using (Stream s = resp.GetResponseStream())
                    {
                        if (s == null) return false;
                        byte[] buf = new byte[24576];
                        int total = 0;
                        while (total < buf.Length)
                        {
                            int n = s.Read(buf, total, buf.Length - total);
                            if (n <= 0) break;
                            total += n;
                        }
                        string text = Encoding.UTF8.GetString(buf, 0, total);
                        return text.IndexOf(keyword, StringComparison.Ordinal) >= 0;
                    }
                }
            }
            catch
            {
                return false;
            }
        }

        public static string KeywordOf(SubjectDef def)
        {
            return "高考" + def.Name;
        }

        private static bool ProbePortKeyword(int port, SubjectDef def, int timeoutMs)
        {
            return HttpMatch(KeywordOf(def), port, timeoutMs);
        }

        public bool ProbeRunning(SubjectRuntime rt, out int port)
        {
            port = 0;
            // 1) 启动器记录的服务实例（最可信）
            RuntimeInfo ri = RuntimeInfo.Read(rt.InstallDir);
            if (ri != null && ri.Port > 0 && ProbePortKeyword(ri.Port, rt.Def, 500))
            {
                port = ri.Port;
                return true;
            }
            // 2) 兼容独立安装器：仅当占用端口的 node 进程命令行属于本安装目录时才认作运行中，
            //    避免把本机其他目录（如开发环境）的同学科服务误判为本启动器实例。
            if (FindServerPids(rt.InstallDir).Count > 0)
            {
                List<int> probePorts = GetCandidatePorts(rt.Def);
                if (rt.Def.Ports != null)
                {
                    foreach (int p in rt.Def.Ports)
                    {
                        if (!probePorts.Contains(p)) probePorts.Add(p);
                    }
                }
                int defaultBase = rt.Def.Ports != null && rt.Def.Ports.Length > 0 ? rt.Def.Ports[0] : 8787;
                for (int p = defaultBase + 100; p <= defaultBase + 140; p++)
                {
                    if (!probePorts.Contains(p)) probePorts.Add(p);
                }
                for (int i = 0; i < probePorts.Count; i++)
                {
                    int p = probePorts[i];
                    if (i >= 3 && !TcpOpen(p, 50)) continue;
                    if (ProbePortKeyword(p, rt.Def, i < 3 ? 320 : 240))
                    {
                        port = p;
                        return true;
                    }
                }
            }
            return false;
        }

        public static bool PortFree(int port)
        {
            try
            {
                TcpListener l = new TcpListener(IPAddress.Loopback, port);
                l.Start();
                l.Stop();
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static bool TcpOpen(int port, int timeoutMs)
        {
            try
            {
                using (TcpClient c = new TcpClient())
                {
                    IAsyncResult ar = c.BeginConnect(IPAddress.Loopback, port, null, null);
                    bool ok = ar.AsyncWaitHandle.WaitOne(timeoutMs);
                    if (!ok) return false;
                    c.EndConnect(ar);
                    return c.Connected;
                }
            }
            catch
            {
                return false;
            }
        }

        public string GetHealth(int port, out string body)
        {
            body = "";
            try
            {
                HttpWebRequest req = CreateRequest("http://127.0.0.1:" + port + "/api/health", 3000);
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    body = sr.ReadToEnd();
                    return ((int)resp.StatusCode == 200 && body.IndexOf("\"ok\":true", StringComparison.OrdinalIgnoreCase) >= 0) ? "ok" : "bad";
                }
            }
            catch (Exception ex)
            {
                body = ex.Message;
                return "error";
            }
        }

        public bool LoginCheck(int port, out string detail)
        {
            detail = "";
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:" + port + "/api/auth/login");
                req.Method = "POST";
                req.Proxy = null;
                req.KeepAlive = false;
                req.ContentType = "application/json; charset=utf-8";
                req.Timeout = 5000;
                req.ReadWriteTimeout = 5000;
                byte[] payload = Encoding.UTF8.GetBytes("{\"username\":\"student\",\"password\":\"123456\"}");
                req.ContentLength = payload.Length;
                using (Stream rs = req.GetRequestStream()) rs.Write(payload, 0, payload.Length);
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    string text = sr.ReadToEnd();
                    detail = text.Length > 160 ? text.Substring(0, 160) : text;
                    return (int)resp.StatusCode == 200 && text.IndexOf("\"user\"", StringComparison.Ordinal) >= 0;
                }
            }
            catch (Exception ex)
            {
                detail = ex.Message;
                return false;
            }
        }

        // ------------------------------------------------------------------ 安装部署

        public void RequestInstall(SubjectRuntime rt)
        {
            lock (Gate)
            {
                SubjectStatus s = rt.Status;
                if (s == SubjectStatus.Installing || s == SubjectStatus.Starting || s == SubjectStatus.Stopping || s == SubjectStatus.Running) return;
                if (rt.Installed) return;
                if (!rt.SourceAvailable)
                {
                    AddToast("warn", rt.Def.Name + " 暂无可用安装源");
                    return;
                }
                rt.Progress = 0;
                rt.Stage = "准备安装…";
                rt.SizeText = "";
                rt.Status = SubjectStatus.Installing;
            }
            Thread t = new Thread(delegate() { InstallWorker(rt); });
            t.IsBackground = true;
            t.Name = "bn-install-" + rt.Def.Key;
            t.Start();
        }

        /// <summary>同步安装（供自测与命令行使用）。</summary>
        public bool InstallSync(SubjectRuntime rt)
        {
            rt.Progress = 0;
            rt.Stage = "准备安装…";
            rt.SizeText = "";
            rt.Status = SubjectStatus.Installing;
            return InstallWorker(rt);
        }

        private bool InstallWorker(SubjectRuntime rt)
        {
            string tempZip = Path.Combine(Path.GetTempPath(), "bn-launch-" + rt.Def.Key + "-" + Guid.NewGuid().ToString("N") + ".zip");
            string staging = Path.Combine(InstallRoot, ".staging-" + rt.Def.Key + "-" + Guid.NewGuid().ToString("N"));
            bool moved = false;
            string target = Path.Combine(InstallRoot, rt.Def.Key);
            string backup = null;
            try
            {
                if (rt.Source == null) RefreshSources();
                SourceEntry entry = rt.Source;
                string origin = rt.SourceOrigin ?? "";
                if (entry == null) throw new Exception("暂无可用的安装源（未找到该学科的安装包）");

                Directory.CreateDirectory(InstallRoot);
                CleanupStaging(rt.Def.Key);

                AppEnv.Log("INSTALL_BEGIN {0} source={1} file={2}", rt.Def.Key, origin, entry.File);
                SetProgress(rt, 2, "正在获取安装包…");

                if (origin == "http")
                {
                    string url = CombineUrl(HttpBase, entry.File);
                    DownloadTo(url, tempZip, rt);
                }
                else
                {
                    string local = Path.Combine(LocalSourceDir, entry.File);
                    CopyLocal(local, tempZip, rt);
                }

                SetProgress(rt, 46, "正在校验安装包…");
                rt.SizeText = "";
                VerifyPackage(tempZip, entry.Size, entry.Sha256);

                SetProgress(rt, 50, "正在解压部署…");
                int fileCount = 0;
                int totalFiles = 0;
                ExtractZipSafe(tempZip, staging, delegate(long bytesDone, long bytesTotal, int idx, int count, string rel)
                {
                    totalFiles = count;
                    fileCount = idx;
                    double ratio = 0;
                    if (bytesTotal > 0) ratio = Math.Min(1.0, (double)bytesDone / bytesTotal);
                    int pct = 50 + (int)(ratio * 45);
                    SetProgress(rt, pct, "正在部署 " + ShortStage(rel));
                    rt.SizeText = "已部署 " + fileCount + "/" + totalFiles + " 个文件 · " + AppEnv.FormatBytes(bytesDone) + " / " + AppEnv.FormatBytes(bytesTotal);
                });

                SetProgress(rt, 96, "正在完成安装…");
                rt.SizeText = "";

                if (Directory.Exists(target))
                {
                    backup = target + ".old-" + DateTime.Now.ToString("yyyyMMddHHmmssfff");
                    MoveDirRetry(target, backup);
                }
                MoveDirRetry(staging, target);
                moved = true;
                WriteMarker(target, rt, entry, origin);

                if (!File.Exists(Path.Combine(target, "server", "index.js")) || !File.Exists(Path.Combine(target, "dist", "index.html")))
                {
                    throw new Exception("安装校验失败：部署后的关键文件缺失");
                }

                if (backup != null)
                {
                    DeleteDirRetry(backup);
                }

                lock (Gate)
                {
                    rt.Installed = true;
                    rt.InstallDir = target;
                    rt.InstalledVersion = entry.Version;
                    rt.ActivePort = 0;
                    rt.Progress = 100;
                    rt.Stage = "安装完成";
                    rt.SizeText = "";
                    rt.Status = SubjectStatus.Stopped;
                    rt.Initialized = true;
                }
                AppEnv.Log("INSTALL_OK {0} dir={1} files={2}", rt.Def.Key, target, fileCount);
                AddToast("ok", rt.Def.Name + " 已安装完成，点击「启动运行」开始学习");
                return true;
            }
            catch (Exception ex)
            {
                AppEnv.Log("INSTALL_FAIL {0}: {1} | {2}", rt.Def.Key, ex.GetType().Name, ex.Message);
                AppEnv.Log("INSTALL_FAIL_STACK {0}: {1}", rt.Def.Key, ex.StackTrace);
                rt.LastError = ex.Message;
                try
                {
                    if (moved && Directory.Exists(target)) DeleteDirRetry(target);
                    if (backup != null && !Directory.Exists(target) && Directory.Exists(backup)) MoveDirRetry(backup, target);
                }
                catch { }
                lock (Gate)
                {
                    rt.Status = SubjectStatus.NotInstalled;
                    rt.Progress = 0;
                    rt.Stage = "";
                    rt.SizeText = "";
                }
                AddToast("err", rt.Def.Name + " 安装失败：" + ex.Message);
                return false;
            }
            finally
            {
                try { if (File.Exists(tempZip)) File.Delete(tempZip); } catch { }
                if (Directory.Exists(staging)) DeleteDirRetry(staging);
            }
        }

        /// <summary>目录移动重试：规避杀毒/索引器短暂占用导致的“访问被拒绝”。</summary>
        public static void MoveDirRetry(string src, string dst)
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

        public static void DeleteDirRetry(string dir)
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

        private static string ShortStage(string rel)
        {
            if (string.IsNullOrEmpty(rel)) return "文件…";
            string s = rel.Replace('\\', '/');
            if (s.StartsWith("node_modules/")) return "运行依赖…";
            if (s.StartsWith("dist/")) return "前端界面…";
            if (s.StartsWith("data/")) return "学习内容…";
            if (s.StartsWith("server/")) return "本地服务…";
            return s;
        }

        private void CleanupStaging(string key)
        {
            try
            {
                if (!Directory.Exists(InstallRoot)) return;
                foreach (string d in Directory.GetDirectories(InstallRoot, ".staging-" + key + "-*"))
                {
                    try { Directory.Delete(d, true); } catch { }
                }
            }
            catch { }
        }

        private static void SetProgress(SubjectRuntime rt, int pct, string stage)
        {
            if (pct < rt.Progress) pct = rt.Progress;
            if (pct > 100) pct = 100;
            rt.Progress = pct;
            if (stage != null) rt.Stage = stage;
        }

        private void CopyLocal(string path, string tempZip, SubjectRuntime rt)
        {
            FileInfo fi = new FileInfo(path);
            if (!fi.Exists) throw new Exception("安装包不存在：" + path);
            long total = fi.Length;
            byte[] buf = new byte[65536];
            long done = 0;
            int lastPct = -1;
            DateTime lastUi = DateTime.MinValue;
            using (FileStream src = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (FileStream dst = new FileStream(tempZip, FileMode.Create, FileAccess.Write, FileShare.Read))
            {
                int n;
                while ((n = src.Read(buf, 0, buf.Length)) > 0)
                {
                    dst.Write(buf, 0, n);
                    done += n;
                    int pct = total > 0 ? (int)(3 + done * 42 / total) : 20;
                    DateTime now = DateTime.UtcNow;
                    if (pct != lastPct || (now - lastUi).TotalMilliseconds > 100)
                    {
                        SetProgress(rt, pct, "正在准备安装包…");
                        rt.SizeText = AppEnv.FormatBytes(done) + " / " + AppEnv.FormatBytes(total);
                        lastPct = pct;
                        lastUi = now;
                    }
                }
            }
        }

        private void DownloadTo(string url, string tempZip, SubjectRuntime rt)
        {
            HttpWebRequest req = CreateRequest(url, 20000);
            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
            using (Stream s = resp.GetResponseStream())
            using (FileStream fs = new FileStream(tempZip, FileMode.Create, FileAccess.Write, FileShare.Read))
            {
                long total = resp.ContentLength;
                byte[] buf = new byte[65536];
                long done = 0;
                int lastPct = -1;
                DateTime lastUi = DateTime.MinValue;
                int n;
                while ((n = s.Read(buf, 0, buf.Length)) > 0)
                {
                    fs.Write(buf, 0, n);
                    done += n;
                    int pct = total > 0 ? (int)(3 + done * 42 / total) : 20;
                    DateTime now = DateTime.UtcNow;
                    if (pct != lastPct || (now - lastUi).TotalMilliseconds > 100)
                    {
                        SetProgress(rt, pct, "正在下载安装包…");
                        rt.SizeText = total > 0
                            ? AppEnv.FormatBytes(done) + " / " + AppEnv.FormatBytes(total)
                            : "已下载 " + AppEnv.FormatBytes(done);
                        lastPct = pct;
                        lastUi = now;
                    }
                }
            }
        }

        public static string Sha256File(string file)
        {
            using (SHA256 sha = SHA256.Create())
            using (FileStream fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                byte[] hash = sha.ComputeHash(fs);
                StringBuilder sb = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++) sb.Append(hash[i].ToString("x2"));
                return sb.ToString();
            }
        }

        public static void VerifyPackage(string file, long expectedSize, string expectedSha)
        {
            if (!File.Exists(file)) throw new Exception("安装包文件缺失");
            if (expectedSize > 0)
            {
                long len = new FileInfo(file).Length;
                if (len != expectedSize) throw new Exception("安装包大小校验失败（期望 " + expectedSize + " 字节，实际 " + len + " 字节）");
            }
            if (!string.IsNullOrEmpty(expectedSha))
            {
                string actual = Sha256File(file);
                if (!string.Equals(actual, expectedSha, StringComparison.OrdinalIgnoreCase))
                {
                    throw new Exception("安装包 SHA256 校验失败，安装包可能已损坏或被篡改");
                }
            }
        }

        /// <summary>安全解压：拒绝一切路径穿越条目，并按字节/文件数回调进度。</summary>
        public static int ExtractZipSafe(string zipPath, string destDir, Action<long, long, int, int, string> onProgress)
        {
            using (ZipArchive zip = ZipFile.OpenRead(zipPath))
            {
                long total = 0;
                int count = 0;
                foreach (ZipArchiveEntry e in zip.Entries)
                {
                    string r = e.FullName.Replace('\\', '/').TrimStart('/');
                    if (r.Length == 0 || r.EndsWith("/")) continue;
                    count++;
                    if (e.Length > 0) total += e.Length;
                }
                string rootFull = Path.GetFullPath(destDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                Directory.CreateDirectory(destDir);
                long done = 0;
                int idx = 0;
                byte[] buf = new byte[65536];
                foreach (ZipArchiveEntry e in zip.Entries)
                {
                    string rel = e.FullName.Replace('\\', '/').TrimStart('/');
                    if (rel.Length == 0) continue;
                    if (rel.IndexOf(':') >= 0) throw new Exception("安装包包含非法路径：" + rel);
                    string[] segs = rel.Split('/');
                    for (int i = 0; i < segs.Length; i++)
                    {
                        if (segs[i] == "..") throw new Exception("安装包包含非法路径（路径穿越）：" + rel);
                    }
                    string target = Path.GetFullPath(Path.Combine(destDir, rel.Replace('/', Path.DirectorySeparatorChar)));
                    if (!target.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new Exception("安装包包含非法路径：" + rel);
                    }
                    if (rel.EndsWith("/"))
                    {
                        Directory.CreateDirectory(target);
                        continue;
                    }
                    string parent = Path.GetDirectoryName(target);
                    if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                    using (Stream es = e.Open())
                    using (FileStream fs = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        int n;
                        while ((n = es.Read(buf, 0, buf.Length)) > 0)
                        {
                            fs.Write(buf, 0, n);
                            done += n;
                            if (onProgress != null) onProgress(done, total, idx, count, rel);
                        }
                    }
                    idx++;
                    if (onProgress != null) onProgress(done, total, idx, count, rel);
                    try { File.SetLastWriteTime(target, e.LastWriteTime.DateTime); } catch { }
                }
                return idx;
            }
        }

        private static void WriteMarker(string target, SubjectRuntime rt, SourceEntry entry, string origin)
        {
            try
            {
                Dictionary<string, object> m = new Dictionary<string, object>();
                m["key"] = rt.Def.Key;
                m["name"] = rt.Def.Name;
                m["version"] = entry.Version ?? "";
                m["packageName"] = rt.Def.PackageName;
                m["installedAt"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                m["source"] = origin == "http" ? "http" : "local";
                m["file"] = entry.File;
                m["sha256"] = entry.Sha256;
                File.WriteAllText(Path.Combine(target, ".bainian-app.json"), Json.Serialize(m), Encoding.UTF8);
            }
            catch (Exception ex)
            {
                AppEnv.Log("写入安装标记失败：" + ex.Message);
            }
        }

        // ------------------------------------------------------------------ 启动本地服务

        public void RequestStart(SubjectRuntime rt)
        {
            lock (Gate)
            {
                SubjectStatus s = rt.Status;
                if (s == SubjectStatus.Starting || s == SubjectStatus.Stopping || s == SubjectStatus.Installing || s == SubjectStatus.Running) return;
                if (!rt.Installed)
                {
                    AddToast("warn", rt.Def.Name + " 尚未安装");
                    return;
                }
                rt.Status = SubjectStatus.Starting;
            }
            Thread t = new Thread(delegate()
            {
                string err;
                bool ok = StartSync(rt, out err);
                if (!ok) AddToast("err", rt.Def.Name + " 启动失败：" + (err ?? "未知错误"));
            });
            t.IsBackground = true;
            t.Name = "bn-start-" + rt.Def.Key;
            t.Start();
        }

        public bool StartSync(SubjectRuntime rt, out string error)
        {
            error = null;
            int port = 0;
            lock (Gate)
            {
                if (rt.Status == SubjectStatus.Running && rt.ActivePort > 0 && ProbePortKeyword(rt.ActivePort, rt.Def, 400)) return true;
                if (rt.Status == SubjectStatus.Installing || rt.Status == SubjectStatus.Starting || rt.Status == SubjectStatus.Stopping)
                {
                    // 允许自测等同步调用：强制继续
                }
                if (!rt.Installed || string.IsNullOrEmpty(rt.InstallDir))
                {
                    error = "尚未安装";
                    return false;
                }
                rt.Status = SubjectStatus.Starting;
            }
            try
            {
                int existing;
                if (ProbeRunning(rt, out existing))
                {
                    lock (Gate)
                    {
                        rt.ActivePort = existing;
                        rt.Status = SubjectStatus.Running;
                        rt.Initialized = true;
                    }
                    return true;
                }

                string node = ResolveNode(rt);
                string server = Path.Combine(rt.InstallDir, "server", "index.js");
                string logDir = Path.Combine(rt.InstallDir, "logs");
                Directory.CreateDirectory(logDir);
                string logFile = Path.Combine(logDir, "server.log");
                long logStart = File.Exists(logFile) ? new FileInfo(logFile).Length : 0;

                // 选端口与拉起进程在同一临界区内完成，并登记“预留端口”，避免并发启动时抢占同一端口
                int pid = 0;
                lock (_spawnGate)
                {
                    int preferredPort = GetPreferredPort(rt.Def);
                    port = ChoosePortLocked(rt);
                    if (port <= 0) throw new Exception("没有可用端口（配置端口 " + preferredPort + " 与备用端口均被占用）");
                    if (port != preferredPort)
                    {
                        AppEnv.Log("PORT_FALLBACK {0}: 首选端口 {1} 被占用，改用 {2}", rt.Def.Key, preferredPort, port);
                    }
                    _reservedPorts.Add(port);
                    try
                    {
                        File.AppendAllText(logFile, "\r\n==== " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " 启动 · 端口 " + port + " ====\r\n", Encoding.UTF8);
                        pid = NativeMethods.SpawnWithLog(node, "--no-warnings \"" + server + "\"", rt.InstallDir, port, logFile);
                    }
                    catch
                    {
                        _reservedPorts.Remove(port);
                        throw;
                    }
                }

                Process proc = null;
                try { proc = Process.GetProcessById(pid); } catch { }
                bool ready = false;
                DateTime deadline = DateTime.UtcNow.AddSeconds(30);
                while (DateTime.UtcNow < deadline)
                {
                    if (proc != null)
                    {
                        try { if (proc.HasExited) break; } catch { }
                    }
                    if (ProbePortKeyword(port, rt.Def, 350))
                    {
                        ready = true;
                        break;
                    }
                    Thread.Sleep(180);
                }
                if (!ready)
                {
                    bool exited = false;
                    int exitCode = 0;
                    try { if (proc != null) { exited = proc.HasExited; if (exited) exitCode = proc.ExitCode; } } catch { }
                    string tail = ReadTailFrom(logFile, logStart, 420);
                    try
                    {
                        if (proc != null && !proc.HasExited)
                        {
                            proc.Kill();
                            proc.WaitForExit(2000);
                        }
                    }
                    catch { }
                    if (!string.IsNullOrEmpty(tail)) throw new Exception(tail);
                    if (exited)
                    {
                        uint code = (uint)exitCode;
                        string hint = "";
                        if (code == 0xC0000139) hint = "，系统缺少运行库入口（可能 Windows 版本过低，内置 Node.js 需要 Windows 7 及以上兼容环境）";
                        else if (code == 0xC0000135) hint = "，缺少运行库 DLL（可能 Windows 版本过低或系统组件不完整）";
                        throw new Exception("本地服务进程提前退出（退出码 0x" + code.ToString("X8") + "）" + hint + "，请查看 logs\\server.log");
                    }
                    throw new Exception("未能在 30 秒内启动本地服务，请查看 logs\\server.log");
                }

                RuntimeInfo.Write(rt.InstallDir, pid, port);
                lock (Gate)
                {
                    rt.ActivePort = port;
                    rt.Status = SubjectStatus.Running;
                    rt.Initialized = true;
                }
                lock (_spawnGate) { _reservedPorts.Remove(port); }
                AppEnv.Log("START_OK {0} pid={1} port={2}", rt.Def.Key, pid, port);
                return true;
            }
            catch (Exception ex)
            {
                lock (_spawnGate) { _reservedPorts.Remove(port); }
                error = ex.Message;
                AppEnv.Log("START_FAIL {0}: {1}", rt.Def.Key, ex.Message);
                lock (Gate)
                {
                    rt.Status = rt.Installed ? SubjectStatus.Stopped : (rt.SourceAvailable ? SubjectStatus.NotInstalled : SubjectStatus.NotAvailable);
                    rt.ActivePort = 0;
                }
                return false;
            }
        }

        /// <summary>调用方需持有 _spawnGate：跳过已预留端口，避免并发启动争抢。</summary>
        private int ChoosePortLocked(SubjectRuntime rt)
        {
            foreach (int p in GetCandidatePorts(rt.Def))
            {
                if (!_reservedPorts.Contains(p) && PortFree(p)) return p;
            }
            return 0;
        }

        private static string ResolveNode(SubjectRuntime rt)
        {
            string[] candidates = new string[]
            {
                Path.Combine(rt.InstallDir, "runtime", "node.exe"),
                Path.Combine(rt.InstallDir, "node.exe"),
                AppEnv.RuntimeNode,
                Path.Combine(AppEnv.ExeDir, "node.exe")
            };
            foreach (string c in candidates)
            {
                if (File.Exists(c)) return c;
            }
            throw new Exception("未找到 Node.js 运行环境（runtime\\node.exe），请重新安装启动器");
        }

        private static string ReadTailFrom(string file, long from, int maxChars)
        {
            try
            {
                if (!File.Exists(file)) return "";
                using (FileStream fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    long start = Math.Max(0, Math.Min(from, fs.Length));
                    fs.Seek(start, SeekOrigin.Begin);
                    long len = fs.Length - start;
                    if (len > 8192) { fs.Seek(fs.Length - 8192, SeekOrigin.Begin); len = 8192; }
                    byte[] buf = new byte[len];
                    int read = fs.Read(buf, 0, (int)len);
                    string text = Encoding.UTF8.GetString(buf, 0, read);
                    string[] lines = text.Replace("\r", "").Split('\n');
                    string firstError = null;
                    string lastLine = null;
                    foreach (string raw in lines)
                    {
                        string t = raw.Trim();
                        if (t.Length == 0) continue;
                        if (t.StartsWith("====") || t.StartsWith("=== ")) continue; // 跳过启动器写入的分隔标题行
                        lastLine = t;
                        if (firstError == null && (t.StartsWith("Error", StringComparison.OrdinalIgnoreCase) || t.IndexOf("EADDRINUSE", StringComparison.Ordinal) >= 0 || t.IndexOf("SyntaxError", StringComparison.Ordinal) >= 0 || t.IndexOf("Cannot find", StringComparison.OrdinalIgnoreCase) >= 0))
                        {
                            firstError = t;
                        }
                    }
                    string summary = firstError ?? lastLine ?? "";
                    if (summary.Length > maxChars) summary = summary.Substring(0, maxChars);
                    return summary;
                }
            }
            catch
            {
                return "";
            }
        }

        // ------------------------------------------------------------------ 停止本地服务

        public void RequestStop(SubjectRuntime rt)
        {
            lock (Gate)
            {
                SubjectStatus s = rt.Status;
                if (s == SubjectStatus.Stopping || s == SubjectStatus.Starting || s == SubjectStatus.Installing || s == SubjectStatus.Stopped || s == SubjectStatus.NotInstalled || s == SubjectStatus.NotAvailable) return;
                rt.Status = SubjectStatus.Stopping;
            }
            Thread t = new Thread(delegate()
            {
                string err;
                bool ok = StopSync(rt, out err);
                if (!ok) AddToast("err", rt.Def.Name + " 停止失败：" + (err ?? "未知错误"));
            });
            t.IsBackground = true;
            t.Name = "bn-stop-" + rt.Def.Key;
            t.Start();
        }

        public bool StopSync(SubjectRuntime rt, out string error)
        {
            error = null;
            lock (Gate)
            {
                SubjectStatus cur = rt.Status;
                if (cur == SubjectStatus.Installing || cur == SubjectStatus.Starting)
                {
                    error = "该学科正在处理中，请稍后再停止";
                    return false;
                }
                rt.Status = SubjectStatus.Stopping;
            }
            try
            {
                string dir = rt.InstallDir ?? "";
                int activePort = rt.ActivePort;
                List<int> pids = new List<int>();
                RuntimeInfo ri = RuntimeInfo.Read(dir);
                if (ri != null && ri.Pid > 0) pids.Add(ri.Pid);
                if (dir.Length > 0)
                {
                    foreach (int p in FindServerPids(dir))
                    {
                        if (!pids.Contains(p)) pids.Add(p);
                    }
                }
                foreach (int pid in pids) KillNodePid(pid);

                DateTime deadline = DateTime.UtcNow.AddSeconds(6);
                while (DateTime.UtcNow < deadline)
                {
                    bool open = false;
                    if (activePort > 0 && TcpOpen(activePort, 150)) open = true;
                    if (!open) break;
                    Thread.Sleep(200);
                }
                RuntimeInfo.Delete(dir);
                lock (Gate)
                {
                    rt.ActivePort = 0;
                    rt.Status = rt.Installed ? SubjectStatus.Stopped : (rt.SourceAvailable ? SubjectStatus.NotInstalled : SubjectStatus.NotAvailable);
                }
                AppEnv.Log("STOP_OK {0} killed={1}", rt.Def.Key, pids.Count);
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                AppEnv.Log("STOP_FAIL {0}: {1}", rt.Def.Key, ex.Message);
                lock (Gate)
                {
                    rt.ActivePort = 0;
                    rt.Status = rt.Installed ? SubjectStatus.Stopped : SubjectStatus.NotInstalled;
                }
                return false;
            }
        }

        private static List<int> FindServerPids(string dir)
        {
            List<int> pids = new List<int>();
            try
            {
                string norm = dir.Replace('/', '\\').TrimEnd('\\').ToLowerInvariant() + "\\server";
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher("SELECT ProcessId, CommandLine FROM Win32_Process WHERE Name='node.exe'"))
                {
                    foreach (ManagementBaseObject mo in searcher.Get())
                    {
                        string cmd = Convert.ToString(mo["CommandLine"]) ?? "";
                        if (cmd.Replace('/', '\\').ToLowerInvariant().IndexOf(norm, StringComparison.Ordinal) >= 0)
                        {
                            try { pids.Add(Convert.ToInt32(mo["ProcessId"])); } catch { }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                AppEnv.Log("WMI 查询服务进程失败：" + ex.Message);
            }
            return pids;
        }

        private static void KillNodePid(int pid)
        {
            try
            {
                using (Process p = Process.GetProcessById(pid))
                {
                    if (!string.Equals(p.ProcessName, "node", StringComparison.OrdinalIgnoreCase)) return;
                    p.Kill();
                    p.WaitForExit(3000);
                }
            }
            catch
            {
            }
        }

        // ------------------------------------------------------------------ 其他

        public bool OpenLearning(SubjectRuntime rt)
        {
            if (rt.Status != SubjectStatus.Running || rt.ActivePort <= 0) return false;
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("http://127.0.0.1:" + rt.ActivePort + "/");
                psi.UseShellExecute = true;
                Process.Start(psi);
                return true;
            }
            catch (Exception ex)
            {
                AppEnv.Log("打开浏览器失败：" + ex.Message);
                AddToast("err", "打开默认浏览器失败：" + ex.Message);
                return false;
            }
        }

        public void OpenInstallRoot()
        {
            try
            {
                Directory.CreateDirectory(InstallRoot);
                Process.Start(new ProcessStartInfo(InstallRoot) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                AppEnv.Log("打开安装目录失败：" + ex.Message);
            }
        }

        public void AddToast(string kind, string text)
        {
            ToastMsg t = new ToastMsg();
            t.Kind = kind;
            t.Text = text;
            t.Created = DateTime.Now;
            lock (_toastGate)
            {
                if (_toasts.Count < 20) _toasts.Enqueue(t);
            }
        }

        public bool DequeueToast(out ToastMsg msg)
        {
            lock (_toastGate)
            {
                if (_toasts.Count > 0)
                {
                    msg = _toasts.Dequeue();
                    return true;
                }
            }
            msg = null;
            return false;
        }

        public bool AnyInstalling
        {
            get
            {
                foreach (SubjectRuntime rt in Subjects) if (rt.Status == SubjectStatus.Installing) return true;
                return false;
            }
        }

        /// <summary>停止所有服务并删除本启动器部署的学科目录（用于自测清理）。</summary>
        public void CleanupAll()
        {
            foreach (SubjectRuntime rt in Subjects)
            {
                try
                {
                    string err;
                    if (rt.Installed || rt.Status == SubjectStatus.Running) StopSync(rt, out err);
                }
                catch { }
            }
            foreach (SubjectRuntime rt in Subjects)
            {
                try
                {
                    string dir = Path.Combine(InstallRoot, rt.Def.Key);
                    string full = Path.GetFullPath(dir);
                    string rootFull = Path.GetFullPath(InstallRoot).TrimEnd('\\') + "\\";
                    if (full.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase) && Directory.Exists(full))
                    {
                        DeleteDirRetry(full);
                    }
                }
                catch (Exception ex)
                {
                    AppEnv.Log("清理安装目录失败：" + ex.Message);
                }
            }
            try
            {
                if (Directory.Exists(InstallRoot))
                {
                    foreach (string d in Directory.GetDirectories(InstallRoot, ".staging-*")) { try { Directory.Delete(d, true); } catch { } }
                    foreach (string d in Directory.GetDirectories(InstallRoot, "*.old-*")) { try { Directory.Delete(d, true); } catch { } }
                }
            }
            catch { }
            lock (_detectGate)
            {
                foreach (SubjectRuntime rt in Subjects)
                {
                    rt.Installed = false;
                    rt.InstallDir = "";
                    rt.ActivePort = 0;
                    rt.InstalledVersion = "";
                    rt.Initialized = false;
                    rt.Status = rt.SourceAvailable ? SubjectStatus.NotInstalled : SubjectStatus.NotAvailable;
                }
            }
        }
    }
}
