# 为暂无独立安装器的学科生成免安装便携发行包（离线源 + Node 运行时 + 启动器）
# 用法（在 启动器 目录下）: powershell -NoProfile -ExecutionPolicy Bypass -File tools\build-portable-releases.ps1
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
Set-Location -LiteralPath $root

$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $csc)) { $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
if (-not (Test-Path -LiteralPath $csc)) { throw 'csc.exe (.NET Framework 4.x) not found' }
Add-Type -AssemblyName System.IO.Compression.FileSystem

$nodeExe = Join-Path $root 'runtime\node.exe'
if (-not (Test-Path -LiteralPath $nodeExe)) { throw '缺少 runtime\node.exe，请先运行 tools\build.ps1' }
$icon = Join-Path $root 'build\app.ico'
$outBase = Join-Path $root 'build\gitee-release'

$subjects = @(
  @{ Key = 'chinese';   Name = '语文'; Port = 8792; En = 'Chinese' },
  @{ Key = 'english';   Name = '英语'; Port = 8789; En = 'English' },
  @{ Key = 'history';   Name = '历史'; Port = 8793; En = 'History' },
  @{ Key = 'geography'; Name = '地理'; Port = 8794; En = 'Geography' }
)
$manifestPath = Join-Path $root '源\manifest.json'
if (-not (Test-Path -LiteralPath $manifestPath)) { throw '缺少 源\manifest.json，请先运行 tools\build.ps1' }
$manifest = Get-Content -LiteralPath $manifestPath -Raw -Encoding UTF8 | ConvertFrom-Json
foreach ($s in $subjects) {
  $entry = $manifest.subjects.PSObject.Properties[$s.Key]
  if (-not $entry -or -not $entry.Value) { throw "manifest 缺少学科 $($s.Key)" }
  $s.Version = [string]$entry.Value.version
}

$launcherTemplate = @'
using System;
using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using System.Threading;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyTitle("百日逆袭 · 高考__NAME__")]
[assembly: System.Reflection.AssemblyDescription("百日逆袭 · 高考__NAME__ 免安装便携版启动器")]
[assembly: System.Reflection.AssemblyCompany("乐呵")]
[assembly: System.Reflection.AssemblyProduct("百日逆袭 · 高考__NAME__")]
[assembly: System.Reflection.AssemblyVersion("__VER__.0")]
[assembly: System.Reflection.AssemblyFileVersion("__VER__.0")]

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        string dir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
        string node = Path.Combine(dir, "node.exe");
        string server = Path.Combine(dir, "server\\index.js");
        if (!File.Exists(node) || !File.Exists(server))
        {
            MessageBox.Show("程序文件不完整，请重新解压免安装包。", "百日逆袭 · 高考__NAME__", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
        int port = __PORT__;
        if (!PortOpen("127.0.0.1", port))
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(node, "--no-warnings \"" + server + "\"");
                psi.WorkingDirectory = dir;
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.EnvironmentVariables["NODE_SKIP_PLATFORM_CHECK"] = "1";
                Process.Start(psi);
            }
            catch (Exception ex)
            {
                MessageBox.Show("启动本地服务失败：" + ex.Message, "百日逆袭 · 高考__NAME__", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
            for (int i = 0; i < 60; i++)
            {
                Thread.Sleep(400);
                if (PortOpen("127.0.0.1", port)) break;
            }
        }
        try
        {
            ProcessStartInfo open = new ProcessStartInfo("http://127.0.0.1:" + port);
            open.UseShellExecute = true;
            Process.Start(open);
        }
        catch (Exception ex)
        {
            MessageBox.Show("服务已启动，但打开浏览器失败，请手动访问 http://127.0.0.1:" + port + "\n" + ex.Message, "百日逆袭 · 高考__NAME__", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        return 0;
    }

    static bool PortOpen(string host, int port)
    {
        try
        {
            using (TcpClient c = new TcpClient())
            {
                IAsyncResult ar = c.BeginConnect(host, port, null, null);
                bool ok = ar.AsyncWaitHandle.WaitOne(300);
                if (ok) c.EndConnect(ar);
                return ok && c.Connected;
            }
        }
        catch { return false; }
    }
}
'@

foreach ($s in $subjects) {
  $key = $s.Key
  $ver = $s.Version
  $srcZip = Join-Path $root ("源\" + $key + "-" + $ver + ".zip")
  if (-not (Test-Path -LiteralPath $srcZip)) { throw "缺少离线源安装包: $srcZip" }
  $work = Join-Path $outBase ("_portable_" + $key)
  if (Test-Path -LiteralPath $work) { Remove-Item -LiteralPath $work -Recurse -Force }
  $stage = Join-Path $work 'stage'
  New-Item -ItemType Directory -Path $stage -Force | Out-Null

  [System.IO.Compression.ZipFile]::ExtractToDirectory($srcZip, $stage)
  Copy-Item -LiteralPath $nodeExe -Destination (Join-Path $stage 'node.exe') -Force

  $src = $launcherTemplate.Replace('__NAME__', $s.Name).Replace('__PORT__', [string]$s.Port).Replace('__VER__', $ver)
  $cs = Join-Path $work 'launcher.cs'
  [System.IO.File]::WriteAllText($cs, $src, (New-Object System.Text.UTF8Encoding($true)))
  $exe = Join-Path $stage '百日逆袭.exe'
  & $csc @('/nologo', '/target:winexe', '/codepage:65001', '/optimize+', '/platform:anycpu', "/out:$exe", "/win32icon:$icon", $cs)
  if ($LASTEXITCODE -ne 0) { throw "编译 $key 便携启动器失败，exit=$LASTEXITCODE" }

  $readme = @"
百日逆袭 · 高考$($s.Name) v$ver（免安装便携版）
================================================

一、使用方法
1. 将本压缩包完整解压到任意目录（路径不要包含特殊符号）。
2. 双击目录中的「百日逆袭.exe」，程序会自动启动本地学习服务并打开默认浏览器。
3. 再次双击「百日逆袭.exe」会直接打开已运行的学习页面，不会重复启动服务。

二、访问地址
http://127.0.0.1:$($s.Port)

三、数据说明
学习记录与数据库保存在本目录的 data 文件夹中，首次启动会自动创建 app.db。
如需备份，直接复制 data 文件夹即可；请勿在服务运行时删除该文件夹。

四、停止服务
本便携版不注册系统服务。关闭所有浏览器标签后，可在任务管理器中结束本目录下的 node.exe 进程。

五、系统要求
Windows 10/11 x64（Windows 7 SP1 兼容模式），无需安装 Node.js 或其它依赖，所有运行环境均已内置。

六、校验
发布页附带 SHA256SUMS.txt，可用于核对压缩包完整性。
"@
  [System.IO.File]::WriteAllText((Join-Path $stage '使用说明.txt'), $readme, (New-Object System.Text.UTF8Encoding($true)))

  $outDir = Join-Path $outBase $key
  if (Test-Path -LiteralPath $outDir) {
    Get-ChildItem -LiteralPath $outDir -File | Where-Object { $_.Name -ne 'SHA256SUMS.txt' } | ForEach-Object { Remove-Item -LiteralPath $_.FullName -Force }
  }
  New-Item -ItemType Directory -Path $outDir -Force | Out-Null
  $zipName = "BainianNixi-$($s.En)-v$ver-Portable.zip"
  $zipPath = Join-Path $outDir $zipName
  if (Test-Path -LiteralPath $zipPath) { Remove-Item -LiteralPath $zipPath -Force }
  [System.IO.Compression.ZipFile]::CreateFromDirectory($stage, $zipPath, [System.IO.Compression.CompressionLevel]::Optimal, $false)
  [System.IO.File]::WriteAllText((Join-Path $outDir 'INSTALL.md'), $readme, (New-Object System.Text.UTF8Encoding($false)))
  $zipSha = (Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
  $mdSha = (Get-FileHash -LiteralPath (Join-Path $outDir 'INSTALL.md') -Algorithm SHA256).Hash.ToLowerInvariant()
  [System.IO.File]::WriteAllText((Join-Path $outDir 'SHA256SUMS.txt'), ("$zipSha  $zipName`n$mdSha  INSTALL.md`n"), (New-Object System.Text.UTF8Encoding($false)))

  Remove-Item -LiteralPath $work -Recurse -Force
  $z = Get-Item -LiteralPath $zipPath
  Write-Output ("$key 便携发行包已生成: " + $z.Name + " (" + [Math]::Round($z.Length / 1MB, 2) + " MB)")
}
