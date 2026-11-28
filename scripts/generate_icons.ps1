$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$root = Resolve-Path (Join-Path $PSScriptRoot '..')
$iconsDir = Join-Path $root 'assets\icons'
$extDir = Join-Path $iconsDir 'ext'
New-Item -ItemType Directory -Force -Path $iconsDir, $extDir | Out-Null

function New-RoundedRectPath([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    $path.AddArc($x, $y, $d, $d, 180, 90)
    $path.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $path.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $path.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    return $path
}

function Save-BitmapsAsIco([string]$outPath, [int[]]$sizes, [scriptblock]$drawFn) {
    $pngList = New-Object System.Collections.Generic.List[byte[]]
    foreach ($sz in $sizes) {
        $b = & $drawFn $sz
        $ms = New-Object System.IO.MemoryStream
        $b.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
        $pngList.Add($ms.ToArray())
        $ms.Dispose(); $b.Dispose()
    }

    $fs = [System.IO.File]::Create($outPath)
    $bw = New-Object System.IO.BinaryWriter($fs)
    $bw.Write([uint16]0)
    $bw.Write([uint16]1)
    $bw.Write([uint16]$sizes.Count)
    $offset = 6 + 16 * $sizes.Count
    for ($i = 0; $i -lt $sizes.Count; $i++) {
        $sz = $sizes[$i]
        $bytes = $pngList[$i]
        $bw.Write([byte]($(if ($sz -eq 256) { 0 } else { $sz })))
        $bw.Write([byte]($(if ($sz -eq 256) { 0 } else { $sz })))
        $bw.Write([byte]0); $bw.Write([byte]0)
        $bw.Write([uint16]1); $bw.Write([uint16]32)
        $bw.Write([uint32]$bytes.Length)
        $bw.Write([uint32]$offset)
        $offset += $bytes.Length
    }
    foreach ($bytes in $pngList) { $bw.Write($bytes) }
    $bw.Dispose(); $fs.Dispose()
}

# 1. Main FPlayer App Icon (Dark Fluent rounded tile + Violet play triangle)
function New-AppIconBitmap([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.Clear([System.Drawing.Color]::Transparent)

    $pad = [float]($size * 0.06)
    $w = [float]($size - $pad * 2)
    $rad = [float]($size * 0.22)

    $bgPath = New-RoundedRectPath $pad $pad $w $w $rad
    $bgBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        [System.Drawing.PointF]::new($pad, $pad),
        [System.Drawing.PointF]::new($size - $pad, $size - $pad),
        [System.Drawing.Color]::FromArgb(255, 44, 42, 54),
        [System.Drawing.Color]::FromArgb(255, 24, 24, 30))
    $borderPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 196, 181, 253), [Math]::Max(1.0, $size * 0.035))
    $g.FillPath($bgBrush, $bgPath)
    $g.DrawPath($borderPen, $bgPath)

    # Play triangle centered with slight optical right offset
    $pts = [System.Drawing.PointF[]]@(
        [System.Drawing.PointF]::new($size * 0.37, $size * 0.27),
        [System.Drawing.PointF]::new($size * 0.74, $size * 0.50),
        [System.Drawing.PointF]::new($size * 0.37, $size * 0.73)
    )
    $triBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 196, 181, 253))
    $g.FillPolygon($triBrush, $pts)

    $g.Dispose(); $bgPath.Dispose(); $bgBrush.Dispose(); $borderPen.Dispose(); $triBrush.Dispose()
    return $bmp
}

# 2. Per-extension media icon (video = play badge top, audio = soundwave bars top)
function New-MediaExtBitmap([int]$size, [string]$label, [string]$kind, [System.Drawing.Color]$accent, [System.Drawing.Color]$textColor) {
    $bmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::AntiAliasGridFit
    $g.Clear([System.Drawing.Color]::Transparent)

    $padX = [float]($size * 0.12)
    $padY = [float]($size * 0.06)
    $docW = [float]($size - $padX * 2)
    $docH = [float]($size - $padY * 2)
    $rad  = [float]($size * 0.14)

    $docPath = New-RoundedRectPath $padX $padY $docW $docH $rad
    $bgBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 38, 38, 42))
    $borderPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 82, 82, 92), [Math]::Max(1.0, $size * 0.035))
    $g.FillPath($bgBrush, $docPath)
    $g.DrawPath($borderPen, $docPath)

    if ($size -ge 32) {
        $symBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(215, $accent.R, $accent.G, $accent.B))
        if ($kind -eq 'video') {
            $pts = [System.Drawing.PointF[]]@(
                [System.Drawing.PointF]::new($size * 0.43, $padY + $size * 0.12),
                [System.Drawing.PointF]::new($size * 0.62, $padY + $size * 0.24),
                [System.Drawing.PointF]::new($size * 0.43, $padY + $size * 0.36)
            )
            $g.FillPolygon($symBrush, $pts)
        }
        else {
            # Audio equalizer bars
            $barW = [float]($size * 0.055)
            $heights = @(0.12, 0.24, 0.18, 0.26, 0.14)
            $startX = [float]($size * 0.30)
            $baseY = [float]($padY + $size * 0.37)
            for ($i = 0; $i -lt $heights.Length; $i++) {
                $bh = [float]($size * $heights[$i])
                $bx = [float]($startX + $i * ($size * 0.088))
                $g.FillRectangle($symBrush, $bx, $baseY - $bh, $barW, $bh)
            }
        }
        $symBrush.Dispose()
    }

    $barX = [float]($size * 0.05)
    $barW = [float]($size * 0.90)
    $barH = [float]($size * 0.40)
    $barY = [float]($size * 0.50)
    $barRad = [float]($size * 0.10)

    $barPath = New-RoundedRectPath $barX $barY $barW $barH $barRad
    $barBrush = New-Object System.Drawing.SolidBrush($accent)
    $g.FillPath($barBrush, $barPath)

    $scale = if ($label.Length -ge 4) { 0.20 } elseif ($label.Length -eq 3) { 0.25 } else { 0.29 }
    $fontSize = [float][Math]::Max(6.5, $size * $scale)
    $font = New-Object System.Drawing.Font("Segoe UI", $fontSize, [System.Drawing.FontStyle]::Bold, [System.Drawing.GraphicsUnit]::Pixel)
    $txtBrush = New-Object System.Drawing.SolidBrush($textColor)
    $sf = New-Object System.Drawing.StringFormat
    $sf.Alignment = [System.Drawing.StringAlignment]::Center
    $sf.LineAlignment = [System.Drawing.StringAlignment]::Center
    $txtRect = New-Object System.Drawing.RectangleF($barX, [float]($barY + $size * 0.015), $barW, $barH)
    $g.DrawString($label, $font, $txtBrush, $txtRect, $sf)

    $g.Dispose(); $docPath.Dispose(); $bgBrush.Dispose(); $borderPen.Dispose()
    $barPath.Dispose(); $barBrush.Dispose(); $font.Dispose(); $txtBrush.Dispose(); $sf.Dispose()
    return $bmp
}

