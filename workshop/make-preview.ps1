<#
.SYNOPSIS
Draws workshop\preview.png, the image of the Workshop item, with Windows' own
drawing library. It uses no art of the game, of Coop or of Diplomacy.
#>
$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Drawing

$width = 1280
$height = 720
$bitmap = New-Object System.Drawing.Bitmap $width, $height
$g = [System.Drawing.Graphics]::FromImage($bitmap)
$g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$g.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::AntiAliasGridFit

function Color([string]$hex) { [System.Drawing.ColorTranslator]::FromHtml($hex) }

function Brush([string]$hex) { New-Object System.Drawing.SolidBrush (Color $hex) }

function Pen([string]$hex, [float]$size) { New-Object System.Drawing.Pen (Color $hex), $size }

function Points([float[]]$xy) {
    $points = @()
    for ($i = 0; $i -lt $xy.Length; $i += 2) { $points += New-Object System.Drawing.PointF $xy[$i], $xy[$i + 1] }
    [System.Drawing.PointF[]]$points
}

function RoundedRectangle([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddArc($x, $y, 2 * $r, 2 * $r, 180, 90)
    $path.AddArc($x + $w - 2 * $r, $y, 2 * $r, 2 * $r, 270, 90)
    $path.AddArc($x + $w - 2 * $r, $y + $h - 2 * $r, 2 * $r, 2 * $r, 0, 90)
    $path.AddArc($x, $y + $h - 2 * $r, 2 * $r, 2 * $r, 90, 90)
    $path.CloseFigure()
    $path
}

# Writes text at x, y, shrinking the font until it fits the given width.
function Text([string]$text, [string]$family, [float]$size, [System.Drawing.FontStyle]$style, [string]$color, [float]$x, [float]$y, [float]$maxWidth) {
    do {
        $font = New-Object System.Drawing.Font $family, $size, $style, ([System.Drawing.GraphicsUnit]::Pixel)
        $measured = $g.MeasureString($text, $font)
        if ($measured.Width -le $maxWidth) { break }
        $font.Dispose()
        $size -= 2
    } while ($size -gt 10)
    $brush = Brush $color
    $g.DrawString($text, $font, $brush, $x, $y)
    $brush.Dispose()
    $font.Dispose()
    $measured.Height
}

# Background and frame
$background = New-Object System.Drawing.Drawing2D.LinearGradientBrush (New-Object System.Drawing.Point 0, 0), (New-Object System.Drawing.Point 0, $height), (Color "#262a32"), (Color "#111317")
$g.FillRectangle($background, 0, 0, $width, $height)
$g.DrawRectangle((Pen "#4a4536" 3), 24, 24, $width - 48, $height - 48)

# A kingdom's banner on its pole: swallow-tailed cloth, an emblem, and its war exhaustion as a gauge.
function Banner([float]$x, [string]$cloth, [string]$gaugeColor, [float]$fill, [scriptblock]$emblem) {
    $center = $x + 70
    $g.DrawLine((Pen "#8c7a4e" 6), $x - 12, 150, $x + 152, 150)
    $g.FillEllipse((Brush "#c9a65a"), $center - 9, 128, 18, 18)
    $g.DrawLine((Pen "#8c7a4e" 6), $center, 144, $center, 150)
    $shape = Points @($x, 156, ($x + 140), 156, ($x + 140), 520, $center, 474, $x, 520)
    $g.FillPolygon((Brush $cloth), $shape)
    $g.DrawPolygon((Pen "#8c7a4e" 3), $shape)
    & $emblem $center 232
    $g.FillRectangle((Brush "#15171c"), $center - 16, 300, 32, 140)
    $g.FillRectangle((Brush $gaugeColor), $center - 16, 300 + 140 * (1 - $fill), 32, 140 * $fill)
}

# A five-pointed star and a lozenge, the two kingdoms' emblems.
$star = {
    param($cx, $cy)
    $xy = @()
    for ($i = 0; $i -lt 10; $i++) {
        $radius = if ($i % 2 -eq 0) { 36 } else { 15 }
        $angle = [math]::PI / 5 * $i - [math]::PI / 2
        $xy += $cx + $radius * [math]::Cos($angle); $xy += $cy + $radius * [math]::Sin($angle)
    }
    $g.FillPolygon((Brush "#d9b45c"), (Points $xy))
}
$lozenge = {
    param($cx, $cy)
    $g.FillPolygon((Brush "#d9b45c"), (Points @($cx, ($cy - 38), ($cx + 26), $cy, $cx, ($cy + 38), ($cx - 26), $cy)))
    $g.FillPolygon((Brush "#22355e"), (Points @($cx, ($cy - 16), ($cx + 11), $cy, $cx, ($cy + 16), ($cx - 11), $cy)))
}
Banner 110 "#4b2a6b" "#c99a3c" 0.70 $star
Banner 390 "#22355e" "#7f9fcc" 0.27 $lozenge

# Crossed swords between the banners: blade, crossguard, grip and pommel, from tip to hilt
function Sword([float]$tipX, [float]$tipY, [float]$hiltX, [float]$hiltY) {
    $dx = $hiltX - $tipX; $dy = $hiltY - $tipY
    $length = [math]::Sqrt($dx * $dx + $dy * $dy)
    $nx = -$dy / $length; $ny = $dx / $length
    $guardX = $tipX + 0.74 * $dx; $guardY = $tipY + 0.74 * $dy
    $blade = Pen "#d4d7de" 6
    $blade.StartCap = [System.Drawing.Drawing2D.LineCap]::Triangle
    $g.DrawLine($blade, $tipX, $tipY, $guardX, $guardY)
    $g.DrawLine((Pen "#6b5532" 6), $guardX, $guardY, $hiltX, $hiltY)
    $guard = Pen "#c9a65a" 6
    $guard.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $guard.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $g.DrawLine($guard, $guardX - 13 * $nx, $guardY - 13 * $ny, $guardX + 13 * $nx, $guardY + 13 * $ny)
    $g.FillEllipse((Brush "#c9a65a"), $hiltX - 6, $hiltY - 6, 12, 12)
}
Sword 292 216 348 320
Sword 348 216 292 320

# A sealed treaty below them: parchment, rolled ends, lines of writing and a wax seal
$g.FillPath((Brush "#d8c9a3"), (RoundedRectangle 266 372 108 84 6))
$g.FillEllipse((Brush "#bfae86"), 256, 366, 20, 96)
$g.FillEllipse((Brush "#bfae86"), 364, 366, 20, 96)
foreach ($line in 0..3) {
    $end = if ($line -eq 3) { 330 } else { 356 }
    $g.DrawLine((Pen "#8a7a55" 3), 284, 390 + 15 * $line, $end, 390 + 15 * $line)
}
$g.FillEllipse((Brush "#9b2c2c"), 336, 428, 26, 26)
$g.FillEllipse((Brush "#7a1f1f"), 343, 435, 12, 12)

# Title, what it is, and what it does
$left = 600
$maxWidth = $width - $left - 70
$y = 140
$y += Text "CoopDiplomacyPatch" "Georgia" 72 ([System.Drawing.FontStyle]::Bold) "#e3c272" $left $y $maxWidth
$y += 16
$g.FillRectangle((Brush "#8c7a4e"), $left + 4, $y, 120, 4)
$y += 26
$y += Text "Diplomacy, played together" "Segoe UI" 40 ([System.Drawing.FontStyle]::Regular) "#e2e4ea" $left $y $maxWidth
$y += Text "in Bannerlord Coop" "Segoe UI" 40 ([System.Drawing.FontStyle]::Regular) "#e2e4ea" $left $y $maxWidth
$y += 26
foreach ($feature in @(
        "War exhaustion kept by the server",
        "Diplomacy's buttons for every ruler",
        "Offers of peace and pacts to players",
        "Civil wars told to every player")) {
    $g.FillPolygon((Brush "#c9a65a"), (Points @(($left + 8), ($y + 12), ($left + 16), ($y + 20), ($left + 8), ($y + 28), $left, ($y + 20))))
    $y += 4 + (Text $feature "Segoe UI" 28 ([System.Drawing.FontStyle]::Regular) "#c3c8d2" ($left + 30) $y ($maxWidth - 30))
}

Text "Unofficial companion mod for Bannerlord Coop and Diplomacy" "Segoe UI" 22 ([System.Drawing.FontStyle]::Italic) "#7d8390" $left 628 $maxWidth | Out-Null

$path = Join-Path $PSScriptRoot "preview.png"
$bitmap.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
$g.Dispose()
$bitmap.Dispose()
Write-Host "Wrote $path ($([math]::Round((Get-Item $path).Length / 1KB)) KB)"
