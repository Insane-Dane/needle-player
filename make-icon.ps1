# Draws the app icon (a record with an amber label) at every size Windows asks for and writes needle.ico.
param([string]$Out = (Join-Path $PSScriptRoot 'needle.ico'))

Add-Type -AssemblyName System.Drawing

function New-Frame([int]$s) {
    $bmp = New-Object System.Drawing.Bitmap($s, $s, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)

    $pad = [single]($s * 0.03)
    $d = [single]($s - 2 * $pad)
    $c = [single]($s / 2)

    $disc = New-Object System.Drawing.RectangleF($pad, $pad, $d, $d)
    $discBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        $disc, [System.Drawing.Color]::FromArgb(255, 58, 58, 68), [System.Drawing.Color]::FromArgb(255, 14, 14, 18), [single]45)
    $g.FillEllipse($discBrush, $disc)

    if ($s -ge 32) {
        $pen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(40, 255, 255, 255), [single][Math]::Max(1, $s / 128))
        foreach ($f in 0.84, 0.70, 0.56) {
            $r = [single]($d * $f)
            $g.DrawEllipse($pen, [single]($c - $r / 2), [single]($c - $r / 2), $r, $r)
        }
        $pen.Dispose()
    }

    $ld = [single]($d * 0.42)
    $label = New-Object System.Drawing.RectangleF([single]($c - $ld / 2), [single]($c - $ld / 2), $ld, $ld)
    $labelBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        $label, [System.Drawing.Color]::FromArgb(255, 255, 196, 96), [System.Drawing.Color]::FromArgb(255, 255, 104, 60), [single]45)
    $g.FillEllipse($labelBrush, $label)

    $hd = [single][Math]::Max(1.5, $d * 0.08)
    $hole = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 14, 14, 18))
    $g.FillEllipse($hole, [single]($c - $hd / 2), [single]($c - $hd / 2), $hd, $hd)

    $hole.Dispose(); $labelBrush.Dispose(); $discBrush.Dispose(); $g.Dispose()
    return $bmp
}

function Get-PngBytes($bmp) {
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    return , $ms.ToArray()
}

# Classic icon frame: a bottom-up 32-bit bitmap followed by an (empty) 1-bit transparency mask.
function Get-DibBytes($bmp) {
    $s = $bmp.Width
    $rect = New-Object System.Drawing.Rectangle(0, 0, $s, $s)
    $data = $bmp.LockBits($rect, [System.Drawing.Imaging.ImageLockMode]::ReadOnly, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $pixels = New-Object byte[] ($s * $s * 4)
    [System.Runtime.InteropServices.Marshal]::Copy($data.Scan0, $pixels, 0, $pixels.Length)
    $bmp.UnlockBits($data)

    $maskStride = [int]([Math]::Ceiling($s / 32.0)) * 4
    $ms = New-Object System.IO.MemoryStream
    $w = New-Object System.IO.BinaryWriter($ms)
    $w.Write([int]40); $w.Write([int]$s); $w.Write([int]($s * 2)); $w.Write([int16]1); $w.Write([int16]32)
    $w.Write([int]0); $w.Write([int]($s * $s * 4 + $maskStride * $s)); $w.Write([int]0); $w.Write([int]0); $w.Write([int]0); $w.Write([int]0)
    for ($y = $s - 1; $y -ge 0; $y--) { $w.Write($pixels, $y * $s * 4, $s * 4) }
    $w.Write([byte[]](New-Object byte[] ($maskStride * $s)))
    $w.Flush()
    return , $ms.ToArray()
}

$frames = foreach ($s in 16, 20, 24, 32, 40, 48, 64, 256) {
    $bmp = New-Frame $s
    if ($s -ge 256) { [byte[]]$bytes = Get-PngBytes $bmp } else { [byte[]]$bytes = Get-DibBytes $bmp }
    $bmp.Dispose()
    [pscustomobject]@{ Size = $s; Bytes = $bytes }
}

$ms = New-Object System.IO.MemoryStream
$w = New-Object System.IO.BinaryWriter($ms)
$w.Write([int16]0); $w.Write([int16]1); $w.Write([int16]$frames.Count)
$offset = 6 + 16 * $frames.Count
foreach ($f in $frames) {
    $dim = if ($f.Size -ge 256) { 0 } else { $f.Size }
    $w.Write([byte]$dim); $w.Write([byte]$dim); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([int16]1); $w.Write([int16]32)
    $w.Write([int]$f.Bytes.Length); $w.Write([int]$offset)
    $offset += $f.Bytes.Length
}
foreach ($f in $frames) { $w.Write([byte[]]$f.Bytes) }
$w.Flush()
[System.IO.File]::WriteAllBytes($Out, $ms.ToArray())
"Wrote $Out ($($ms.Length) bytes, $($frames.Count) sizes)"
