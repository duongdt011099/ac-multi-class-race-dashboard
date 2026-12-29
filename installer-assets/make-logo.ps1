# Draws the logo: wwwroot\logo.png (flag and name, for the splash screens), wwwroot\favicon.png and Assets\favicon.ico.
# Run from anywhere:  powershell -ExecutionPolicy Bypass -File installer-assets\make-logo.ps1
# Then run make-wizard-images.ps1, which builds the installer's pictures from the first two.
# The top bar draws the same flag as SVG (Components\Layout\TopBar.razor): keep them in step.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$root = Split-Path -Parent $PSScriptRoot

function Color($hex, $alpha = 255) { [System.Drawing.Color]::FromArgb($alpha, [System.Drawing.ColorTranslator]::FromHtml($hex)) }
function Solid($hex, $alpha = 255) { New-Object System.Drawing.SolidBrush (Color $hex $alpha) }

function New-Canvas($w, $h) {
    $bmp = New-Object System.Drawing.Bitmap $w, $h
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.InterpolationMode = 'HighQualityBicubic'; $g.PixelOffsetMode = 'HighQuality'
    return @($bmp, $g)
}

# Units of the drawing to pixels, then a lean to the right: the top moves right as in skewX(-lean).
function Set-Lean($g, $scale, $x, $y, $lean) {
    $shear = -[Math]::Tan($lean * [Math]::PI / 180)
    $g.Transform = New-Object System.Drawing.Drawing2D.Matrix ([float]$scale), ([float]0), ([float]($shear * $scale)), ([float]$scale), ([float]$x), ([float]$y)
}

# Text as a shape, its left edge and top exactly at x, y; returns its width. Spacing is added after every letter.
function Add-Text($g, $text, $family, $style, $height, $x, $y, $spacing, $brush) {
    $format = [System.Drawing.StringFormat]::GenericTypographic
    $left = $x
    foreach ($letter in $text.ToCharArray()) {
        if ($letter -eq ' ') { $left += $height * 0.4 + $spacing; continue }
        $path = New-Object System.Drawing.Drawing2D.GraphicsPath
        $path.AddString([string]$letter, $family, [int]$style, [float]100, [System.Drawing.PointF]::new(0, 0), $format)
        $cap = New-Object System.Drawing.Drawing2D.GraphicsPath
        $cap.AddString('E', $family, [int]$style, [float]100, [System.Drawing.PointF]::new(0, 0), $format)
        $e = $cap.GetBounds(); $b = $path.GetBounds(); $s = $height / $e.Height
        $path.Transform((New-Object System.Drawing.Drawing2D.Matrix ([float]$s), ([float]0), ([float]0), ([float]$s), ([float]($left - $b.X * $s)), ([float]($y - $e.Y * $s))))
        if ($brush) { $g.FillPath($brush, $path) }
        $left += $b.Width * $s + $spacing
    }
    return $left - $spacing - $x
}

# ---------- The whole logo, 900 x 600 ----------
$logo, $g = New-Canvas 900 600
Set-Lean $g 6.1 210 28 18
foreach ($streak in @(16, 1, 24), @(2, 16, 38), @(10, 31, 30)) {
    $x, $y, $w = $streak
    $area = [System.Drawing.RectangleF]::new($x, $y, $w, 12)
    # A little wider than the streak: the gradient would otherwise repeat on its last pixels.
    $fade = New-Object System.Drawing.Drawing2D.LinearGradientBrush ([System.Drawing.RectangleF]::new($x - 0.5, $y, $w + 1, 12)), (Color '#e10600'), (Color '#ff2e24'), ([float]0)
    $blend = New-Object System.Drawing.Drawing2D.ColorBlend 3
    $blend.Colors = @((Color '#e10600' 0), (Color '#e10600'), (Color '#ff2e24'))
    $blend.Positions = @([float]0, [float]0.55, [float]1)
    $fade.InterpolationColors = $blend
    $g.FillRectangle($fade, $area)
}
foreach ($row in 0..2) { foreach ($column in 0..2) {
    $brush = if (($row + $column) % 2 -eq 0) { Solid '#ffffff' } else { Solid '#ffffff' 41 }
    $g.FillRectangle($brush, [float](42 + 12 * $column), [float](1 + 14 * $row), [float]12, [float]14)
} }

