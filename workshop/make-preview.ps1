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
    $brush = New-Object System.Drawing.SolidBrush (Color $color)
    $g.DrawString($text, $font, $brush, $x, $y)
    $brush.Dispose()
    $font.Dispose()
    $measured.Height
}

# Background and frame
$background = New-Object System.Drawing.Drawing2D.LinearGradientBrush (New-Object System.Drawing.Point 0, 0), (New-Object System.Drawing.Point 0, $height), (Color "#262a32"), (Color "#111317")
$g.FillRectangle($background, 0, 0, $width, $height)
$frame = New-Object System.Drawing.Pen (Color "#4a4536"), 3
$g.DrawRectangle($frame, 24, 24, $width - 48, $height - 48)

# Two war exhaustion gauges, one per side of a war
$gaugeTop = 190
$gaugeHeight = 380
$gauges = @(
    @{ X = 120; Fill = 0.70; Color = "#c99a3c"; Banner = "#4b2a6b"; Label = "70%" },
    @{ X = 370; Fill = 0.27; Color = "#7f9fcc"; Banner = "#22355e"; Label = "27%" }
)
Text "WAR EXHAUSTION" "Georgia" 30 ([System.Drawing.FontStyle]::Bold) "#b9a77a" 118 110 400 | Out-Null
foreach ($gauge in $gauges) {
    $banner = RoundedRectangle $gauge.X $gaugeTop 150 $gaugeHeight 14
    $g.FillPath((New-Object System.Drawing.SolidBrush (Color $gauge.Banner)), $banner)
    $g.DrawPath((New-Object System.Drawing.Pen (Color "#8c7a4e"), 3), $banner)
    $inner = 22
    $trackHeight = $gaugeHeight - 2 * $inner - 60
    $trackTop = $gaugeTop + $inner + 60
    $g.FillRectangle((New-Object System.Drawing.SolidBrush (Color "#15171c")), $gauge.X + 45, $trackTop, 60, $trackHeight)
    $filled = $trackHeight * $gauge.Fill
    $g.FillRectangle((New-Object System.Drawing.SolidBrush (Color $gauge.Color)), $gauge.X + 45, $trackTop + $trackHeight - $filled, 60, $filled)
    Text $gauge.Label "Georgia" 34 ([System.Drawing.FontStyle]::Bold) "#f1e3bd" ($gauge.X + 30) ($gaugeTop + 18) 120 | Out-Null
}

# Crossed swords between the gauges: blade, crossguard, grip and pommel, from tip to hilt
function Sword([float]$tipX, [float]$tipY, [float]$hiltX, [float]$hiltY) {
    $dx = $hiltX - $tipX; $dy = $hiltY - $tipY
    $length = [math]::Sqrt($dx * $dx + $dy * $dy)
    $nx = -$dy / $length; $ny = $dx / $length
    $guardX = $tipX + 0.74 * $dx; $guardY = $tipY + 0.74 * $dy
    $blade = New-Object System.Drawing.Pen (Color "#d4d7de"), 6
    $blade.StartCap = [System.Drawing.Drawing2D.LineCap]::Triangle
    $g.DrawLine($blade, $tipX, $tipY, $guardX, $guardY)
    $grip = New-Object System.Drawing.Pen (Color "#6b5532"), 6
    $g.DrawLine($grip, $guardX, $guardY, $hiltX, $hiltY)
    $guard = New-Object System.Drawing.Pen (Color "#c9a65a"), 6
    $guard.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $guard.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $g.DrawLine($guard, $guardX - 13 * $nx, $guardY - 13 * $ny, $guardX + 13 * $nx, $guardY + 13 * $ny)
    $g.FillEllipse((New-Object System.Drawing.SolidBrush (Color "#c9a65a")), $hiltX - 6, $hiltY - 6, 12, 12)
}
Sword 292 326 348 430
Sword 348 326 292 430

# Title and description
$left = 580
$maxWidth = $width - $left - 70
$y = 170
$y += Text "CoopDiplomacyPatch" "Georgia" 76 ([System.Drawing.FontStyle]::Bold) "#e3c272" $left $y $maxWidth
$y += 18
$g.FillRectangle((New-Object System.Drawing.SolidBrush (Color "#8c7a4e")), $left + 4, $y, 120, 4)
$y += 30
$y += Text "Diplomacy's war exhaustion," "Segoe UI" 40 ([System.Drawing.FontStyle]::Regular) "#e2e4ea" $left $y $maxWidth
$y += Text "kept by the Coop server" "Segoe UI" 40 ([System.Drawing.FontStyle]::Regular) "#e2e4ea" $left $y $maxWidth
$y += 26
$y += Text "Every player sees the server's values:" "Segoe UI" 27 ([System.Drawing.FontStyle]::Regular) "#a3a9b5" $left $y $maxWidth
$y += Text "map gauge, war report, forced peace" "Segoe UI" 27 ([System.Drawing.FontStyle]::Regular) "#a3a9b5" $left $y $maxWidth

Text "Unofficial companion mod for Bannerlord Coop and Diplomacy" "Segoe UI" 22 ([System.Drawing.FontStyle]::Italic) "#7d8390" $left 600 $maxWidth | Out-Null

$path = Join-Path $PSScriptRoot "preview.png"
$bitmap.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
$g.Dispose()
$bitmap.Dispose()
Write-Host "Wrote $path ($([math]::Round((Get-Item $path).Length / 1KB)) KB)"
