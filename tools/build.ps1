# 高考百日逆袭 · 学习启动器 构建脚本
# 用法（在 启动器 目录下）: powershell -NoProfile -ExecutionPolicy Bypass -File tools\build.ps1
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
Set-Location -LiteralPath $root

$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $csc)) { $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
if (-not (Test-Path -LiteralPath $csc)) { throw 'csc.exe (.NET Framework 4.x) not found' }

# 1) 运行时 Node.js（从系统 Node 复制，随启动器分发，学科服务共用）
$runtimeDir = Join-Path $root 'runtime'
$runtimeNode = Join-Path $runtimeDir 'node.exe'
$nodeCmd = Get-Command node -ErrorAction SilentlyContinue
if (-not $nodeCmd) { throw '未找到 node.exe，请先安装 Node.js 或将其加入 PATH' }
$nodeSrc = $nodeCmd.Source
if (-not (Test-Path -LiteralPath $runtimeNode) -or ((Get-Item -LiteralPath $runtimeNode).Length -ne (Get-Item -LiteralPath $nodeSrc).Length)) {
  New-Item -ItemType Directory -Path $runtimeDir -Force | Out-Null
  Copy-Item -LiteralPath $nodeSrc -Destination $runtimeNode -Force
  Write-Output ("runtime node.exe 已更新: " + $nodeSrc)
}

# 1.1) Windows 7 兼容补丁：改写 node.exe 导入表中的 Windows 8+ API（详见 tools\patch-node-win7.cs）
New-Item -ItemType Directory -Path (Join-Path $root 'build') -Force | Out-Null
$patchExe = Join-Path $root 'build\patch-node-win7.exe'
& $csc /nologo /codepage:65001 "/out:$patchExe" (Join-Path $root 'tools\patch-node-win7.cs')
if ($LASTEXITCODE -ne 0) { throw "编译 node.exe Win7 兼容补丁工具失败，exit=$LASTEXITCODE" }
& $patchExe $runtimeNode
if ($LASTEXITCODE -ne 0) { throw "node.exe Win7 兼容补丁失败，exit=$LASTEXITCODE" }

# 2) 运行时依赖（express + multer，供离线包内置）
$deps = Join-Path $root 'build\deps\node_modules'
if (-not (Test-Path -LiteralPath $deps)) {
  $depDir = Join-Path $root 'build\deps'
  New-Item -ItemType Directory -Path $depDir -Force | Out-Null
  Set-Content -LiteralPath (Join-Path $depDir 'package.json') -Encoding UTF8 -Value '{"name":"bn-runtime-deps","private":true,"dependencies":{"express":"4.21.2","multer":"1.4.5-lts.1"}}'
  Push-Location -LiteralPath $depDir
  try { & npm.cmd install --omit=dev --no-audit --no-fund --no-package-lock | Out-Host } finally { Pop-Location }
  if (-not (Test-Path -LiteralPath $deps)) { throw '运行时依赖安装失败' }
}

# 3) 重新打包 7 门学科离线安装包与 manifest
& node --no-warnings tools\pack-sources.mjs
if ($LASTEXITCODE -ne 0) { throw "打包安装源失败，exit=$LASTEXITCODE" }

# 4) 生成应用图标
& powershell.exe -NoProfile -ExecutionPolicy Bypass -File tools\make-icon.ps1 -Out build\app.ico
if ($LASTEXITCODE -ne 0) { throw "生成图标失败，exit=$LASTEXITCODE" }

# 5) 编译启动器
$outExe = Join-Path $root '百日逆袭启动器.exe'
$sources = Get-ChildItem -LiteralPath (Join-Path $root 'src') -Filter '*.cs' | ForEach-Object { $_.FullName }
$refs = @(
  'System.dll', 'System.Core.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll',
  'System.Web.Extensions.dll', 'System.Management.dll',
  'System.IO.Compression.dll', 'System.IO.Compression.FileSystem.dll'
)
$cscArgs = @(
  '/nologo', '/target:winexe', '/codepage:65001', '/optimize+', '/platform:anycpu',
  "/out:$outExe",
  "/win32icon:$(Join-Path $root 'build\app.ico')",
  "/win32manifest:$(Join-Path $root 'assets\app.manifest')"
)
foreach ($r in $refs) { $cscArgs += "/r:$r" }
$cscArgs += $sources
& $csc @cscArgs
if ($LASTEXITCODE -ne 0) { throw "编译失败，exit=$LASTEXITCODE" }

# 6) 编译自测用模拟更新安装程序（仅用于更新流程自动化验证）
$mockDir = Join-Path $root 'build\mock'
New-Item -ItemType Directory -Path $mockDir -Force | Out-Null
$mockExe = Join-Path $mockDir 'mock-subject-installer.exe'
& $csc @('/nologo', '/target:winexe', '/codepage:65001', "/out:$mockExe", (Join-Path $root 'tools\mock-installer.cs'))
if ($LASTEXITCODE -ne 0) { throw "编译模拟更新安装程序失败，exit=$LASTEXITCODE" }

$exe = Get-Item -LiteralPath $outExe
Write-Output ("构建完成: " + $exe.FullName + "  (" + [Math]::Round($exe.Length / 1KB, 1) + " KB)")
Get-ChildItem -LiteralPath (Join-Path $root '源') | Select-Object Name, Length | Format-Table -AutoSize | Out-String -Width 120
