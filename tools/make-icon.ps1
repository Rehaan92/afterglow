# Draws Afterglow's icon: a dark tile with a two-colour light running around its edge. Also the square picture for the Microsoft Store.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$out = Join-Path (Resolve-Path (Join-Path $PSScriptRoot '..\src\Afterglow\Assets')) 'afterglow.ico'
function New-Tile([float]$x, [float]$y, [float]$s, [float]$r) {
  $p = New-Object Drawing.Drawing2D.GraphicsPath
  $d = 2 * $r
  $p.AddArc($x, $y, $d, $d, 180, 90); $p.AddArc($x + $s - $d, $y, $d, $d, 270, 90)
  $p.AddArc($x + $s - $d, $y + $s - $d, $d, $d, 0, 90); $p.AddArc($x, $y + $s - $d, $d, $d, 90, 90)
  $p.CloseFigure(); $p
}
$frames = foreach ($n in 16, 20, 24, 32, 48, 64, 128, 256, 300) {
  $bmp = New-Object Drawing.Bitmap $n, $n, ([Drawing.Imaging.PixelFormat]::Format32bppArgb)
  $g = [Drawing.Graphics]::FromImage($bmp); $g.SmoothingMode = 'AntiAlias'; $g.PixelOffsetMode = 'HighQuality'
  $m = $n * 0.04; $s = $n - 2 * $m; $r = $s * 0.26
  $tile = New-Tile $m $m $s $r
  $g.FillPath((New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(255, 13, 12, 20))), $tile)
  $g.SetClip($tile)
  $rect = New-Object Drawing.RectangleF 0, 0, $n, $n
  $pink = [Drawing.Color]::FromArgb(255, 95, 150); $cyan = [Drawing.Color]::FromArgb(70, 205, 255)
  $w0 = [Math]::Max(1.6, $n * 0.07)
  $steps = if ($n -ge 64) { 32 } else { 8 }       # large pictures need finer steps, or the light looks striped
  foreach ($i in $steps..1) {
    $k = $i * 8 / $steps
    $a = [int]((22 + (8 - $k) * 6) * 8 / $steps)
    $br = New-Object Drawing.Drawing2D.LinearGradientBrush $rect, ([Drawing.Color]::FromArgb($a, $pink)), ([Drawing.Color]::FromArgb($a, $cyan)), 45
    $g.DrawPath((New-Object Drawing.Pen $br, ($w0 * 2 + $k * $n * 0.055)), $tile)
  }
  $br = New-Object Drawing.Drawing2D.LinearGradientBrush $rect, $pink, $cyan, 45
  $g.DrawPath((New-Object Drawing.Pen $br, ($w0 * 2)), $tile)
  $ms = New-Object IO.MemoryStream; $bmp.Save($ms, 'Png'); $g.Dispose()
  , @($n, $ms.ToArray())
}
$store = Join-Path (Resolve-Path (Join-Path $PSScriptRoot '..')) 'store\microsoft\tile.png'
[IO.File]::WriteAllBytes($store, [byte[]]$frames[-1][1])
$frames = $frames[0..($frames.Count - 2)]
$fs = New-Object IO.MemoryStream; $w = New-Object IO.BinaryWriter $fs
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$frames.Count)
$offset = 6 + 16 * $frames.Count
foreach ($f in $frames) {
  $b = [byte]($f[0] % 256)
  $w.Write($b); $w.Write($b); $w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]32)
  $w.Write([uint32]$f[1].Length); $w.Write([uint32]$offset); $offset += $f[1].Length
}
foreach ($f in $frames) { $w.Write([byte[]]$f[1]) }
[IO.File]::WriteAllBytes($out, $fs.ToArray())
"afterglow.ico: $($fs.Length) bytes"
