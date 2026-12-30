# 构建「高考百日逆袭 · 全套安装包」：内置启动器、Node 运行时、8 门学科离线包与卸载程序
# 用法（在 启动器 目录）: powershell -NoProfile -ExecutionPolicy Bypass -File tools\build-full-installer.ps1
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
Set-Location -LiteralPath $root

$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $csc)) { $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
if (-not (Test-Path -LiteralPath $csc)) { throw 'csc.exe (.NET Framework 4.x) not found' }

# 1) 构建启动器本体、离线源与自测辅助
Write-Output '[suite] 构建启动器与学科离线包…'
& powershell.exe -NoProfile -ExecutionPolicy Bypass -File tools\build.ps1 | Out-Host
if ($LASTEXITCODE -ne 0) { throw "构建启动器失败，exit=$LASTEXITCODE" }

$suiteWork = Join-Path $root 'build\suite'
if (Test-Path -LiteralPath $suiteWork) { [System.IO.Directory]::Delete($suiteWork, $true) }
$payloadDir = Join-Path $suiteWork 'payload'
$launcherStage = Join-Path $payloadDir 'launcher'
$unStage = Join-Path $payloadDir 'uninstaller'
$srcStageDir = Join-Path $launcherStage '源'
New-Item -ItemType Directory -Path $srcStageDir -Force | Out-Null
New-Item -ItemType Directory -Path (Join-Path $launcherStage 'runtime') -Force | Out-Null
New-Item -ItemType Directory -Path $unStage -Force | Out-Null

# 2) 编译卸载程序
$unExe = Join-Path $unStage '卸载.exe'
& $csc @(
  '/nologo', '/target:winexe', '/codepage:65001', '/optimize+', '/platform:anycpu',
  "/out:$unExe",
  "/win32icon:$(Join-Path $root 'build\app.ico')",
  "/win32manifest:$(Join-Path $root 'assets\app.manifest')",
  '/r:System.dll', '/r:System.Core.dll', '/r:System.Windows.Forms.dll', '/r:System.Management.dll', '/r:System.Web.Extensions.dll',
  (Join-Path $root 'installer\Uninstaller.cs')
)
if ($LASTEXITCODE -ne 0) { throw "编译卸载程序失败，exit=$LASTEXITCODE" }

# 3) 组装安装载荷
Copy-Item -LiteralPath (Join-Path $root '百日逆袭启动器.exe') -Destination (Join-Path $launcherStage '百日逆袭启动器.exe') -Force
Copy-Item -LiteralPath (Join-Path $root 'README.md') -Destination (Join-Path $launcherStage 'README.md') -Force
Copy-Item -LiteralPath (Join-Path $root 'runtime\node.exe') -Destination (Join-Path $launcherStage 'runtime\node.exe') -Force
Copy-Item -Path (Join-Path $root '源\*') -Destination $srcStageDir -Force

$payloadZip = Join-Path $suiteWork 'payload.zip'
& tar -a -cf $payloadZip -C $payloadDir launcher uninstaller
if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $payloadZip)) { throw '打包安装载荷失败' }
Write-Output ("[suite] payload.zip 大小: " + [Math]::Round((Get-Item -LiteralPath $payloadZip).Length / 1MB, 2) + " MB")

# 4) 编译全套安装程序（嵌入载荷与学科清单）
$outDir = Join-Path (Split-Path -Parent $root) '安装包'
if (-not (Test-Path -LiteralPath $outDir)) { New-Item -ItemType Directory -Path $outDir -Force | Out-Null }
$suiteVersion = '1.2.0'
$suiteName = "高考百日逆袭·全套安装包-v$suiteVersion.exe"
$outExe = Join-Path $outDir $suiteName
if (Test-Path -LiteralPath $outExe) { Remove-Item -LiteralPath $outExe -Force }

$installerRefs = @(
  'System.dll', 'System.Core.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll',
  'System.Web.Extensions.dll', 'System.Management.dll',
  'System.IO.Compression.dll', 'System.IO.Compression.FileSystem.dll', 'Microsoft.CSharp.dll'
)
$installerSources = @(
  (Join-Path $root 'src\Theme.cs'),
  (Join-Path $root 'src\NativeMethods.cs'),
  (Join-Path $root 'installer\FullInstaller.cs'),
  (Join-Path $root 'installer\InstallerForm.cs')
)
$cscArgs = @(
  '/nologo', '/target:winexe', '/codepage:65001', '/optimize+', '/platform:anycpu',
  "/out:$outExe",
  "/win32icon:$(Join-Path $root 'build\app.ico')",
  "/win32manifest:$(Join-Path $root 'assets\app.manifest')",
  "/resource:$payloadZip,payload.zip",
  "/resource:$(Join-Path $root '源\manifest.json'),suite-manifest.json"
)
foreach ($r in $installerRefs) { $cscArgs += "/r:$r" }
$cscArgs += $installerSources
& $csc @cscArgs
if ($LASTEXITCODE -ne 0) { throw "编译全套安装程序失败，exit=$LASTEXITCODE" }

$exe = Get-Item -LiteralPath $outExe
$sha = (Get-FileHash -LiteralPath $outExe -Algorithm SHA256).Hash.ToLowerInvariant()
$sizeMB = [Math]::Round($exe.Length / 1MB, 2)
[System.IO.File]::WriteAllText((Join-Path $outDir 'SHA256SUMS-全套.txt'), ("$sha  $suiteName`n"), (New-Object System.Text.UTF8Encoding($false)))
Write-Output ("[suite] 全套安装包: " + $exe.FullName)
Write-Output ("[suite] 大小: $sizeMB MB")
Write-Output ("[suite] SHA256: $sha")
