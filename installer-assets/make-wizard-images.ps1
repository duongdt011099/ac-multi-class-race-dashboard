# Regenerates the installer's wizard images from wwwroot\logo.png and favicon.png (see make-logo.ps1) in the app's black & red theme.
# Run from anywhere:  powershell -File installer-assets\make-wizard-images.ps1
Add-Type -AssemblyName System.Drawing
$root = Split-Path -Parent $PSScriptRoot
$logo = [System.Drawing.Image]::FromFile((Join-Path $root 'wwwroot\logo.png'))
$icon = [System.Drawing.Image]::FromFile((Join-Path $root 'wwwroot\favicon.png'))
$out  = $PSScriptRoot

function Color($hex) { [System.Drawing.ColorTranslator]::FromHtml($hex) }
$bg = Color '#000000'; $surface = Color '#000000'; $red = Color '#e10600'; $redDeep = Color '#8f0400'

function New-Canvas($w, $h) {
    $bmp = New-Object System.Drawing.Bitmap $w, $h
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.InterpolationMode = 'HighQualityBicubic'; $g.PixelOffsetMode = 'HighQuality'
    return @($bmp, $g)
}

# Tall panel on the welcome/finish pages. Drawn at 100% (164x314) and scaled up by factor.
function Make-Panel($scale) {
    $w = [int](164 * $scale); $h = [int](314 * $scale)
    $bmp, $g = New-Canvas $w $h
    $grad = New-Object System.Drawing.Drawing2D.LinearGradientBrush ([System.Drawing.Rectangle]::new(0,0,$w,$h)), $surface, $bg, 90
    $g.FillRectangle($grad, 0, 0, $w, $h)

    # Logo across the top third.
    $lw = $w - [int](16 * $scale); $lh = [int]($lw * $logo.Height / $logo.Width)
    $g.DrawImage($logo, [int](8 * $scale), [int](60 * $scale), $lw, $lh)

    # Red speed stripes sweeping across the bottom.
    foreach ($i in 0..2) {
        $y = $h - [int]((70 - $i * 18) * $scale)
        $c = if ($i -eq 0) { $red } elseif ($i -eq 1) { $redDeep } else { Color '#2a2a32' }
        $pts = @(
            [System.Drawing.PointF]::new(0, $y + 22 * $scale),
            [System.Drawing.PointF]::new($w, $y - 14 * $scale),
            [System.Drawing.PointF]::new($w, $y - 14 * $scale + (7 - $i * 2) * $scale),
            [System.Drawing.PointF]::new(0, $y + 22 * $scale + (7 - $i * 2) * $scale))
        $g.FillPolygon((New-Object System.Drawing.SolidBrush $c), $pts)
    }
    # Thin red edge on the right so the panel separates from the page.
    $g.FillRectangle((New-Object System.Drawing.SolidBrush $red), $w - [int](2 * $scale), 0, [int](2 * $scale), $h)
    $bmp.Save((Join-Path $out ("wizard-{0}.bmp" -f $w)), [System.Drawing.Imaging.ImageFormat]::Bmp)
    $g.Dispose(); $bmp.Dispose()
}

# Small square in the top-right of the inner pages. Setup shows it edge to edge, so the icon's dark tile
# (the same gradient as in make-logo.ps1) runs on into the corners that are rounded off in the app's own icon.
function Make-Small($size) {
    $bmp, $g = New-Canvas $size $size
    $tile = [System.Drawing.RectangleF]::new(0, -$size / 64, $size, $size * 66 / 64)
    $g.FillRectangle((New-Object System.Drawing.Drawing2D.LinearGradientBrush $tile, (Color '#24242c'), (Color '#08080a'), ([float]90)), 0, 0, $size, $size)
    $g.DrawImage($icon, 0, 0, $size, $size)
    $bmp.Save((Join-Path $out ("wizard-small-{0}.bmp" -f $size)), [System.Drawing.Imaging.ImageFormat]::Bmp)
    $g.Dispose(); $bmp.Dispose()
}

