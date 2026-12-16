<#
.SYNOPSIS
    Генерация multi-size app.ico для smetana (волна 8).

.DESCRIPTION
    Рисует иконку продукта — скруглённый тёмный квадрат с изометрическим
    каркасом куба в акценте темы (#E8A33D) — в размерах 16/24/32/48/64/128/256
    и собирает из PNG-кадров один .ico (Vista+ PNG-кодирование).
    Токены цветов — из Themes/DesignTokens.axaml (ThemeControlBackground,
    ThemeAccentBrush).
#>
[CmdletBinding()]
param(
    [string]$OutIco = ""
)

$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Drawing

if ($OutIco -eq "") {
    $OutIco = Join-Path $PSScriptRoot "..\src\SmetaNA.EditorUI\Assets\app.ico"
}
$OutDir = Split-Path $OutIco -Parent
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
$OutIco = Join-Path $OutDir (Split-Path $OutIco -Leaf)

$sizes = 16, 24, 32, 48, 64, 128, 256
$bg     = [System.Drawing.Color]::FromArgb(255, 0x17, 0x1B, 0x21)   # ThemeControlBackground (тёмная)
$accent = [System.Drawing.Color]::FromArgb(255, 0xE8, 0xA3, 0x3D)   # ThemeAccentBrush

function New-IconBitmap {
    param([int]$Size)

    $bmp = New-Object System.Drawing.Bitmap($Size, $Size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.Clear([System.Drawing.Color]::Transparent)

    # Скруглённый тёмный квадрат.
    $radius = [Math]::Max(2.0, $Size * 0.18)
    $d = [float]($radius * 2.0)
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddArc(0, 0, $d, $d, 180, 90)
    $path.AddArc($Size - $d, 0, $d, $d, 270, 90)
    $path.AddArc($Size - $d, $Size - $d, $d, $d, 0, 90)
    $path.AddArc(0, $Size - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    $bgBrush = New-Object System.Drawing.SolidBrush($bg)
    $g.FillPath($bgBrush, $path)
    $bgBrush.Dispose()
    $path.Dispose()

    # Изометрический каркас куба: шестиугольник + «Y» к верхней и нижним вершинам.
    $cx = [float]($Size / 2.0)
    $cy = [float]($Size / 2.0)
    $R  = [float]($Size * 0.30)
    $Rx = [float]($R * 0.866)
    $Ry = [float]($R * 0.5)

    $T  = New-Object System.Drawing.PointF($cx, ($cy - $R))
    $TR = New-Object System.Drawing.PointF(($cx + $Rx), ($cy - $Ry))
    $BR = New-Object System.Drawing.PointF(($cx + $Rx), ($cy + $Ry))
    $B  = New-Object System.Drawing.PointF($cx, ($cy + $R))
    $BL = New-Object System.Drawing.PointF(($cx - $Rx), ($cy + $Ry))
    $TL = New-Object System.Drawing.PointF(($cx - $Rx), ($cy - $Ry))
    $O  = New-Object System.Drawing.PointF($cx, $cy)

    $penW = [Math]::Max(1.0, $Size * 0.075)
    $pen = New-Object System.Drawing.Pen($accent, [float]$penW)
    $pen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $pen.EndCap   = [System.Drawing.Drawing2D.LineCap]::Round
    $pen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round

    $hex = [System.Drawing.PointF[]]@($T, $TR, $BR, $B, $BL, $TL)
    $g.DrawPolygon($pen, $hex)
    $g.DrawLine($pen, $O, $T)
    $g.DrawLine($pen, $O, $BR)
    $g.DrawLine($pen, $O, $BL)

    $pen.Dispose()
    $g.Dispose()
    return $bmp
}

# PNG-кадры во временный каталог.
$temp = Join-Path ([System.IO.Path]::GetTempPath()) ("smetana-icon-" + [Guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Path $temp | Out-Null

$pngBytes = @{}
foreach ($s in $sizes) {
    $bmp = New-IconBitmap -Size $s
    $pngPath = Join-Path $temp "$s.png"
    $bmp.Save($pngPath, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    $pngBytes[$s] = [System.IO.File]::ReadAllBytes($pngPath)
}

# Сборка ICO (ICONDIR + ICONDIRENTRY×N + PNG-данные).
$ms = New-Object System.IO.MemoryStream
$bw = New-Object System.IO.BinaryWriter($ms)
$bw.Write([UInt16]0)          # reserved
$bw.Write([UInt16]1)          # type = icon
$bw.Write([UInt16]$sizes.Count)

$offset = 6 + (16 * $sizes.Count)
foreach ($s in $sizes) {
    $data = $pngBytes[$s]
    $dim = if ($s -ge 256) { 0 } else { $s }
    $bw.Write([byte]$dim)     # width
    $bw.Write([byte]$dim)     # height
    $bw.Write([byte]0)        # color count
    $bw.Write([byte]0)        # reserved
    $bw.Write([UInt16]1)      # planes
    $bw.Write([UInt16]32)     # bit count
    $bw.Write([UInt32]$data.Length)
    $bw.Write([UInt32]$offset)
    $offset += $data.Length
}
foreach ($s in $sizes) {
    $bw.Write($pngBytes[$s])
}
$bw.Flush()
[System.IO.File]::WriteAllBytes($OutIco, $ms.ToArray())
$bw.Dispose()
$ms.Dispose()
Remove-Item -Recurse -Force $temp

Write-Host "Сгенерировано: $OutIco ($([Math]::Round((Get-Item $OutIco).Length / 1KB, 1)) KB, размеры: $($sizes -join '/'))"
