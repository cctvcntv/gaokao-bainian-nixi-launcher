// 自测用模拟学科更新安装程序：把目标安装目录下 package.json 的 version 改为 9.9.9
// 支持参数：--silent --dir <目录> ...  或  --silent --dir=<目录> ...
using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        string dir = null;
        for (int i = 0; i < args.Length; i++)
        {
            string a = (args[i] ?? "").Trim();
            if (a == "--dir" && i + 1 < args.Length)
            {
                dir = args[i + 1];
            }
            else if (a.StartsWith("--dir=", StringComparison.OrdinalIgnoreCase))
            {
                dir = a.Substring(6);
            }
            else if (a.StartsWith("/DIR=", StringComparison.OrdinalIgnoreCase))
            {
                dir = a.Substring(5);
            }
        }
        if (string.IsNullOrEmpty(dir)) return 2;
        dir = dir.Trim('"');
        string pkg = Path.Combine(dir, "package.json");
        if (!File.Exists(pkg)) return 3;
        try
        {
            string txt = File.ReadAllText(pkg, Encoding.UTF8);
            string updated = Regex.Replace(txt, "\"version\"\\s*:\\s*\"[^\"]*\"", "\"version\": \"9.9.9\"", RegexOptions.None);
            File.WriteAllText(pkg, updated, Encoding.UTF8);
            return 0;
        }
        catch
        {
            return 4;
        }
    }
}
