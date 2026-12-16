# Draws the two rims as original vector artwork (no photos, no logos) and writes
# src\rim_gt.png and src\rim_open.png (512 x 512, transparent). Geometry matches the button
# positions in the Rims table (TMControl.cs), so the Buttons page highlights line up.
# Drawn at 2x and scaled down for smooth edges.
param([string]$OutDir = $PSScriptRoot)
Add-Type -AssemblyName System.Drawing
$S = 2   # supersampling

function C([string]$hex, [int]$a = 255) { $v = [Convert]::ToInt32($hex.TrimStart('#'), 16); [Drawing.Color]::FromArgb($a, ($v -shr 16) -band 255, ($v -shr 8) -band 255, $v -band 255) }
function Pt([double]$x, [double]$y) { New-Object Drawing.PointF ([float]($x * $S)), ([float]($y * $S)) }
function Pts([double[]]$xy) { $a = @(); for ($i = 0; $i -lt $xy.Length; $i += 2) { $a += Pt $xy[$i] $xy[$i + 1] }; return ,[Drawing.PointF[]]$a }
function Mirror([double[]]$xy) { $o = @(); for ($i = 0; $i -lt $xy.Length; $i += 2) { $o += (512 - $xy[$i]); $o += $xy[$i + 1] }; return ,[double[]]$o }
function Br($c) { New-Object Drawing.SolidBrush $c }
function Pn($c, [double]$w) { $p = New-Object Drawing.Pen $c, ([float]($w * $S)); $p.LineJoin = 'Round'; $p.StartCap = 'Round'; $p.EndCap = 'Round'; $p }
function Circle($g, $brush, $pen, [double]$x, [double]$y, [double]$r) {
  $rect = New-Object Drawing.RectangleF ([float](($x - $r) * $S)), ([float](($y - $r) * $S)), ([float](2 * $r * $S)), ([float](2 * $r * $S))
  if ($brush) { $g.FillEllipse($brush, $rect) }; if ($pen) { $g.DrawEllipse($pen, $rect) } }
function Shape($g, $brush, $pen, [double[]]$xy, [bool]$smooth = $true) {
  $path = New-Object Drawing.Drawing2D.GraphicsPath
  if ($smooth) { $path.AddClosedCurve((Pts $xy), 0.35) } else { $path.AddPolygon((Pts $xy)) }
  if ($brush) { $g.FillPath($brush, $path) }; if ($pen) { $g.DrawPath($pen, $path) }; return $path }
function Txt($g, [string]$text, [double]$x, [double]$y, [double]$size, $color) {
  $f = New-Object Drawing.Font 'Segoe UI Semibold', ([float]($size * $S)), ([Drawing.GraphicsUnit]::Pixel)
  $sf = New-Object Drawing.StringFormat; $sf.Alignment = 'Center'; $sf.LineAlignment = 'Center'
  $g.DrawString($text, $f, (Br $color), (Pt $x $y), $sf) }
function Canvas { $b = New-Object Drawing.Bitmap (512 * $S), (512 * $S), ([Drawing.Imaging.PixelFormat]::Format32bppArgb)
  $g = [Drawing.Graphics]::FromImage($b); $g.SmoothingMode = 'AntiAlias'; $g.TextRenderingHint = 'AntiAliasGridFit'; $g.Clear([Drawing.Color]::Transparent); return @($b, $g) }
function Save($b, [string]$name) {
  $o = New-Object Drawing.Bitmap 512, 512, ([Drawing.Imaging.PixelFormat]::Format32bppArgb)
  $g = [Drawing.Graphics]::FromImage($o); $g.InterpolationMode = 'HighQualityBicubic'; $g.PixelOffsetMode = 'HighQuality'; $g.CompositingQuality = 'HighQuality'
  $g.DrawImage($b, 0, 0, 512, 512); $g.Dispose(); $o.Save((Join-Path $OutDir $name), [Drawing.Imaging.ImageFormat]::Png); $o.Dispose(); $b.Dispose() }
function Dots($g, $clipPath, [double]$step, $color) {
  $st = $g.Save(); $g.SetClip($clipPath); $br = Br $color
  for ($y = 0; $y -lt 512; $y += $step) { for ($x = (($y / $step) % 2) * $step / 2; $x -lt 512; $x += $step) { $g.FillEllipse($br, [float]($x * $S), [float]($y * $S), [float](1.3 * $S), [float](1.3 * $S)) } }
  $g.Restore($st) }

