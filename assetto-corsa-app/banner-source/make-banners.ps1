# Draws the in-game banner pictures of the Multi_Class Lua app, one folder per language:
#   assetto-corsa-app\Multi_Class\banners\<language>\<banner>.png
# The text comes from text\<language>.json beside this script: one file per language, each banner a
# [title, subtitle] pair ({0} in yellow_in is the countdown number). Edit one and run again to change a
# banner; add a file to add a language.
# Run from anywhere:  powershell -File assetto-corsa-app\banner-source\make-banners.ps1
Add-Type -AssemblyName System.Drawing
$ErrorActionPreference = 'Stop'

$out = Join-Path (Split-Path -Parent $PSScriptRoot) 'Multi_Class\banners'
$textFiles = Get-ChildItem (Join-Path $PSScriptRoot 'text') -Filter *.json

# Pictures are drawn at twice the size the app was designed for (500 x 120), so they stay sharp on big
# screens; the app keeps the same 120 / 500 aspect, so it does not care about the pixel size.
$S = 2
$W = 500 * $S; $H = 120 * $S

function Color($hex, $alpha = 255) {
    $c = [System.Drawing.ColorTranslator]::FromHtml($hex)
    [System.Drawing.Color]::FromArgb($alpha, $c.R, $c.G, $c.B)
}

# Latin, Vietnamese and Arabic all render in Segoe UI. The CJK languages need a font that has their characters.
function FontFamilyFor($language) {
    switch ($language) {
        'zh-Hans' { 'Microsoft YaHei' }
        'ja'      { 'Yu Gothic UI' }
        'ko'      { 'Malgun Gothic' }
        default   { 'Segoe UI' }
    }
}

# Each banner: background, border, title and subtitle colours, and the title weight.
$styles = @{
    auto_pilot         = @{ Bg = (Color '#25282f' 235); Border = (Color '#5abeff'); Title = (Color '#5abeff'); SubColor = (Color '#f2f4f7'); TitleSize=44 }
    manual_control     = @{ Bg = (Color '#25282f' 235); Border = (Color '#ffaa28'); Title = (Color '#ffaa28'); SubColor = (Color '#f2f4f7'); TitleSize=42; SubSize=25; TitleY=36; SubY=86 }
    you_have_control_1 = @{ Bg = (Color '#32363e');     Border = (Color '#4caad9'); Title = (Color '#4caad9'); SubColor = (Color '#f2f4f7'); TitleSize=37; SubSize=24; TitleY=38; SubY=88 }
    you_have_control_2 = @{ Bg = (Color '#4caad9');     Border = (Color '#4caad9'); Title = (Color '#14202b'); SubColor = (Color '#14202b'); TitleSize=37; SubSize=24; TitleY=38; SubY=88 }
    last_lap_1         = @{ Bg = (Color '#141416');     Border = (Color '#ffffff'); Title = (Color '#ffffff'); SubColor = (Color '#ffffff'); TitleSize=34; SubSize=22; TitleY=38; SubY=90 }
    last_lap_2         = @{ Bg = (Color '#ffffff');     Border = (Color '#141416'); Title = (Color '#141416'); SubColor = (Color '#141416'); TitleSize=34; SubSize=22; TitleY=38; SubY=90 }
    lane_left          = @{ Bg = (Color '#32363c' 235); Border = (Color '#ffa826'); Title = (Color '#ffa826'); SubColor = (Color '#f2f4f7'); TitleSize=34; SubSize=22; TitleY=38; SubY=89 }
    lane_right         = @{ Bg = (Color '#32363c' 235); Border = (Color '#ffa826'); Title = (Color '#ffa826'); SubColor = (Color '#f2f4f7'); TitleSize=34; SubSize=22; TitleY=38; SubY=89 }
    race_finished      = @{ Bg = (Color '#1f2125');     Border = $null;             Title = (Color '#ffffff'); SubColor = (Color '#c8ccd2'); Checker = $true; TitleSize=25; SubSize=17; TitleY=46; SubY=82 }
    result_saved       = @{ Bg = (Color '#25282f' 235); Border = (Color '#50dc78'); Title = (Color '#50dc78'); SubColor = (Color '#f2f4f7'); TitleSize=36 }
    wait_for_others    = @{ Bg = (Color '#25282f' 235); Border = (Color '#ffaa28'); Title = (Color '#ffaa28'); SubColor = (Color '#f2f4f7'); TitleSize=42; SubSize=22; TitleY=36; SubY=87 }
    yellow_in          = @{ Bg = (Color '#27292f' 245); Border = (Color '#fcdd09'); Title = (Color '#fcdd09'); SubColor = (Color '#f2f4f7'); TitleSize=24; SubSize=17; TitleY=40; SubY=88; Weight=1 }
}

function RoundedRect($x, $y, $w, $h, $r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    $p.AddArc($x, $y, $d, $d, 180, 90)
    $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    $p
}

