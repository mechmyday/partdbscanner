# Draws src\app.ico: a chip with a barcode on it, and a scanner's red line. Only needed to change the icon.
# -Preview also saves a PNG with all sizes.
param([string]$Preview)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$sizes = 16, 32, 45, 48, 64, 90, 128 # Windows Mobile's Start screen uses 45 or 90, its lists 16 or 32

function New-Rounded([single]$X, [single]$Y, [single]$W, [single]$H, [single]$R) {
    $p = New-Object Drawing.Drawing2D.GraphicsPath
    $d = 2 * $R
    $p.AddArc($X, $Y, $d, $d, 180, 90); $p.AddArc($X + $W - $d, $Y, $d, $d, 270, 90)
    $p.AddArc($X + $W - $d, $Y + $H - $d, $d, $d, 0, 90); $p.AddArc($X, $Y + $H - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    $p
}

function New-Drawing([int]$Size) {
    # Drawn 8 times as large on a grid of 32 (small: 16) units, then made smaller, for smooth edges
    $small = $Size -lt 24
    $big = New-Object Drawing.Bitmap ($Size * 8), ($Size * 8)
    $g = [Drawing.Graphics]::FromImage($big)
    $g.SmoothingMode = 'AntiAlias'
    $units = $(if ($small) { 16 } else { 32 })
    $g.ScaleTransform($Size * 8 / $units, $Size * 8 / $units)
    $tile = New-Object Drawing.Drawing2D.LinearGradientBrush (New-Object Drawing.PointF 0, -1), (New-Object Drawing.PointF 0, ($units + 1)), ([Drawing.Color]::FromArgb(47, 128, 196)), ([Drawing.Color]::FromArgb(20, 72, 128))
    $white = [Drawing.Brushes]::White
    $dark = New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(24, 44, 68))
    $red = New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(232, 48, 42))
    if ($small) {
        $g.FillPath($tile, (New-Rounded 0 0 16 16 3))
        foreach ($p in 4, 7, 10) { $g.FillRectangle($white, $p, 1, 2, 14) }
        $g.FillRectangle($white, 2, 3, 12, 10)
        foreach ($b in @(3, 1), @(5, 2), @(8, 1), @(10, 1), @(12, 1)) { $g.FillRectangle($dark, $b[0], 4, $b[1], 8) }
        $g.FillRectangle($red, 1, 7, 14, 2)
    }
    else {
        $g.FillPath($tile, (New-Rounded 0.5 0.5 31 31 6))
        foreach ($p in 8, 12.5, 17, 21.5) { $g.FillPath($white, (New-Rounded $p 3.5 2.5 25 0.8)) }
        $g.FillPath($white, (New-Rounded 5 7 22 18 2))
        foreach ($b in @(7.5, 1), @(9.5, 2), @(12.5, 1), @(14.5, 1), @(16.5, 2.5), @(20, 1), @(22, 1), @(23.75, 0.9)) {
            $g.FillRectangle($dark, [single]$b[0], 9.5, [single]$b[1], 13)
        }
        $g.FillRectangle($red, 2.5, 15, 27, 2)
    }
    $g.Dispose()
    $icon = New-Object Drawing.Bitmap $Size, $Size
    $g = [Drawing.Graphics]::FromImage($icon)
    $g.InterpolationMode = 'HighQualityBicubic'; $g.PixelOffsetMode = 'HighQuality'
    $wrap = New-Object Drawing.Imaging.ImageAttributes
    $wrap.SetWrapMode('TileFlipXY')
    $g.DrawImage($big, (New-Object Drawing.Rectangle 0, 0, $Size, $Size), 0, 0, $big.Width, $big.Height, 'Pixel', $wrap)
    $g.Dispose(); $big.Dispose()
    $icon
}

# Plain bitmaps with an alpha channel and a mask, because Windows Mobile cannot read PNGs in an icon
function Get-Entry([Drawing.Bitmap]$Bitmap) {
    $n = $Bitmap.Width
    $stream = New-Object IO.MemoryStream
    $w = New-Object IO.BinaryWriter $stream
    $w.Write([int]40); $w.Write([int]$n); $w.Write([int](2 * $n)); $w.Write([int16]1); $w.Write([int16]32)
    foreach ($i in 1..6) { $w.Write([int]0) }
    for ($y = $n - 1; $y -ge 0; $y--) { for ($x = 0; $x -lt $n; $x++) { $w.Write($Bitmap.GetPixel($x, $y).ToArgb()) } }
    $row = [int][Math]::Ceiling($n / 32) * 4
    for ($y = $n - 1; $y -ge 0; $y--) {
        $mask = New-Object byte[] $row
        for ($x = 0; $x -lt $n; $x++) {
            if ($Bitmap.GetPixel($x, $y).A -lt 128) { $mask[$x -shr 3] = $mask[$x -shr 3] -bor (0x80 -shr ($x -band 7)) }
        }
        $w.Write($mask)
    }
    , $stream.ToArray()
}

$drawings = @($sizes | ForEach-Object { New-Drawing $_ })
$entries = @($drawings | ForEach-Object { , (Get-Entry $_) })
$file = [IO.File]::Create("$PSScriptRoot\..\src\app.ico")
$w = New-Object IO.BinaryWriter $file
$w.Write([int16]0); $w.Write([int16]1); $w.Write([int16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $w.Write([byte]$sizes[$i]); $w.Write([byte]$sizes[$i]); $w.Write([int16]0); $w.Write([int16]1); $w.Write([int16]32)
    $w.Write([int]$entries[$i].Length); $w.Write([int]$offset)
    $offset += $entries[$i].Length
}
foreach ($e in $entries) { $w.Write($e) }
$w.Close()

if ($Preview) {
    $sheet = New-Object Drawing.Bitmap 760, 300
    $g = [Drawing.Graphics]::FromImage($sheet)
    $g.Clear([Drawing.Color]::White)
    $g.FillRectangle([Drawing.Brushes]::Black, 0, 140, 760, 160)
    foreach ($top in 6, 150) {
        $x = 6
        foreach ($d in $drawings) { $g.DrawImage($d, $x, $top, $d.Width, $d.Height); $x += $d.Width + 12 }
        # The smallest again, enlarged to check its pixels
        $g.InterpolationMode = 'NearestNeighbor'; $g.PixelOffsetMode = 'Half'
        $g.DrawImage($drawings[0], $x, $top, 128, 128)
    }
    $g.Dispose()
    $sheet.Save($Preview)
}