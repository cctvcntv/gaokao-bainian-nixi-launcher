using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace BainianLauncher
{
    /// <summary>远端发布信息（码云 Release 或自定义更新源）。</summary>
    public class UpdateRelease
    {
        public string Version = "";
        public string Notes = "";
        public string AssetName = "";
        public string Url = "";
        public long Size;
        public string Sha256 = "";
        public string PublishedAt = "";
        public string ChecksumsUrl = "";
        public string AssetKind = ""; // "exe"：独立安装器；"zip"：免安装便携包
        public bool NoRelease;
        public string Error = "";
    }

    /// <summary>启动器自身的新版本发布信息（码云 launcher 仓库 Releases）。</summary>
    public class LauncherRelease
    {
        public string Version = "";
        public string Notes = "";
        public string AssetName = "";
        public string Url = "";
        public long Size;
        public string Sha256 = "";
        public string PublishedAt = "";
        public string ChecksumsUrl = "";
        public bool NoRelease;
        public string Error = "";
    }

    /// <summary>
    /// 学科与启动器新版本检测与更新：默认从码云（Gitee）Releases 读取最新版本与资产，
    /// 学科支持 exe 安装器与便携包 zip 更新；启动器自身支持下载新版 exe 后自替换并重启。
    /// </summary>
    public class UpdateService
    {
        public const string GiteeOwner = "my2021eof";
        public const string GiteeRepoPrefix = "gaokao-bainian-nixi-";
        private const int CacheTtlHours = 12;
        private const int CacheRecheckMinutes = 1; // 启动时超过该间隔即重新联网检查，避免旧缓存掩盖刚发布的新版本
        private const int HttpTimeoutMs = 10000;
        private const int MetaTimeoutMs = 8000;

        private readonly LauncherCore _core;
        private readonly object _gate = new object();
        private readonly Dictionary<string, UpdateRelease> _remote = new Dictionary<string, UpdateRelease>(StringComparer.OrdinalIgnoreCase);
        private static readonly JavaScriptSerializer Json = new JavaScriptSerializer();

        private volatile bool _checking;
        private int _promptGeneration;
        private volatile bool _lastCheckOk;
        private volatile string _lastCheckMessage = "";
        private volatile string _sourceDesc = "码云 Releases";
        private DateTime _lastCheckTime = DateTime.MinValue;
        private DateTime _cacheCheckedAtUtc = DateTime.MinValue;

        // 启动器自身更新
        private readonly object _launcherGate = new object();
        private volatile bool _launcherChecking;
        private int _launcherApplyingInt;
        private int _launcherPromptGen;
        private volatile bool _launcherLastOk;
        private volatile string _launcherMsg = "";
        private DateTime _launcherLastCheck = DateTime.MinValue;
        private LauncherRelease _launcherLatest;
        private volatile int _launcherProgress;
        private volatile string _launcherStage = "";
        private volatile string _launcherError = "";
        private volatile bool _launcherRestartPending;

        public bool Checking { get { return _checking; } }
        public int PromptGeneration { get { return _promptGeneration; } }
        public bool LastCheckOk { get { return _lastCheckOk; } }
        public string LastCheckMessage { get { return _lastCheckMessage; } }
        public DateTime LastCheckTime { get { return _lastCheckTime; } }
        public string SourceDescription { get { return _sourceDesc; } }

        public static string CacheFile { get { return Path.Combine(AppEnv.AppDataDir, "update-cache.json"); } }

        public bool LauncherChecking { get { return _launcherChecking; } }
        public bool LauncherApplying { get { return _launcherApplyingInt == 1; } }
        public int LauncherPromptGeneration { get { return _launcherPromptGen; } }
        public bool LauncherLastCheckOk { get { return _launcherLastOk; } }
        public string LauncherLastCheckMessage { get { return _launcherMsg; } }
        public DateTime LauncherLastCheckTime { get { return _launcherLastCheck; } }
        public int LauncherProgress { get { return _launcherProgress; } }
        public string LauncherStage { get { return _launcherStage; } }
        public string LauncherError { get { return _launcherError; } }
        public bool LauncherRestartPending { get { return _launcherRestartPending; } set { _launcherRestartPending = value; } }

        public LauncherRelease LauncherLatest
        {
            get { lock (_launcherGate) { return _launcherLatest; } }
        }

        public bool LauncherHasUpdate
        {
            get
            {
                LauncherRelease rel;
                lock (_launcherGate) { rel = _launcherLatest; }
                if (rel == null || rel.NoRelease || rel.Version.Length == 0 || rel.Url.Length == 0) return false;
                return CompareVersions(rel.Version, CurrentLauncherVersion()) > 0;
            }
        }

        /// <summary>当前启动器版本（From AssemblyVersion，格式 x.y.z）。</summary>
        public static string CurrentLauncherVersion()
        {
            try
            {
                Version v = Assembly.GetExecutingAssembly().GetName().Version;
                if (v == null) return "0.0.0";
                return v.Major + "." + v.Minor + "." + v.Build;
            }
            catch { return "0.0.0"; }
        }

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
            return feed.Length == 0 ? "gitee" : "custom:" + feed;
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
                _sourceDesc = IsCustomFeed ? "自定义更新源" : "码云 Releases";
                bool cacheUsable = LoadCacheIfFresh();
                bool cacheJustChecked = cacheUsable && (DateTime.UtcNow - _cacheCheckedAtUtc).TotalMinutes < CacheRecheckMinutes;
                bool ok = true;
                if (forceNetwork || !cacheJustChecked)
                {
                    bool fetched = IsCustomFeed ? FetchCustomFeed() : FetchGiteeAll();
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
                AppEnv.Log("UPDATE_CHECK {0} force={1} cacheJustChecked={2} source={3} updates={4}", ok ? "OK" : "FAIL", forceNetwork, cacheJustChecked, _sourceDesc, UpdateAvailableCount);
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

        // ------------------------------------------------------------------ 码云 Releases（Gitee）

        private bool FetchGiteeAll()
        {
            bool allOk = true;
            foreach (SubjectRuntime rt in _core.Subjects)
            {
                UpdateRelease rel = FetchGiteeRelease(rt.Def.Key);
                if (rel == null)
                {
                    allOk = false;
                    continue;
                }
                _remote[rt.Def.Key] = rel;
            }
            return allOk;
        }

        private UpdateRelease FetchGiteeRelease(string key)
        {
            string repo = GiteeRepoPrefix + key;
            string apiUrl = "https://gitee.com/api/v5/repos/" + GiteeOwner + "/" + repo + "/releases/latest";
            string apiErr = null;
            try
            {
                HttpWebRequest req = CreateRequest(apiUrl, HttpTimeoutMs);
                req.Accept = "application/json";
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    Dictionary<string, object> d = Json.Deserialize<Dictionary<string, object>>(sr.ReadToEnd());
                    UpdateRelease rel = ParseGiteeRelease(d);
                    FillGiteeAssetMeta(rel);
                    return rel;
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
                apiErr = ex.Message;
            }
            catch (Exception ex)
            {
                apiErr = ex.Message;
            }
            // OpenAPI 匿名访问可能被限流（403 Rate Limit Exceeded）：回退到码云发行版页面 JSON 端点
            AppEnv.Log("UPDATE_GITEE_API_FALLBACK {0}: {1}", key, apiErr ?? "unknown");
            return FetchGiteeWebRelease(key, repo);
        }

        private UpdateRelease FetchGiteeWebRelease(string key, string repo)
        {
            string webUrl = "https://gitee.com/" + GiteeOwner + "/" + repo + "/releases/latest";
            try
            {
                HttpWebRequest req = CreateRequest(webUrl, HttpTimeoutMs);
                req.Accept = "application/json";
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    string text = sr.ReadToEnd();
                    Dictionary<string, object> d = Json.Deserialize<Dictionary<string, object>>(text);
                    UpdateRelease rel = ParseGiteeWebRelease(d);
                    FillGiteeAssetMeta(rel);
                    return rel;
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
                AppEnv.Log("UPDATE_GITEE_FAIL {0}: {1}", key, ex.Message);
                return null;
            }
            catch (Exception ex)
            {
                AppEnv.Log("UPDATE_GITEE_FAIL {0}: {1}", key, ex.Message);
                return null;
            }
        }

        /// <summary>解析码云 OpenAPI Release JSON（tag_name/body/assets），选择 exe 安装包资产。</summary>
        public static UpdateRelease ParseGiteeRelease(Dictionary<string, object> d)
        {
            UpdateRelease rel = new UpdateRelease();
            if (d == null) { rel.NoRelease = true; return rel; }
            rel.Version = NormalizeVersion(GetStr(d, "tag_name"));
            rel.Notes = Truncate(GetStr(d, "body"), 400);
            rel.PublishedAt = GetStr(d, "created_at");
            if (rel.PublishedAt.Length == 0) rel.PublishedAt = GetStr(d, "published_at");
            if (rel.Version.Length == 0)
            {
                rel.NoRelease = true;
                return rel;
            }
            object assetsObj;
            IList assets = null;
            if (d.TryGetValue("assets", out assetsObj)) assets = assetsObj as IList;
            ApplyGiteeAssets(rel, assets);
            return rel;
        }

        /// <summary>解析码云发行版页面 JSON（release.tag.name / release.release.attach_files）。</summary>
        public static UpdateRelease ParseGiteeWebRelease(Dictionary<string, object> d)
        {
            UpdateRelease rel = new UpdateRelease();
            if (d == null) { rel.NoRelease = true; return rel; }
            object wrapperObj;
            Dictionary<string, object> wrapper = null;
            if (d.TryGetValue("release", out wrapperObj)) wrapper = wrapperObj as Dictionary<string, object>;
            if (wrapper == null) wrapper = d;
            object tagObj;
            Dictionary<string, object> tag = null;
            if (wrapper.TryGetValue("tag", out tagObj)) tag = tagObj as Dictionary<string, object>;
            string tagName = tag != null ? GetStr(tag, "name") : GetStr(wrapper, "tag_name");
            rel.Version = NormalizeVersion(tagName);
            if (rel.Version.Length == 0)
            {
                rel.NoRelease = true;
                return rel;
            }
            object infoObj;
            Dictionary<string, object> info = null;
            if (wrapper.TryGetValue("release", out infoObj)) info = infoObj as Dictionary<string, object>;
            if (info == null) info = wrapper;
            rel.Notes = Truncate(GetStr(info, "description"), 400);
            if (rel.Notes.Length == 0) rel.Notes = Truncate(GetStr(info, "body"), 400);
            rel.PublishedAt = GetStr(info, "created_at");
            if (rel.PublishedAt.Length == 0) rel.PublishedAt = GetStr(info, "published_at");

            object filesObj;
            IList files = null;
            if (info.TryGetValue("attach_files", out filesObj)) files = filesObj as IList;
            if (files == null)
            {
                rel.Error = "发布中未找到安装资产";
                return rel;
            }
            List<object> normalized = new List<object>();
            foreach (object o in files)
            {
                Dictionary<string, object> a = o as Dictionary<string, object>;
                if (a == null) continue;
                string url = GetStr(a, "cli_download_url");
                if (url.Length == 0)
                {
                    string p = GetStr(a, "download_url");
                    if (p.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || p.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) url = p;
                    else if (p.Length > 0) url = "https://gitee.com" + (p.StartsWith("/") ? p : "/" + p);
                }
                Dictionary<string, object> n = new Dictionary<string, object>();
                n["name"] = GetStr(a, "name");
                n["browser_download_url"] = url;
                normalized.Add(n);
            }
            ApplyGiteeAssets(rel, normalized);
            return rel;
        }

        private static void ApplyGiteeAssets(UpdateRelease rel, IList assets)
        {
            if (assets == null)
            {
                rel.Error = "发布中未找到安装资产";
                return;
            }
            Dictionary<string, object> fallback = null;
            Dictionary<string, object> preferred = null;
            Dictionary<string, object> zipPreferred = null;
            Dictionary<string, object> zipFallback = null;
            Dictionary<string, object> sums = null;
            foreach (object o in assets)
            {
                Dictionary<string, object> a = o as Dictionary<string, object>;
                if (a == null) continue;
                string name = GetStr(a, "name");
                if (name.Length == 0) continue;
                if (name.IndexOf("SHA256SUMS", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    if (sums == null) sums = a;
                    continue;
                }
                if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    string lower = name.ToLowerInvariant();
                    if (fallback == null) fallback = a;
                    if (preferred == null && (lower.IndexOf("setup") >= 0 || lower.IndexOf("install") >= 0 || name.IndexOf("安装", StringComparison.Ordinal) >= 0))
                    {
                        preferred = a;
                    }
                    continue;
                }
                // 免安装便携包（语文/英语/历史/地理等无独立 exe 安装器的学科）
                if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    // 排除码云/GitHub 自动生成的源码归档（如 v1.2.0.zip）
                    if (Regex.IsMatch(name, @"^v?\d+(?:\.\d+)+\.zip$", RegexOptions.IgnoreCase)) continue;
                    if (zipFallback == null) zipFallback = a;
                    if (zipPreferred == null && (name.IndexOf("Portable", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("便携", StringComparison.Ordinal) >= 0 || name.IndexOf("update-", StringComparison.OrdinalIgnoreCase) >= 0))
                    {
                        zipPreferred = a;
                    }
                }
            }
            Dictionary<string, object> pick = preferred ?? fallback;
            string kind = "exe";
            if (pick == null)
            {
                pick = zipPreferred ?? zipFallback;
                kind = "zip";
            }
            if (pick != null)
            {
                rel.AssetKind = kind;
                rel.AssetName = GetStr(pick, "name");
                rel.Url = GetStr(pick, "browser_download_url");
                rel.Size = GetLong(pick, "size");
                string digest = GetStr(pick, "digest");
                if (digest.Length == 0) digest = GetStr(pick, "sha256");
                if (digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) digest = digest.Substring(7);
                rel.Sha256 = digest.Trim().ToLowerInvariant();
            }
            else
            {
                rel.Error = "发布中未找到 exe 安装包或便携包";
            }
            if (sums != null) rel.ChecksumsUrl = GetStr(sums, "browser_download_url");
        }

        /// <summary>据资产文件名推断类型：zip 视为便携包，其余视为 exe 安装器。</summary>
        private static string InferKind(string assetName)
        {
            if (!string.IsNullOrEmpty(assetName) && assetName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) return "zip";
            return "exe";
        }

        /// <summary>解析 SHA256SUMS.txt，返回指定资产对应的 SHA256（未找到返回空串）。</summary>
        public static string ParseSha256Sums(string text, string assetName)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(assetName)) return "";
            string[] lines = text.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string raw in lines)
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#")) continue;
                Match m = Regex.Match(line, @"^([0-9a-fA-F]{64})\s+\*?(.+)$");
                if (!m.Success) continue;
                string name = m.Groups[2].Value.Trim();
                if (string.Equals(name, assetName, StringComparison.OrdinalIgnoreCase))
                {
                    return m.Groups[1].Value.ToLowerInvariant();
                }
            }
            return "";
        }

        /// <summary>码云 Release 接口不返回资产大小与 SHA256：从 SHA256SUMS.txt 取哈希，HEAD 探测安装包大小。</summary>
        private static void FillGiteeAssetMeta(UpdateRelease rel)
        {
            if (rel == null || rel.NoRelease || rel.Url.Length == 0) return;
            if (rel.Sha256.Length == 0 && rel.ChecksumsUrl.Length > 0)
            {
                string text = TryFetchText(rel.ChecksumsUrl, MetaTimeoutMs);
                if (text.Length > 0)
                {
                    rel.Sha256 = ParseSha256Sums(text, rel.AssetName);
                }
            }
            if (rel.Size <= 0)
            {
                rel.Size = ProbeContentLength(rel.Url, MetaTimeoutMs);
            }
        }

        private static string TryFetchText(string url, int timeoutMs)
        {
            try
            {
                HttpWebRequest req = CreateRequest(url, timeoutMs);
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    return sr.ReadToEnd();
                }
            }
            catch (Exception ex)
            {
                AppEnv.Log("UPDATE_SUMS_FAIL: " + ex.Message);
                return "";
            }
        }

        private static long ProbeContentLength(string url, int timeoutMs)
        {
            try
            {
                HttpWebRequest req = CreateRequest(url, timeoutMs);
                req.Method = "HEAD";
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                {
                    return resp.ContentLength > 0 ? resp.ContentLength : 0;
                }
            }
            catch (Exception ex)
            {
                AppEnv.Log("UPDATE_HEAD_FAIL: " + ex.Message);
                return 0;
            }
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
                    rel.AssetKind = InferKind(rel.AssetName.Length > 0 ? rel.AssetName : url);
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
                _cacheCheckedAtUtc = checkedAt;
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
                    rel.AssetKind = GetStr(e, "kind");
                    if (rel.AssetKind.Length == 0) rel.AssetKind = InferKind(rel.AssetName);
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
                    e["kind"] = rel.AssetKind ?? "";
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
                rt.UpdateKind = rel.AssetKind.Length > 0 ? rel.AssetKind : InferKind(rel.AssetName ?? "");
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
                rt.UpdateKind = "";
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
            string kind = !string.IsNullOrEmpty(rt.UpdateKind) ? rt.UpdateKind : InferKind(!string.IsNullOrEmpty(rt.UpdateAssetName) ? rt.UpdateAssetName : rt.UpdateUrl);
            bool portable = string.Equals(kind, "zip", StringComparison.OrdinalIgnoreCase);
            string tempExe = Path.Combine(Path.GetTempPath(), "bn-update-" + rt.Def.Key + "-" + Guid.NewGuid().ToString("N") + (portable ? ".zip" : ".exe"));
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

                AppEnv.Log("UPDATE_BEGIN {0} target=v{1} kind={2} url={3}", rt.Def.Key, wantVersion, portable ? "portable" : "exe", url);
                DownloadUpdate(url, tempExe, rt);
                rt.UpdateProgress = 82;
                rt.UpdateStage = "正在校验安装包…";
                VerifyUpdateFile(tempExe, rt.UpdateSize, rt.UpdateSha256);

                rt.UpdatePhase = 2;
                rt.UpdateProgress = 86;
                rt.UpdateStage = "正在安装新版…";
                string targetDir = string.IsNullOrEmpty(rt.InstallDir) ? Path.Combine(_core.InstallRoot, rt.Def.Key) : rt.InstallDir;
                if (portable) InstallPortableZip(tempExe, rt, targetDir, wantVersion);
                else RunInstallerWithFallback(tempExe, rt, targetDir, wantVersion);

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

        // ------------------------------------------------------------------ 便携包（zip）原地升级

        /// <summary>
        /// 安装免安装便携包（zip）：安全解压到暂存目录 → 校验包内版本与关键文件 → 合并保留原学习数据
        /// （data\app.db*、data\uploads、uploads、backups）→ 原子换目录（旧目录备份，失败回滚）。
        /// </summary>
        private void InstallPortableZip(string zipPath, SubjectRuntime rt, string targetDir, string wantVersion)
        {
            string parent = Path.GetDirectoryName(targetDir.TrimEnd('\\'));
            if (string.IsNullOrEmpty(parent)) parent = Path.GetTempPath();
            Directory.CreateDirectory(parent);
            string staging = Path.Combine(parent, ".staging-" + rt.Def.Key + "-upd-" + Guid.NewGuid().ToString("N"));
            string backup = null;
            bool movedOld = false;
            try
            {
                AppEnv.Log("UPDATE_PORTABLE_BEGIN {0} zip={1} target={2}", rt.Def.Key, Path.GetFileName(zipPath), targetDir);
                LauncherCore.ExtractZipSafe(zipPath, staging, delegate(long done, long total, int idx, int count, string rel)
                {
                    double ratio = total > 0 ? Math.Min(1.0, (double)done / total) : 0;
                    int pct = 86 + (int)(ratio * 8);
                    if (pct > rt.UpdateProgress) rt.UpdateProgress = pct;
                    rt.UpdateStage = "正在解压新版 … " + AppEnv.FormatBytes(done) + (total > 0 ? " / " + AppEnv.FormatBytes(total) : "");
                });

                string srcRoot = FindExtractedRoot(staging);
                string ver = LauncherCore.ReadPackageVersion(srcRoot);
                if (ver.Length == 0 || CompareVersions(ver, wantVersion) < 0)
                {
                    throw new Exception("更新包版本校验失败（包内 v" + (ver.Length == 0 ? "?" : ver) + "，期望 v" + wantVersion + "）");
                }
                if (!File.Exists(Path.Combine(srcRoot, "server", "index.js")) || !File.Exists(Path.Combine(srcRoot, "dist", "index.html")))
                {
                    throw new Exception("更新包内容不完整（缺少服务端或前端文件）");
                }

                PreserveUserData(targetDir, srcRoot);
                rt.UpdateProgress = Math.Max(rt.UpdateProgress, 94);
                rt.UpdateStage = "正在替换新版文件…";

                if (Directory.Exists(targetDir))
                {
                    backup = targetDir.TrimEnd('\\') + ".old-" + DateTime.Now.ToString("yyyyMMddHHmmssfff");
                    LauncherCore.MoveDirRetry(targetDir, backup);
                    movedOld = true;
                }
                LauncherCore.MoveDirRetry(srcRoot, targetDir);
                if (!string.Equals(Path.GetFullPath(srcRoot), Path.GetFullPath(staging), StringComparison.OrdinalIgnoreCase))
                {
                    try { if (Directory.Exists(staging)) LauncherCore.DeleteDirRetry(staging); } catch { }
                }

                WriteUpdateMarker(targetDir, rt, wantVersion);
                if (backup != null) LauncherCore.DeleteDirRetry(backup);
                rt.UpdateProgress = Math.Max(rt.UpdateProgress, 98);
                AppEnv.Log("UPDATE_PORTABLE_OK {0} version={1} dir={2}", rt.Def.Key, ver, targetDir);
            }
            catch (Exception ex)
            {
                try { if (movedOld && backup != null && !Directory.Exists(targetDir) && Directory.Exists(backup)) LauncherCore.MoveDirRetry(backup, targetDir); } catch { }
                try { if (Directory.Exists(staging)) LauncherCore.DeleteDirRetry(staging); } catch { }
                AppEnv.Log("UPDATE_PORTABLE_FAIL {0}: {1}", rt.Def.Key, ex.Message);
                throw;
            }
        }

        private static string FindExtractedRoot(string staging)
        {
            if (File.Exists(Path.Combine(staging, "package.json")) && Directory.Exists(Path.Combine(staging, "server"))) return staging;
            try
            {
                string[] dirs = Directory.GetDirectories(staging);
                if (dirs.Length == 1)
                {
                    string inner = dirs[0];
                    if (File.Exists(Path.Combine(inner, "package.json")) && Directory.Exists(Path.Combine(inner, "server"))) return inner;
                }
            }
            catch { }
            return staging;
        }

        private static void PreserveUserData(string targetDir, string srcRoot)
        {
            if (!Directory.Exists(targetDir)) return;
            string oldData = Path.Combine(targetDir, "data");
            if (Directory.Exists(oldData))
            {
                string newData = Path.Combine(srcRoot, "data");
                Directory.CreateDirectory(newData);
                foreach (string f in Directory.GetFiles(oldData, "app.db*"))
                {
                    string dst = Path.Combine(newData, Path.GetFileName(f));
                    try { File.Copy(f, dst, true); }
                    catch (Exception ex) { throw new Exception("保留学习数据库失败：" + ex.Message); }
                }
                CopyDirMerge(Path.Combine(oldData, "uploads"), Path.Combine(newData, "uploads"));
            }
            CopyDirMerge(Path.Combine(targetDir, "uploads"), Path.Combine(srcRoot, "uploads"));
            CopyDirMerge(Path.Combine(targetDir, "backups"), Path.Combine(srcRoot, "backups"));
        }

        private static void CopyDirMerge(string srcDir, string dstDir)
        {
            if (!Directory.Exists(srcDir)) return;
            Directory.CreateDirectory(dstDir);
            foreach (string dir in Directory.GetDirectories(srcDir, "*", SearchOption.AllDirectories))
            {
                string rel = dir.Substring(srcDir.Length).TrimStart(Path.DirectorySeparatorChar);
                Directory.CreateDirectory(Path.Combine(dstDir, rel));
            }
            foreach (string file in Directory.GetFiles(srcDir, "*", SearchOption.AllDirectories))
            {
                string rel = file.Substring(srcDir.Length).TrimStart(Path.DirectorySeparatorChar);
                string dst = Path.Combine(dstDir, rel);
                string pdir = Path.GetDirectoryName(dst);
                if (!string.IsNullOrEmpty(pdir)) Directory.CreateDirectory(pdir);
                try { File.Copy(file, dst, true); }
                catch (Exception ex) { throw new Exception("保留学习数据失败：" + ex.Message); }
            }
        }

        private static void WriteUpdateMarker(string targetDir, SubjectRuntime rt, string version)
        {
            try
            {
                Dictionary<string, object> m = new Dictionary<string, object>();
                m["key"] = rt.Def.Key;
                m["name"] = rt.Def.Name;
                m["version"] = version ?? "";
                m["packageName"] = rt.Def.PackageName;
                m["installedAt"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                m["source"] = "portable";
                m["file"] = rt.UpdateAssetName ?? "";
                m["sha256"] = rt.UpdateSha256 ?? "";
                File.WriteAllText(Path.Combine(targetDir, ".bainian-app.json"), Json.Serialize(m), Encoding.UTF8);
            }
            catch (Exception ex)
            {
                AppEnv.Log("写入更新标记失败：" + ex.Message);
            }
        }

        // ------------------------------------------------------------------ 启动器自身更新（码云 launcher 仓库）

        public void StartLauncherStartupCheck()
        {
            if (!_core.Config.CheckUpdatesOnStartup) return;
            Thread t = new Thread(delegate() { CheckLauncher(); });
            t.IsBackground = true;
            t.Name = "bn-launcher-check";
            t.Start();
        }

        public void StartLauncherCheck()
        {
            Thread t = new Thread(delegate() { CheckLauncher(); });
            t.IsBackground = true;
            t.Name = "bn-launcher-check";
            t.Start();
        }

        public void StartLauncherUpdate(string relaunchArgs)
        {
            if (_launcherApplyingInt == 1) return;
            Thread t = new Thread(delegate()
            {
                string err;
                ApplyLauncherUpdateSync(relaunchArgs, out err);
            });
            t.IsBackground = true;
            t.Name = "bn-launcher-update";
            t.Start();
        }

        /// <summary>检查码云 launcher 仓库最新发行版，与当前启动器版本比较。</summary>
        public bool CheckLauncher()
        {
            lock (_launcherGate)
            {
                if (_launcherChecking) return false;
                _launcherChecking = true;
            }
            try
            {
                LauncherRelease rel = FetchLauncherRelease();
                bool ok = rel != null;
                if (ok)
                {
                    lock (_launcherGate) { _launcherLatest = rel; }
                }
                bool has = ok && rel != null && !rel.NoRelease && rel.Version.Length > 0 && rel.Url.Length > 0
                    && CompareVersions(rel.Version, CurrentLauncherVersion()) > 0;
                _launcherLastOk = ok;
                _launcherMsg = ok ? (has ? "发现启动器新版本 v" + rel.Version : "启动器已是最新版本") : "检查启动器更新失败（请检查网络连接）";
                _launcherLastCheck = DateTime.Now;
                AppEnv.Log("LAUNCHER_UPDATE_CHECK {0} current={1} latest={2} hasUpdate={3} err={4}",
                    ok ? "OK" : "FAIL", CurrentLauncherVersion(), rel != null ? rel.Version : "", has, rel != null ? (rel.Error ?? "") : "");
                return ok;
            }
            catch (Exception ex)
            {
                _launcherLastOk = false;
                _launcherMsg = ex.Message;
                _launcherLastCheck = DateTime.Now;
                AppEnv.Log("LAUNCHER_UPDATE_CHECK_EX: " + ex.Message);
                return false;
            }
            finally
            {
                _launcherChecking = false;
                Interlocked.Increment(ref _launcherPromptGen);
            }
        }

        private LauncherRelease FetchLauncherRelease()
        {
            string repo = "gaokao-bainian-nixi-launcher";
            string apiUrl = "https://gitee.com/api/v5/repos/" + GiteeOwner + "/" + repo + "/releases/latest";
            string apiErr = null;
            try
            {
                HttpWebRequest req = CreateRequest(apiUrl, HttpTimeoutMs);
                req.Accept = "application/json";
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    Dictionary<string, object> d = Json.Deserialize<Dictionary<string, object>>(sr.ReadToEnd());
                    LauncherRelease rel = ParseLauncherRelease(d);
                    FillLauncherAssetMeta(rel);
                    return rel;
                }
            }
            catch (WebException ex)
            {
                HttpWebResponse r = ex.Response as HttpWebResponse;
                if (r != null && (int)r.StatusCode == 404)
                {
                    LauncherRelease none = new LauncherRelease();
                    none.NoRelease = true;
                    return none;
                }
                apiErr = ex.Message;
            }
            catch (Exception ex)
            {
                apiErr = ex.Message;
            }
            AppEnv.Log("LAUNCHER_UPDATE_API_FALLBACK: " + (apiErr ?? "unknown"));
            string webUrl = "https://gitee.com/" + GiteeOwner + "/" + repo + "/releases/latest";
            try
            {
                HttpWebRequest req = CreateRequest(webUrl, HttpTimeoutMs);
                req.Accept = "application/json";
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    Dictionary<string, object> d = Json.Deserialize<Dictionary<string, object>>(sr.ReadToEnd());
                    LauncherRelease rel = ParseLauncherWebRelease(d);
                    FillLauncherAssetMeta(rel);
                    return rel;
                }
            }
            catch (WebException ex)
            {
                HttpWebResponse r = ex.Response as HttpWebResponse;
                if (r != null && (int)r.StatusCode == 404)
                {
                    LauncherRelease none = new LauncherRelease();
                    none.NoRelease = true;
                    return none;
                }
                AppEnv.Log("LAUNCHER_UPDATE_FETCH_FAIL: " + ex.Message);
                return null;
            }
            catch (Exception ex)
            {
                AppEnv.Log("LAUNCHER_UPDATE_FETCH_FAIL: " + ex.Message);
                return null;
            }
        }

        /// <summary>解析码云 OpenAPI Release JSON（tag_name/body/assets），选择启动器 exe 资产。</summary>
        public static LauncherRelease ParseLauncherRelease(Dictionary<string, object> d)
        {
            LauncherRelease rel = new LauncherRelease();
            if (d == null) { rel.NoRelease = true; return rel; }
            rel.Version = NormalizeVersion(GetStr(d, "tag_name"));
            rel.Notes = Truncate(GetStr(d, "body"), 300);
            rel.PublishedAt = GetStr(d, "created_at");
            if (rel.PublishedAt.Length == 0) rel.PublishedAt = GetStr(d, "published_at");
            if (rel.Version.Length == 0) { rel.NoRelease = true; return rel; }
            object assetsObj;
            IList assets = null;
            if (d.TryGetValue("assets", out assetsObj)) assets = assetsObj as IList;
            ApplyLauncherAssets(rel, assets);
            return rel;
        }

        /// <summary>解析码云发行版页面 JSON（release.tag.name / release.release.attach_files）。</summary>
        public static LauncherRelease ParseLauncherWebRelease(Dictionary<string, object> d)
        {
            LauncherRelease rel = new LauncherRelease();
            if (d == null) { rel.NoRelease = true; return rel; }
            object wrapperObj;
            Dictionary<string, object> wrapper = null;
            if (d.TryGetValue("release", out wrapperObj)) wrapper = wrapperObj as Dictionary<string, object>;
            if (wrapper == null) wrapper = d;
            object tagObj;
            Dictionary<string, object> tag = null;
            if (wrapper.TryGetValue("tag", out tagObj)) tag = tagObj as Dictionary<string, object>;
            string tagName = tag != null ? GetStr(tag, "name") : GetStr(wrapper, "tag_name");
            rel.Version = NormalizeVersion(tagName);
            if (rel.Version.Length == 0) { rel.NoRelease = true; return rel; }
            object infoObj;
            Dictionary<string, object> info = null;
            if (wrapper.TryGetValue("release", out infoObj)) info = infoObj as Dictionary<string, object>;
            if (info == null) info = wrapper;
            rel.Notes = Truncate(GetStr(info, "description"), 300);
            if (rel.Notes.Length == 0) rel.Notes = Truncate(GetStr(info, "body"), 300);
            rel.PublishedAt = GetStr(info, "created_at");
            if (rel.PublishedAt.Length == 0) rel.PublishedAt = GetStr(info, "published_at");
            object filesObj;
            IList files = null;
            if (info.TryGetValue("attach_files", out filesObj)) files = filesObj as IList;
            if (files == null)
            {
                rel.Error = "发布中未找到启动器资产";
                return rel;
            }
            List<object> normalized = new List<object>();
            foreach (object o in files)
            {
                Dictionary<string, object> a = o as Dictionary<string, object>;
                if (a == null) continue;
                string url = GetStr(a, "cli_download_url");
                if (url.Length == 0)
                {
                    string p = GetStr(a, "download_url");
                    if (p.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || p.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) url = p;
                    else if (p.Length > 0) url = "https://gitee.com" + (p.StartsWith("/") ? p : "/" + p);
                }
                Dictionary<string, object> n = new Dictionary<string, object>();
                n["name"] = GetStr(a, "name");
                n["browser_download_url"] = url;
                normalized.Add(n);
            }
            ApplyLauncherAssets(rel, normalized);
            return rel;
        }

        private static void ApplyLauncherAssets(LauncherRelease rel, IList assets)
        {
            if (assets == null)
            {
                rel.Error = "发布中未找到启动器资产";
                return;
            }
            Dictionary<string, object> launcherExe = null;
            Dictionary<string, object> otherExe = null;
            Dictionary<string, object> sums = null;
            foreach (object o in assets)
            {
                Dictionary<string, object> a = o as Dictionary<string, object>;
                if (a == null) continue;
                string name = GetStr(a, "name");
                if (name.Length == 0) continue;
                if (name.IndexOf("SHA256SUMS", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    if (sums == null) sums = a;
                    continue;
                }
                if (!name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
                string lower = name.ToLowerInvariant();
                if (lower.IndexOf("fullsuite") >= 0 || lower.IndexOf("setup") >= 0 || name.IndexOf("安装", StringComparison.Ordinal) >= 0)
                {
                    if (otherExe == null) otherExe = a;
                    continue;
                }
                if (lower.IndexOf("launcher") >= 0)
                {
                    if (launcherExe == null) launcherExe = a;
                }
                else if (otherExe == null) otherExe = a;
            }
            Dictionary<string, object> pick = launcherExe ?? otherExe;
            if (pick != null)
            {
                rel.AssetName = GetStr(pick, "name");
                rel.Url = GetStr(pick, "browser_download_url");
                rel.Size = GetLong(pick, "size");
                string digest = GetStr(pick, "digest");
                if (digest.Length == 0) digest = GetStr(pick, "sha256");
                if (digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) digest = digest.Substring(7);
                rel.Sha256 = digest.Trim().ToLowerInvariant();
            }
            else
            {
                rel.Error = "发布中未找到启动器 exe 资产";
            }
            if (sums != null) rel.ChecksumsUrl = GetStr(sums, "browser_download_url");
        }

        private static void FillLauncherAssetMeta(LauncherRelease rel)
        {
            if (rel == null || rel.NoRelease || rel.Url.Length == 0) return;
            if (rel.Sha256.Length == 0 && rel.ChecksumsUrl.Length > 0)
            {
                string text = TryFetchText(rel.ChecksumsUrl, MetaTimeoutMs);
                if (text.Length > 0) rel.Sha256 = ParseSha256Sums(text, rel.AssetName);
            }
            if (rel.Size <= 0) rel.Size = ProbeContentLength(rel.Url, MetaTimeoutMs);
        }

        /// <summary>下载新版启动器并校验，随后以新 exe 作为更新助手等待当前进程退出后自替换并重启。</summary>
        public bool ApplyLauncherUpdateSync(string relaunchArgs, out string error)
        {
            error = null;
            if (Interlocked.CompareExchange(ref _launcherApplyingInt, 1, 0) != 0)
            {
                error = "启动器正在更新中";
                return false;
            }
            try
            {
                _launcherProgress = 0;
                _launcherStage = "准备下载…";
                _launcherError = "";
                LauncherRelease rel = LauncherLatest;
                if (rel == null || rel.NoRelease || rel.Version.Length == 0 || rel.Url.Length == 0) throw new Exception("当前没有可用的启动器新版本");
                if (CompareVersions(rel.Version, CurrentLauncherVersion()) <= 0) throw new Exception("启动器已是最新版本 v" + CurrentLauncherVersion());
                if (string.IsNullOrEmpty(rel.Sha256)) throw new Exception("启动器发行版缺少 SHA256 校验值，已取消自动更新");

                string dir = Path.Combine(Path.GetTempPath(), "BainianNixiSelfUpdate");
                Directory.CreateDirectory(dir);
                string tempNew = Path.Combine(dir, "BainianNixi-Launcher-v" + rel.Version + ".exe");
                string currentExe = Process.GetCurrentProcess().MainModule.FileName;

                AppEnv.Log("LAUNCHER_UPDATE_BEGIN target=v{0} url={1}", rel.Version, rel.Url);
                HttpWebResponse resp = null;
                try
                {
                    HttpWebRequest req = CreateRequest(rel.Url, 20000);
                    req.ReadWriteTimeout = 20000;
                    resp = (HttpWebResponse)req.GetResponse();
                }
                catch (Exception ex)
                {
                    throw new Exception("下载新版启动器失败：" + ex.Message);
                }
                using (resp)
                using (Stream s = resp.GetResponseStream())
                using (FileStream fs = new FileStream(tempNew, FileMode.Create, FileAccess.Write, FileShare.Read))
                {
                    long total = resp.ContentLength > 0 ? resp.ContentLength : rel.Size;
                    byte[] buf = new byte[65536];
                    long done = 0;
                    int lastPct = -1;
                    int n;
                    while ((n = s.Read(buf, 0, buf.Length)) > 0)
                    {
                        fs.Write(buf, 0, n);
                        done += n;
                        int pct = total > 0 ? (int)(3 + done * 76 / total) : 40;
                        if (pct > _launcherProgress) _launcherProgress = Math.Min(80, pct);
                        if (pct != lastPct)
                        {
                            _launcherStage = "正在下载 v" + rel.Version + " · " + AppEnv.FormatBytes(done) + (total > 0 ? " / " + AppEnv.FormatBytes(total) : "");
                            lastPct = pct;
                        }
                    }
                }
                _launcherProgress = 82;
                _launcherStage = "正在校验新版启动器…";
                VerifyUpdateFile(tempNew, rel.Size, rel.Sha256);
                try
                {
                    string fileVer = NormalizeVersion(FileVersionInfo.GetVersionInfo(tempNew).FileVersion);
                    if (fileVer.Length > 0 && CompareVersions(fileVer, rel.Version) < 0)
                    {
                        throw new Exception("下载的启动器版本校验失败（文件 v" + fileVer + "，期望 v" + rel.Version + "）");
                    }
                }
                catch (Exception ex)
                {
                    if (ex.Message.IndexOf("版本校验失败", StringComparison.Ordinal) >= 0) throw;
                }

                _launcherProgress = 95;
                _launcherStage = "正在重启并替换启动器…";
                int pid = Process.GetCurrentProcess().Id;
                StringBuilder argLine = new StringBuilder();
                argLine.Append("--selfupdate-apply ").Append(pid).Append(" \"").Append(currentExe).Append("\"");
                if (!string.IsNullOrEmpty(relaunchArgs))
                {
                    argLine.Append(" --relaunch \"").Append(relaunchArgs.Replace("\"", "")).Append("\"");
                }
                ProcessStartInfo psi = new ProcessStartInfo(tempNew, argLine.ToString());
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.WorkingDirectory = dir;
                using (Process helper = Process.Start(psi))
                {
                    if (helper == null) throw new Exception("无法启动启动器更新助手进程");
                }
                _launcherProgress = 100;
                _launcherStage = "正在重启启动器…";
                _launcherRestartPending = true;
                AppEnv.Log("LAUNCHER_UPDATE_SPAWNED version={0} current={1} target={2}", rel.Version, currentExe, tempNew);
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                _launcherError = ex.Message;
                _launcherStage = "更新失败";
                _launcherProgress = 0;
                AppEnv.Log("LAUNCHER_UPDATE_FAIL: " + ex.Message);
                return false;
            }
            finally
            {
                Interlocked.Exchange(ref _launcherApplyingInt, 0);
            }
        }

        // ------------------------------------------------------------------ 辅助

        private static int _tlsReady;

        private static HttpWebRequest CreateRequest(string url, int timeoutMs)
        {
            if (Interlocked.Exchange(ref _tlsReady, 1) == 0)
            {
                try
                {
                    // .NET Framework 默认可能只启用旧版 TLS，码云（Gitee）要求 TLS 1.2+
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
