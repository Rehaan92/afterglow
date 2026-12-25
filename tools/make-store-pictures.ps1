# Makes the pictures for the Google Play page from four emulator pictures: words.png, line.png, player.png and colours.png.
param([Parameter(Mandatory)][string]$Shots)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$out = Join-Path (Resolve-Path (Join-Path $PSScriptRoot '..')) 'store\google-play'
New-Item -ItemType Directory -Force $out | Out-Null
$pink = [Drawing.Color]::FromArgb(255, 88, 160); $violet = [Drawing.Color]::FromArgb(139, 123, 255); $cyan = [Drawing.Color]::FromArgb(56, 214, 232)
$dark = [Drawing.Color]::FromArgb(13, 12, 18)

function New-Canvas([int]$w, [int]$h, [string]$format = 'Format24bppRgb') {
  $b = New-Object Drawing.Bitmap $w, $h, ([Drawing.Imaging.PixelFormat]::$format)
  $g = [Drawing.Graphics]::FromImage($b)
  $g.SmoothingMode = 'AntiAlias'; $g.InterpolationMode = 'HighQualityBicubic'; $g.PixelOffsetMode = 'HighQuality'; $g.TextRenderingHint = 'AntiAlias'
  $g.Clear($dark)
  $b, $g
}
function New-Round([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
  $p = New-Object Drawing.Drawing2D.GraphicsPath; $d = 2 * $r
  $p.AddArc($x, $y, $d, $d, 180, 90); $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
  $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90); $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
  $p.CloseFigure(); $p
}
# Light along the edge of a picture: many faint wide lines on top of each other, then a bright thin one.
function Add-Glow($g, [int]$w, [int]$h, $a, $b, [int]$spread) {
  $box = New-Object Drawing.Rectangle 0, 0, $w, $h
  foreach ($k in 0..23) {
    $size = $spread * 2 * (1 - $k / 24)
    $brush = New-Object Drawing.Drawing2D.LinearGradientBrush $box, ([Drawing.Color]::FromArgb(9 + [int]($k / 3), $a)), ([Drawing.Color]::FromArgb(9 + [int]($k / 3), $b)), 35
    $g.DrawRectangle((New-Object Drawing.Pen $brush, $size), 0, 0, $w, $h)
  }
  $brush = New-Object Drawing.Drawing2D.LinearGradientBrush $box, $a, $b, 35
  $g.DrawRectangle((New-Object Drawing.Pen $brush, 8), 0, 0, $w, $h)
}
function Add-Text($g, [string]$text, [float]$size, [string]$style, $color, [float]$x, [float]$y, [float]$w, [float]$h, [string]$align = 'Center') {
  $f = New-Object Drawing.Font 'Segoe UI', $size, ([Drawing.FontStyle]::$style), ([Drawing.GraphicsUnit]::Pixel)
  $sf = New-Object Drawing.StringFormat; $sf.Alignment = $align; $sf.LineAlignment = 'Center'
  $g.DrawString($text, $f, (New-Object Drawing.SolidBrush $color), (New-Object Drawing.RectangleF $x, $y, $w, $h), $sf)
}
# The app's icon: a ring of light around three bars, on a 108-unit grid.
function Add-Mark($g, [float]$x, [float]$y, [float]$unit) {
  $box = New-Object Drawing.RectangleF ($x + 28 * $unit), ($y + 28 * $unit), (52 * $unit), (52 * $unit)
  $pen = New-Object Drawing.Pen (New-Object Drawing.Drawing2D.LinearGradientBrush $box, $violet, $cyan, 45), (6 * $unit)
  $g.DrawPath($pen, (New-Round ($x + 32 * $unit) ($y + 32 * $unit) (44 * $unit) (44 * $unit) (14 * $unit)))
  foreach ($bar in @(44, 49, 10), @(52, 43, 22), @(60, 47, 14)) {
    $g.FillPath([Drawing.Brushes]::White, (New-Round ($x + $bar[0] * $unit) ($y + $bar[1] * $unit) (4 * $unit) ($bar[2] * $unit) (1.99 * $unit)))
  }
}

# Icon, 512 x 512. Google Play rounds the corners itself.
$b, $g = New-Canvas 512 512 'Format32bppArgb'
Add-Mark $g -128 -128 7.11
$b.Save("$out\icon.png", 'Png')

# Banner, 1024 x 500
$b, $g = New-Canvas 1024 500
Add-Glow $g 1024 500 $pink $cyan 90
Add-Mark $g 84 52 3.7
Add-Text $g 'Afterglow' 92 'Bold' ([Drawing.Color]::White) 400 150 540 130 'Near'
Add-Text $g 'Your music as light and lyrics' 36 'Regular' ([Drawing.Color]::FromArgb(215, 215, 225)) 405 270 540 60 'Near'
$b.Save("$out\banner.png", 'Png')

# Phone pictures, 1080 x 1920
$pages = @(
  @('words', 'Each word as it is sung', $pink), @('line', 'Lyrics, big and in time', $violet),
  @('player', 'Works with your music app', $pink), @('colours', 'Light from your album', $cyan))
$n = 0
foreach ($p in $pages) {
  $n++
  $shot = [Drawing.Image]::FromFile((Join-Path (Resolve-Path $Shots) "$($p[0]).png"))
  $b, $g = New-Canvas 1080 1920
  $back = New-Object Drawing.Drawing2D.LinearGradientBrush (New-Object Drawing.Rectangle 0, 0, 1080, 1920), ([Drawing.Color]::FromArgb(36, 30, 56)), $dark, 70
  $g.FillRectangle($back, 0, 0, 1080, 1920)
  Add-Text $g $p[1] 72 'Bold' ([Drawing.Color]::White) 40 70 1000 150
  $h = 1580; $w = [int]($h * $shot.Width / $shot.Height); $x = (1080 - $w) / 2; $y = 260
  $shape = New-Round $x $y $w $h 56
  $g.DrawPath((New-Object Drawing.Pen ([Drawing.Color]::FromArgb(70, 66, 84)), 18), $shape)
  # Painted through the shape, because cutting along it would leave jagged corners.
  $paint = New-Object Drawing.Bitmap $w, $h; $pg = [Drawing.Graphics]::FromImage($paint); $pg.InterpolationMode = 'HighQualityBicubic'; $pg.PixelOffsetMode = 'HighQuality'
  $pg.DrawImage($shot, 0, 0, $w, $h)
  $brush = New-Object Drawing.TextureBrush $paint; $brush.TranslateTransform($x, $y)
  $g.FillPath($brush, $shape)
  $b.Save("$out\phone-$n.png", 'Png')
  $shot.Dispose()
}
Get-ChildItem $out -Filter *.png | ForEach-Object { $i = [Drawing.Image]::FromFile($_.FullName); "$($_.Name) $($i.Width)x$($i.Height) $([int]($_.Length / 1KB)) KB"; $i.Dispose() }
