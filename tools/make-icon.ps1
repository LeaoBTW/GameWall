# Gera assets\muro.ico: muro de tijolos em linhas brancas, fundo transparente.
# Cada tamanho é desenhado à parte, alinhado aos pixels, para ficar nítido.
Add-Type -AssemblyName System.Drawing

$root = Split-Path $PSScriptRoot -Parent
$out = Join-Path $root "assets\muro.ico"
New-Item -ItemType Directory -Force (Split-Path $out) | Out-Null

function New-Brick([int]$s) {
    $bmp = New-Object System.Drawing.Bitmap $s, $s, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.Clear([System.Drawing.Color]::Transparent)
    $brush = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::White)

    $line = [Math]::Max(1, [int][Math]::Round($s / 16.0))          # espessura da linha
    if ($s -ge 128) { $line = [int][Math]::Round($s / 30.0) }
    $m = [Math]::Max(1, [int][Math]::Round($s * 0.06))           # margem
    $rows = if ($s -lt 24) { 3 } else { 4 }
    $left = $m; $right = $s - $m; $wallW = $right - $left
    $wallH = [int][Math]::Round($wallW * 0.82)
    $top = [int][Math]::Floor(($s - $wallH) / 2); $bottom = $top + $wallH

    # contorno
    $g.FillRectangle($brush, $left, $top, $wallW, $line)
    $g.FillRectangle($brush, $left, $bottom - $line, $wallW, $line)
    $g.FillRectangle($brush, $left, $top, $line, $wallH)
    $g.FillRectangle($brush, $right - $line, $top, $line, $wallH)

    # fiadas e juntas desencontradas
    for ($k = 0; $k -lt $rows; $k++) {
        $y0 = $top + [int][Math]::Round($k * ($wallH - $line) / $rows)
        $y1 = $top + [int][Math]::Round(($k + 1) * ($wallH - $line) / $rows)
        if ($k -gt 0) { $g.FillRectangle($brush, $left, $y0, $wallW, $line) }
        $joints = if ($k % 2 -eq 0) { @(0.5) } else { @(0.25, 0.75) }
        foreach ($f in $joints) {
            $x = $left + [int][Math]::Round(($wallW - $line) * $f)
            $g.FillRectangle($brush, $x, $y0, $line, $y1 - $y0 + $line)
        }
    }
    $g.Dispose()
    $ms = New-Object System.IO.MemoryStream
    if ($s -ge 256) {
        $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    } else {
        # formato clássico (DIB 32 bits + máscara), lido por qualquer versão do Windows
        $bw = New-Object System.IO.BinaryWriter $ms
        $bw.Write([UInt32]40); $bw.Write([Int32]$s); $bw.Write([Int32]($s * 2))
        $bw.Write([UInt16]1); $bw.Write([UInt16]32); $bw.Write([UInt32]0)
        $bw.Write([UInt32]($s * $s * 4)); $bw.Write([Int32]0); $bw.Write([Int32]0); $bw.Write([UInt32]0); $bw.Write([UInt32]0)
        for ($y = $s - 1; $y -ge 0; $y--) {
            for ($x = 0; $x -lt $s; $x++) {
                $c = $bmp.GetPixel($x, $y)
                $bw.Write([byte]$c.B); $bw.Write([byte]$c.G); $bw.Write([byte]$c.R); $bw.Write([byte]$c.A)
            }
        }
        $maskRow = [int]([Math]::Ceiling($s / 32.0) * 4)
        $bw.Write((New-Object byte[] ($maskRow * $s)))
        $bw.Flush()
    }
    $bmp.Dispose()
    return ,$ms.ToArray()
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$images = foreach ($s in $sizes) { ,(New-Brick $s) }

$fs = [System.IO.File]::Create($out)
$bw = New-Object System.IO.BinaryWriter $fs
$bw.Write([UInt16]0); $bw.Write([UInt16]1); $bw.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $data = $images[$i]
    $b = if ($s -ge 256) { 0 } else { $s }
    $bw.Write([byte]$b); $bw.Write([byte]$b); $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([UInt16]1); $bw.Write([UInt16]32)
    $bw.Write([UInt32]$data.Length); $bw.Write([UInt32]$offset)
    $offset += $data.Length
}
foreach ($d in $images) { $bw.Write($d) }
$bw.Close()

# prévia ampliada para conferir
$prev = Join-Path $root "assets\muro-preview.png"
[System.IO.File]::WriteAllBytes($prev, (New-Brick 256))
"ok: $out"

