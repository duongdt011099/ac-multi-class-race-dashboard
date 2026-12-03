# Regenerates the installer's wizard images from wwwroot\logo.png in the app's black & red theme.
# Run from anywhere:  powershell -File installer-assets\make-wizard-images.ps1
Add-Type -AssemblyName System.Drawing
$root = Split-Path -Parent $PSScriptRoot
$logo = [System.Drawing.Image]::FromFile((Join-Path $root 'wwwroot\logo.png'))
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

# Small square in the top-right of the inner pages.
function Make-Small($size) {
    $bmp, $g = New-Canvas $size $size
    $g.Clear($bg)
    $lh = [int]($size * $logo.Height / $logo.Width)
    $g.DrawImage($logo, 0, [int](($size - $lh) / 2), $size, $lh)
    $bmp.Save((Join-Path $out ("wizard-small-{0}.bmp" -f $size)), [System.Drawing.Imaging.ImageFormat]::Bmp)
    $g.Dispose(); $bmp.Dispose()
}

# The splash a silent update shows while installing (BuildUpdateSplash in EnduranceRaceDashboard.iss).
# Setup's dark theme ignores the colours set on its own controls, so everything that is not text is a
# bitmap: the whole background with the logo, and the two halves of the progress bar. Same layout and
# colours as the app's own splash (Infrastructure\SplashScreen.cs): 520x320, drawn at 2x for sharpness.
Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @"
using System.Drawing;
using System.Drawing.Imaging;
public static class SplashLogo
{
    // The logo is white and red on solid black. Turning brightness into opacity lets it sit on any
    // dark background without a black box around it.
    public static Bitmap WithoutBlack(Image source, int width, int height)
    {
        var bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            g.DrawImage(source, 0, 0, width, height);
        }
        var data = bmp.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
        var bytes = new byte[data.Stride * height];
        System.Runtime.InteropServices.Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
        for (int i = 0; i < bytes.Length; i += 4)
        {
            int b = bytes[i], gr = bytes[i + 1], r = bytes[i + 2];
            int m = System.Math.Max(r, System.Math.Max(gr, b));
            if (m == 0) { bytes[i + 3] = 0; continue; }
            bytes[i] = (byte)(b * 255 / m); bytes[i + 1] = (byte)(gr * 255 / m); bytes[i + 2] = (byte)(r * 255 / m);
            bytes[i + 3] = (byte)m;
        }
        System.Runtime.InteropServices.Marshal.Copy(bytes, 0, data.Scan0, bytes.Length);
        bmp.UnlockBits(data);
        return bmp;
    }
}
"@

function Make-Splash {
    $s = 2; $w = 520 * $s; $h = 320 * $s
    $bmp, $g = New-Canvas $w $h

    $bgBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush ([System.Drawing.Rectangle]::new(0, 0, $w, $h)), (Color '#16161b'), (Color '#060607'), 90
    $g.FillRectangle($bgBrush, 0, 0, $w, $h)

    # A soft red glow rising from below the progress bar.
    $glowPath = New-Object System.Drawing.Drawing2D.GraphicsPath
    $glowPath.AddEllipse([float](-40 * $s), [float](200 * $s), [float](600 * $s), [float](260 * $s))
    $glow = New-Object System.Drawing.Drawing2D.PathGradientBrush $glowPath
    $glow.CenterColor = [System.Drawing.Color]::FromArgb(64, 225, 6, 0)
    $glow.SurroundColors = @([System.Drawing.Color]::FromArgb(0, 225, 6, 0))
    $g.FillPath($glow, $glowPath)

    # Accent line along the top, brightest in the middle.
    $accent = New-Object System.Drawing.Drawing2D.LinearGradientBrush ([System.Drawing.Rectangle]::new(0, 0, $w, 3 * $s)), (Color '#e10600'), (Color '#e10600'), 0
    $blend = New-Object System.Drawing.Drawing2D.ColorBlend 3
    $blend.Colors = @([System.Drawing.Color]::FromArgb(0, 225, 6, 0), (Color '#ff2e24'), [System.Drawing.Color]::FromArgb(0, 225, 6, 0))
    $blend.Positions = @([float]0, [float]0.5, [float]1)
    $accent.InterpolationColors = $blend
    $g.FillRectangle($accent, 0, 0, $w, 3 * $s)

    $g.DrawRectangle((New-Object System.Drawing.Pen (Color '#24242b'), $s), [int]($s / 2), [int]($s / 2), $w - $s, $h - $s)

    $lh = 140 * $s; $lw = [int]($lh * $logo.Width / $logo.Height)
    $clean = [SplashLogo]::WithoutBlack($logo, $lw, $lh)
    $g.DrawImage($clean, [int](($w - $lw) / 2), 34 * $s, $lw, $lh)
    $clean.Dispose()

    $bmp.Save((Join-Path $out 'splash-bg.bmp'), [System.Drawing.Imaging.ImageFormat]::Bmp)
    $g.Dispose(); $bmp.Dispose()

    # Progress bar, 400x4 at 1x: an empty track and a full red fill that Setup stretches to the progress.
    $bw = 400 * $s; $bh = 4 * $s
    $track, $g = New-Canvas $bw $bh
    $g.Clear((Color '#22222a'))
    $track.Save((Join-Path $out 'splash-bar-track.bmp'), [System.Drawing.Imaging.ImageFormat]::Bmp)
    $g.Dispose(); $track.Dispose()

    $fill, $g = New-Canvas $bw $bh
    $fillBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush ([System.Drawing.Rectangle]::new(0, 0, $bw, $bh)), (Color '#a30400'), (Color '#ff2e24'), 0
    $g.FillRectangle($fillBrush, 0, 0, $bw, $bh)
    $fill.Save((Join-Path $out 'splash-bar-fill.bmp'), [System.Drawing.Imaging.ImageFormat]::Bmp)
    $g.Dispose(); $fill.Dispose()
}

foreach ($s in 1, 1.25, 1.5, 2) { Make-Panel $s }
foreach ($s in 55, 69, 83, 110) { Make-Small $s }
Make-Splash
$logo.Dispose()
