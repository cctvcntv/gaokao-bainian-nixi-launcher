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

        private static void WriteJson(string path, Dictionary<string, object> root)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
            JavaScriptSerializer js = new JavaScriptSerializer();
            File.WriteAllText(path, js.Serialize(root), Encoding.UTF8);
        }
    }
}