# =====================================================================================
# T300 RS GT default rim
# =====================================================================================
$cv = Canvas; $bmp = $cv[0]; $g = $cv[1]
$edge = Pn (C '#33373e') 1.2

# paddles (behind everything else)
$padL = @(122,128, 140,134, 142,180, 134,240, 122,300, 112,352, 98,356, 92,340, 100,280, 110,220, 116,160)
$null = Shape $g (Br (C '#0c0d0f')) (Pn (C '#2c3036') 1.4) $padL
$null = Shape $g (Br (C '#0c0d0f')) (Pn (C '#2c3036') 1.4) (Mirror $padL)

# rim ring with perforated leather look
$ring = New-Object Drawing.Drawing2D.GraphicsPath
$ring.AddEllipse([float](6 * $S), [float](6 * $S), [float](500 * $S), [float](500 * $S))
$ring.AddEllipse([float](56 * $S), [float](56 * $S), [float](400 * $S), [float](400 * $S))
$rb = New-Object Drawing.Drawing2D.LinearGradientBrush (Pt 0 0), (Pt 0 512), (C '#1d1f23'), (C '#0c0d0f')
$g.FillPath($rb, $ring)
Dots $g $ring 4.2 (C '#000000' 150)
$g.DrawEllipse((Pn (C '#3a3e45') 1.2), [float](6 * $S), [float](6 * $S), [float](500 * $S), [float](500 * $S))
$g.DrawEllipse((Pn (C '#0a0b0c') 1.2), [float](56 * $S), [float](56 * $S), [float](400 * $S), [float](400 * $S))
# soft highlight on the upper left of the ring
$hl = Pn (C '#ffffff' 12) 8; $g.DrawArc($hl, [float](16 * $S), [float](16 * $S), [float](480 * $S), [float](480 * $S), 200, 70)

# blue centre marker
$g.FillRectangle((Br (C '#1d57c9')), [float](248 * $S), [float](7 * $S), [float](16 * $S), [float](19 * $S))
$g.FillRectangle((Br (C '#2f7bf0')), [float](248 * $S), [float](30 * $S), [float](16 * $S), [float](19 * $S))

# side spokes
$spokeL = @(50,214, 90,214, 124,206, 152,208, 154,290, 122,292, 90,300, 56,318)
$sp = Shape $g (Br (C '#15171a')) $edge $spokeL
Dots $g $sp 4.2 (C '#000000' 110)
$sp = Shape $g (Br (C '#15171a')) $edge (Mirror $spokeL)
Dots $g $sp 4.2 (C '#000000' 110)

# bottom spoke (textured)
$bs = Shape $g (Br (C '#191b1f')) $edge @(226,350, 286,350, 296,410, 306,462, 206,462, 216,410)
Dots $g $bs 4.2 (C '#000000' 110)

# L2 / R2 brackets
$brk = @(110,184, 150,178, 222,204, 150,216, 110,214)
$null = Shape $g (Br (C '#0e0f11')) $edge $brk $false
$null = Shape $g (Br (C '#0e0f11')) $edge (Mirror $brk) $false

# centre plate with SE/ST pods and the stem to the PS button
$plate = @(146,204, 366,204, 372,212, 372,284, 356,298, 302,298, 288,318, 288,356, 224,356, 224,318, 210,298, 156,298, 140,284, 140,212)
$null = Shape $g (Br (C '#0d0e10')) (Pn (C '#2a2d33') 1.4) $plate $false
Circle $g (Br (C '#121417')) (Pn (C '#2a2d33') 1.2) 173 300 17
Circle $g (Br (C '#121417')) (Pn (C '#2a2d33') 1.2) 338 300 17

# screws
foreach ($p in @(@(256,212),@(216,228),@(296,228),@(216,276),@(296,276),@(256,318),@(198,288),@(314,288))) { Circle $g (Br (C '#1e2126')) (Pn (C '#3a3f47') 0.8) $p[0] $p[1] 3.2 }

# hub (plain, no logo)
Circle $g (Br (C '#08090a')) (Pn (C '#454b54') 2.2) 256 252 33
Circle $g (Br (C '#111316')) (Pn (C '#23272c') 1) 256 252 24