# Draws one line of text centred on (cx, cy), shrinking the font until it fits maxWidth.
function DrawFitted($g, $text, $family, $style, $size, $color, $cx, $cy, $maxWidth, $rtl) {
    if ([string]::IsNullOrEmpty($text)) { return }
    $format = New-Object System.Drawing.StringFormat ([System.Drawing.StringFormat]::GenericTypographic)
    $format.FormatFlags = $format.FormatFlags -bor [System.Drawing.StringFormatFlags]::NoWrap -bor [System.Drawing.StringFormatFlags]::MeasureTrailingSpaces
    if ($rtl) { $format.FormatFlags = $format.FormatFlags -bor [System.Drawing.StringFormatFlags]::DirectionRightToLeft }
    while ($true) {
        $font = New-Object System.Drawing.Font $family, $size, $style, ([System.Drawing.GraphicsUnit]::Pixel)
        $m = $g.MeasureString($text, $font, 100000, $format)
        if ($m.Width -le $maxWidth -or $size -le 12) { break }
        $font.Dispose(); $size -= 1
    }
    # Centre on the font's cap band rather than the full line box, which carries space for accents below.
    $lineH = $font.GetHeight($g)
    # A centred layout box rather than a start point: right-to-left text anchors at its right edge.
    $format.Alignment = [System.Drawing.StringAlignment]::Center
    $box = [System.Drawing.RectangleF]::new($cx - $W, $cy - $lineH / 2, 2 * $W, $lineH * 1.5)
    $g.DrawString($text, $font, (New-Object System.Drawing.SolidBrush $color), $box, $format)
    $font.Dispose()
}

function Make-Banner($language, $name, $style, $title, $subtitle) {
    $bmp = New-Object System.Drawing.Bitmap $W, $H, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.PixelOffsetMode = 'HighQuality'
    $g.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::AntiAlias
    $g.Clear([System.Drawing.Color]::Transparent)

    $inset = 2 * $S
    if ($style.Checker) {
        # Chequered strip with a dark panel in the middle, like a finish line.
        $sq = 10 * $S
        $outer = RoundedRect 0 0 ($W - 1) ($H - 1) (8 * $S)
        $g.SetClip($outer)
        for ($cx = 0; $cx -lt $W; $cx += $sq) { for ($cy = 0; $cy -lt $H; $cy += $sq) {
            $white = ((($cx / $sq) + ($cy / $sq)) % 2) -eq 0
            $g.FillRectangle((New-Object System.Drawing.SolidBrush (Color ($(if ($white) { '#f5f5f5' } else { '#141416' })))), $cx, $cy, $sq, $sq)
        } }
        $g.ResetClip()
        $panel = RoundedRect (60 * $S) (12 * $S) (380 * $S) (96 * $S) (6 * $S)
        $g.FillPath((New-Object System.Drawing.SolidBrush $style.Bg), $panel)
        $g.DrawPath((New-Object System.Drawing.Pen (Color '#ffffff' 90), (1.5 * $S)), $panel)
        $textWidth = 360 * $S
    } else {
        $rect = RoundedRect $inset $inset ($W - 2 * $inset) ($H - 2 * $inset) (12 * $S)
        $g.FillPath((New-Object System.Drawing.SolidBrush $style.Bg), $rect)
        if ($style.Border) { $g.DrawPath((New-Object System.Drawing.Pen $style.Border, (2.5 * $S)), $rect) }
        $textWidth = 456 * $S
    }

    $family = FontFamilyFor $language
    $rtl = $language -eq 'ar'
    # Sizes are in the 500 x 120 design space. Weight 1 is the regular face (the countdown banners).
    $titleStyle = if ($style.Weight -eq 1) { [System.Drawing.FontStyle]::Regular } else { [System.Drawing.FontStyle]::Bold }
    if ([string]::IsNullOrEmpty($subtitle)) {
        DrawFitted $g $title $family $titleStyle ($style.TitleSize * $S) $style.Title ($W / 2) ($H / 2) $textWidth $rtl
    } else {
        DrawFitted $g $title $family $titleStyle ($style.TitleSize * $S) $style.Title ($W / 2) ($style.TitleY * $S) $textWidth $rtl
        DrawFitted $g $subtitle $family ([System.Drawing.FontStyle]::Regular) ($style.SubSize * $S) $style.SubColor ($W / 2) ($style.SubY * $S) $textWidth $rtl
    }

    $dir = Join-Path $out $language
    New-Item -ItemType Directory -Force $dir | Out-Null
    $bmp.Save((Join-Path $dir "$name.png"), [System.Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose(); $bmp.Dispose()
}

foreach ($file in $textFiles) {
    $language = @{ Name = $file.BaseName }
    $t = Get-Content -Raw -Encoding UTF8 $file.FullName | ConvertFrom-Json
    foreach ($entry in $t.PSObject.Properties) {
        $key = $entry.Name; $title = $entry.Value[0]; $subtitle = $entry.Value[1]
        switch ($key) {
            'yellow_in' {
                foreach ($n in 1..5) { Make-Banner $language.Name "yellow_in_$n" $styles.yellow_in ($title -f $n) $subtitle }
            }
            'you_have_control' {
                foreach ($n in 1..2) { Make-Banner $language.Name "you_have_control_$n" $styles["you_have_control_$n"] $title $subtitle }
            }
            'last_lap' {
                foreach ($n in 1..2) { Make-Banner $language.Name "last_lap_$n" $styles["last_lap_$n"] $title $subtitle }
            }
            default { Make-Banner $language.Name $key $styles[$key] $title $subtitle }
        }
    }
    Write-Host "banners: $($language.Name)"
}
