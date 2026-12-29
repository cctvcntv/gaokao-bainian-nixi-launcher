using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace BainianLauncher
{
    public enum SubjectStatus
    {
        NotInstalled = 0,
        NotAvailable = 1,
        Installing = 2,
        Stopped = 3,
        Starting = 4,
        Running = 5,
        Stopping = 6
    }

    /// <summary>一门学科的静态定义。</summary>
    public class SubjectDef
    {
        public string Key;
        public string Name;          // 语文 / 数学 ...
        public string ShortName;     // 图标单字
        public string Tagline;       // 卡片一句话描述
        public string Color1;        // 主色（深）
        public string Color2;        // 主色（浅）
        public string PackageName;   // package.json 中的 name，用于安装校验
        public int[] Ports;          // 首选端口 + 兼容端口
        public string[] LegacyDirs;  // 历史独立安装器默认目录（相对 %LOCALAPPDATA%）
    }

    /// <summary>一门学科的运行期状态（UI 与后台线程共享，字段用 volatile 保证可见性）。</summary>
    public class SubjectRuntime
    {
        public SubjectDef Def;
        public volatile int StatusRaw;
        public volatile bool Installed;
        public volatile string InstallDir;
        public volatile bool SourceAvailable;
        public volatile SourceEntry Source;
        public volatile string SourceOrigin;   // "local" / "http"
        public volatile int Progress;          // 0..100 目标进度
        public volatile string Stage;          // 安装阶段文案
        public volatile string SizeText;       // 下载/部署附加信息
        public volatile int ActivePort;
        public volatile string InstalledVersion;
        public volatile string LastError;      // 最近一次失败原因
        public volatile bool Initialized;      // 是否已完成首次状态探测

        // 新版本检测与更新（UpdateService 维护）
        public volatile bool UpdateAvailable;
        public volatile string UpdateVersion;
        public volatile string UpdateNotes;
        public volatile string UpdateAssetName;
        public volatile string UpdateKind;     // "exe"（独立安装器）或 "zip"（免安装便携包）
        public volatile string UpdateUrl;
        public long UpdateSize;
        public volatile string UpdateSha256;
        public volatile string UpdatePublishedAt;
        public int UpdateBusy;                 // 1 = 正在下载/安装
        public volatile int UpdatePhase;       // 0 空闲 / 1 下载中 / 2 安装中 / 3 完成 / 4 失败
        public volatile int UpdateProgress;    // 0..100
        public volatile string UpdateStage;
        public volatile string UpdateError;

        public bool IsUpdating { get { return UpdateBusy == 1; } }

        // 以下字段仅 UI 线程使用
        public double UiProgress;
        public double UiHover;

        public SubjectStatus Status
        {
            get { return (SubjectStatus)StatusRaw; }
            set { StatusRaw = (int)value; }
        }

        public bool IsTransient
        {
            get
            {
                SubjectStatus s = Status;
                return s == SubjectStatus.Installing || s == SubjectStatus.Starting || s == SubjectStatus.Stopping;
            }
        }
    }

    public class SourceEntry
    {
        public string Name;
        public string PackageName;
        public string Version;
        public string File;
        public long Size;
        public string Sha256;
    }

    public class SourceManifest
    {
        public Dictionary<string, SourceEntry> Subjects = new Dictionary<string, SourceEntry>(StringComparer.OrdinalIgnoreCase);
    }

    public class AppConfig
    {
        public string SourceDir = "";
        public string HttpSource = "";
        public string InstallRoot = "";
        public bool CheckUpdatesOnStartup = true;
        public string UpdateFeed = ""; // 留空 = 默认码云 Releases；可填自定义更新源 URL 或本地 JSON 路径
        public Dictionary<string, int> Ports = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase); // 学科端口覆盖（key → 端口，未配置则用学科默认端口）

        public static AppConfig Load()
        {
            try
            {
                if (File.Exists(AppEnv.ConfigFile))
                {
                    string json = File.ReadAllText(AppEnv.ConfigFile, Encoding.UTF8);
                    JavaScriptSerializer js = new JavaScriptSerializer();
                    Dictionary<string, object> d = js.Deserialize<Dictionary<string, object>>(json);
                    AppConfig c = new AppConfig();
                    if (d != null)
                    {
                        c.SourceDir = GetString(d, "sourceDir");
                        c.HttpSource = GetString(d, "httpSource");
                        c.InstallRoot = GetString(d, "installRoot");
                        c.UpdateFeed = GetString(d, "updateFeed");
                        object v;
                        if (d.TryGetValue("checkUpdatesOnStartup", out v) && v != null)
                        {
                            bool b;
                            if (bool.TryParse(Convert.ToString(v), out b)) c.CheckUpdatesOnStartup = b;
                        }
                        if (d.TryGetValue("ports", out v) && v != null)
                        {
                            Dictionary<string, object> pd = v as Dictionary<string, object>;
                            if (pd != null)
                            {
                                foreach (KeyValuePair<string, object> kv in pd)
                                {
                                    int p;
                                    try { p = Convert.ToInt32(kv.Value); }
                                    catch { continue; }
                                    if (LauncherCore.IsValidPort(p)) c.Ports[kv.Key] = p;
                                }
                            }
                        }
                    }
                    return c;
                }
            }
            catch (Exception ex)
            {
                AppEnv.Log("读取配置失败，使用默认配置：" + ex.Message);
            }
            return new AppConfig();
        }

        public void Save()
        {
            try
            {
                AppEnv.EnsureDir(AppEnv.AppDataDir);
                Dictionary<string, object> d = new Dictionary<string, object>();
                d["sourceDir"] = SourceDir ?? "";
                d["httpSource"] = HttpSource ?? "";
                d["installRoot"] = InstallRoot ?? "";
                d["checkUpdatesOnStartup"] = CheckUpdatesOnStartup;
                d["updateFeed"] = UpdateFeed ?? "";
                Dictionary<string, object> ports = new Dictionary<string, object>();
                if (Ports != null)
                {
                    foreach (KeyValuePair<string, int> kv in Ports)
                    {
                        if (LauncherCore.IsValidPort(kv.Value)) ports[kv.Key] = kv.Value;
                    }
                }
                d["ports"] = ports;
                JavaScriptSerializer js = new JavaScriptSerializer();
                File.WriteAllText(AppEnv.ConfigFile, js.Serialize(d), Encoding.UTF8);
            }
            catch (Exception ex)
            {
                AppEnv.Log("保存配置失败：" + ex.Message);
            }
        }

        internal static string GetString(Dictionary<string, object> d, string key)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v) && v != null) return Convert.ToString(v);
            return "";
        }
    }

    public class ToastMsg
    {
        public string Kind;   // ok / warn / err
        public string Text;
        public DateTime Created;
    }

    public class RuntimeInfo
    {
        public int Pid;
        public int Port;
        public string StartedAt;

        public static RuntimeInfo Read(string installDir)
        {
            if (string.IsNullOrEmpty(installDir)) return null;
            try
            {
                string file = Path.Combine(installDir, ".bainian-runtime.json");
                if (!File.Exists(file)) return null;
                JavaScriptSerializer js = new JavaScriptSerializer();
                Dictionary<string, object> d = js.Deserialize<Dictionary<string, object>>(File.ReadAllText(file, Encoding.UTF8));
                if (d == null) return null;
                RuntimeInfo r = new RuntimeInfo();
                object v;
                if (d.TryGetValue("pid", out v) && v != null) r.Pid = Convert.ToInt32(v);
                if (d.TryGetValue("port", out v) && v != null) r.Port = Convert.ToInt32(v);
                if (d.TryGetValue("startedAt", out v) && v != null) r.StartedAt = Convert.ToString(v);
                return r.Port > 0 ? r : null;
            }
            catch
            {
                return null;
            }
        }

        public static void Write(string installDir, int pid, int port)
        {
            try
            {
                Dictionary<string, object> d = new Dictionary<string, object>();
                d["pid"] = pid;
                d["port"] = port;
                d["startedAt"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                JavaScriptSerializer js = new JavaScriptSerializer();
                File.WriteAllText(Path.Combine(installDir, ".bainian-runtime.json"), js.Serialize(d), Encoding.UTF8);
            }
            catch (Exception ex)
            {
                AppEnv.Log("写入运行状态失败：" + ex.Message);
            }
        }

        public static void Delete(string installDir)
        {
            if (string.IsNullOrEmpty(installDir)) return;
            try
            {
                string file = Path.Combine(installDir, ".bainian-runtime.json");
                if (File.Exists(file)) File.Delete(file);
            }
            catch
            {
            }
        }
    }

    /// <summary>八门学科目录（顺序即界面展示顺序）。</summary>
    public static class SubjectCatalog
    {
        public static List<SubjectDef> Create()
        {
            List<SubjectDef> list = new List<SubjectDef>();

            list.Add(new SubjectDef
            {
                Key = "chinese", Name = "语文", ShortName = "语",
                Tagline = "图景背记 · 每日精读 · 作文工坊",
                Color1 = "#F97316", Color2 = "#FDBA74",
                PackageName = "gaokao-100-chinese",
                Ports = new int[] { 8792 },
                LegacyDirs = new string[] { "BainianNixi-Chinese" }
            });

            list.Add(new SubjectDef
            {
                Key = "math", Name = "数学", ShortName = "数",
                Tagline = "五地区真题 · 知识图谱 · 错题复盘",
                Color1 = "#3B82F6", Color2 = "#93C5FD",
                PackageName = "gaokao-100-math-beijing",
                Ports = new int[] { 8787 },
                LegacyDirs = new string[] { "Programs\\BainianNixiMath", "BainianNixi-Math" }
            });

            list.Add(new SubjectDef
            {
                Key = "english", Name = "英语", ShortName = "英",
                Tagline = "图景记词 · 听说陪练 · 单词游戏",
                Color1 = "#8B5CF6", Color2 = "#C4B5FD",
                PackageName = "gaokao-100-english",
                Ports = new int[] { 8789 },
                LegacyDirs = new string[] { "BainianNixi-English" }
            });

            list.Add(new SubjectDef
            {
                Key = "physics", Name = "物理", ShortName = "物",
                Tagline = "五地区真题 · 手把手例题 · 闪卡",
                Color1 = "#0EA5E9", Color2 = "#7DD3FC",
                PackageName = "gaokao-100-physics-beijing",
                Ports = new int[] { 8788 },
                LegacyDirs = new string[] { "BainianNixi-Physics" }
            });

            list.Add(new SubjectDef
            {
                Key = "chemistry", Name = "化学", ShortName = "化",
                Tagline = "五地区真题 · 入门桥 · 实验专题",
                Color1 = "#10B981", Color2 = "#6EE7B7",
                PackageName = "gaokao-100-chemistry",
                Ports = new int[] { 8791 },
                LegacyDirs = new string[] { "BainianNixi-Chemistry" }
            });

            list.Add(new SubjectDef
            {
                Key = "biology", Name = "生物", ShortName = "生",
                Tagline = "五地区真题 · 图景记忆 · 入门桥",
                Color1 = "#65A30D", Color2 = "#BEF264",
                PackageName = "gaokao-100-biology",
                Ports = new int[] { 8790 },
                LegacyDirs = new string[] { "BainianNixi-Biology" }
            });

            list.Add(new SubjectDef
            {
                Key = "history", Name = "历史", ShortName = "史",
                Tagline = "图景背记 · 史料研读 · 小论文工坊",
                Color1 = "#D97706", Color2 = "#FCD34D",
                PackageName = "gaokao-100-history",
                Ports = new int[] { 8793 },
                LegacyDirs = new string[] { "BainianNixi-History" }
            });

            list.Add(new SubjectDef
            {
                Key = "geography", Name = "地理", ShortName = "地",
                Tagline = "图景背记 · 地理图谱 · 综合题工坊",
                Color1 = "#14B8A6", Color2 = "#5EEAD4",
                PackageName = "gaokao-100-geography",
                Ports = new int[] { 8794, 8793 },
                LegacyDirs = new string[] { "BainianNixi-Geography" }
            });

            return list;
        }
    }
}
