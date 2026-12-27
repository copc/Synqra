# Generates src\Synqra.App\app.ico (16–256 px, PNG-compressed entries).
param([string]$Out = "$PSScriptRoot\..\src\Synqra.App\app.ico")
Add-Type -AssemblyName System.Drawing

function Draw([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap $size, $size
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $r = $size * 0.22
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddArc(0, 0, $r*2, $r*2, 180, 90)
    $path.AddArc($size-$r*2-1, 0, $r*2, $r*2, 270, 90)
    $path.AddArc($size-$r*2-1, $size-$r*2-1, $r*2, $r*2, 0, 90)
    $path.AddArc(0, $size-$r*2-1, $r*2, $r*2, 90, 90)
    $path.CloseFigure()
    $rect = New-Object System.Drawing.Rectangle 0, 0, $size, $size
    $brush = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect, ([System.Drawing.Color]::FromArgb(37,99,235)), ([System.Drawing.Color]::FromArgb(14,116,144)), 45
    $g.FillPath($brush, $path)
    $pw = [Math]::Max(1.5, $size * 0.1)
    $m = $size * 0.24
    $arcRect = New-Object System.Drawing.RectangleF $m, $m, ($size-2*$m), ($size-2*$m)
    $pen = New-Object System.Drawing.Pen ([System.Drawing.Color]::White), $pw
    $pen.StartCap = 'Round'
    $pen.CustomEndCap = New-Object System.Drawing.Drawing2D.AdjustableArrowCap 2.2, 2.2, $true
    $g.DrawArc($pen, $arcRect, 200, 140)
    $g.DrawArc($pen, $arcRect, 20, 140)
    $g.Dispose()
    return $bmp
}

$sizes = 16, 24, 32, 48, 64, 128, 256
$pngs = foreach ($s in $sizes) {
    $b = Draw $s; $ms = New-Object System.IO.MemoryStream
    $b.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png); $b.Dispose()
    ,$ms.ToArray()
}
$fs = [System.IO.File]::Create((Resolve-Path -LiteralPath (Split-Path $Out)).Path + "\" + (Split-Path $Out -Leaf))
$w = New-Object System.IO.BinaryWriter $fs
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $dim = if ($s -ge 256) { 0 } else { $s }
    $w.Write([byte]$dim); $w.Write([byte]$dim); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32)
    $w.Write([uint32]$pngs[$i].Length); $w.Write([uint32]$offset)
    $offset += $pngs[$i].Length
}
foreach ($p in $pngs) { $w.Write($p) }
$w.Close()
"Wrote icon"
