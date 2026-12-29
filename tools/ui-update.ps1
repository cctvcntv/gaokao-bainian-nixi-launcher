# 界面自动化验证：启动检查新版本弹窗 → 全部更新 → 版本号更新（需先配置 updateFeed 指向 build\mock\feed.json 并已有安装的学科）
param(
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
public class UpdCap {
 [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
 [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);
 [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
 [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr hWnd, out RECT r);
 [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr hwnd);
 [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr ctx);
}
"@
[UpdCap]::SetThreadDpiAwarenessContext([IntPtr](-4)) | Out-Null

function Shot([IntPtr]$hwnd, [string]$name) {
  $c = New-Object UpdCap+RECT
  [UpdCap]::GetClientRect($hwnd, [ref]$c) | Out-Null
  $pw = $c.Right; $ph = $c.Bottom
  $bmp = New-Object System.Drawing.Bitmap $pw, $ph
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $hdc = $g.GetHdc()
  $ok = [UpdCap]::PrintWindow($hwnd, $hdc, 2)
  $g.ReleaseHdc($hdc); $g.Dispose()
  $bmp.Save((Join-Path $outPath ($name + '.png')), [System.Drawing.Imaging.ImageFormat]::Png)
  $sh = [int]($ph * 1120 / $pw)
  $b2 = New-Object System.Drawing.Bitmap 1120, $sh
  $g2 = [System.Drawing.Graphics]::FromImage($b2)
  $g2.InterpolationMode = 'HighQualityBicubic'
  $g2.DrawImage($bmp, 0, 0, $b2.Width, $b2.Height)
  $g2.Dispose()
  $b2.Save((Join-Path $outPath ($name + '-s.png')), [System.Drawing.Imaging.ImageFormat]::Png)
  $b2.Dispose(); $bmp.Dispose()
  Write-Output ("[shot] " + $name + " " + $pw + "x" + $ph + " ok=" + $ok)
}

function ClickL([IntPtr]$hwnd, [single]$lx, [single]$ly, [double]$scale) {
  $x = [int][Math]::Round($lx * $scale); $y = [int][Math]::Round($ly * $scale)
  $lp = [IntPtr](($y -shl 16) -bor ($x -band 0xFFFF))
  [UpdCap]::PostMessage($hwnd, 0x0200, [IntPtr]0, $lp) | Out-Null
  [UpdCap]::PostMessage($hwnd, 0x0201, [IntPtr]1, $lp) | Out-Null
  Start-Sleep -Milliseconds 90
  [UpdCap]::PostMessage($hwnd, 0x0202, [IntPtr]0, $lp) | Out-Null
}

$proc = Start-Process -FilePath $exe -PassThru
Start-Sleep -Milliseconds 3200
$proc.Refresh()
$hwnd = $proc.MainWindowHandle
if ($hwnd -eq [IntPtr]::Zero) { throw '启动器窗口未出现' }
$scale = [UpdCap]::GetDpiForWindow($hwnd) / 96.0
Write-Output ("[app] pid=" + $proc.Id + " hwnd=" + $hwnd + " scale=" + $scale)
Shot $hwnd 'update-1-modal'
ClickL $hwnd 807 496 $scale      # 全部更新（3 条更新时按钮中心）
Start-Sleep -Milliseconds 160
Shot $hwnd 'update-2-progress'
Start-Sleep -Milliseconds 2200
Shot $hwnd 'update-3-done'
ClickL $hwnd 807 496 $scale      # 完成
Start-Sleep -Milliseconds 500
Shot $hwnd 'update-4-cards'
try { $proc.CloseMainWindow() | Out-Null; Start-Sleep -Milliseconds 500 } catch { }
if (-not $proc.HasExited) { Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue }
Write-Output '[done]'
