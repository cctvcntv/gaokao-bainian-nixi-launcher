# 将 8 门学科发行版发布到码云（Gitee）对应仓库
# 用法（在 启动器 目录下）: powershell -NoProfile -ExecutionPolicy Bypass -File tools\publish-gitee-releases.ps1 [-Only math,physics]
# 凭据：通过 git credential fill 从本机凭据管理器读取 gitee.com 令牌，仅内存使用，不落盘、不打印。
param(
  [string[]]$Only = @()
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
Set-Location -LiteralPath $root

$owner = 'my2021eof'
$prevEap = $ErrorActionPreference
$ErrorActionPreference = 'Continue'
$cred = "protocol=https`nhost=gitee.com`n`n" | git credential fill 2>$null
$ErrorActionPreference = $prevEap
$token = ($cred | Where-Object { $_ -like 'password=*' }) -replace '^password=',''
if ([string]::IsNullOrWhiteSpace($token)) { throw '未从 git credential 获取到 gitee.com 令牌' }

$subjects = @(
  @{ Key = 'chinese';   Name = '语文'; En = 'Chinese';   Kind = 'portable' },
  @{ Key = 'math';      Name = '数学'; En = 'Math';      Kind = 'installer' },
  @{ Key = 'english';   Name = '英语'; En = 'English';   Kind = 'portable' },
  @{ Key = 'physics';   Name = '物理'; En = 'Physics';   Kind = 'installer' },
  @{ Key = 'chemistry'; Name = '化学'; En = 'Chemistry'; Kind = 'installer' },
  @{ Key = 'biology';   Name = '生物'; En = 'Biology';   Kind = 'installer' },
  @{ Key = 'history';   Name = '历史'; En = 'History';   Kind = 'portable' },
  @{ Key = 'geography'; Name = '地理'; En = 'Geography'; Kind = 'portable' }
)
$manifestPath = Join-Path $root '源\manifest.json'
if (-not (Test-Path -LiteralPath $manifestPath)) { throw '缺少 源\manifest.json，请先运行 tools\build.ps1' }
$manifest = Get-Content -LiteralPath $manifestPath -Raw -Encoding UTF8 | ConvertFrom-Json
foreach ($s in $subjects) {
  $entry = $manifest.subjects.PSObject.Properties[$s.Key]
  if (-not $entry -or -not $entry.Value) { throw "manifest 缺少学科 $($s.Key)" }
  $s.Version = [string]$entry.Value.version
}

foreach ($s in $subjects) {
  if ($Only.Count -gt 0 -and ($Only -notcontains $s.Key)) { continue }
  $key = $s.Key
  $name = $s.Name
  $ver = $s.Version
  $tag = "v$ver"
  $repo = "gaokao-bainian-nixi-$key"
  $base = "https://gitee.com/api/v5/repos/$owner/$repo"
  $dir = Join-Path $root "build\gitee-release\$key"
  if (-not (Test-Path -LiteralPath $dir)) { throw "缺少发行资产目录: $dir" }

  if ($s.Kind -eq 'installer') {
    $body = @'
## 高考百日逆袭 · __NAME__ __TAG__

Windows 安装包与配套更新资产（与 GitHub 发行版同源，SHA256 一致）。

- 安装包：见下方 .exe 资产，下载后双击按向导安装
- 更新包：update-*.zip / bainian-nixi-*.zip
- 校验清单：SHA256SUMS.txt

启动器「高考百日逆袭启动器」已默认从码云 Releases 检测学科新版本，发现更高版本时会提示下载并静默安装，原有学习数据保留。
'@
  } else {
    $body = @'
## 高考百日逆袭 · __NAME__ __TAG__

免安装便携版（解压即用，内置 Node 运行时与全部依赖）。

- 发行包：BainianNixi-__EN__-__TAG__-Portable.zip
- 使用说明：INSTALL.md
- 校验清单：SHA256SUMS.txt

使用方法：解压到任意目录，双击「百日逆袭.exe」即可自动启动本地服务并打开浏览器。
启动器「高考百日逆袭启动器」已支持检测本学科码云发行版并直接升级便携包（停止服务 → 下载校验 SHA256 → 原地升级，原有 data\app.db、uploads、backups 学习数据保留）。
说明：本学科当前版本以免安装便携包发布，暂未提供独立 exe 安装器；如后续发布 exe 安装包，启动器会优先使用 exe 安装器更新。
'@
  }
  $body = $body.Replace('__NAME__', $name).Replace('__TAG__', $tag).Replace('__EN__', [string]$s.En)

  $relId = $null
  $existingNames = @()
  $list = Invoke-RestMethod -Uri "$base/releases?access_token=$token&per_page=20" -Method Get
  foreach ($r in @($list)) {
    if ($r.tag_name -eq $tag) { $relId = $r.id; break }
  }
  if (-not $relId) {
    $payload = @{
      access_token = $token
      tag_name = $tag
      name = "$tag · 高考百日逆袭（$name）"
      body = $body
      target_commitish = 'main'
      prerelease = $false
    } | ConvertTo-Json -Depth 4
    $rel = Invoke-RestMethod -Uri "$base/releases" -Method Post -ContentType 'application/json; charset=utf-8' -Body ([System.Text.Encoding]::UTF8.GetBytes($payload)) -TimeoutSec 120
    $relId = $rel.id
    Write-Output "[$key] 已创建发行版 $tag id=$relId"
  } else {
    Write-Output "[$key] 发行版 $tag 已存在 id=$relId"
    try {
      $detail = Invoke-RestMethod -Uri "$base/releases/$relId?access_token=$token" -Method Get -TimeoutSec 60
      $existingNames = @($detail.assets | ForEach-Object { $_.name })
    } catch { }
  }

  $files = Get-ChildItem -LiteralPath $dir -File | Where-Object { $_.Name -ne 'SHA256SUMS.txt' } | Sort-Object Name
  $sums = Join-Path $dir 'SHA256SUMS.txt'
  if (Test-Path -LiteralPath $sums) { $files = @($files) + @(Get-Item -LiteralPath $sums) }
  foreach ($f in $files) {
    if ($existingNames -contains $f.Name) {
      Write-Output "[$key] 跳过已存在资产 $($f.Name)"
      continue
    }
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $resp = Invoke-RestMethod -Uri "$base/releases/$relId/attach_files?access_token=$token" -Method Post -Form @{ release_id = [string]$relId; file = $f } -TimeoutSec 900
    $sw.Stop()
    Write-Output ("[$key] 已上传 {0} ({1} bytes, {2} ms) -> {3}" -f $resp.name, $resp.size, $sw.ElapsedMilliseconds, $resp.browser_download_url)
  }
}
Write-Output '全部学科发行版发布完成。'
