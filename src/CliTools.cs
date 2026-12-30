using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace BainianLauncher
{
    /// <summary>命令行辅助能力：状态导出、更新检查报告（供安装包、运维与自动化验证使用）。</summary>
    public static class CliTools
    {
        public static int StatusReport(string reportPath)
        {
            try
            {
                LauncherCore core = new LauncherCore();
                core.DetectAllOnce();
                Dictionary<string, object> root = new Dictionary<string, object>();
                root["ok"] = true;
                root["generatedAt"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                root["installRoot"] = core.InstallRoot;
                List<object> list = new List<object>();
                foreach (SubjectRuntime rt in core.Subjects)
                {
                    Dictionary<string, object> s = new Dictionary<string, object>();
                    s["key"] = rt.Def.Key;
                    s["name"] = rt.Def.Name;
                    s["installed"] = rt.Installed;
                    s["version"] = rt.Installed ? rt.InstalledVersion : (rt.Source != null ? rt.Source.Version : "");
                    s["status"] = rt.Status.ToString();
                    s["port"] = rt.ActivePort;
                    s["preferredPort"] = core.GetPreferredPort(rt.Def);
                    s["installDir"] = rt.InstallDir ?? "";
                    s["sourceAvailable"] = rt.SourceAvailable;
                    s["updateAvailable"] = rt.UpdateAvailable;
                    s["updateVersion"] = rt.UpdateVersion ?? "";
                    list.Add(s);
                }
                root["subjects"] = list;
                Dictionary<string, object> ports = new Dictionary<string, object>();
                foreach (KeyValuePair<string, int> kv in core.Config.Ports) ports[kv.Key] = kv.Value;
                root["ports"] = ports;
                WriteJson(reportPath, root);
                return 0;
            }
            catch (Exception ex)
            {
                AppEnv.Log("STATUS_FAIL: " + ex.Message);
                return 1;
            }
        }

        public static int UpdateCheckReport(string reportPath)
        {
            try
            {
                LauncherCore core = new LauncherCore();
                UpdateService us = new UpdateService(core);
                bool ok = us.Check(true);
                Dictionary<string, object> root = new Dictionary<string, object>();
                root["ok"] = ok;
                root["checkedAt"] = us.LastCheckTime.ToString("yyyy-MM-dd HH:mm:ss");
                root["source"] = us.SourceDescription;
                root["updateFeed"] = core.Config.UpdateFeed ?? "";
                root["message"] = us.LastCheckMessage ?? "";
                List<object> list = new List<object>();
                foreach (SubjectRuntime rt in core.Subjects)
                {
                    Dictionary<string, object> s = new Dictionary<string, object>();
                    s["key"] = rt.Def.Key;
                    s["name"] = rt.Def.Name;
                    s["installed"] = rt.Installed;
                    s["currentVersion"] = rt.Installed ? rt.InstalledVersion : (rt.Source != null ? rt.Source.Version : "");
                    s["remoteVersion"] = rt.UpdateVersion ?? "";
                    s["updateAvailable"] = rt.UpdateAvailable;
                    s["assetName"] = rt.UpdateAssetName ?? "";
                    s["kind"] = rt.UpdateKind ?? "";
                    s["url"] = rt.UpdateUrl ?? "";
                    s["size"] = rt.UpdateSize;
                    s["sha256"] = rt.UpdateSha256 ?? "";
                    s["notes"] = rt.UpdateNotes ?? "";
                    list.Add(s);
                }
                root["subjects"] = list;
                WriteJson(reportPath, root);
                return ok ? 0 : 1;
            }
            catch (Exception ex)
            {
                AppEnv.Log("UPDATECHECK_FAIL: " + ex.Message);
                return 1;
            }
        }

        /// <summary>真实执行一次学科更新（检查 → 下载 → 校验 → 安装），并写出结果报告。</summary>
        public static int UpdateApply(string key, string reportPath)
        {
            Dictionary<string, object> root = new Dictionary<string, object>();
            try
            {
                LauncherCore core = new LauncherCore();
                UpdateService us = new UpdateService(core);
                bool checkOk = us.Check(true);
                root["ok"] = false;
                root["checkOk"] = checkOk;
                root["key"] = key ?? "";
                root["source"] = us.SourceDescription.ToString();
                SubjectRuntime target = null;
                foreach (SubjectRuntime rt in core.Subjects)
                {
                    if (string.Equals(rt.Def.Key, key, StringComparison.OrdinalIgnoreCase)) target = rt;
                }
                if (target == null)
                {
                    root["error"] = "未知学科: " + key;
                    WriteJson(reportPath, root);
                    return 2;
                }
                string fromVersion = target.Installed ? (target.InstalledVersion ?? "") : (target.Source != null ? target.Source.Version : "");
                root["fromVersion"] = fromVersion;
                root["remoteVersion"] = target.UpdateVersion ?? "";
                root["kind"] = target.UpdateKind ?? "";
                root["assetName"] = target.UpdateAssetName ?? "";
                root["url"] = target.UpdateUrl ?? "";
                root["size"] = target.UpdateSize;
                root["sha256"] = target.UpdateSha256 ?? "";
                root["updateAvailable"] = target.UpdateAvailable;
                if (!target.UpdateAvailable)
                {
                    root["error"] = "没有可更新的版本（当前 v" + fromVersion + "，远端 v" + (target.UpdateVersion ?? "") + "）";
                    WriteJson(reportPath, root);
                    return 1;
                }
                string err;
                bool ok = us.UpdateSync(target, out err);
                root["ok"] = ok;
                root["error"] = err ?? "";
                root["toVersion"] = target.InstalledVersion ?? "";
                root["status"] = target.Status.ToString();
                root["updateAvailableAfter"] = target.UpdateAvailable;
                root["installDir"] = target.InstallDir ?? "";
                WriteJson(reportPath, root);
                return ok ? 0 : 1;
            }
            catch (Exception ex)
            {
                root["ok"] = false;
                root["error"] = ex.Message;
                try { WriteJson(reportPath, root); } catch { }
                return 1;
            }
        }

        /// <summary>检查码云 launcher 仓库是否有启动器新版本。</summary>
        public static int SelfCheckReport(string reportPath)
        {
            Dictionary<string, object> root = new Dictionary<string, object>();
            try
            {
                LauncherCore core = new LauncherCore();
                UpdateService us = new UpdateService(core);
                bool ok = us.CheckLauncher();
                LauncherRelease rel = us.LauncherLatest;
                root["ok"] = ok;
                root["currentVersion"] = UpdateService.CurrentLauncherVersion();
                root["latestVersion"] = rel != null ? (rel.Version ?? "") : "";
                root["hasUpdate"] = us.LauncherHasUpdate;
                root["assetName"] = rel != null ? (rel.AssetName ?? "") : "";
                root["url"] = rel != null ? (rel.Url ?? "") : "";
                root["size"] = rel != null ? rel.Size : 0;
                root["sha256"] = rel != null ? (rel.Sha256 ?? "") : "";
                root["notes"] = rel != null ? (rel.Notes ?? "") : "";
                root["publishedAt"] = rel != null ? (rel.PublishedAt ?? "") : "";
                root["error"] = rel != null ? (rel.Error ?? "") : "";
                root["message"] = us.LauncherLastCheckMessage ?? "";
                WriteJson(reportPath, root);
                return ok ? 0 : 1;
            }
            catch (Exception ex)
            {
                root["ok"] = false;
                root["error"] = ex.Message;
                try { WriteJson(reportPath, root); } catch { }
                return 1;
            }
        }

        /// <summary>真实执行启动器自更新：检查 → 下载校验 → 启动更新助手自替换并重启。</summary>
        public static int SelfUpdateReport(string reportPath, bool relaunch)
        {
            Dictionary<string, object> root = new Dictionary<string, object>();
            try
            {
                LauncherCore core = new LauncherCore();
                UpdateService us = new UpdateService(core);
                bool checkOk = us.CheckLauncher();
                LauncherRelease rel = us.LauncherLatest;
                string cur = UpdateService.CurrentLauncherVersion();
                string latest = rel != null ? (rel.Version ?? "") : "";
                root["ok"] = false;
                root["checkOk"] = checkOk;
                root["currentVersion"] = cur;
                root["latestVersion"] = latest;
                root["assetName"] = rel != null ? (rel.AssetName ?? "") : "";
                root["url"] = rel != null ? (rel.Url ?? "") : "";
                root["size"] = rel != null ? rel.Size : 0;
                root["sha256"] = rel != null ? (rel.Sha256 ?? "") : "";
                root["hasUpdate"] = us.LauncherHasUpdate;
                if (!us.LauncherHasUpdate)
                {
                    root["error"] = "启动器已是最新版本或检查失败（当前 v" + cur + "，远端 v" + latest + "）";
                    WriteJson(reportPath, root);
                    return 1;
                }
                string relaunchArgs = relaunch ? ("--updated-from " + cur + " --updated-to " + latest) : "";
                string err;
                bool applied = us.ApplyLauncherUpdateSync(relaunchArgs, out err);
                root["ok"] = applied;
                root["error"] = err ?? "";
                root["relaunch"] = relaunch;
                root["restartPending"] = us.LauncherRestartPending;
                WriteJson(reportPath, root);
                return applied ? 0 : 1;
            }
            catch (Exception ex)
            {
                root["ok"] = false;
                root["error"] = ex.Message;
                try { WriteJson(reportPath, root); } catch { }
                return 1;
            }
        }

        private static void WriteJson(string path, Dictionary<string, object> root)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
            JavaScriptSerializer js = new JavaScriptSerializer();
            File.WriteAllText(path, js.Serialize(root), Encoding.UTF8);
        }
    }
}
