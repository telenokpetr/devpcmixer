Add-Type -AssemblyName System.Drawing
$dir = Join-Path $PSScriptRoot "..\public\icons"
if (-not (Test-Path $dir)) { New-Item -ItemType Directory -Path $dir -Force }

function Draw-Icon([int]$sz, [string]$outPath) {
    $bmp = New-Object System.Drawing.Bitmap $sz, $sz
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.Clear([System.Drawing.ColorTranslator]::FromHtml("#171a21"))

    $scale = $sz / 32.0
    $brush = New-Object System.Drawing.SolidBrush ([System.Drawing.ColorTranslator]::FromHtml("#ffc83d"))

    # Fader bars
    $faders = @(
        @(6, 18, 4, 8),
        @(12, 12, 4, 14),
        @(18, 8, 4, 18),
        @(24, 14, 4, 12)
    )
    foreach ($f in $faders) {
        $x = $f[0] * $scale
        $y = $f[1] * $scale
        $w = $f[2] * $scale
        $h = $f[3] * $scale
        $g.FillRectangle($brush, [float]$x, [float]$y, [float]$w, [float]$h)
    }

    $bmp.Save($outPath, [System.Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose()
    $bmp.Dispose()
    Write-Host "Wrote: $outPath"
}

Draw-Icon 192 (Join-Path $dir "icon-192.png")
Draw-Icon 512 (Join-Path $dir "icon-512.png")
Draw-Icon 512 (Join-Path $dir "icon-maskable.png")
