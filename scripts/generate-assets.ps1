# Generates the sKTG icon (multi-size .ico + PNG previews) using System.Drawing.
# Usage: powershell -ExecutionPolicy Bypass -File scripts\generate-assets.ps1
param(
    [string]$OutDir = (Join-Path $PSScriptRoot '..\assets')
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

function New-RoundedRectPath([single]$x, [single]$y, [single]$w, [single]$h, [single]$r) {
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = [single]($r * 2)
    if ($d -gt $w) { $d = $w }
    if ($d -gt $h) { $d = $h }
    $path.AddArc($x, $y, $d, $d, 180, 90)
    $path.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $path.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $path.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    return $path
}

function New-EllipsePolygonPath([single]$cx, [single]$cy, [single]$rx, [single]$ry, [single]$angleDeg) {
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $pts = New-Object 'System.Collections.Generic.List[System.Drawing.PointF]'
    $a = $angleDeg * [Math]::PI / 180.0
    $cos = [Math]::Cos($a); $sin = [Math]::Sin($a)
    for ($i = 0; $i -lt 48; $i++) {
        $t = 2 * [Math]::PI * $i / 48.0
        $x = $rx * [Math]::Cos($t); $y = $ry * [Math]::Sin($t)
        $px = $cx + $x * $cos - $y * $sin
        $py = $cy + $x * $sin + $y * $cos
        $pts.Add((New-Object System.Drawing.PointF([single]$px, [single]$py)))
    }
    $path.AddPolygon($pts.ToArray())
    return $path
}

function New-IconMaster {
    $size = 256
    $bmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)

    # Rounded-square background with violet gradient
    $bg = New-RoundedRectPath 8 8 240 240 56
    $grad = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        (New-Object System.Drawing.PointF(28, 8)), (New-Object System.Drawing.PointF(228, 248)),
        [System.Drawing.Color]::FromArgb(255, 138, 122, 255), [System.Drawing.Color]::FromArgb(255, 70, 52, 212))
    $grad.WrapMode = [System.Drawing.Drawing2D.WrapMode]::TileFlipXY
    $g.FillPath($grad, $bg)

    # Subtle inner border
    $borderPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(64, 255, 255, 255), 3)
    $g.DrawPath($borderPen, $bg)

    # Gamepad silhouette = capsule body + two tilted grips
    $capsule = New-RoundedRectPath 42 82 172 86 43
    $gripL = New-EllipsePolygonPath 74 176 27 50 16
    $gripR = New-EllipsePolygonPath 182 176 27 50 -16

    $region = New-Object System.Drawing.Region($capsule)
    $region.Union($gripL)
    $region.Union($gripR)

    # Cut-outs: D-pad plus and four face buttons
    $cut = New-Object System.Drawing.Drawing2D.GraphicsPath([System.Drawing.Drawing2D.FillMode]::Winding)
    $cut.AddPath((New-RoundedRectPath 61 124 38 11 5), $false)
    $cut.AddPath((New-RoundedRectPath 74.5 110.5 11 38 5), $false)
    $cut.AddEllipse(158, 111, 16, 16)
    $cut.AddEllipse(158, 141, 16, 16)
    $cut.AddEllipse(143, 126, 16, 16)
    $cut.AddEllipse(173, 126, 16, 16)
    $region.Exclude($cut)

    $g.SetClip($region, [System.Drawing.Drawing2D.CombineMode]::Replace)
    $white = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        (New-Object System.Drawing.PointF(0, 82)), (New-Object System.Drawing.PointF(0, 226)),
        [System.Drawing.Color]::FromArgb(255, 255, 255, 255), [System.Drawing.Color]::FromArgb(255, 230, 227, 255))
    $white.WrapMode = [System.Drawing.Drawing2D.WrapMode]::TileFlipY
    $g.FillPath($white, $capsule)
    $g.FillPath($white, $gripL)
    $g.FillPath($white, $gripR)
    $g.ResetClip()

    $g.Dispose()
    $bg.Dispose(); $grad.Dispose(); $borderPen.Dispose()
    $capsule.Dispose(); $gripL.Dispose(); $gripR.Dispose(); $cut.Dispose(); $region.Dispose(); $white.Dispose()
    return $bmp
}
function Resize-Bitmap($source, [int]$size) {
    $dst = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($dst)
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
    $g.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)
    $attr = New-Object System.Drawing.Imaging.ImageAttributes
    $attr.SetWrapMode([System.Drawing.Drawing2D.WrapMode]::TileFlipXY)
    $g.DrawImage($source, (New-Object System.Drawing.Rectangle(0, 0, $size, $size)), 0, 0, $source.Width, $source.Height, [System.Drawing.GraphicsUnit]::Pixel, $attr)
    $g.Dispose(); $attr.Dispose()
    return $dst
}