$heavy = New-Object System.Drawing.FontFamily 'Segoe UI Black'
$semibold = New-Object System.Drawing.FontFamily 'Segoe UI Semibold'
$regular = [System.Drawing.FontStyle]::Regular
Set-Lean $g 1 78 366 10
$width = Add-Text $g 'ENDURANCE' $heavy $regular 94 0 0 6 (Solid '#ffffff')
# Letter spacing that makes the second line exactly as wide as the first.
$plain = Add-Text $null 'RACE DASHBOARD' $semibold $regular 42 0 0 0 $null
$null = Add-Text $g 'RACE DASHBOARD' $semibold $regular 42 0 130 (($width - $plain) / 13) (Solid '#d3d4db')
$g.Dispose()
$logo.Save((Join-Path $root 'wwwroot\logo.png'), [System.Drawing.Imaging.ImageFormat]::Png)
$logo.Dispose()

# ---------- The icon: a heavier, squarer flag that stays readable at 16 pixels ----------
function New-Icon($size) {
    $bmp, $g = New-Canvas $size $size
    $g.ScaleTransform([float]($size / 64), [float]($size / 64))
    $tile = New-Object System.Drawing.Drawing2D.GraphicsPath
    foreach ($corner in @(0, 0, 180), @(38, 0, 270), @(38, 38, 0), @(0, 38, 90)) {
        $tile.AddArc([float]$corner[0], [float]$corner[1], [float]26, [float]26, [float]$corner[2], [float]90)
    }
    $tile.CloseFigure()
    $g.FillPath((New-Object System.Drawing.Drawing2D.LinearGradientBrush ([System.Drawing.RectangleF]::new(0, -1, 64, 66)), (Color '#24242c'), (Color '#08080a'), ([float]90)), $tile)

    Set-Lean $g (0.82 * $size / 64) (13 * $size / 64) (5.8 * $size / 64) 14
    $red = Solid '#ff1f14'; $white = Solid '#ffffff'
    foreach ($r in @(9, 13, 14, 11), @(2, 26.5, 21, 11), @(7, 40, 16, 11)) { $g.FillRectangle($red, [float]$r[0], [float]$r[1], [float]$r[2], [float]$r[3]) }
    foreach ($r in @(25, 13, 11, 13), @(47, 13, 10, 13), @(36, 26, 11, 12), @(25, 38, 11, 13), @(47, 38, 10, 13)) { $g.FillRectangle($white, [float]$r[0], [float]$r[1], [float]$r[2], [float]$r[3]) }
    $g.Dispose()

    $png = New-Object IO.MemoryStream
    $bmp.Save($png, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    return , $png.ToArray()
}

# One picture per size Windows asks for.
$sizes = 16, 20, 24, 32, 40, 48, 64, 256
$frames = @(foreach ($size in $sizes) { , (New-Icon $size) })
[IO.File]::WriteAllBytes((Join-Path $root 'wwwroot\favicon.png'), $frames[-1])

$writer = New-Object IO.BinaryWriter ([IO.File]::Create((Join-Path $root 'Assets\favicon.ico')))
$writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $length = [byte]($sizes[$i] % 256)   # 0 stands for 256
    $writer.Write($length); $writer.Write($length); $writer.Write([uint16]0)
    $writer.Write([uint16]1); $writer.Write([uint16]32)
    $writer.Write([uint32]$frames[$i].Length); $writer.Write([uint32]$offset)
    $offset += $frames[$i].Length
}
foreach ($frame in $frames) { $writer.Write([byte[]]$frame) }
$writer.Dispose()