# d-pad
$dp = Br (C '#24272c'); $dpe = Pn (C '#4b515a') 1
$g.FillRectangle($dp, [float](176 * $S), [float](230 * $S), [float](14 * $S), [float](42 * $S)); $g.DrawRectangle($dpe, [float](176 * $S), [float](230 * $S), [float](14 * $S), [float](42 * $S))
$g.FillRectangle($dp, [float](162 * $S), [float](244 * $S), [float](42 * $S), [float](14 * $S)); $g.DrawRectangle($dpe, [float](162 * $S), [float](244 * $S), [float](42 * $S), [float](14 * $S))
$g.FillRectangle($dp, [float](177 * $S), [float](245 * $S), [float](12 * $S), [float](12 * $S))

# face buttons with simple geometric symbols
$fb = Br (C '#16181c'); $fe = Pn (C '#454b54') 1; $sym = Pn (C '#c8ced6') 1.4
Circle $g $fb $fe 315 251 9.5; $g.DrawRectangle($sym, [float](311 * $S), [float](247 * $S), [float](8 * $S), [float](8 * $S))
Circle $g $fb $fe 330 234 9.5; $g.DrawPolygon($sym, (Pts @(330,229, 335,238, 325,238)))
Circle $g $fb $fe 349 251 9.5; Circle $g $null $sym 349 251 4.5
Circle $g $fb $fe 330 269 9.5; $g.DrawLine($sym, (Pt 326 265), (Pt 334 273)); $g.DrawLine($sym, (Pt 334 265), (Pt 326 273))

# small round buttons with labels
$lb = Br (C '#1b1e22'); $le = Pn (C '#5a616b') 1.2; $lt = C '#d5dae1'
foreach ($b in @(@(135,199,'L2'),@(376,199,'R2'),@(173,300,'SE'),@(338,300,'ST'),@(255,342,'PS'))) { Circle $g $lb $le $b[0] $b[1] 10.5; Txt $g $b[2] $b[0] ($b[1] + 0.5) 8 $lt }
Txt $g 'SHARE' 150 291 6 (C '#9aa1ab'); Txt $g 'OPTION' 362 291 6 (C '#9aa1ab')

$g.Dispose(); Save $bmp 'rim_gt.png'

# =====================================================================================
# TM Open Wheel style rim
# =====================================================================================
$cv = Canvas; $bmp = $cv[0]; $g = $cv[1]


# grips (suede) with rubber end caps
$grip = @(102,86, 62,90, 28,122, 9,190, 5,258, 13,328, 36,388, 66,426, 96,424, 102,398, 90,352, 84,290, 86,226, 96,166, 112,118)
foreach ($pts in @($grip, (Mirror $grip))) {
  $gp = Shape $g (New-Object Drawing.Drawing2D.LinearGradientBrush (Pt 0 80), (Pt 0 430), (C '#3a3c40'), (C '#24262a')) (Pn (C '#4b4e53') 1.2) $pts
  Dots $g $gp 2.6 (C '#000000' 60) }
$cap = @(40,392, 86,382, 100,406, 92,426, 66,430)
$null = Shape $g (Br (C '#17181a')) (Pn (C '#33363a') 1) $cap
$null = Shape $g (Br (C '#17181a')) (Pn (C '#33363a') 1) (Mirror $cap)
$capT = @(60,90, 100,86, 112,112, 100,130, 52,124)
$null = Shape $g (Br (C '#1d1e21')) (Pn (C '#33363a') 1) $capT
$null = Shape $g (Br (C '#1d1e21')) (Pn (C '#33363a') 1) (Mirror $capT)

# shift paddles between grips and plate
$pdl = @(72,184, 116,178, 122,236, 78,242)
$null = Shape $g (Br (C '#3b3e43')) (Pn (C '#5c6066') 1) $pdl
$null = Shape $g (Br (C '#3b3e43')) (Pn (C '#5c6066') 1) (Mirror $pdl)

# brushed metal plate
$plate = @(112,112, 142,98, 370,98, 400,112, 410,172, 398,228, 402,326, 372,368, 322,372, 304,360, 208,360, 190,372, 140,368, 110,326, 114,228, 102,172)
$pp = Shape $g (New-Object Drawing.Drawing2D.LinearGradientBrush (Pt 0 98), (Pt 0 372), (C '#71767c'), (C '#45494e')) (Pn (C '#8a8f95') 1.4) $plate $false
$st = $g.Save(); $g.SetClip($pp)
for ($y = 98; $y -lt 372; $y += 1.6) { $g.DrawLine((Pn (C '#ffffff' 14) 0.5), (Pt 100 $y), (Pt 412 ($y + 2))) }
$g.Restore($st)

