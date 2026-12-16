# Builds the TM Control icon from src\tmcontrol.png (the red "TM" circle on white):
# cuts the circle out with an anti-aliased mask, then writes src\tmcontrol.ico (16-256 px)
# and src\logo.png (sidebar logo, embedded into the exe).
Add-Type -AssemblyName System.Drawing
$src = [System.Drawing.Image]::FromFile((Join-Path $PSScriptRoot 'tmcontrol.png'))
$n = $src.Width
# circle cut-out (the artwork's circle fills the square with a small white margin)
$cx = $n / 2.0; $r = $n * 0.4875
$cut = New-Object System.Drawing.Bitmap $n, $n, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
$g = [System.Drawing.Graphics]::FromImage($cut); $g.SmoothingMode = 'AntiAlias'; $g.Clear([System.Drawing.Color]::Transparent)
$g.FillEllipse((New-Object System.Drawing.TextureBrush $src), [float]($cx - $r), [float]($cx - $r), [float](2 * $r), [float](2 * $r))
$g.Dispose(); $src.Dispose()

function Png([int]$s) {
  $b = New-Object System.Drawing.Bitmap $s, $s, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
  $g = [System.Drawing.Graphics]::FromImage($b); $g.InterpolationMode = 'HighQualityBicubic'; $g.PixelOffsetMode = 'HighQuality'; $g.CompositingQuality = 'HighQuality'
  $g.DrawImage($cut, 0, 0, $s, $s); $g.Dispose()
  $ms = New-Object System.IO.MemoryStream; $b.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png); $b.Dispose()
  return ,$ms.ToArray()
}

[System.IO.File]::WriteAllBytes((Join-Path $PSScriptRoot 'logo.png'), (Png 128))

$sizes = 16, 24, 32, 48, 64, 256
$pngs = @(); foreach ($s in $sizes) { $pngs += ,(Png $s) }
$fs = [System.IO.File]::Create((Join-Path $PSScriptRoot 'tmcontrol.ico')); $bw = New-Object System.IO.BinaryWriter $fs
$bw.Write([UInt16]0); $bw.Write([UInt16]1); $bw.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
  $d = if ($sizes[$i] -ge 256) { 0 } else { $sizes[$i] }
  $bw.Write([Byte]$d); $bw.Write([Byte]$d); $bw.Write([Byte]0); $bw.Write([Byte]0)
  $bw.Write([UInt16]1); $bw.Write([UInt16]32); $bw.Write([UInt32]$pngs[$i].Length); $bw.Write([UInt32]$offset)
  $offset += $pngs[$i].Length
}
foreach ($p in $pngs) { $bw.Write($p) }
$bw.Close(); $cut.Dispose()
