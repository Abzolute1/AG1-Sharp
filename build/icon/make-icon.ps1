param([string]$Dir)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$edge = 'C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe'
$profileDir = Join-Path $Dir 'edge-profile'

function Export-Svg([string]$name) {
    $svg = Join-Path $Dir "$name.svg"
    $png = Join-Path $Dir "$name-1024.png"
    if (Test-Path $png) { Remove-Item $png -Confirm:$false }
    $uri = ([System.Uri]$svg).AbsoluteUri
    $argList = @('--headless=new', '--disable-gpu', '--hide-scrollbars', '--no-first-run', "--user-data-dir=$profileDir",
        '--default-background-color=00000000', '--window-size=1024,1024', "--screenshot=$png", $uri)
    $p = Start-Process -FilePath $edge -ArgumentList $argList -PassThru -WindowStyle Hidden
    if (-not $p.WaitForExit(60000)) { $p.Kill(); throw "Edge did not finish for $name" }
    if (-not (Test-Path $png)) { throw "No screenshot for $name" }
    return $png
}

function Resize-Png([string]$source, [int]$size, [string]$target) {
    $src = [System.Drawing.Image]::FromFile($source)
    try {
        $bmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        $g.CompositingMode = [System.Drawing.Drawing2D.CompositingMode]::SourceCopy
        $g.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
        $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
        $attr = New-Object System.Drawing.Imaging.ImageAttributes
        $attr.SetWrapMode([System.Drawing.Drawing2D.WrapMode]::TileFlipXY)
        $rect = New-Object System.Drawing.Rectangle(0, 0, $size, $size)
        $g.DrawImage($src, $rect, 0, 0, $src.Width, $src.Height, [System.Drawing.GraphicsUnit]::Pixel, $attr)
        $g.Dispose()
        $bmp.Save($target, [System.Drawing.Imaging.ImageFormat]::Png)
        return $bmp
    }
    finally { $src.Dispose() }
}

function Get-DibBytes([System.Drawing.Bitmap]$bmp) {
    $size = $bmp.Width
    $rect = New-Object System.Drawing.Rectangle(0, 0, $size, $size)
    $data = $bmp.LockBits($rect, [System.Drawing.Imaging.ImageLockMode]::ReadOnly, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $raw = New-Object byte[] ($size * $size * 4)
    [System.Runtime.InteropServices.Marshal]::Copy($data.Scan0, $raw, 0, $raw.Length)
    $bmp.UnlockBits($data)
    $maskRow = [int]([math]::Ceiling($size / 32.0) * 4)
    $ms = New-Object System.IO.MemoryStream
    $w = New-Object System.IO.BinaryWriter($ms)
    $w.Write([int]40); $w.Write([int]$size); $w.Write([int]($size * 2)); $w.Write([int16]1); $w.Write([int16]32)
    $w.Write([int]0); $w.Write([int]($size * $size * 4 + $maskRow * $size)); $w.Write([int]0); $w.Write([int]0); $w.Write([int]0); $w.Write([int]0)
    for ($y = $size - 1; $y -ge 0; $y--) { $w.Write($raw, $y * $size * 4, $size * 4) }
    $w.Write((New-Object byte[] ($maskRow * $size)))
    $w.Flush()
    return ,([byte[]]$ms.ToArray())
}

$large = Export-Svg 'icon-large'
$small = Export-Svg 'icon-small'
$out = Join-Path $Dir 'out'
New-Item -ItemType Directory -Force $out | Out-Null

$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$entries = @()
foreach ($s in $sizes) {
    $source = if ($s -le 32) { $small } else { $large }
    $png = Join-Path $out "AppIcon-$s.png"
    $bmp = Resize-Png $source $s $png
    if ($s -eq 256) { $bytes = [System.IO.File]::ReadAllBytes($png) } else { [byte[]]$bytes = Get-DibBytes $bmp }
    $bmp.Dispose()
    $entries += [pscustomobject]@{ Size = $s; Bytes = $bytes }
}
Copy-Item $large (Join-Path $out 'AppIcon-1024.png') -Force

$ico = Join-Path $out 'AppIcon.ico'
$fs = [System.IO.File]::Create($ico)
$w = New-Object System.IO.BinaryWriter($fs)
$w.Write([int16]0); $w.Write([int16]1); $w.Write([int16]$entries.Count)
$offset = 6 + 16 * $entries.Count
foreach ($e in $entries) {
    $dim = if ($e.Size -ge 256) { 0 } else { $e.Size }
    $w.Write([byte]$dim); $w.Write([byte]$dim); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([int16]1); $w.Write([int16]32); $w.Write([int]$e.Bytes.Length); $w.Write([int]$offset)
    $offset += $e.Bytes.Length
}
foreach ($e in $entries) { $w.Write([byte[]]$e.Bytes, 0, $e.Bytes.Length) }
$w.Flush(); $fs.Dispose()

# A contact sheet to look at: every size on a dark and a light strip.
$sheet = New-Object System.Drawing.Bitmap(900, 620, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
$g = [System.Drawing.Graphics]::FromImage($sheet)
$g.Clear([System.Drawing.Color]::FromArgb(255, 32, 32, 36))
$g.FillRectangle((New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 238, 240, 244))), 0, 310, 900, 310)
foreach ($row in 0, 1) {
    $x = 20
    foreach ($s in 256, 128, 64, 48, 40, 32, 24, 20, 16) {
        $img = [System.Drawing.Image]::FromFile((Join-Path $out "AppIcon-$s.png"))
        $g.DrawImage($img, $x, 27 + $row * 310, $s, $s)
        $img.Dispose()
        $x += $s + 22
    }
}
$g.Dispose()
$sheet.Save((Join-Path $out 'sheet.png'), [System.Drawing.Imaging.ImageFormat]::Png)
$sheet.Dispose()
Get-ChildItem $out | Select-Object Name, Length | Format-Table -AutoSize | Out-String | Write-Output