# clamps that hold the grips (on top of the plate edge)
$mnt = @(84,224, 134,222, 138,300, 86,302)
$null = Shape $g (Br (C '#151619')) (Pn (C '#33363b') 1) $mnt
$null = Shape $g (Br (C '#151619')) (Pn (C '#33363b') 1) (Mirror $mnt)

# top strip with vents (no wordmark)
$null = Shape $g (Br (C '#1b1c1f')) (Pn (C '#3a3d42') 1) @(124,112, 388,112, 384,144, 128,144) $false
$vent = Pn (C '#8d939a') 1.2
foreach ($x in @(138,146,154,162,170,178)) { $g.DrawLine($vent, (Pt $x 124), (Pt ($x + 6) 118)) }
foreach ($x in @(328,336,344,352,360,368)) { $g.DrawLine($vent, (Pt $x 124), (Pt ($x + 6) 118)) }
foreach ($x in @(210,218,226,234,242,270,278,286,294,302)) { $g.DrawLine($vent, (Pt $x 140), (Pt ($x + 6) 134)) }

# coloured button pairs (pill + two buttons)
function Pair($g, [double]$x1, [double]$y1, $c1, [double]$x2, [double]$y2, $c2) {
  $r = 18
  $g.FillEllipse((Br $c1), [float](($x1 - $r) * $S), [float](($y1 - $r) * $S), [float](2 * $r * $S), [float](2 * $r * $S))
  $g.FillEllipse((Br $c2), [float](($x2 - $r) * $S), [float](($y2 - $r) * $S), [float](2 * $r * $S), [float](2 * $r * $S))
  foreach ($b in @(@($x1,$y1),@($x2,$y2))) { Circle $g (Br (C '#0c0d0f')) (Pn (C '#2a2c30') 1) $b[0] $b[1] 10; Circle $g $null (Pn (C '#5b6068') 1) $b[0] $b[1] 6 } }
Pair $g 134 192 (C '#dd2328') 171 192 (C '#1ea0e6')
Pair $g 340 195 (C '#db74d2') 376 194 (C '#f0781c')
Pair $g 158 327 (C '#14b39c') 195 324 (C '#f0cf18')

# d-pad: ring with four arrows
Circle $g (Br (C '#2b2e33')) (Pn (C '#e9ecef') 2.2) 183 259 22
$ar = Br (C '#f2f4f6')
$g.FillPolygon($ar, (Pts @(183,229, 188,236, 178,236))); $g.FillPolygon($ar, (Pts @(183,289, 188,282, 178,282)))
$g.FillPolygon($ar, (Pts @(153,259, 160,254, 160,264))); $g.FillPolygon($ar, (Pts @(213,259, 206,254, 206,264)))
$g.FillRectangle((Br (C '#1a1c20')), [float](179 * $S), [float](247 * $S), [float](8 * $S), [float](24 * $S)); $g.FillRectangle((Br (C '#1a1c20')), [float](171 * $S), [float](255 * $S), [float](24 * $S), [float](8 * $S))

# hub (plain, no logo)
Circle $g (Br (C '#0b0c0e')) (Pn (C '#9aa0a7') 2.4) 256 262 31
Circle $g (Br (C '#16181b')) (Pn (C '#2e3136') 1) 256 262 22

# rotary selector: three coloured segments around a knob
$rc = Pt 346 330; $rr = 30
$segs = @(@(150, 60, '#14b39c'), @(210, 50, '#db74d2'), @(260, 55, '#f0cf18'))
foreach ($sg in $segs) { $g.FillPie((Br (C $sg[2])), [float]((346 - $rr) * $S), [float]((330 - $rr) * $S), [float](2 * $rr * $S), [float](2 * $rr * $S), [float]$sg[0], [float]$sg[1]) }
Circle $g (Br (C '#d9dcdf')) (Pn (C '#8d9298') 1.5) 346 330 17
Circle $g (Br (C '#3a3d42')) $null 346 330 8

# screws
foreach ($p in @(@(256,212),@(224,236),@(288,236),@(224,288),@(288,288),@(256,312),@(120,160),@(392,160))) { Circle $g (Br (C '#2c2f33')) (Pn (C '#9ba0a6') 0.8) $p[0] $p[1] 3.4 }

$g.Dispose(); Save $bmp 'rim_open.png'
"drawn"
