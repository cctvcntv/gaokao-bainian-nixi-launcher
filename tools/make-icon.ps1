# 生成应用图标（多尺寸 ICO：圆角渐变绿底 + 白色「百」字 + 暖黄四角星）
# 用法: powershell -NoProfile -ExecutionPolicy Bypass -File tools\make-icon.ps1 -Out build\app.ico
param(
  [string]$Out = "build\app.ico"
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$outPath = [System.IO.Path]::GetFullPath((Join-Path (Get-Location) $Out))
$outDir = Split-Path -Parent $outPath
if (-not (Test-Path -LiteralPath $outDir)) { New-Item -ItemType Directory -Path $outDir -Force | Out-Null }

$sizes = @(16, 24, 32, 48, 64, 128, 256)
$pngList = New-Object System.Collections.Generic.List[byte[]]

foreach ($s in $sizes) {
  $bmp = New-Object System.Drawing.Bitmap ([int]$s), ([int]$s)
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
  $g.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::AntiAliasGridFit
  $g.Clear([System.Drawing.Color]::Transparent)

  $radius = [single]($s * 0.23)
  $d = $radius * 2
  $path = New-Object System.Drawing.Drawing2D.GraphicsPath
  $path.AddArc(0, 0, $d, $d, 180, 90)
  $path.AddArc($s - $d, 0, $d, $d, 270, 90)
  $path.AddArc($s - $d, $s - $d, $d, $d, 0, 90)
  $path.AddArc(0, $s - $d, $d, $d, 90, 90)
  $path.CloseFigure()

  $c1 = [System.Drawing.Color]::FromArgb(255, 38, 150, 99)
  $c2 = [System.Drawing.Color]::FromArgb(255, 109, 216, 161)
  $brush = New-Object System.Drawing.Drawing2D.LinearGradientBrush (New-Object System.Drawing.PointF(0, 0)), (New-Object System.Drawing.PointF($s, $s)), $c1, $c2
  $g.FillPath($brush, $path)

  # 顶部柔和高光
  $hl = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(30, 255, 255, 255))
  $g.FillEllipse($hl, [single]($s * 0.10), [single](-$s * 0.28), [single]($s * 0.95), [single]($s * 0.86))

  # 白色「百」字
  $fontPx = [single]($s * 0.56)
  if ($s -le 24) { $fontPx = [single]($s * 0.64) }
  $font = New-Object System.Drawing.Font('Microsoft YaHei UI', $fontPx, [System.Drawing.FontStyle]::Bold, [System.Drawing.GraphicsUnit]::Pixel)
  $sf = New-Object System.Drawing.StringFormat
  $sf.Alignment = [System.Drawing.StringAlignment]::Center
  $sf.LineAlignment = [System.Drawing.StringAlignment]::Center
  $textRect = New-Object System.Drawing.RectangleF 0, ([single]($s * 0.045)), $s, $s
  $g.DrawString('百', $font, [System.Drawing.Brushes]::White, $textRect, $sf)

  # 暖黄四角星
  if ($s -ge 24) {
    $sb = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 255, 209, 102))
    $cx = [single]($s * 0.80); $cy = [single]($s * 0.20); $rr = [single]($s * 0.11); $ri = [single]($rr * 0.3)
    $pts = @(
      (New-Object System.Drawing.PointF($cx, ($cy - $rr))),
      (New-Object System.Drawing.PointF(($cx + $ri), ($cy - $ri))),
      (New-Object System.Drawing.PointF(($cx + $rr), $cy)),
      (New-Object System.Drawing.PointF(($cx + $ri), ($cy + $ri))),
      (New-Object System.Drawing.PointF($cx, ($cy + $rr))),
      (New-Object System.Drawing.PointF(($cx - $ri), ($cy + $ri))),
      (New-Object System.Drawing.PointF(($cx - $rr), $cy)),
      (New-Object System.Drawing.PointF(($cx - $ri), ($cy - $ri)))
    )
    $g.FillPolygon($sb, [System.Drawing.PointF[]]$pts)
  }

  $ms = New-Object System.IO.MemoryStream
  $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
  $pngList.Add($ms.ToArray())
  $ms.Dispose(); $g.Dispose(); $bmp.Dispose(); $path.Dispose(); $brush.Dispose(); $font.Dispose()
}

# 写入多尺寸 ICO（各尺寸使用 PNG 压缩数据）
$bin = New-Object System.IO.MemoryStream
$bw = New-Object System.IO.BinaryWriter($bin)
$bw.Write([uint16]0)          # reserved
$bw.Write([uint16]1)          # type: icon
$bw.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
  $s = $sizes[$i]
  $bw.Write([byte]($(if ($s -ge 256) { 0 } else { $s })))
  $bw.Write([byte]($(if ($s -ge 256) { 0 } else { $s })))
  $bw.Write([byte]0)   # color count
  $bw.Write([byte]0)   # reserved
  $bw.Write([uint16]1) # planes
  $bw.Write([uint16]32) # bit count
  $bw.Write([uint32]$pngList[$i].Length)
  $bw.Write([uint32]$offset)
  $offset += $pngList[$i].Length
}
foreach ($png in $pngList) { $bw.Write($png) }
$bw.Flush()
[System.IO.File]::WriteAllBytes($outPath, $bin.ToArray())
$bw.Dispose(); $bin.Dispose()
Write-Output ("icon generated: " + $outPath + " (" + (Get-Item -LiteralPath $outPath).Length + " bytes)")