function Get-PngBytes($bitmap) {
    $ms = New-Object System.IO.MemoryStream
    $bitmap.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bytes = $ms.ToArray()
    $ms.Dispose()
    return $bytes
}

function Get-DibBytes($bitmap) {
    $w = $bitmap.Width; $h = $bitmap.Height
    $rect = New-Object System.Drawing.Rectangle(0, 0, $w, $h)
    $data = $bitmap.LockBits($rect, [System.Drawing.Imaging.ImageLockMode]::ReadOnly, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $stride = $data.Stride
    $pixels = New-Object byte[] ($stride * $h)
    [System.Runtime.InteropServices.Marshal]::Copy($data.Scan0, $pixels, 0, $pixels.Length)
    $bitmap.UnlockBits($data)

    $maskStride = [int]([Math]::Floor(($w + 31) / 32) * 4)
    $mask = New-Object byte[] ($maskStride * $h)
    $ms = New-Object System.IO.MemoryStream
    $bw = New-Object System.IO.BinaryWriter($ms)
    $bw.Write([uint32]40)            # biSize
    $bw.Write([int32]$w)             # biWidth
    $bw.Write([int32]($h * 2))       # biHeight (XOR + AND)
    $bw.Write([uint16]1)             # biPlanes
    $bw.Write([uint16]32)            # biBitCount
    $bw.Write([uint32]0)             # biCompression BI_RGB
    $bw.Write([uint32]($w * $h * 4 + $mask.Length))
    $bw.Write([int32]0); $bw.Write([int32]0)
    $bw.Write([uint32]0); $bw.Write([uint32]0)
    for ($y = $h - 1; $y -ge 0; $y--) {
        $bw.Write($pixels, $y * $stride, $w * 4)
    }
    $bw.Write($mask, 0, $mask.Length)
    $bw.Flush()
    $bytes = $ms.ToArray()
    $bw.Dispose(); $ms.Dispose()
    return $bytes
}

$master = New-IconMaster
$master.Save((Join-Path $OutDir 'icon-256.png'), [System.Drawing.Imaging.ImageFormat]::Png)
$tmp64 = Resize-Bitmap $master 64
$tmp64.Save((Join-Path $OutDir 'icon-64.png'), [System.Drawing.Imaging.ImageFormat]::Png)
$tmp64.Dispose()

# Build multi-size ICO: PNG frame for 256 px, DIB frames for 16..128 px
$sizes = @(16, 20, 24, 32, 40, 48, 64, 128, 256)
$frames = @()
foreach ($s in $sizes) {
    if ($s -eq 256) {
        $frames += ,@($s, (Get-PngBytes $master))
    } else {
        $b = Resize-Bitmap $master $s
        $frames += ,@($s, (Get-DibBytes $b))
        $b.Dispose()
    }
}

$icoPath = Join-Path $OutDir 'icon.ico'
$fs = [System.IO.File]::Create($icoPath)
$bw = New-Object System.IO.BinaryWriter($fs)
$bw.Write([uint16]0)                 # reserved
$bw.Write([uint16]1)                 # type = icon
$bw.Write([uint16]$frames.Count)     # image count
$offset = 6 + 16 * $frames.Count
foreach ($frame in $frames) {
    $s = [int]$frame[0]; $len = [int]$frame[1].Length
    $dim = if ($s -ge 256) { 0 } else { $s }
    $bw.Write([byte]$dim)
    $bw.Write([byte]$dim)
    $bw.Write([byte]0)
    $bw.Write([byte]0)
    $bw.Write([uint16]1)
    $bw.Write([uint16]32)
    $bw.Write([uint32]$len)
    $bw.Write([uint32]$offset)
    $offset += $len
}
foreach ($frame in $frames) {
    $bw.Write([byte[]]$frame[1])
}
$bw.Flush(); $bw.Dispose(); $fs.Dispose()

$master.Dispose()
Write-Host "Generated: $icoPath, icon-256.png, icon-64.png"
Get-ChildItem $OutDir -File | Select-Object Name, Length | Format-Table -AutoSize
