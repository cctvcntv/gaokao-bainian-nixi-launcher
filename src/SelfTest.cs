using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace BainianLauncher
{
    /// <summary>自动化端到端自测（真实安装 7 门学科 → 启动 → 接口校验 → 停止），生成 JSON 报告。</summary>
    public static class SelfTest
    {
        public static int Run(string reportPath, bool keep, bool cleanupOnly)
        {
            LauncherCore core = new LauncherCore();
            List<Dictionary<string, object>> tests = new List<Dictionary<string, object>>();
            List<Dictionary<string, object>> subjectReports = new List<Dictionary<string, object>>();
            bool allOk = true;
            DateTime started = DateTime.Now;

            try
            {
                if (cleanupOnly)
                {
                    core.CleanupAll();
                    AddTest(tests, "清理所有由启动器部署的学科目录", true, "已清理 " + core.InstallRoot, 0);
                    allOk = true;
                    return WriteReport(reportPath, tests, subjectReports, allOk, started);
                }

                // ---------- 基础单元校验 ----------
                bool httpConfigured = core.HttpBase.Length > 0;
                if (httpConfigured) core.LoadHttpManifest();
                long t0 = Environment.TickCount;
                int available = 0;
                bool geoOk = false;
                foreach (SubjectRuntime rt in core.Subjects)
                {
                    if (rt.SourceAvailable) available++;
                    if (rt.Def.Key == "geography" && rt.SourceAvailable) geoOk = true;
                }
                allOk &= AddTest(tests, "安装源清单加载", available == 8, "可用学科数=" + available + "（期望 8）", Environment.TickCount - t0);
                allOk &= AddTest(tests, "地理学科安装包可用", geoOk, "geography 离线包 " + (geoOk ? "已就绪" : "缺失"), 0);
                if (httpConfigured)
                {
                    bool allHttp = true;
                    foreach (SubjectRuntime rt in core.Subjects)
                    {
                        if (rt.SourceAvailable && rt.SourceOrigin != "http") allHttp = false;
                    }
                    allOk &= AddTest(tests, "HTTP 安装源清单与包选择", available == 8 && allHttp, "HTTP 源=" + core.HttpBase + "，可用学科=" + available + "，全部来自 HTTP=" + allHttp, 0);
                }

                string norm = LauncherCore.NormalizeHttpBase("192.168.1.5:8799");
                bool normOk = norm == "http://192.168.1.5:8799/" && LauncherCore.ManifestUrl(norm) == "http://192.168.1.5:8799/manifest.json";
                allOk &= AddTest(tests, "HTTP 安装源地址归一化", normOk, norm + " → " + LauncherCore.ManifestUrl(norm), 0);

                // 学科端口配置校验（范围、覆盖生效、备用端口与恢复默认）
                int prevMathPref = core.GetPreferredPort(core.Subjects[1].Def);
                core.Config.Ports["math"] = 18887;
                int customPref = core.GetPreferredPort(core.Subjects[1].Def);
                List<int> customCands = core.GetCandidatePorts(core.Subjects[1].Def);
                core.Config.Ports["math"] = 65500;
                List<int> highCands = core.GetCandidatePorts(core.Subjects[1].Def);
                bool highCandsOk = highCands.Count == 1 && highCands[0] == 65500;
                core.Config.Ports.Remove("math");
                bool portCfgOk = LauncherCore.IsValidPort(1024) && LauncherCore.IsValidPort(65535)
                    && !LauncherCore.IsValidPort(1023) && !LauncherCore.IsValidPort(65536) && !LauncherCore.IsValidPort(0)
                    && customPref == 18887 && customCands.Count > 0 && customCands[0] == 18887 && customCands.Contains(18987)
                    && highCandsOk
                    && core.GetPreferredPort(core.Subjects[1].Def) == prevMathPref;
                allOk &= AddTest(tests, "端口配置校验与自定义候选端口", portCfgOk,
                    "有效范围 1024–65535；math 覆盖 18887 生效且备用端口含 18987；覆盖 65500 时备用端口不超过 65535（候选数=" + highCands.Count + "）；清除后恢复默认 " + prevMathPref, 0);

                // 内置 Node.js 运行时 Windows 7 兼容补丁校验（导入表不含 Windows 8+ 独占 API）
                string runtimeDetail;
                bool runtimeOk = CheckNodeWin7Patch(AppEnv.RuntimeNode, out runtimeDetail);
                allOk &= AddTest(tests, "内置 Node.js 运行时 Windows 7 兼容补丁", runtimeOk, runtimeDetail, 0);

                // SHA256 篡改校验（独立读取本地离线清单，兼容本地源 / HTTP 源两种模式）
                bool shaOk = false;
                string shaDetail = "";
                string genuine = "";
                SourceEntry en = null;
                try
                {
                    string localManifestFile = Path.Combine(core.LocalSourceDir, "manifest.json");
                    if (File.Exists(localManifestFile))
                    {
                        SourceManifest lm = LauncherCore.ParseManifest(File.ReadAllText(localManifestFile, Encoding.UTF8));
                        SourceEntry le;
                        if (lm.Subjects.TryGetValue("english", out le))
                        {
                            en = le;
                            genuine = Path.Combine(core.LocalSourceDir, le.File);
                        }
                    }
                }
                catch { }
                try
                {
                    if (genuine.Length > 0 && File.Exists(genuine) && en != null)
                    {
                        LauncherCore.VerifyPackage(genuine, en.Size, en.Sha256); // 正品应通过
                        string bad = Path.Combine(Path.GetTempPath(), "bn-selftest-tamper-" + Guid.NewGuid().ToString("N") + ".zip");
                        File.Copy(genuine, bad, true);
                        byte[] bytes = File.ReadAllBytes(bad);
                        bytes[bytes.Length - 10] = (byte)(bytes[bytes.Length - 10] ^ 0xFF);
                        File.WriteAllBytes(bad, bytes);
                        bool rejected = false;
                        try { LauncherCore.VerifyPackage(bad, en.Size, en.Sha256); }
                        catch { rejected = true; }
                        try { File.Delete(bad); } catch { }
                        shaOk = rejected;
                        shaDetail = rejected ? "篡改后的安装包被 SHA256 校验拒绝" : "篡改后的安装包未被拒绝";
                    }
                    else
                    {
                        shaDetail = "未找到本地 english 安装包";
                    }
                }
                catch (Exception ex)
                {
                    shaDetail = "异常：" + ex.Message;
                }
                allOk &= AddTest(tests, "安装包 SHA256 完整性校验", shaOk, shaDetail, 0);

                // 路径穿越防护
                bool slipBlocked = false;
                string slipDetail = "";
                string slipDir = Path.Combine(Path.GetTempPath(), "bn-selftest-slip-" + Guid.NewGuid().ToString("N"));
                try
                {
                    Directory.CreateDirectory(slipDir);
                    string zipPath = Path.Combine(slipDir, "evil.zip");
                    using (ZipArchive za = ZipFile.Open(zipPath, ZipArchiveMode.Create))
                    {
                        ZipArchiveEntry e = za.CreateEntry("../evil.txt");
                        using (StreamWriter sw = new StreamWriter(e.Open(), Encoding.UTF8)) sw.Write("evil");
                    }
                    string dest = Path.Combine(slipDir, "out");
                    bool threw = false;
                    try { LauncherCore.ExtractZipSafe(zipPath, dest, null); }
                    catch { threw = true; }
                    string outside = Path.Combine(slipDir, "evil.txt");
                    slipBlocked = threw && !File.Exists(outside);
                    slipDetail = slipBlocked ? "含 ../ 的恶意条目被拒绝且未写出目标外文件" : "路径穿越防护失败";
                }
                catch (Exception ex)
                {
                    slipDetail = "异常：" + ex.Message;
                }
                finally
                {
                    try { if (Directory.Exists(slipDir)) Directory.Delete(slipDir, true); } catch { }
                }
                allOk &= AddTest(tests, "解压路径穿越防护", slipBlocked, slipDetail, 0);

                // ---------- 真实安装 / 启动 / 停止（7 门） ----------
                core.CleanupAll();
                core.DetectAllOnce();

                foreach (SubjectRuntime rt in core.Subjects)
                {
                    if (!rt.SourceAvailable) continue;
                    string key = rt.Def.Key;
                    string name = rt.Def.Name;
                    Dictionary<string, object> sr = new Dictionary<string, object>();
                    sr["key"] = key;
                    sr["name"] = name;
                    bool itemOk = true;
                    try
                    {
                        // 安装
                        long sw = Environment.TickCount;
                        long progressAtEnd = 0;
                        bool instOk = core.InstallSync(rt);
                        progressAtEnd = rt.Progress;
                        long installMs = Environment.TickCount - sw;
                        sr["installMs"] = installMs;
                        string dir = rt.InstallDir ?? "";
                        sr["installDir"] = dir;
                        sr["version"] = rt.Source != null ? rt.Source.Version : "";
                        sr["source"] = rt.SourceOrigin ?? "";
                        if (httpConfigured)
                        {
                            bool fromHttp = rt.SourceOrigin == "http";
                            AddTest(tests, name + " · HTTP 源下载并校验", fromHttp && instOk, "来源=" + rt.SourceOrigin, 0);
                            itemOk &= fromHttp;
                        }

                        bool markerOk = File.Exists(Path.Combine(dir, ".bainian-app.json"));
                        bool dbAbsent = !File.Exists(Path.Combine(dir, "data", "app.db"));
                        bool depsOk = Directory.Exists(Path.Combine(dir, "node_modules", "express"));
                        bool instCheck = instOk && rt.Installed && rt.Status == SubjectStatus.Stopped && progressAtEnd == 100 && markerOk && dbAbsent && depsOk;
                        AddTest(tests, name + " · 一键安装部署", instCheck,
                            "安装成功=" + instOk + "，状态=" + rt.Status + "，进度=" + progressAtEnd + "%，安装标记=" + markerOk + "，未携带源数据库=" + dbAbsent + "，运行时依赖=" + depsOk + "，耗时=" + installMs + "ms",
                            0);
                        itemOk &= instCheck;

                        // 启动（英语学科使用自定义端口 18889，验证端口设置端到端生效）
                        bool customPortTest = key == "english";
                        int customPort = 18889;
                        if (customPortTest) core.Config.Ports[key] = customPort;
                        sw = Environment.TickCount;
                        string startErr;
                        bool startOk = core.StartSync(rt, out startErr);
                        long startMs = Environment.TickCount - sw;
                        sr["startMs"] = startMs;
                        sr["port"] = rt.ActivePort;
                        int port = rt.ActivePort;
                        bool runningState = startOk && rt.Status == SubjectStatus.Running && port > 0;
                        bool customPortOk = !customPortTest || port == customPort;
                        bool titleOk = runningState && LauncherCore.HttpMatch("高考" + name, port, 1200);
                        string healthBody;
                        string health = runningState ? core.GetHealth(port, out healthBody) : "n/a";
                        string loginDetail;
                        bool loginOk = runningState && core.LoginCheck(port, out loginDetail);
                        bool dbCreated = File.Exists(Path.Combine(dir, "data", "app.db"));
                        bool runtimeFile = File.Exists(Path.Combine(dir, ".bainian-runtime.json"));
                        bool startCheck = runningState && titleOk && health == "ok" && loginOk && dbCreated && runtimeFile && customPortOk;
                        AddTest(tests, name + " · 启动运行与接口校验", startCheck,
                            "启动=" + startOk + (startErr != null ? "（" + startErr + "）" : "") + "，端口=" + port + (customPortTest ? "（自定义端口 " + customPort + "）" : "") + "，首页标题匹配=" + titleOk + "，/api/health=" + health + "，默认账号登录=" + loginOk + "，数据库自动初始化=" + dbCreated + "，运行状态文件=" + runtimeFile + "，耗时=" + startMs + "ms",
                            0);
                        itemOk &= startCheck;

                        // 再次探测应保持运行中
                        core.DetectAllOnce();
                        bool detectOk = rt.Status == SubjectStatus.Running && rt.ActivePort == port;
                        AddTest(tests, name + " · 运行状态回读", detectOk, "状态=" + rt.Status + "，端口=" + rt.ActivePort, 0);
                        itemOk &= detectOk;

                        // 停止
                        sw = Environment.TickCount;
                        string stopErr;
                        bool stopOk = core.StopSync(rt, out stopErr);
                        long stopMs = Environment.TickCount - sw;
                        sr["stopMs"] = stopMs;
                        bool stoppedState = stopOk && rt.Status == SubjectStatus.Stopped && rt.ActivePort == 0;
                        bool portClosed = LauncherCore.PortFree(port);
                        bool runtimeGone = !File.Exists(Path.Combine(dir, ".bainian-runtime.json"));
                        core.DetectAllOnce();
                        bool stillStopped = rt.Status == SubjectStatus.Stopped;
                        bool stopCheck = stoppedState && portClosed && runtimeGone && stillStopped;
                        AddTest(tests, name + " · 停止运行与端口释放", stopCheck,
                            "停止=" + stopOk + (stopErr != null ? "（" + stopErr + "）" : "") + "，状态=" + rt.Status + "，端口已释放=" + portClosed + "，运行状态文件已清理=" + runtimeGone + "，回读状态=" + rt.Status + "，耗时=" + stopMs + "ms",
                            0);
                        itemOk &= stopCheck;
                        if (customPortTest) core.Config.Ports.Remove(key);

                        sr["ok"] = itemOk;
                    }
                    catch (Exception ex)
                    {
                        if (key == "english") core.Config.Ports.Remove("english");
                        itemOk = false;
                        sr["ok"] = false;
                        sr["error"] = ex.Message;
                        AddTest(tests, name + " · 端到端流程", false, "异常：" + ex.Message, 0);
                    }
                    if (!itemOk) allOk = false;
                    subjectReports.Add(sr);
                }

                // ---------- 学科新版本检测与更新（默认码云源解析 + 模拟更新源端到端） ----------
                bool verCmpOk = UpdateService.CompareVersions("1.10.0", "1.9.9") > 0
                    && UpdateService.CompareVersions("1.5.1", "v1.5.1") == 0
                    && UpdateService.CompareVersions("1.0.0", "1.0.1") < 0
                    && UpdateService.NormalizeVersion("v1.2.0") == "1.2.0"
                    && UpdateService.NormalizeVersion("") == "";
                allOk &= AddTest(tests, "版本号解析与比较规则", verCmpOk, "1.10.0 > 1.9.9；v1.5.1 == 1.5.1；v1.2.0 → 1.2.0", 0);

                Dictionary<string, object> sample = new Dictionary<string, object>();
                sample["tag_name"] = "v1.6.0";
                sample["body"] = "本次更新内容";
                sample["created_at"] = "2026-12-29T20:00:00+08:00";
                // 使用 object[] 模拟 JavaScriptSerializer 对真实码云 JSON 数组的反序列化结果
                object[] sampleAssets = new object[4];
                Dictionary<string, object> sa1 = new Dictionary<string, object>();
                sa1["name"] = "update-1.6.0.zip"; sa1["browser_download_url"] = "https://example.invalid/update.zip";
                Dictionary<string, object> sa2 = new Dictionary<string, object>();
                sa2["name"] = "BainianNixi-Math-Setup-v1.6.0.exe"; sa2["browser_download_url"] = "https://example.invalid/BainianNixi-Math-Setup-v1.6.0.exe";
                Dictionary<string, object> sa3 = new Dictionary<string, object>();
                sa3["name"] = "SHA256SUMS.txt"; sa3["browser_download_url"] = "https://example.invalid/SHA256SUMS.txt";
                Dictionary<string, object> sa4 = new Dictionary<string, object>();
                sa4["name"] = "v1.6.0.zip"; sa4["browser_download_url"] = "https://example.invalid/archive/v1.6.0.zip";
                sampleAssets[0] = sa1;
                sampleAssets[1] = sa2;
                sampleAssets[2] = sa3;
                sampleAssets[3] = sa4;
                sample["assets"] = sampleAssets;
                UpdateRelease parsedRel = UpdateService.ParseGiteeRelease(sample);
                string sampleSums = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef  update-1.6.0.zip\r\n"
                    + "ABCDEF0123456789abcdef0123456789ABCDEF0123456789abcdef0123456789  BainianNixi-Math-Setup-v1.6.0.exe\r\n";
                string parsedSha = UpdateService.ParseSha256Sums(sampleSums, parsedRel.AssetName);
                bool parseOk = parsedRel.Version == "1.6.0" && parsedRel.AssetName == "BainianNixi-Math-Setup-v1.6.0.exe"
                    && parsedRel.Url.EndsWith("BainianNixi-Math-Setup-v1.6.0.exe")
                    && parsedRel.ChecksumsUrl.EndsWith("SHA256SUMS.txt")
                    && parsedSha == "abcdef0123456789abcdef0123456789abcdef0123456789abcdef0123456789"
                    && parsedRel.PublishedAt.StartsWith("2026-12-29");

                // 码云发行版页面 JSON（OpenAPI 匿名限流时的回退数据源）
                Dictionary<string, object> webTag = new Dictionary<string, object>();
                webTag["name"] = "v1.6.0";
                object[] webFiles = new object[3];
                Dictionary<string, object> wf1 = new Dictionary<string, object>();
                wf1["name"] = "update-1.6.0.zip"; wf1["cli_download_url"] = "https://gitee.com/example/update.zip";
                Dictionary<string, object> wf2 = new Dictionary<string, object>();
                wf2["name"] = "BainianNixi-Math-Setup-v1.6.0.exe"; wf2["cli_download_url"] = "https://gitee.com/example/BainianNixi-Math-Setup-v1.6.0.exe";
                Dictionary<string, object> wf3 = new Dictionary<string, object>();
                wf3["name"] = "SHA256SUMS.txt"; wf3["download_url"] = "/example/attach_files/1/download/SHA256SUMS.txt";
                webFiles[0] = wf1; webFiles[1] = wf2; webFiles[2] = wf3;
                Dictionary<string, object> webInfo = new Dictionary<string, object>();
                webInfo["description"] = "Web 更新说明";
                webInfo["created_at"] = "2026-12-29T20:00:00+08:00";
                webInfo["attach_files"] = webFiles;
                Dictionary<string, object> webWrap = new Dictionary<string, object>();
                webWrap["tag"] = webTag;
                webWrap["release"] = webInfo;
                Dictionary<string, object> webRoot = new Dictionary<string, object>();
                webRoot["release"] = webWrap;
                UpdateRelease webRel = UpdateService.ParseGiteeWebRelease(webRoot);
                bool webOk = webRel.Version == "1.6.0" && webRel.AssetName == "BainianNixi-Math-Setup-v1.6.0.exe"
                    && webRel.Url == "https://gitee.com/example/BainianNixi-Math-Setup-v1.6.0.exe"
                    && webRel.ChecksumsUrl == "https://gitee.com/example/attach_files/1/download/SHA256SUMS.txt"
                    && webRel.Notes == "Web 更新说明";
                parseOk = parseOk && webOk;
                allOk &= AddTest(tests, "码云 Release 解析、exe 资产选择与校验清单解析", parseOk,
                    "tag=v1.6.0，选择资产 " + parsedRel.AssetName + "，SHA256SUMS → sha256 " + (parsedSha.Length > 16 ? parsedSha.Substring(0, 16) + "…" : parsedSha) + "，网页 JSON 回退解析=" + webOk, 0);

                // 仅提供免安装便携包（无 exe 安装器）的发布：应选中 Portable.zip 并排除码云自动生成的源码归档
                Dictionary<string, object> portableSample = new Dictionary<string, object>();
                portableSample["tag_name"] = "v1.4.0";
                portableSample["body"] = "便携版更新说明";
                portableSample["created_at"] = "2026-12-29T23:00:00+08:00";
                object[] portableAssets = new object[5];
                Dictionary<string, object> pa1 = new Dictionary<string, object>();
                pa1["name"] = "INSTALL.md"; pa1["browser_download_url"] = "https://example.invalid/INSTALL.md";
                Dictionary<string, object> pa2 = new Dictionary<string, object>();
                pa2["name"] = "SHA256SUMS.txt"; pa2["browser_download_url"] = "https://example.invalid/SHA256SUMS.txt";
                Dictionary<string, object> pa3 = new Dictionary<string, object>();
                pa3["name"] = "BainianNixi-English-v1.4.0-Portable.zip"; pa3["browser_download_url"] = "https://example.invalid/BainianNixi-English-v1.4.0-Portable.zip";
                Dictionary<string, object> pa4 = new Dictionary<string, object>();
                pa4["name"] = "v1.4.0.zip"; pa4["browser_download_url"] = "https://example.invalid/archive/v1.4.0.zip";
                Dictionary<string, object> pa5 = new Dictionary<string, object>();
                pa5["name"] = "v1.4.0.tar.gz"; pa5["browser_download_url"] = "https://example.invalid/archive/v1.4.0.tar.gz";
                portableAssets[0] = pa1; portableAssets[1] = pa2; portableAssets[2] = pa3; portableAssets[3] = pa4; portableAssets[4] = pa5;
                portableSample["assets"] = portableAssets;
                UpdateRelease portableRel = UpdateService.ParseGiteeRelease(portableSample);
                bool portableParseOk = portableRel.Version == "1.4.0" && portableRel.AssetKind == "zip"
                    && portableRel.AssetName == "BainianNixi-English-v1.4.0-Portable.zip"
                    && portableRel.Url.EndsWith("BainianNixi-English-v1.4.0-Portable.zip")
                    && portableRel.ChecksumsUrl.EndsWith("SHA256SUMS.txt");
                allOk &= AddTest(tests, "码云便携包发行版解析（无 exe 时回退 Portable.zip）", portableParseOk,
                    "tag=v1.4.0，类型=" + portableRel.AssetKind + "，选择资产 " + portableRel.AssetName + "，已排除源码归档 v1.4.0.zip", 0);

                // 启动器自身更新：从 launcher 仓库 Release 中应选中 BainianNixi-Launcher-vX.exe，排除 FullSuite/Setup 安装包
                Dictionary<string, object> selfSample = new Dictionary<string, object>();
                selfSample["tag_name"] = "v9.8.7";
                selfSample["body"] = "启动器更新说明";
                selfSample["created_at"] = "2026-12-30T10:00:00+08:00";
                object[] selfAssets = new object[4];
                Dictionary<string, object> sl1 = new Dictionary<string, object>();
                sl1["name"] = "BainianNixi-FullSuite-Setup-v9.8.7.exe"; sl1["browser_download_url"] = "https://example.invalid/FullSuite.exe"; sl1["size"] = 50000000;
                Dictionary<string, object> sl2 = new Dictionary<string, object>();
                sl2["name"] = "BainianNixi-Launcher-v9.8.7.exe"; sl2["browser_download_url"] = "https://example.invalid/Launcher.exe"; sl2["size"] = 170000;
                Dictionary<string, object> sl3 = new Dictionary<string, object>();
                sl3["name"] = "BainianNixi-OfflineSources-v9.8.7.zip"; sl3["browser_download_url"] = "https://example.invalid/Sources.zip";
                Dictionary<string, object> sl4 = new Dictionary<string, object>();
                sl4["name"] = "SHA256SUMS.txt"; sl4["browser_download_url"] = "https://example.invalid/SHA256SUMS.txt";
                selfAssets[0] = sl1; selfAssets[1] = sl2; selfAssets[2] = sl3; selfAssets[3] = sl4;
                selfSample["assets"] = selfAssets;
                LauncherRelease selfRel = UpdateService.ParseLauncherRelease(selfSample);
                bool selfParseOk = selfRel.Version == "9.8.7" && selfRel.AssetName == "BainianNixi-Launcher-v9.8.7.exe"
                    && selfRel.Url.EndsWith("Launcher.exe") && selfRel.Size == 170000
                    && selfRel.ChecksumsUrl.EndsWith("SHA256SUMS.txt")
                    && UpdateService.CompareVersions(selfRel.Version, UpdateService.CurrentLauncherVersion()) > 0;
                allOk &= AddTest(tests, "码云启动器 Release 解析与启动器资产选择", selfParseOk,
                    "tag=v9.8.7，选择资产 " + selfRel.AssetName + "（已排除 FullSuite 安装包），当前启动器 v" + UpdateService.CurrentLauncherVersion() + "，可判定有新版=" + selfParseOk, 0);

                UpdateService us = new UpdateService(core);
                string prevFeed = core.Config.UpdateFeed;
                TinyHttpServer mockServer = null;
                try
                {
                    string mockExe = Path.Combine(AppEnv.ExeDir, "build", "mock", "mock-subject-installer.exe");
                    if (!File.Exists(mockExe))
                    {
                        AddTest(tests, "下载、校验并静默安装新版本 exe（模拟）", true, "未随附模拟更新安装程序（build\\mock），已跳过模拟更新端到端验证", 0);
                    }
                    else
                    {
                    byte[] mockBytes = File.ReadAllBytes(mockExe);
                    string mockSha = LauncherCore.Sha256File(mockExe);

                    // 生成模拟便携包：复制语文离线包并把包内 package.json 版本改为 9.9.9
                    string mockPortablePath = Path.Combine(Path.GetTempPath(), "bn-mock-portable-" + Guid.NewGuid().ToString("N") + ".zip");
                    string chineseFile = "chinese-1.0.0.zip";
                    try
                    {
                        SourceManifest lm = LauncherCore.ParseManifest(File.ReadAllText(Path.Combine(core.LocalSourceDir, "manifest.json"), Encoding.UTF8));
                        SourceEntry ce;
                        if (lm.Subjects.TryGetValue("chinese", out ce) && !string.IsNullOrEmpty(ce.File)) chineseFile = ce.File;
                    }
                    catch { }
                    File.Copy(Path.Combine(core.LocalSourceDir, chineseFile), mockPortablePath, true);
                    using (ZipArchive za = ZipFile.Open(mockPortablePath, ZipArchiveMode.Update))
                    {
                        ZipArchiveEntry pe = za.GetEntry("package.json");
                        if (pe == null) throw new Exception("模拟便携包缺少 package.json");
                        string pjText;
                        using (StreamReader sr = new StreamReader(pe.Open(), Encoding.UTF8)) pjText = sr.ReadToEnd();
                        pe.Delete();
                        Dictionary<string, object> pj = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(pjText);
                        pj["version"] = "9.9.9";
                        ZipArchiveEntry ne = za.CreateEntry("package.json");
                        using (StreamWriter sw = new StreamWriter(ne.Open(), new UTF8Encoding(false))) sw.Write(new JavaScriptSerializer().Serialize(pj));
                    }
                    byte[] mockPortableBytes = File.ReadAllBytes(mockPortablePath);
                    string mockPortableSha = LauncherCore.Sha256File(mockPortablePath);

                    JavaScriptSerializer js = new JavaScriptSerializer();
                    Dictionary<string, object> feedRoot = new Dictionary<string, object>();
                    Dictionary<string, object> feedSubs = new Dictionary<string, object>();

                    Dictionary<string, object> cEntry = new Dictionary<string, object>();
                    cEntry["version"] = "9.9.9";
                    cEntry["notes"] = "自测模拟便携包新版本";
                    cEntry["name"] = "BainianNixi-Chinese-v9.9.9-Portable.zip";
                    cEntry["url"] = "/mock-chinese-portable.zip";
                    cEntry["size"] = mockPortableBytes.Length;
                    cEntry["sha256"] = mockPortableSha;
                    feedSubs["chinese"] = cEntry;

                    Dictionary<string, object> mExe = new Dictionary<string, object>();
                    mExe["name"] = "mock-math-setup-v9.9.9.exe";
                    mExe["url"] = "mock-subject-installer.exe";
                    mExe["size"] = mockBytes.Length;
                    mExe["sha256"] = mockSha;
                    Dictionary<string, object> mEntry = new Dictionary<string, object>();
                    mEntry["version"] = "9.9.9";
                    mEntry["notes"] = "自测模拟新版本";
                    mEntry["exe"] = mExe;
                    feedSubs["math"] = mEntry;

                    Dictionary<string, object> eExe = new Dictionary<string, object>();
                    eExe["name"] = "mock-english-setup-v9.9.9.exe";
                    eExe["url"] = "mock-subject-installer.exe";
                    eExe["size"] = mockBytes.Length;
                    eExe["sha256"] = new string('0', 64);
                    Dictionary<string, object> eEntry = new Dictionary<string, object>();
                    eEntry["version"] = "9.9.9";
                    eEntry["notes"] = "自测模拟坏包";
                    eEntry["exe"] = eExe;
                    feedSubs["english"] = eEntry;

                    feedRoot["subjects"] = feedSubs;
                    Dictionary<string, byte[]> routes = new Dictionary<string, byte[]>();
                    routes["/feed.json"] = Encoding.UTF8.GetBytes(js.Serialize(feedRoot));
                    routes["/mock-subject-installer.exe"] = mockBytes;
                    routes["/mock-chinese-portable.zip"] = mockPortableBytes;
                    mockServer = new TinyHttpServer(routes);
                    core.Config.UpdateFeed = "http://127.0.0.1:" + mockServer.Port + "/feed.json";

                    bool checkOk = us.Check(true);
                    SubjectRuntime mathRt = null;
                    SubjectRuntime engRt = null;
                    SubjectRuntime chiRt = null;
                    foreach (SubjectRuntime rt in core.Subjects)
                    {
                        if (rt.Def.Key == "math") mathRt = rt;
                        if (rt.Def.Key == "english") engRt = rt;
                        if (rt.Def.Key == "chinese") chiRt = rt;
                    }
                    bool found = checkOk && mathRt != null && engRt != null && mathRt.UpdateAvailable && engRt.UpdateAvailable
                        && mathRt.UpdateVersion == "9.9.9" && mathRt.UpdateUrl.EndsWith("/mock-subject-installer.exe")
                        && mathRt.UpdateSize == mockBytes.Length && mathRt.UpdateSha256 == mockSha;
                    allOk &= AddTest(tests, "启动检查发现新版本（模拟更新源）", found,
                        "math / english 均发现 v9.9.9；资产 URL、大小与 SHA256 解析正确=" + found, 0);

                    bool portableFound = checkOk && chiRt != null && chiRt.UpdateAvailable && chiRt.UpdateKind == "zip"
                        && chiRt.UpdateVersion == "9.9.9" && chiRt.UpdateAssetName.EndsWith("-Portable.zip")
                        && chiRt.UpdateSize == mockPortableBytes.Length && chiRt.UpdateSha256 == mockPortableSha;
                    allOk &= AddTest(tests, "启动检查发现便携包新版本（模拟更新源）", portableFound,
                        "chinese 发现 v9.9.9 便携包，类型=" + (chiRt != null ? chiRt.UpdateKind : "?") + "，资产=" + (chiRt != null ? chiRt.UpdateAssetName : "?")
                        + "，大小=" + (chiRt != null ? chiRt.UpdateSize : 0) + "，SHA256 前 12 位=" + (chiRt != null && chiRt.UpdateSha256 != null && chiRt.UpdateSha256.Length >= 12 ? chiRt.UpdateSha256.Substring(0, 12) : ""), 0);

                    string upErr = null;
                    bool upOk = found && us.UpdateSync(mathRt, out upErr);
                    string mathVerAfter = mathRt != null ? (mathRt.InstalledVersion ?? "") : "";
                    bool upCheck = upOk && mathVerAfter == "9.9.9" && !mathRt.UpdateAvailable && mathRt.Status == SubjectStatus.Stopped
                        && LauncherCore.ReadPackageVersion(mathRt.InstallDir) == "9.9.9";
                    allOk &= AddTest(tests, "下载、校验并静默安装新版本 exe", upCheck,
                        "math v1.5.1 → v" + mathVerAfter + (upErr != null ? "（" + upErr + "）" : "，安装后状态 Stopped、更新标记清除"), 0);

                    // 便携包（zip）原地升级端到端：保留 app.db 与 uploads 用户数据
                    string chiVerBefore = chiRt != null ? (chiRt.InstalledVersion ?? "") : "";
                    string sentinelDir = chiRt != null ? Path.Combine(chiRt.InstallDir, "data", "uploads") : "";
                    string sentinelFile = sentinelDir.Length > 0 ? Path.Combine(sentinelDir, "bn-selftest-sentinel.txt") : "";
                    string dbBefore = "";
                    bool dbExisted = chiRt != null && File.Exists(Path.Combine(chiRt.InstallDir, "data", "app.db"));
                    if (dbExisted) dbBefore = LauncherCore.Sha256File(Path.Combine(chiRt.InstallDir, "data", "app.db"));
                    if (sentinelFile.Length > 0)
                    {
                        Directory.CreateDirectory(sentinelDir);
                        File.WriteAllText(sentinelFile, "keep-me-" + Guid.NewGuid().ToString("N"), Encoding.UTF8);
                    }
                    string pErr = null;
                    bool pOk = portableFound && us.UpdateSync(chiRt, out pErr);
                    string chiVerAfter = chiRt != null ? (chiRt.InstalledVersion ?? "") : "";
                    bool pVersionOk = pOk && chiVerAfter == "9.9.9" && !chiRt.UpdateAvailable && chiRt.Status == SubjectStatus.Stopped
                        && LauncherCore.ReadPackageVersion(chiRt.InstallDir) == "9.9.9";
                    bool pSentinelOk = sentinelFile.Length > 0 && File.Exists(sentinelFile) && File.ReadAllText(sentinelFile, Encoding.UTF8).StartsWith("keep-me-");
                    bool pDbOk = true;
                    if (dbExisted)
                    {
                        string dbAfter = Path.Combine(chiRt.InstallDir, "data", "app.db");
                        pDbOk = File.Exists(dbAfter) && LauncherCore.Sha256File(dbAfter) == dbBefore;
                    }
                    string markerPath = chiRt != null ? Path.Combine(chiRt.InstallDir, ".bainian-app.json") : "";
                    bool pMarkerOk = markerPath.Length > 0 && File.Exists(markerPath) && File.ReadAllText(markerPath, Encoding.UTF8).IndexOf("\"portable\"", StringComparison.Ordinal) >= 0;
                    allOk &= AddTest(tests, "下载、校验并升级免安装便携包（zip 原地升级）", pVersionOk && pSentinelOk && pDbOk && pMarkerOk,
                        "chinese v" + chiVerBefore + " → v" + chiVerAfter + (pErr != null ? "（" + pErr + "）" : "")
                        + "，版本校验=" + pVersionOk + "，uploads 文件保留=" + pSentinelOk + "，app.db 保持不变=" + pDbOk + "（存在=" + dbExisted + "），便携标记=" + pMarkerOk, 0);

                    string badErr = null;
                    string engVerBefore = engRt != null ? (engRt.InstalledVersion ?? "") : "";
                    bool badRes = found && us.UpdateSync(engRt, out badErr);
                    bool badCheck = found && !badRes && engVerBefore.Length > 0 && engRt.InstalledVersion == engVerBefore && engRt.UpdateAvailable
                        && !string.IsNullOrEmpty(badErr) && badErr.IndexOf("SHA256", StringComparison.OrdinalIgnoreCase) >= 0;
                    allOk &= AddTest(tests, "SHA256 校验失败时拒绝更新", badCheck,
                        "english 保持 v" + (engRt != null ? engRt.InstalledVersion : "?") + "，原因：" + (badErr ?? ""), 0);

                    core.Config.UpdateFeed = prevFeed;
                    bool restoreOk = mathRt != null && core.InstallSync(mathRt);
                    bool restoreChiOk = chiRt != null && core.InstallSync(chiRt);
                    us.ClearUpdateState();
                    bool restoreCheck = restoreOk && restoreChiOk && mathRt.Installed && mathRt.InstalledVersion == "1.5.1"
                        && chiRt.Installed && chiRt.InstalledVersion == chiVerBefore;
                    allOk &= AddTest(tests, "更新验证后恢复离线包版本", restoreCheck,
                        "math 已恢复为离线包版本 v" + (mathRt != null ? mathRt.InstalledVersion : "?")
                        + "，chinese 已恢复为离线包版本 v" + (chiRt != null ? chiRt.InstalledVersion : "?"), 0);
                    try { if (File.Exists(mockPortablePath)) File.Delete(mockPortablePath); } catch { }
                    }
                }
                catch (Exception ex)
                {
                    allOk &= AddTest(tests, "新版本检测与更新流程", false, "异常：" + ex.Message, 0);
                }
                finally
                {
                    core.Config.UpdateFeed = prevFeed;
                    if (mockServer != null) mockServer.Dispose();
                    try { us.ClearUpdateState(); } catch { }
                }

                if (keep)
                {
                    AddTest(tests, "保留已安装学科（--keep 模式）", true, "自测完成后保留 8 门学科安装目录供界面验证", 0);
                }
                else
                {
                    // 清理后状态回读
                    core.CleanupAll();
                    core.DetectAllOnce();
                    int notInstalledNow = 0;
                    foreach (SubjectRuntime rt in core.Subjects)
                    {
                        if (!rt.Installed) notInstalledNow++;
                    }
                    allOk &= AddTest(tests, "清理后状态回读为未安装", notInstalledNow == 8, "未安装学科数=" + notInstalledNow + "/8", 0);
                }
            }
            catch (Exception ex)
            {
                allOk = false;
                AddTest(tests, "自测执行异常", false, ex.ToString(), 0);
            }
            finally
            {
                if (!keep)
                {
                    try { core.CleanupAll(); } catch { }
                }
            }
            return WriteReport(reportPath, tests, subjectReports, allOk, started);
        }

        /// <summary>校验 runtime\node.exe 导入表：不得静态导入 Win7 缺失的 GetSystemTimePreciseAsFileTime / EventSetInformation。</summary>
        private static bool CheckNodeWin7Patch(string nodePath, out string detail)
        {
            detail = "";
            try
            {
                if (!File.Exists(nodePath)) { detail = "未找到运行时 " + nodePath; return false; }
                byte[] b = File.ReadAllBytes(nodePath);
                int pe = (int)BitConverter.ToUInt32(b, 0x3c);
                int opt = pe + 24;
                bool is64 = BitConverter.ToUInt16(b, opt) == 0x20b;
                int dataDir = opt + (is64 ? 112 : 96);
                int sizeOpt = BitConverter.ToUInt16(b, pe + 20);
                int secTable = opt + sizeOpt;
                int numSec = BitConverter.ToUInt16(b, pe + 6);
                long importRva = BitConverter.ToUInt32(b, dataDir + 8);
                int off = RvaToOffset(b, importRva, secTable, numSec);
                if (off < 0) { detail = "无法定位 node.exe 导入表"; return false; }
                bool hasPrecise = false, hasSetInfo = false, hasFallback = false, hasUnregister = false;
                ulong highFlag = is64 ? 0x8000000000000000UL : 0x80000000UL;
                ulong mask = is64 ? 0x7fffffffffffffffUL : 0x7fffffffUL;
                int thunkSize = is64 ? 8 : 4;
                int guard = 0;
                while (guard++ < 512)
                {
                    uint oft = BitConverter.ToUInt32(b, off);
                    uint nameRva = BitConverter.ToUInt32(b, off + 12);
                    uint ft = BitConverter.ToUInt32(b, off + 16);
                    if (oft == 0 && nameRva == 0 && ft == 0) break;
                    uint tableRva = oft != 0 ? oft : ft;
                    for (int i = 0; i < 20000; i++)
                    {
                        int thunkOff = RvaToOffset(b, (long)tableRva + (long)i * thunkSize, secTable, numSec);
                        if (thunkOff < 0 || thunkOff + thunkSize > b.Length) break;
                        ulong val = is64 ? BitConverter.ToUInt64(b, thunkOff) : BitConverter.ToUInt32(b, thunkOff);
                        if (val == 0) break;
                        if ((val & highFlag) != 0) continue;
                        int nameOff = RvaToOffset(b, (long)(val & mask), secTable, numSec);
                        if (nameOff < 2 || nameOff + 2 >= b.Length) continue;
                        StringBuilder sb = new StringBuilder();
                        int p = nameOff + 2;
                        while (p < b.Length && b[p] != 0 && sb.Length < 256) { sb.Append((char)b[p]); p++; }
                        string name = sb.ToString();
                        if (name == "GetSystemTimePreciseAsFileTime") hasPrecise = true;
                        else if (name == "EventSetInformation") hasSetInfo = true;
                        else if (name == "GetSystemTimeAsFileTime") hasFallback = true;
                        else if (name == "EventUnregister") hasUnregister = true;
                    }
                    off += 20;
                }
                bool ok = !hasPrecise && !hasSetInfo && hasFallback && hasUnregister;
                detail = "GetSystemTimePreciseAsFileTime=" + (hasPrecise ? "仍存在" : "已替换为 GetSystemTimeAsFileTime")
                    + "，EventSetInformation=" + (hasSetInfo ? "仍存在" : "已替换为 EventUnregister")
                    + "，OS=" + Environment.OSVersion.VersionString;
                return ok;
            }
            catch (Exception ex)
            {
                detail = "校验异常：" + ex.Message;
                return false;
            }
        }

        private static int RvaToOffset(byte[] b, long rva, int secTable, int numSec)
        {
            for (int i = 0; i < numSec; i++)
            {
                int s = secTable + i * 40;
                long vsize = BitConverter.ToUInt32(b, s + 8);
                long va = BitConverter.ToUInt32(b, s + 12);
                long rsize = BitConverter.ToUInt32(b, s + 16);
                long raw = BitConverter.ToUInt32(b, s + 20);
                long size = Math.Max(vsize, rsize);
                if (rva >= va && rva < va + size) return (int)(rva - va + raw);
            }
            return -1;
        }

        private static bool AddTest(List<Dictionary<string, object>> tests, string name, bool ok, string detail, long ms)
        {
            Dictionary<string, object> t = new Dictionary<string, object>();
            t["name"] = name;
            t["ok"] = ok;
            t["detail"] = detail;
            t["ms"] = ms;
            tests.Add(t);
            AppEnv.Log("SELFTEST {0} {1} — {2}", ok ? "PASS" : "FAIL", name, detail);
            return ok;
        }

        private static int WriteReport(string reportPath, List<Dictionary<string, object>> tests, List<Dictionary<string, object>> subjects, bool ok, DateTime started)
        {
            Dictionary<string, object> report = new Dictionary<string, object>();
            report["ok"] = ok;
            report["startedAt"] = started.ToString("yyyy-MM-dd HH:mm:ss");
            report["finishedAt"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            report["durationMs"] = (long)(DateTime.Now - started).TotalMilliseconds;
            report["tests"] = tests;
            report["subjects"] = subjects;
            try
            {
                string dir = Path.GetDirectoryName(reportPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                JavaScriptSerializer js = new JavaScriptSerializer();
                File.WriteAllText(reportPath, js.Serialize(report), Encoding.UTF8);
                AppEnv.Log("SELFTEST_REPORT {0} ok={1} path={2}", ok ? "OK" : "FAILED", ok, reportPath);
            }
            catch (Exception ex)
            {
                AppEnv.Log("写入自测报告失败：" + ex.Message);
            }
            try { Console.WriteLine("selftest ok=" + ok + " report=" + reportPath); } catch { }
            return ok ? 0 : 1;
        }
    }
}
