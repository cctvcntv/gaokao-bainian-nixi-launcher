using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace BainianLauncher
{
    /// <summary>远端发布信息（GitHub Release 或自定义更新源）。</summary>
    public class UpdateRelease
    {
        public string Version = "";
        public string Notes = "";
        public string AssetName = "";
        public string Url = "";
        public long Size;
        public string Sha256 = "";
        public string PublishedAt = "";
        public bool NoRelease;
        public string Error = "";
    }

    /// <summary>
    /// 学科新版本检测与更新：默认从 GitHub Releases 读取各学科最新版本与 exe 安装包，
    /// 发现新版本时提示用户，下载并校验后静默安装，保留原有学习数据。
    /// </summary>
    public class UpdateService
    {
        public const string GitHubOwner = "cctvcntv";
        public const string GitHubRepoPrefix = "gaokao-bainian-nixi-";
        private const int CacheTtlHours = 12;
        private const int HttpTimeoutMs = 10000;

        private readonly LauncherCore _core;
        private readonly object _gate = new object();
        private readonly Dictionary<string, UpdateRelease> _remote = new Dictionary<string, UpdateRelease>(StringComparer.OrdinalIgnoreCase);
        private static readonly JavaScriptSerializer Json = new JavaScriptSerializer();

        private volatile bool _checking;
        private int _promptGeneration;
        private volatile bool _lastCheckOk;
        private volatile string _lastCheckMessage = "";
        private volatile string _sourceDesc = "GitHub Releases";
        private DateTime _lastCheckTime = DateTime.MinValue;

        public bool Checking { get { return _checking; } }
        public int PromptGeneration { get { return _promptGeneration; } }
        public bool LastCheckOk { get { return _lastCheckOk; } }
        public string LastCheckMessage { get { return _lastCheckMessage; } }
        public DateTime LastCheckTime { get { return _lastCheckTime; } }
        public string SourceDescription { get { return _sourceDesc; } }

        public static string CacheFile { get { return Path.Combine(AppEnv.AppDataDir, "update-cache.json"); } }

        public UpdateService(LauncherCore core)
        {
            _core = core;
        }

        public bool HasAnyUpdate
        {
            get
            {
                foreach (SubjectRuntime rt in _core.Subjects) if (rt.UpdateAvailable) return true;
                return false;
            }
        }

        public int UpdateAvailableCount
        {
            get
            {
                int n = 0;
                foreach (SubjectRuntime rt in _core.Subjects) if (rt.UpdateAvailable) n++;
                return n;
            }
        }

        private string SourceKey()
        {
            string feed = (_core.Config.UpdateFeed ?? "").Trim();
            return feed.Length == 0 ? "github" : "custom:" + feed;
        }

        private bool IsCustomFeed
        {
            get { return (_core.Config.UpdateFeed ?? "").Trim().Length > 0; }
        }

        // ------------------------------------------------------------------ 版本工具

        public static string NormalizeVersion(string v)
        {
            if (v == null) return "";
            string s = v.Trim();
            if (s.StartsWith("v", StringComparison.OrdinalIgnoreCase)) s = s.Substring(1);
            Match m = Regex.Match(s, @"^(\d+(?:\.\d+){0,3})");
            return m.Success ? m.Groups[1].Value : "";
        }

        public static int CompareVersions(string a, string b)
        {
            string na = NormalizeVersion(a);
            string nb = NormalizeVersion(b);
            string[] pa = na.Length == 0 ? new string[0] : na.Split('.');
            string[] pb = nb.Length == 0 ? new string[0] : nb.Split('.');
            int n = Math.Max(pa.Length, pb.Length);
            if (n == 0) n = 1;
            for (int i = 0; i < n; i++)
            {
                int va = 0;
                int vb = 0;
                if (i < pa.Length) int.TryParse(pa[i], out va);
                if (i < pb.Length) int.TryParse(pb[i], out vb);
                if (va != vb) return va < vb ? -1 : 1;
            }
            return 0;
        }

        private string CurrentVersionFor(SubjectRuntime rt)
        {
            if (rt.Installed && !string.IsNullOrEmpty(rt.InstalledVersion)) return rt.InstalledVersion;
            if (rt.Source != null && !string.IsNullOrEmpty(rt.Source.Version)) return rt.Source.Version;
            return "0.0.0";
        }

        // ------------------------------------------------------------------ 检查入口

        public void StartStartupCheck()
        {
            if (!_core.Config.CheckUpdatesOnStartup) return;
            Thread t = new Thread(delegate() { Check(false); });
            t.IsBackground = true;
            t.Name = "bn-update-startup";
            t.Start();
        }

        public void StartCheck(bool forceNetwork)
        {
            Thread t = new Thread(delegate() { Check(forceNetwork); });
            t.IsBackground = true;
            t.Name = "bn-update-check";
            t.Start();
        }

        /// <summary>同步检查更新。forceNetwork=false 时优先使用 12 小时内的本地缓存。</summary>
        public bool Check(bool forceNetwork)
        {
            lock (_gate)
            {
                if (_checking) return false;
                _checking = true;
            }
            try
            {
                _sourceDesc = IsCustomFeed ? "自定义更新源" : "GitHub Releases";
                bool cacheUsable = LoadCacheIfFresh();
                bool ok = true;
                if (forceNetwork || !cacheUsable)
                {
                    bool fetched = IsCustomFeed ? FetchCustomFeed() : FetchGitHubAll();
                    ok = fetched;
                    if (fetched)
                    {
                        SaveCache();
                    }
                    else
                    {
                        AppEnv.Log("UPDATE_CHECK 失败（保留缓存结果，如有）");
                    }
                }
                ApplyToSubjects();
                _lastCheckOk = ok || (cacheUsable && _remote.Count > 0);
                _lastCheckMessage = ok ? "检查完成" : "检查更新失败（请检查网络连接）";
                _lastCheckTime = DateTime.Now;
                AppEnv.Log("UPDATE_CHECK {0} force={1} source={2} updates={3}", ok ? "OK" : "FAIL", forceNetwork, _sourceDesc, UpdateAvailableCount);
                return ok;
            }
            catch (Exception ex)
            {
                _lastCheckOk = false;
                _lastCheckMessage = ex.Message;
                _lastCheckTime = DateTime.Now;
                AppEnv.Log("UPDATE_CHECK_EX: " + ex.Message);
                try { ApplyToSubjects(); } catch { }
                return false;
            }
            finally
            {
                _checking = false;
                Interlocked.Increment(ref _promptGeneration);
            }
        }

        // ------------------------------------------------------------------ GitHub Releases

        private bool FetchGitHubAll()
        {
            bool allOk = true;
            foreach (SubjectRuntime rt in _core.Subjects)
            {
                UpdateRelease rel = FetchGitHubRelease(rt.Def.Key);
                if (rel == null)
                {
                    allOk = false;
                    continue;
                }
                _remote[rt.Def.Key] = rel;
            }
            return allOk;
        }

        private UpdateRelease FetchGitHubRelease(string key)
        {
            string url = "https://api.github.com/repos/" + GitHubOwner + "/" + GitHubRepoPrefix + key + "/releases/latest";
            try
            {
                HttpWebRequest req = CreateRequest(url, HttpTimeoutMs);
                req.Accept = "application/vnd.github+json";
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    Dictionary<string, object> d = Json.Deserialize<Dictionary<string, object>>(sr.ReadToEnd());
                    return ParseGitHubRelease(d);
                }
            }
            catch (WebException ex)
            {
                HttpWebResponse r = ex.Response as HttpWebResponse;
                if (r != null && (int)r.StatusCode == 404)
                {
                    UpdateRelease none = new UpdateRelease();
                    none.NoRelease = true;
                    return none;
                }
                AppEnv.Log("UPDATE_GH_FAIL {0}: {1}", key, ex.Message);
                return null;
            }
            catch (Exception ex)
            {
                AppEnv.Log("UPDATE_GH_FAIL {0}: {1}", key, ex.Message);
                return null;
            }
        }

        public static UpdateRelease ParseGitHubRelease(Dictionary<string, object> d)
        {
            UpdateRelease rel = new UpdateRelease();
            if (d == null) { rel.NoRelease = true; return rel; }
            rel.Version = NormalizeVersion(GetStr(d, "tag_name"));
            rel.Notes = Truncate(GetStr(d, "body"), 400);
            rel.PublishedAt = GetStr(d, "published_at");
            if (rel.Version.Length == 0)
            {
                rel.NoRelease = true;
                return rel;
            }
            object assetsObj;
            List<object> assets = null;
            if (d.TryGetValue("assets", out assetsObj)) assets = assetsObj as List<object>;
            if (assets != null)
            {
                Dictionary<string, object> fallback = null;
                Dictionary<string, object> preferred = null;
                foreach (object o in assets)
                {
                    Dictionary<string, object> a = o as Dictionary<string, object>;
                    if (a == null) continue;
                    string name = GetStr(a, "name");
                    if (!name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
                    string lower = name.ToLowerInvariant();
                    if (fallback == null) fallback = a;
                    if (lower.IndexOf("setup") >= 0 || lower.IndexOf("install") >= 0 || name.IndexOf("安装", StringComparison.Ordinal) >= 0)
                    {
                        preferred = a;
                        break;
                    }
                }
                Dictionary<string, object> pick = preferred ?? fallback;
                if (pick != null)
                {
                    rel.AssetName = GetStr(pick, "name");
                    rel.Url = GetStr(pick, "browser_download_url");
                    rel.Size = GetLong(pick, "size");
                    string digest = GetStr(pick, "digest");
                    if (digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) digest = digest.Substring(7);
                    rel.Sha256 = digest.Trim().ToLowerInvariant();
                }
                else
                {
                    rel.Error = "发布中未找到 exe 安装包";
                }
            }
            else
            {
                rel.Error = "发布中未找到安装资产";
            }
            return rel;
        }

        // ------------------------------------------------------------------ 自定义更新源

        private bool FetchCustomFeed()
        {
            string feed = (_core.Config.UpdateFeed ?? "").Trim();
            try
            {
                string json;
                Uri baseUri = null;
                string baseDir = null;
                if (feed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || feed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                {
                    HttpWebRequest req = CreateRequest(feed, HttpTimeoutMs);
                    using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                    using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    {
                        json = sr.ReadToEnd();
                    }
                    baseUri = new Uri(feed);
                }
                else
                {
                    if (!File.Exists(feed)) throw new Exception("自定义更新源文件不存在：" + feed);
                    json = File.ReadAllText(feed, Encoding.UTF8);
                    baseDir = Path.GetDirectoryName(Path.GetFullPath(feed));
                }

                Dictionary<string, object> root = Json.Deserialize<Dictionary<string, object>>(json);
                object subsObj;
                if (root == null || !root.TryGetValue("subjects", out subsObj) || subsObj == null) throw new Exception("更新源 JSON 缺少 subjects 字段");
                Dictionary<string, object> subs = subsObj as Dictionary<string, object>;
                if (subs == null) throw new Exception("更新源 subjects 字段格式不正确");

                Dictionary<string, UpdateRelease> parsed = new Dictionary<string, UpdateRelease>(StringComparer.OrdinalIgnoreCase);
                foreach (KeyValuePair<string, object> kv in subs)
                {
                    Dictionary<string, object> e = kv.Value as Dictionary<string, object>;
                    if (e == null) continue;
                    UpdateRelease rel = new UpdateRelease();
                    rel.Version = NormalizeVersion(GetStr(e, "version"));
                    rel.Notes = Truncate(GetStr(e, "notes"), 400);
                    rel.PublishedAt = GetStr(e, "publishedAt");
                    string url = "";
                    string name = "";
                    long size = 0;
                    string sha = "";
                    object exeObj;
                    if (e.TryGetValue("exe", out exeObj) && exeObj is Dictionary<string, object>)
                    {
                        Dictionary<string, object> exe = (Dictionary<string, object>)exeObj;
                        url = GetStr(exe, "url");
                        name = GetStr(exe, "name");
                        size = GetLong(exe, "size");
                        sha = GetStr(exe, "sha256");
                    }
                    if (url.Length == 0) url = GetStr(e, "url");
                    if (name.Length == 0) name = GetStr(e, "name");
                    if (size == 0) size = GetLong(e, "size");
                    if (sha.Length == 0) sha = GetStr(e, "sha256");
                    if (sha.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) sha = sha.Substring(7);
                    if (url.Length > 0)
                    {
                        if (baseUri != null)
                        {
                            Uri abs;
                            if (Uri.TryCreate(baseUri, url, out abs)) url = abs.AbsoluteUri;
                        }
                        else if (baseDir != null && !Path.IsPathRooted(url))
                        {
                            url = Path.Combine(baseDir, url.Replace('/', Path.DirectorySeparatorChar));
                        }
                    }
                    rel.Url = url;
                    rel.AssetName = name.Length > 0 ? name : Path.GetFileName(url.Replace('/', Path.DirectorySeparatorChar));
                    rel.Size = size;
                    rel.Sha256 = sha.Trim().ToLowerInvariant();
                    if (rel.Version.Length == 0 || rel.Url.Length == 0) rel.NoRelease = true;
                    parsed[kv.Key] = rel;
                }
                _remote.Clear();
                foreach (KeyValuePair<string, UpdateRelease> kv in parsed) _remote[kv.Key] = kv.Value;
                return true;
            }
            catch (Exception ex)
            {
                AppEnv.Log("UPDATE_FEED_FAIL: " + ex.Message);
                return false;
            }
        }

        // ------------------------------------------------------------------ 缓存

        private bool LoadCacheIfFresh()
        {
            _remote.Clear();
            try
            {
                if (!File.Exists(CacheFile)) return false;
                Dictionary<string, object> root = Json.Deserialize<Dictionary<string, object>>(File.ReadAllText(CacheFile, Encoding.UTF8));
                if (root == null) return false;
                string srcKey = GetStr(root, "sourceKey");
                if (srcKey != SourceKey())
                {
                    AppEnv.Log("UPDATE_CACHE_SOURCE_MISMATCH cached={0} current={1}", srcKey, SourceKey());
                    return false;
                }
                DateTime checkedAt;
                if (!DateTime.TryParse(GetStr(root, "checkedAt"), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out checkedAt)) return false;
                object relsObj;
                Dictionary<string, object> rels = null;
                if (root.TryGetValue("releases", out relsObj)) rels = relsObj as Dictionary<string, object>;
                if (rels == null) return false;
                foreach (KeyValuePair<string, object> kv in rels)
                {
                    Dictionary<string, object> e = kv.Value as Dictionary<string, object>;
                    if (e == null) continue;
                    UpdateRelease rel = new UpdateRelease();
                    rel.Version = GetStr(e, "version");
                    rel.Notes = GetStr(e, "notes");
                    rel.AssetName = GetStr(e, "assetName");
                    rel.Url = GetStr(e, "url");
                    rel.Size = GetLong(e, "size");
                    rel.Sha256 = GetStr(e, "sha256");
                    rel.PublishedAt = GetStr(e, "publishedAt");
                    rel.NoRelease = GetBool(e, "noRelease");
                    rel.Error = GetStr(e, "error");
                    _remote[kv.Key] = rel;
                }
                bool fresh = (DateTime.UtcNow - checkedAt).TotalHours < CacheTtlHours;
                AppEnv.Log("UPDATE_CACHE loaded source={0} age={1:0.0}h fresh={2}", srcKey, (DateTime.UtcNow - checkedAt).TotalHours, fresh);
                return fresh;
            }
            catch (Exception ex)
            {
                AppEnv.Log("UPDATE_CACHE_FAIL: " + ex.Message);
                return false;
            }
        }

        private void SaveCache()
        {
            try
            {
                Dictionary<string, object> root = new Dictionary<string, object>();
                root["checkedAt"] = DateTime.UtcNow.ToString("o");
                root["sourceKey"] = SourceKey();
                Dictionary<string, object> rels = new Dictionary<string, object>();
                foreach (KeyValuePair<string, UpdateRelease> kv in _remote)
                {
                    UpdateRelease rel = kv.Value;
                    Dictionary<string, object> e = new Dictionary<string, object>();
                    e["version"] = rel.Version ?? "";
                    e["notes"] = rel.Notes ?? "";
                    e["assetName"] = rel.AssetName ?? "";
                    e["url"] = rel.Url ?? "";
                    e["size"] = rel.Size;
                    e["sha256"] = rel.Sha256 ?? "";
                    e["publishedAt"] = rel.PublishedAt ?? "";
                    e["noRelease"] = rel.NoRelease;
                    e["error"] = rel.Error ?? "";
                    rels[kv.Key] = e;
                }
                root["releases"] = rels;
                AppEnv.EnsureDir(AppEnv.AppDataDir);
                File.WriteAllText(CacheFile, Json.Serialize(root), Encoding.UTF8);
            }
            catch (Exception ex)
            {
                AppEnv.Log("UPDATE_CACHE_SAVE_FAIL: " + ex.Message);
            }
        }

        private void ApplyToSubjects()
        {
            foreach (SubjectRuntime rt in _core.Subjects)
            {
                UpdateRelease rel = null;
                _remote.TryGetValue(rt.Def.Key, out rel);
                if (rel == null || rel.NoRelease || rel.Version.Length == 0 || string.IsNullOrEmpty(rel.Url))
                {
                    rt.UpdateAvailable = false;
                    if (rel != null)
                    {
                        rt.UpdateVersion = rel.Version ?? "";
                        rt.UpdateNotes = rel.Notes ?? "";
                    }
                    continue;
                }
                string current = CurrentVersionFor(rt);
                bool newer = CompareVersions(rel.Version, current) > 0;
                rt.UpdateVersion = rel.Version;
                rt.UpdateNotes = rel.Notes ?? "";
                rt.UpdateAssetName = rel.AssetName ?? "";
                rt.UpdateUrl = rel.Url ?? "";
                rt.UpdateSize = rel.Size;
                rt.UpdateSha256 = rel.Sha256 ?? "";
                rt.UpdatePublishedAt = rel.PublishedAt ?? "";
                rt.UpdateAvailable = newer;
            }
        }

        /// <summary>清空所有学科的更新运行态与缓存（自测隔离/维护用）。</summary>
        public void ClearUpdateState()
        {
            foreach (SubjectRuntime rt in _core.Subjects)
            {
                rt.UpdateAvailable = false;
                rt.UpdateVersion = "";
                rt.UpdateNotes = "";
                rt.UpdateAssetName = "";
                rt.UpdateUrl = "";
                rt.UpdateSize = 0;
                rt.UpdateSha256 = "";
                rt.UpdatePublishedAt = "";
                rt.UpdateBusy = 0;
                rt.UpdatePhase = 0;
                rt.UpdateProgress = 0;
                rt.UpdateStage = "";
                rt.UpdateError = "";
            }
            _remote.Clear();
            try { if (File.Exists(CacheFile)) File.Delete(CacheFile); } catch { }
        }

        // ------------------------------------------------------------------ 更新安装

        public void RequestUpdate(SubjectRuntime rt)
        {
            if (!rt.UpdateAvailable) return;
            if (rt.UpdateBusy == 1) return;
            Thread t = new Thread(delegate()
            {
                string err;
                UpdateSync(rt, out err);
            });
            t.IsBackground = true;
            t.Name = "bn-update-" + rt.Def.Key;
            t.Start();
        }

        public void RequestUpdateAll()
        {
            Thread t = new Thread(delegate()
            {
                foreach (SubjectRuntime rt in _core.Subjects)
                {
                    if (rt.UpdateAvailable && rt.UpdateBusy == 0)
                    {
                        string err;
                        UpdateSync(rt, out err);
                    }
                }
            });
            t.IsBackground = true;
            t.Name = "bn-update-all";
            t.Start();
        }

        public bool UpdateSync(SubjectRuntime rt, out string error)
        {
            error = null;
            if (Interlocked.CompareExchange(ref rt.UpdateBusy, 1, 0) != 0)
            {
                error = "该学科正在更新中";
                return false;
            }
            string tempExe = Path.Combine(Path.GetTempPath(), "bn-update-" + rt.Def.Key + "-" + Guid.NewGuid().ToString("N") + ".exe");
            try
            {
                rt.UpdatePhase = 1;
                rt.UpdateProgress = 0;
                rt.UpdateStage = "准备下载…";
                rt.UpdateError = "";
                if (!rt.UpdateAvailable || string.IsNullOrEmpty(rt.UpdateUrl)) throw new Exception("当前没有可用的新版本安装包");
                string wantVersion = rt.UpdateVersion;
                string url = rt.UpdateUrl;

                // 运行中的服务先停止，再替换安装目录
                if (rt.Status == SubjectStatus.Running || rt.Status == SubjectStatus.Starting || rt.Status == SubjectStatus.Stopping)
                {
                    string stopErr;
                    _core.StopSync(rt, out stopErr);
                }

                AppEnv.Log("UPDATE_BEGIN {0} target=v{1} url={2}", rt.Def.Key, wantVersion, url);
                DownloadUpdate(url, tempExe, rt);
                rt.UpdateProgress = 82;
                rt.UpdateStage = "正在校验安装包…";
                VerifyUpdateFile(tempExe, rt.UpdateSize, rt.UpdateSha256);

                rt.UpdatePhase = 2;
                rt.UpdateProgress = 86;
                rt.UpdateStage = "正在安装新版…";
                string targetDir = string.IsNullOrEmpty(rt.InstallDir) ? Path.Combine(_core.InstallRoot, rt.Def.Key) : rt.InstallDir;
                RunInstallerWithFallback(tempExe, rt, targetDir, wantVersion);

                string installedVer = LauncherCore.ReadPackageVersion(targetDir);
                if (installedVer.Length == 0 || CompareVersions(installedVer, wantVersion) < 0)
                {
                    throw new Exception("安装完成后版本校验失败（当前 v" + (installedVer.Length == 0 ? "?" : installedVer) + "，期望 v" + wantVersion + "）");
                }

                lock (_core.Gate)
                {
                    rt.Installed = true;
                    rt.InstallDir = targetDir;
                    rt.InstalledVersion = installedVer;
                    rt.ActivePort = 0;
                    rt.Status = SubjectStatus.Stopped;
                    rt.UpdateAvailable = false;
                    rt.UpdateError = "";
                    rt.UpdatePhase = 3;
                    rt.UpdateProgress = 100;
                    rt.UpdateStage = "已更新到 v" + installedVer;
                    rt.Initialized = true;
                }
                AppEnv.Log("UPDATE_OK {0} version={1} dir={2}", rt.Def.Key, installedVer, targetDir);
                _core.AddToast("ok", rt.Def.Name + " 已更新到 v" + installedVer);
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                rt.UpdateError = ex.Message;
                rt.UpdatePhase = 4;
                rt.UpdateStage = "更新失败";
                rt.UpdateProgress = 0;
                AppEnv.Log("UPDATE_FAIL {0}: {1}", rt.Def.Key, ex.Message);
                _core.AddToast("err", rt.Def.Name + " 更新失败：" + ex.Message);
                return false;
            }
            finally
            {
                Interlocked.Exchange(ref rt.UpdateBusy, 0);
                try { if (File.Exists(tempExe)) File.Delete(tempExe); } catch { }
            }
        }

        private void DownloadUpdate(string url, string tempFile, SubjectRuntime rt)
        {
            string ver = rt.UpdateVersion;
            if (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                HttpWebResponse resp = null;
                try
                {
                    HttpWebRequest req = CreateRequest(url, 20000);
                    req.ReadWriteTimeout = 20000;
                    resp = (HttpWebResponse)req.GetResponse();
                }
                catch (Exception ex)
                {
                    throw new Exception("下载新版本失败：" + ex.Message);
                }
                using (resp)
                using (Stream s = resp.GetResponseStream())
                using (FileStream fs = new FileStream(tempFile, FileMode.Create, FileAccess.Write, FileShare.Read))
                {
                    long total = resp.ContentLength > 0 ? resp.ContentLength : rt.UpdateSize;
                    byte[] buf = new byte[65536];
                    long done = 0;
                    int lastPct = -1;
                    DateTime lastUi = DateTime.MinValue;
                    int n;
                    while ((n = s.Read(buf, 0, buf.Length)) > 0)
                    {
                        fs.Write(buf, 0, n);
                        done += n;
                        int pct = total > 0 ? (int)(3 + done * 76 / total) : 40;
                        DateTime now = DateTime.UtcNow;
                        if (pct != lastPct || (now - lastUi).TotalMilliseconds > 100)
                        {
                            if (pct > rt.UpdateProgress) rt.UpdateProgress = Math.Min(80, pct);
                            rt.UpdateStage = "正在下载 v" + ver + " · " + AppEnv.FormatBytes(done) + (total > 0 ? " / " + AppEnv.FormatBytes(total) : "");
                            lastPct = pct;
                            lastUi = now;
                        }
                    }
                }
                return;
            }
            // 本地文件形式（自定义源）
            string local = url;
            if (local.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
            {
                Uri u;
                if (Uri.TryCreate(local, UriKind.Absolute, out u)) local = u.LocalPath;
            }
            FileInfo fi = new FileInfo(local);
            if (!fi.Exists) throw new Exception("新版本安装包不存在：" + local);
            long fTotal = fi.Length;
            byte[] fbuf = new byte[65536];
            long fDone = 0;
            using (FileStream src = new FileStream(local, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (FileStream dst = new FileStream(tempFile, FileMode.Create, FileAccess.Write, FileShare.Read))
            {
                int n;
                while ((n = src.Read(fbuf, 0, fbuf.Length)) > 0)
                {
                    dst.Write(fbuf, 0, n);
                    fDone += n;
                    rt.UpdateProgress = fTotal > 0 ? Math.Min(80, (int)(3 + fDone * 76 / fTotal)) : 40;
                    rt.UpdateStage = "正在准备 v" + ver + " · " + AppEnv.FormatBytes(fDone) + " / " + AppEnv.FormatBytes(fTotal);
                }
            }
        }

        public static void VerifyUpdateFile(string file, long expectedSize, string expectedSha)
        {
            if (!File.Exists(file)) throw new Exception("安装包文件缺失");
            if (expectedSize > 0)
            {
                long len = new FileInfo(file).Length;
                if (len != expectedSize) throw new Exception("新版本安装包大小校验失败（期望 " + expectedSize + " 字节，实际 " + len + " 字节）");
            }
            if (!string.IsNullOrEmpty(expectedSha))
            {
                string actual = LauncherCore.Sha256File(file);
                if (!string.Equals(actual, expectedSha, StringComparison.OrdinalIgnoreCase))
                {
                    throw new Exception("新版本安装包 SHA256 校验失败，已中止更新");
                }
            }
        }

        private void RunInstallerWithFallback(string exePath, SubjectRuntime rt, string targetDir, string wantVersion)
        {
            List<string> variants = new List<string>();
            if (rt.Def.Key == "math")
            {
                // 新版数学安装器：--silent --dir <目录> --no-desktop --no-startmenu --no-launch
                variants.Add("--silent --dir \"" + targetDir + "\" --no-desktop --no-startmenu --no-launch");
            }
            else
            {
                // 物理/化学/生物等安装器：--silent --dir=<目录> --no-shortcut
                variants.Add("--silent --dir=" + targetDir + " --no-shortcut");
            }
            // 通用兜底参数组合（不同版本安装器可能支持其一）
            variants.Add("--silent --dir=" + targetDir + " --no-shortcut");
            variants.Add("--silent --dir \"" + targetDir + "\" --no-desktop --no-startmenu --no-launch");
            variants.Add("--silent --dir \"" + targetDir + "\"");
            variants.Add("/S /DIR=" + targetDir);

            int lastCode = -1;
            Exception lastEx = null;
            for (int i = 0; i < variants.Count; i++)
            {
                string args = variants[i];
                try
                {
                    AppEnv.Log("UPDATE_RUN {0} try={1} args={2}", rt.Def.Key, i + 1, args);
                    ProcessStartInfo psi = new ProcessStartInfo(exePath, args);
                    psi.UseShellExecute = false;
                    psi.CreateNoWindow = true;
                    psi.WorkingDirectory = Path.GetTempPath();
                    using (Process p = Process.Start(psi))
                    {
                        if (p == null) throw new Exception("无法启动安装程序");
                        if (!p.WaitForExit(180000))
                        {
                            try { p.Kill(); } catch { }
                            throw new Exception("安装程序超时未结束");
                        }
                        lastCode = p.ExitCode;
                    }
                    string ver = LauncherCore.ReadPackageVersion(targetDir);
                    AppEnv.Log("UPDATE_RUN {0} try={1} exit={2} version={3}", rt.Def.Key, i + 1, lastCode, ver);
                    if (ver.Length > 0 && CompareVersions(ver, wantVersion) >= 0)
                    {
                        return;
                    }
                }
                catch (Exception ex)
                {
                    lastEx = ex;
                    AppEnv.Log("UPDATE_RUN_FAIL {0} try={1}: {2}", rt.Def.Key, i + 1, ex.Message);
                }
            }
            string cur = LauncherCore.ReadPackageVersion(targetDir);
            string reason = lastEx != null ? lastEx.Message : ("退出码 " + lastCode + "，当前版本 v" + (cur.Length == 0 ? "?" : cur));
            throw new Exception("新版本安装程序未能完成更新（" + reason + "）");
        }

        // ------------------------------------------------------------------ 辅助

        private static int _tlsReady;

        private static HttpWebRequest CreateRequest(string url, int timeoutMs)
        {
            if (Interlocked.Exchange(ref _tlsReady, 1) == 0)
            {
                try
                {
                    // .NET Framework 默认可能只启用旧版 TLS，GitHub 要求 TLS 1.2+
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

        private static string GetStr(Dictionary<string, object> d, string key)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v) && v != null) return Convert.ToString(v);
            return "";
        }

        private static long GetLong(Dictionary<string, object> d, string key)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v) && v != null)
            {
                long n;
                if (long.TryParse(Convert.ToString(v), out n)) return n;
            }
            return 0;
        }

        private static bool GetBool(Dictionary<string, object> d, string key)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v) && v != null)
            {
                bool b;
                if (bool.TryParse(Convert.ToString(v), out b)) return b;
                if (Convert.ToString(v) == "1") return true;
            }
            return false;
        }

        private static string Truncate(string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return "";
            string t = s.Trim();
            if (t.Length <= max) return t;
            return t.Substring(0, max) + "…";
        }
    }
}
