# Generates Assets/AppIcon.ico (16..256 px) and Assets/AppIcon-256.png for Nax-GameBackup.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$repoRoot = Split-Path $PSScriptRoot -Parent
$assets = Join-Path $repoRoot 'src\NaxGameBackup\Assets'
New-Item -ItemType Directory -Force $assets | Out-Null

function New-RoundedRect([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $p.AddArc($x, $y, 2 * $r, 2 * $r, 180, 90)
    $p.AddArc($x + $w - 2 * $r, $y, 2 * $r, 2 * $r, 270, 90)
    $p.AddArc($x + $w - 2 * $r, $y + $h - 2 * $r, 2 * $r, 2 * $r, 0, 90)
    $p.AddArc($x, $y + $h - 2 * $r, 2 * $r, 2 * $r, 90, 90)
    $p.CloseFigure()
    $p
}

function New-IconBitmap([int]$size) {
    $s = $size / 256.0
    $bmp = New-Object System.Drawing.Bitmap $size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.InterpolationMode = 'HighQualityBicubic'
    $g.PixelOffsetMode = 'HighQuality'
    $g.Clear([System.Drawing.Color]::Transparent)

    # Rounded dark-purple to indigo-violet background matching Windows 11 dark accent
    $bg = New-RoundedRect (8 * $s) (8 * $s) (240 * $s) (240 * $s) (52 * $s)
    $bgBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush (
        (New-Object System.Drawing.PointF 0, 0),
        (New-Object System.Drawing.PointF $size, $size),
        ([System.Drawing.Color]::FromArgb(255, 138, 63, 252)),
        ([System.Drawing.Color]::FromArgb(255, 42, 24, 112))
    )
    $g.FillPath($bgBrush, $bg)

    # Subtle inner border ring
    $borderPen = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(70, 255, 255, 255)), ([Math]::Max(1, 3 * $s))
    $g.DrawPath($borderPen, $bg)

    # External drive / vault base rectangle at bottom
    $driveRect = New-RoundedRect (44 * $s) (154 * $s) (168 * $s) (54 * $s) (14 * $s)
    $driveBrush = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(240, 255, 255, 255))
    $g.FillPath($driveBrush, $driveRect)

    # Drive activity LED dot (mint cyan) + slot bar
    $ledBrush = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 16, 185, 129))
    $g.FillEllipse($ledBrush, 64 * $s, 173 * $s, 16 * $s, 16 * $s)
    $slotRect = New-RoundedRect (94 * $s) (175 * $s) (96 * $s) (12 * $s) (6 * $s)
    $slotBrush = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 76, 42, 168))
    $g.FillPath($slotBrush, $slotRect)

    # Stylized shield / save-to-drive downward arrow in top half
    $arcPen = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(230, 255, 255, 255)), ([Math]::Max(2, 16 * $s))
    $arcPen.StartCap = 'Round'
    $arcPen.EndCap = 'Round'
    $arcPen.LineJoin = 'Round'

    # Circular backup ring arc around the arrow
    $g.DrawArc($arcPen, 68 * $s, 42 * $s, 120 * $s, 108 * $s, 155, 230)

    # Downward save arrow into the drive
    $g.DrawLine($arcPen, 128 * $s, 62 * $s, 128 * $s, 136 * $s)
    $arrowPts = [System.Drawing.PointF[]]@(
        (New-Object System.Drawing.PointF (98 * $s), (110 * $s)),
        (New-Object System.Drawing.PointF (128 * $s), (140 * $s)),
        (New-Object System.Drawing.PointF (158 * $s), (110 * $s))
    )
    $g.DrawLines($arcPen, $arrowPts)

    $g.Dispose()
    $bmp
}

$sizes = 16, 24, 32, 48, 64, 256
$pngs = foreach ($size in $sizes) {
    $bmp = New-IconBitmap $size
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    if ($size -eq 256) {
        $bmp.Save((Join-Path $assets 'AppIcon-256.png'), [System.Drawing.Imaging.ImageFormat]::Png)
    }
    $bmp.Dispose()
    , $ms.ToArray()
}

$out = New-Object System.IO.MemoryStream
$w = New-Object System.IO.BinaryWriter $out
$w.Write([uint16]0)
$w.Write([uint16]1)
$w.Write([uint16]$sizes.Count)

$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $dim = if ($sizes[$i] -ge 256) { 0 } else { $sizes[$i] }
    $w.Write([byte]$dim)
    $w.Write([byte]$dim)
    $w.Write([byte]0)
    $w.Write([byte]0)
    $w.Write([uint16]1)
    $w.Write([uint16]32)
    $w.Write([uint32]$pngs[$i].Length)
    $w.Write([uint32]$offset)
    $offset += $pngs[$i].Length
}
foreach ($png in $pngs) {
    $w.Write($png)
}

[IO.File]::WriteAllBytes((Join-Path $assets 'AppIcon.ico'), $out.ToArray())
Get-ChildItem $assets | Select-Object Name, Length