# The splash screen's picture, in the style of the main menu: the menu's photo, darker where the text goes,
# with the logo at the top left. The app draws it (Assets\splash.jpg, see Infrastructure\SplashScreen.cs)
# and so does the setup while it installs an update (splash-bg.bmp, see BuildUpdateSplash in
# EnduranceRaceDashboard.iss, where everything that is not text has to be a bitmap).
# 640x360, drawn at 2x for sharpness. splash-photo.jpg is wwwroot\images\menu\background.webp cut to size.
function Make-Splash {
    $s = 2; $w = 640 * $s; $h = 360 * $s
    $bmp, $g = New-Canvas $w $h
    $photo = [System.Drawing.Image]::FromFile((Join-Path $out 'splash-photo.jpg'))
    $g.DrawImage($photo, 0, 0, $w, $h)
    $photo.Dispose()

    # Darker behind the logo and behind the status line.
    function Fade($y, $height, $from, $to) {
        # A little taller than what is painted: the gradient would otherwise repeat on its last pixels.
        $area = [System.Drawing.RectangleF]::new(0, $y - 1, $w, $height + 2)
        $brush = New-Object System.Drawing.Drawing2D.LinearGradientBrush $area, ([System.Drawing.Color]::FromArgb($from, 8, 9, 12)), ([System.Drawing.Color]::FromArgb($to, 8, 9, 12)), 90
        $g.FillRectangle($brush, 0, $y, $w, $height)
    }
    Fade 0 (130 * $s) 225 0
    Fade (175 * $s) (125 * $s) 0 240
    $g.FillRectangle((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(240, 8, 9, 12))), 0, 300 * $s, $w, 60 * $s)

    # The logo as in the top bar: the flag, with the name beside it (both cut from logo.png).
    $flag = [System.Drawing.Rectangle]::new(150, 20, 600, 290); $name = [System.Drawing.Rectangle]::new(40, 350, 820, 200)
    $flagHeight = 50 * $s; $flagWidth = [int]($flagHeight * $flag.Width / $flag.Height)
    $nameHeight = 46 * $s; $nameWidth = [int]($nameHeight * $name.Width / $name.Height)
    $g.DrawImage($logo, [System.Drawing.Rectangle]::new(14 * $s, 22 * $s, $flagWidth, $flagHeight), $flag, 'Pixel')
    $g.DrawImage($logo, [System.Drawing.Rectangle]::new(116 * $s, 25 * $s, $nameWidth, $nameHeight), $name, 'Pixel')

    # A red mark in front of the status line, and a thin edge around the window.
    $g.FillRectangle((New-Object System.Drawing.SolidBrush (Color '#b52620')), 28 * $s, 294 * $s, 4 * $s, 38 * $s)
    $g.SmoothingMode = 'None'
    $g.DrawRectangle((New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(38, 255, 255, 255)), $s), [int]($s / 2), [int]($s / 2), $w - $s, $h - $s)

    $bmp.Save((Join-Path $out 'splash-bg.bmp'), [System.Drawing.Imaging.ImageFormat]::Bmp)
    $jpeg = [System.Drawing.Imaging.ImageCodecInfo]::GetImageEncoders() | Where-Object { $_.MimeType -eq 'image/jpeg' }
    $quality = New-Object System.Drawing.Imaging.EncoderParameters 1
    $quality.Param[0] = New-Object System.Drawing.Imaging.EncoderParameter ([System.Drawing.Imaging.Encoder]::Quality), ([long]92)
    $bmp.Save((Join-Path $root 'Assets\splash.jpg'), $jpeg, $quality)
    $g.Dispose(); $bmp.Dispose()

    # The progress bar along the bottom edge, 640x4 at 1x: an empty track and a full fill that Setup stretches.
    foreach ($part in @('splash-bar-track.bmp', '#2a2b31'), @('splash-bar-fill.bmp', '#b52620')) {
        $bar, $g = New-Canvas $w (4 * $s)
        $g.Clear((Color $part[1]))
        $bar.Save((Join-Path $out $part[0]), [System.Drawing.Imaging.ImageFormat]::Bmp)
        $g.Dispose(); $bar.Dispose()
    }
}

foreach ($s in 1, 1.25, 1.5, 2) { Make-Panel $s }
foreach ($s in 55, 69, 83, 110) { Make-Small $s }
Make-Splash
$logo.Dispose(); $icon.Dispose()
