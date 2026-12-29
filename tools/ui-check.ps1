# 启动器界面自动化验证：启动真实窗口 → 模拟点击 → PrintWindow 截图 → 记录证据
# 用法（在 启动器 目录）: powershell -NoProfile -ExecutionPolicy Bypass -File tools\ui-check.ps1 -Flow uninstalled
param(
  [string]$Flow = "uninstalled",
  [string]$OutDir = "build\shots"
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
Set-Location -LiteralPath $root
$exe = Join-Path $root '百日逆袭启动器.exe'
$outPath = Join-Path $root $OutDir
if (-not (Test-Path -LiteralPath $outPath)) { New-Item -ItemType Directory -Path $outPath -Force | Out-Null }

Add-Type -AssemblyName System.Drawing
Add-Type @"
using System; using System.Runtime.InteropServices;
public class UiCap {
 [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
 [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);
 [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
 [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr hWnd, out RECT r);
 [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr hwnd);
 [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr ctx);
}
"@
[UiCap]::SetThreadDpiAwarenessContext([IntPtr](-4)) | Out-Null

function Shot([IntPtr]$hwnd, [string]$name) {
  $c = New-Object UiCap+RECT
  [UiCap]::GetClientRect($hwnd, [ref]$c) | Out-Null
  $pw = $c.Right; $ph = $c.Bottom
  $bmp = New-Object System.Drawing.Bitmap $pw, $ph
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $hdc = $g.GetHdc()
  $ok = [UiCap]::PrintWindow($hwnd, $hdc, 2)
  $g.ReleaseHdc($hdc); $g.Dispose()
  $big = Join-Path $outPath ($name + '.png')
  $bmp.Save($big, [System.Drawing.Imaging.ImageFormat]::Png)
  $small = 1120
  $sh = [int]($ph * $small / $pw)
  $b2 = New-Object System.Drawing.Bitmap $small, $sh
  $g2 = [System.Drawing.Graphics]::FromImage($b2)
  $g2.InterpolationMode = 'HighQualityBicubic'
  $g2.DrawImage($bmp, 0, 0, $b2.Width, $b2.Height)
  $g2.Dispose()
  $b2.Save((Join-Path $outPath ($name + '-s.png')), [System.Drawing.Imaging.ImageFormat]::Png)
  $b2.Dispose(); $bmp.Dispose()
  Write-Output ("[shot] " + $name + " " + $pw + "x" + $ph + " ok=" + $ok)
}

function Click([IntPtr]$hwnd, [single]$lx, [single]$ly, [double]$scale) {
  $x = [int][Math]::Round($lx * $scale); $y = [int][Math]::Round($ly * $scale)
  $lp = [IntPtr](($y -shl 16) -bor ($x -band 0xFFFF))
  [UiCap]::PostMessage($hwnd, 0x0200, [IntPtr]0, $lp) | Out-Null
  [UiCap]::PostMessage($hwnd, 0x0201, [IntPtr]1, $lp) | Out-Null
  Start-Sleep -Milliseconds 90
  [UiCap]::PostMessage($hwnd, 0x0202, [IntPtr]0, $lp) | Out-Null
}

function Get-NodeProcs {
  Get-CimInstance Win32_Process -Filter "Name='node.exe'" |
    Where-Object { $_.CommandLine -and $_.CommandLine -match 'BainianNixi\\' } |
    ForEach-Object { "$($_.ProcessId)" }
}

function Get-BrowserProcs {
  Get-Process -Name msedge, chrome, firefox, 360se, QQBrowser, opera -ErrorAction SilentlyContinue |
    ForEach-Object { $_. ProcessName }
}

# 清理历史残留（仅启动器部署目录）
Start-Process -FilePath $exe -ArgumentList '--selftest', (Join-Path $root 'build\cleanup-report.json'), '--cleanup' -Wait -WindowStyle Hidden | Out-Null

if ($Flow -eq 'full') {
  Start-Process -FilePath $exe -ArgumentList '--selftest', (Join-Path $root 'build\selftest-report.json'), '--keep' -Wait -WindowStyle Hidden | Out-Null
}

$proc = Start-Process -FilePath $exe -PassThru
Start-Sleep -Milliseconds 2800
$proc.Refresh()
$hwnd = $proc.MainWindowHandle
$scale = [UiCap]::GetDpiForWindow($hwnd) / 96.0
Write-Output ("[app] pid=" + $proc.Id + " hwnd=" + $hwnd + " scale=" + $scale)

if ($Flow -eq 'uninstalled') {
  Shot $hwnd 'final-1-uninstalled'
  Click $hwnd 161 316 $scale          # 语文「一键安装」
  Start-Sleep -Milliseconds 240
  Shot $hwnd 'final-2-installing'
  Start-Sleep -Milliseconds 1800
  Shot $hwnd 'final-3-installed-stopped'
  Click $hwnd 108 316 $scale          # 语文「启动运行」
  Start-Sleep -Milliseconds 1900
  Shot $hwnd 'final-4-running'
  $before = @(Get-Process chrome, msedge, firefox, browser -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowTitle } | ForEach-Object { $_.ProcessName + ':' + $_.MainWindowTitle })
  Click $hwnd 209 316 $scale          # 语文「开始学习」
  Start-Sleep -Milliseconds 2600
  $after = @(Get-Process chrome, msedge, firefox, browser -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowTitle } | ForEach-Object { $_.ProcessName + ':' + $_.MainWindowTitle })
  Write-Output ("[learn] browser windows before=" + ($before -join ' | ') + " || after=" + ($after -join ' | '))
  Shot $hwnd 'final-5-after-learn'
  Click $hwnd 108 316 $scale          # 语文「停止运行」
  Start-Sleep -Milliseconds 1500
  Shot $hwnd 'final-6-stopped-again'
  Click $hwnd 1038 704 $scale         # 「安装源设置」
  Start-Sleep -Milliseconds 700
  Shot $hwnd 'final-7-settings'
  Click $hwnd 642 618 $scale          # 「取消」
  Start-Sleep -Milliseconds 500
}
elseif ($Flow -eq 'full') {
  Shot $hwnd 'full-1-all-installed'
  Click $hwnd 108 316 $scale          # 语文 启动
  Click $hwnd 374 316 $scale          # 数学 启动
  Click $hwnd 640 316 $scale          # 英语 启动
  Click $hwnd 906 316 $scale          # 物理 启动
  Click $hwnd 640 578 $scale          # 历史 启动
  Click $hwnd 906 578 $scale          # 地理 启动
  Start-Sleep -Milliseconds 3200
  Shot $hwnd 'full-2-running'
  Click $hwnd 1038 704 $scale
  Start-Sleep -Milliseconds 700
  Shot $hwnd 'full-3-settings'
  Click $hwnd 642 618 $scale
  Start-Sleep -Milliseconds 300
}

$nodes = @(Get-NodeProcs)
Write-Output ("[state] launcher alive=" + (-not $proc.HasExited) + " nodePids=" + ($nodes -join ','))
try { $proc.CloseMainWindow() | Out-Null; Start-Sleep -Milliseconds 600 } catch { }
if (-not $proc.HasExited) { Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue }
Write-Output "[done]"
