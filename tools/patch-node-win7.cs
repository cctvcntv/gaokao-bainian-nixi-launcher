// 高考百日逆袭 · 内置 Node.js 运行时 Windows 7 兼容补丁
// 背景：Node.js 22 仅支持 Windows 8.1 及以上，node.exe 静态导入了 Windows 8 才提供的两个 API：
//   kernel32.dll!GetSystemTimePreciseAsFileTime  → Windows 7 加载时弹窗“无法定位程序输入点”
//   advapi32.dll!EventSetInformation             → Windows 7 同样缺失
// 本工具在不改变文件大小的前提下改写导入名称表中的函数名（与开源社区 Windows 7 回移植思路一致）：
//   GetSystemTimePreciseAsFileTime → GetSystemTimeAsFileTime（相同签名与语义，精度略低，不影响学习服务）
//   EventSetInformation            → EventUnregister（仅影响 ETW 诊断事件注册，失败会被忽略）
// 另由启动器在拉起服务进程时设置环境变量 NODE_SKIP_PLATFORM_CHECK=1，跳过 Node 的 Windows 8.1 版本检查。
// 用法：patch-node-win7.exe <node.exe 路径>
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

class PatchNodeWin7
{
    private static byte[] data;

    private static int U16(int o) { return BitConverter.ToUInt16(data, o); }
    private static uint U32(int o) { return BitConverter.ToUInt32(data, o); }
    private static ulong U64(int o) { return BitConverter.ToUInt64(data, o); }

    private static string ReadCString(int o)
    {
        StringBuilder sb = new StringBuilder();
        while (o >= 0 && o < data.Length && data[o] != 0 && sb.Length < 256)
        {
            sb.Append((char)data[o]);
            o++;
        }
        return sb.ToString();
    }

    private static int Main(string[] args)
    {
        if (args.Length < 1 || !File.Exists(args[0]))
        {
            Console.Error.WriteLine("用法: patch-node-win7.exe <node.exe 路径>");
            return 2;
        }
        string path = args[0];
        try
        {
            data = File.ReadAllBytes(path);
            if (data.Length < 0x100 || data[0] != (byte)'M' || data[1] != (byte)'Z')
            {
                Console.Error.WriteLine("不是有效的 PE 文件: " + path);
                return 3;
            }
            int pe = (int)U32(0x3c);
            if (pe <= 0 || pe + 24 >= data.Length || data[pe] != (byte)'P' || data[pe + 1] != (byte)'E')
            {
                Console.Error.WriteLine("PE 头无效: " + path);
                return 3;
            }
            int opt = pe + 24;
            int magic = U16(opt);
            bool is64 = magic == 0x20b;
            int dataDir = opt + (is64 ? 112 : 96);
            int sizeOfOpt = U16(pe + 20);
            int secTable = opt + sizeOfOpt;
            int numSec = U16(pe + 6);
            uint importRva = U32(dataDir + 8);

            int importOff = R2O(importRva, secTable, numSec);
            if (importOff < 0)
            {
                Console.Error.WriteLine("未找到导入表: " + path);
                return 4;
            }

            Dictionary<string, string> rename = new Dictionary<string, string>(StringComparer.Ordinal);
            rename["GetSystemTimePreciseAsFileTime"] = "GetSystemTimeAsFileTime";
            rename["EventSetInformation"] = "EventUnregister";

            Dictionary<string, int> counts = new Dictionary<string, int>(StringComparer.Ordinal);
            ulong ordinalFlag = is64 ? 0x8000000000000000UL : 0x80000000UL;
            ulong mask = is64 ? 0x7fffffffffffffffUL : 0x7fffffffUL;
            int thunkSize = is64 ? 8 : 4;

            int off = importOff;
            int guard = 0;
            while (guard++ < 512)
            {
                uint oft = U32(off);
                uint nameRva = U32(off + 12);
                uint ft = U32(off + 16);
                if (oft == 0 && nameRva == 0 && ft == 0) break;
                uint tableRva = oft != 0 ? oft : ft;
                for (int i = 0; i < 20000; i++)
                {
                    int thunkOff = R2O((long)tableRva + (long)i * thunkSize, secTable, numSec);
                    if (thunkOff < 0 || thunkOff + thunkSize > data.Length) break;
                    ulong val = is64 ? U64(thunkOff) : U32(thunkOff);
                    if (val == 0) break;
                    if ((val & ordinalFlag) != 0) continue;
                    int nameEntryOff = R2O((long)(val & mask), secTable, numSec);
                    if (nameEntryOff < 2 || nameEntryOff + 2 >= data.Length) continue;
                    string oldName = ReadCString(nameEntryOff + 2);
                    string newName;
                    if (!rename.TryGetValue(oldName, out newName)) continue;
                    byte[] nb = Encoding.ASCII.GetBytes(newName);
                    if (nb.Length > oldName.Length)
                    {
                        Console.Error.WriteLine("新名称过长，无法原地改写: " + oldName);
                        return 5;
                    }
                    int baseOff = nameEntryOff + 2;
                    for (int k = 0; k < oldName.Length; k++)
                    {
                        data[baseOff + k] = k < nb.Length ? nb[k] : (byte)0;
                    }
                    int c;
                    counts.TryGetValue(oldName, out c);
                    counts[oldName] = c + 1;
                }
                off += 20;
            }

            if (counts.Count == 0)
            {
                Console.WriteLine("node.exe 已包含 Windows 7 兼容补丁（无需重复改写）: " + path);
                return 0;
            }
            File.WriteAllBytes(path, data);
            foreach (KeyValuePair<string, int> kv in counts)
            {
                Console.WriteLine("已改写导入: " + kv.Key + " → " + rename[kv.Key] + "（" + kv.Value + " 处）");
            }
            Console.WriteLine("Windows 7 兼容补丁完成: " + path);
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("补丁失败: " + ex.Message);
            return 1;
        }
    }

    private static int R2O(long rva, int secTable, int numSec)
    {
        for (int i = 0; i < numSec; i++)
        {
            int s = secTable + i * 40;
            long vsize = U32(s + 8);
            long va = U32(s + 12);
            long rsize = U32(s + 16);
            long raw = U32(s + 20);
            long size = Math.Max(vsize, rsize);
            if (rva >= va && rva < va + size)
            {
                return (int)(rva - va + raw);
            }
        }
        return -1;
    }
}
