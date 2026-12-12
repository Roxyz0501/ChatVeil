# Draw an original speech bubble folded behind a second cutout, with three light dots.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$bitmap = [System.Drawing.Bitmap]::new(512, 512)
$graphics = [System.Drawing.Graphics]::FromImage($bitmap)
$graphics.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::AntiAlias
$graphics.Clear([Drawing.Color]::Transparent)
function New-ChatVeilGradient([string]$initial, [string]$final) {
    return [Drawing.Drawing2D.LinearGradientBrush]::new([Drawing.Rectangle]::new(0,0,512,512),
        [Drawing.ColorTranslator]::FromHtml($initial), [Drawing.ColorTranslator]::FromHtml($final), [single]62)
}
$base = New-ChatVeilGradient '#203D55' '#091021'
$back = New-ChatVeilGradient '#82F5DC' '#118A99'
$front = New-ChatVeilGradient '#FFFFFF' '#AEDEE8'
function New-ChatVeilShape([int]$x, [int]$y, [int]$w, [int]$h, [int]$r, [bool]$tail) {
    $path = [Drawing.Drawing2D.GraphicsPath]::new()
    $d = $r*2
    $path.AddArc($x,$y,$d,$d,180,90)
    $path.AddArc(($x+$w-$d),$y,$d,$d,270,90)
    $path.AddArc(($x+$w-$d),($y+$h-$d),$d,$d,0,90)
    if ($tail) {
        $path.AddLine(($x+143),($y+$h),($x+61),($y+$h+59))
        $path.AddLine(($x+61),($y+$h+59),($x+61),($y+$h))
    }
    $path.AddArc($x,($y+$h-$d),$d,$d,90,90)
    $path.CloseFigure()
    return $path
}
$square = New-ChatVeilShape 2 2 508 508 103 $false
$bubble = New-ChatVeilShape 68 90 300 208 56 $true
$veil = New-ChatVeilShape 147 162 300 208 56 $true
$mirror = [Drawing.Drawing2D.Matrix]::new(-1,0,0,1,594,0)
$veil.Transform($mirror)
$outline = [Drawing.Pen]::new([Drawing.ColorTranslator]::FromHtml('#162C40'), 31)
$outline.LineJoin = [Drawing.Drawing2D.LineJoin]::Round
try {
    $graphics.FillPath($base, $square)
    $graphics.FillPath($back, $bubble)
    $graphics.DrawPath($outline, $veil)
    $graphics.FillPath($front, $veil)
    foreach ($x in @(205, 275, 345)) { $graphics.FillEllipse($base, $x, 244, 44, 44) }
    $bitmap.Save((Join-Path $PSScriptRoot 'ChatVeil/images/icon.png'),[Drawing.Imaging.ImageFormat]::Png)
} finally {
    foreach ($item in @($base,$back,$front,$outline,$mirror,$square,$bubble,$veil,$graphics,$bitmap)) { $item.Dispose() }
}
