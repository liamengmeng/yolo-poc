Add-Type -AssemblyName System.Drawing
$ws = Split-Path $PSScriptRoot -Parent
$srcImg = Join-Path $ws 'dataset\images'
$srcLbl = Join-Path $ws 'dataset\labels'
$out = Join-Path $PSScriptRoot 'crops'
New-Item -ItemType Directory -Force -Path $out | Out-Null
Remove-Item "$out\*.png" -Force -ErrorAction SilentlyContinue

$items = New-Object System.Collections.ArrayList
foreach ($lf in Get-ChildItem $srcLbl -Filter *.txt) {
    $lines = @(Get-Content $lf.FullName | Where-Object { $_.Trim() })
    for ($i = 0; $i -lt $lines.Count; $i++) {
        $p = $lines[$i].Trim() -split '\s+'
        [void]$items.Add([pscustomobject]@{
            img = $lf.BaseName; idx = $i; cls = [int]$p[0]
            cx = [double]$p[1]; cy = [double]$p[2]; w = [double]$p[3]; h = [double]$p[4]
        })
    }
}
"total boxes parsed: $($items.Count)"
"cls0: $(@($items | Where-Object { $_.cls -eq 0 }).Count)  cls1: $(@($items | Where-Object { $_.cls -eq 1 }).Count)"

$cache = @{}
foreach ($it in $items) {
    if (-not $cache.ContainsKey($it.img)) { $cache[$it.img] = [System.Drawing.Image]::FromFile((Join-Path $srcImg ($it.img + '.png'))) }
    $img = $cache[$it.img]
    $W = $img.Width; $H = $img.Height
    $bw = [Math]::Max(1, [int]($it.w * $W)); $bh = [Math]::Max(1, [int]($it.h * $H))
    $bx = [int]($it.cx * $W - $bw / 2.0); $by = [int]($it.cy * $H - $bh / 2.0)
    $pad = [int]([Math]::Max($bw, $bh) * 1.2)
    $x = [Math]::Max(0, $bx - $pad); $y = [Math]::Max(0, $by - $pad)
    $x2 = [Math]::Min($W, $bx + $bw + $pad); $y2 = [Math]::Min($H, $by + $bh + $pad)
    $cw = $x2 - $x; $ch = $y2 - $y
    if ($cw -lt 8 -or $ch -lt 8) { "skip tiny $($it.img) #$($it.idx)"; continue }
    $bmp = New-Object System.Drawing.Bitmap -ArgumentList $cw, $ch
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $srcRect = New-Object System.Drawing.Rectangle -ArgumentList $x, $y, $cw, $ch
    $dstRect = New-Object System.Drawing.Rectangle -ArgumentList 0, 0, $cw, $ch
    $g.DrawImage($img, $dstRect, $srcRect, [System.Drawing.GraphicsUnit]::Pixel)
    $g.DrawRectangle([System.Drawing.Pens]::Red, ($bx - $x), ($by - $y), $bw, $bh)
    $g.Dispose()
    $name = "cls$($it.cls)_$($it.img)_$($it.idx)_${bw}x${bh}.png"
    $bmp.Save((Join-Path $out $name), [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    "saved $name"
}
foreach ($k in $cache.Keys) { $cache[$k].Dispose() }
