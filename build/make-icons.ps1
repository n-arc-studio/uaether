# uaether アイコン生成（→ docs/RELEASE.md）
#
# packaging/uaether.png（AppImage 用）と packaging/uaether.ico（MSI / ARP アイコン用）を作る。
# 手元で描き直したら実行して再生成する（CI では実行しない）。
#
#   pwsh -File build/make-icons.ps1
param(
    [string]$OutputDir = "packaging"
)

$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Drawing

# 背景（濃紺 → テアル）と前面（シアン）
$TopColor = [System.Drawing.Color]::FromArgb(255, 11, 43, 51)
$BottomColor = [System.Drawing.Color]::FromArgb(255, 18, 60, 70)
$Accent = [System.Drawing.Color]::FromArgb(255, 56, 225, 198)

function New-UaetherBitmap {
    param([int]$Size)

    $bmp = New-Object System.Drawing.Bitmap $Size, $Size
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.Clear([System.Drawing.Color]::Transparent)

    $radius = [Math]::Max(1, [int]($Size * 0.18))
    $rect = New-Object System.Drawing.RectangleF 0, 0, $Size, $Size
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $radius * 2
    $path.AddArc($rect.X, $rect.Y, $d, $d, 180, 90)
    $path.AddArc($rect.Right - $d, $rect.Y, $d, $d, 270, 90)
    $path.AddArc($rect.Right - $d, $rect.Bottom - $d, $d, $d, 0, 90)
    $path.AddArc($rect.X, $rect.Bottom - $d, $d, $d, 90, 90)
    $path.CloseFigure()

    $bg = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        $rect, $TopColor, $BottomColor, [System.Drawing.Drawing2D.LinearGradientMode]::Vertical)
    $g.FillPath($bg, $path)

    # 前面: "U" を形取った太い弧（GDI+ は y 軸下向き・角度は時計回りなので 20° から 140° 掃引）+ 右上のドット
    $inset = $Size * 0.26
    $box = New-Object System.Drawing.RectangleF $inset, ($inset * 0.75), ($Size - 2 * $inset), ($Size - 2 * $inset)
    $penWidth = [Math]::Max(1.0, ($Size * 0.13))
    $pen = New-Object System.Drawing.Pen -ArgumentList $Accent, $penWidth
    $pen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $pen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $g.DrawArc($pen, $box, 20, 140)

    $dot = $Size * 0.13
    $dotBrush = New-Object System.Drawing.SolidBrush $Accent
    $g.FillEllipse($dotBrush, ($Size - $inset - $dot), ($Size * 0.14), $dot, $dot)

    $g.Dispose()
    $pen.Dispose()
    $dotBrush.Dispose()
    $bg.Dispose()
    $path.Dispose()

    return $bmp
}

function Save-Png {
    param([System.Drawing.Bitmap]$Bitmap, [string]$Path)
    $Bitmap.Save($Path, [System.Drawing.Imaging.ImageFormat]::Png)
    Write-Host "  -> $Path"
}

# PNG を 1 エントリ = 1 サイズとして ICO にまとめる（Vista 以降は PNG 形式のアイコンを許容する）
function New-IcoFileWithSizes {
    param([string]$Path, [int[]]$Sizes)

    $entries = foreach ($size in $Sizes) {
        $bmp = New-UaetherBitmap -Size $size
        $ms = New-Object System.IO.MemoryStream
        $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
        $bmp.Dispose()
        [pscustomobject]@{ Size = $size; Png = $ms.ToArray() }
    }

    $out = New-Object System.IO.MemoryStream
    $w = New-Object System.IO.BinaryWriter $out
    $w.Write([uint16]0)
    $w.Write([uint16]1)
    $w.Write([uint16]$entries.Count)

    $offset = 6 + (16 * $entries.Count)
    foreach ($e in $entries) {
        $w.Write([byte]($(if ($e.Size -ge 256) { 0 } else { $e.Size })))
        $w.Write([byte]($(if ($e.Size -ge 256) { 0 } else { $e.Size })))
        $w.Write([byte]0)
        $w.Write([byte]0)
        $w.Write([uint16]1)
        $w.Write([uint16]32)
        $w.Write([uint32]$e.Png.Length)
        $w.Write([uint32]$offset)
        $offset += $e.Png.Length
    }
    foreach ($e in $entries) { $w.Write($e.Png) }
    $w.Flush()
    [System.IO.File]::WriteAllBytes($Path, $out.ToArray())
    $w.Dispose()
    Write-Host "  -> $Path"
}

New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null
Write-Host "アイコンを生成します ..."

$big = New-UaetherBitmap -Size 256
Save-Png -Bitmap $big -Path (Join-Path $OutputDir "uaether.png")
$big.Dispose()

New-IcoFileWithSizes -Path (Join-Path $OutputDir "uaether.ico") -Sizes @(16, 24, 32, 48, 256)

Write-Host "完了" -ForegroundColor Green