$sizes = @(256, 64, 48, 32, 16)
Save-BitmapsAsIco (Join-Path $iconsDir 'fplayer.ico') $sizes { param($s) New-AppIconBitmap $s }

$darkTxt  = [System.Drawing.Color]::FromArgb(255, 18, 18, 22)
$lightTxt = [System.Drawing.Color]::FromArgb(255, 255, 255, 255)

$specs = @(
    # Video formats
    @{ ext='mp4';  label='MP4';  kind='video'; color=[System.Drawing.Color]::FromArgb(255, 196, 181, 253); txt=$darkTxt },
    @{ ext='mkv';  label='MKV';  kind='video'; color=[System.Drawing.Color]::FromArgb(255, 108, 203, 95);  txt=$darkTxt },
    @{ ext='avi';  label='AVI';  kind='video'; color=[System.Drawing.Color]::FromArgb(255, 251, 146, 60);  txt=$darkTxt },
    @{ ext='mov';  label='MOV';  kind='video'; color=[System.Drawing.Color]::FromArgb(255, 56, 189, 248);  txt=$darkTxt },
    @{ ext='webm'; label='WEBM'; kind='video'; color=[System.Drawing.Color]::FromArgb(255, 45, 212, 191);  txt=$darkTxt },
    @{ ext='wmv';  label='WMV';  kind='video'; color=[System.Drawing.Color]::FromArgb(255, 34, 211, 238);  txt=$darkTxt },
    @{ ext='ts';   label='TS';   kind='video'; color=[System.Drawing.Color]::FromArgb(255, 129, 140, 248); txt=$lightTxt },
    @{ ext='m4v';  label='M4V';  kind='video'; color=[System.Drawing.Color]::FromArgb(255, 167, 139, 250); txt=$darkTxt },
    @{ ext='flv';  label='FLV';  kind='video'; color=[System.Drawing.Color]::FromArgb(255, 250, 204, 21);  txt=$darkTxt },
    @{ ext='mpg';  label='MPG';  kind='video'; color=[System.Drawing.Color]::FromArgb(255, 148, 163, 184); txt=$darkTxt },
    # Audio formats
    @{ ext='mp3';  label='MP3';  kind='audio'; color=[System.Drawing.Color]::FromArgb(255, 244, 114, 182); txt=$darkTxt },
    @{ ext='flac'; label='FLAC'; kind='audio'; color=[System.Drawing.Color]::FromArgb(255, 52, 211, 153);  txt=$darkTxt },
    @{ ext='wav';  label='WAV';  kind='audio'; color=[System.Drawing.Color]::FromArgb(255, 253, 224, 71);  txt=$darkTxt },
    @{ ext='aac';  label='AAC';  kind='audio'; color=[System.Drawing.Color]::FromArgb(255, 251, 113, 133); txt=$darkTxt },
    @{ ext='ogg';  label='OGG';  kind='audio'; color=[System.Drawing.Color]::FromArgb(255, 163, 230, 53);  txt=$darkTxt },
    @{ ext='m4a';  label='M4A';  kind='audio'; color=[System.Drawing.Color]::FromArgb(255, 232, 121, 249); txt=$darkTxt },
    @{ ext='opus'; label='OPUS'; kind='audio'; color=[System.Drawing.Color]::FromArgb(255, 192, 132, 252); txt=$darkTxt },
    @{ ext='wma';  label='WMA';  kind='audio'; color=[System.Drawing.Color]::FromArgb(255, 96, 165, 250);  txt=$darkTxt }
)

foreach ($s in $specs) {
    $path = Join-Path $extDir "$($s.ext).ico"
    Save-BitmapsAsIco $path $sizes { param($sz) New-MediaExtBitmap $sz $s.label $s.kind $s.color $s.txt }
}

Write-Host "Generated app icon + $($specs.Count) extension icons."
Get-ChildItem $iconsDir -Recurse -File | Measure-Object | Select-Object Count
