<#
.SYNOPSIS
    Generates custom MuGenAI-CEF application icons (appicon.png and multi-size icon.ico)
    in GitHub Dark visual style without external image assets.
#>
param(
    [string]$OutputDir = (Join-Path $PSScriptRoot '..\src\MuGenAI.App\Assets'),
    [string]$RootAssetsDir = (Join-Path $PSScriptRoot '..\Assets')
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName System.Drawing

function New-RoundedRectPath {
    param(
        [float]$X,
        [float]$Y,
        [float]$Width,
        [float]$Height,
        [float]$Radius
    )
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = [float]($Radius * 2.0)
    $path.AddArc($X, $Y, $d, $d, 180, 90)
    $path.AddArc([float]($X + $Width - $d), $Y, $d, $d, 270, 90)
    $path.AddArc([float]($X + $Width - $d), [float]($Y + $Height - $d), $d, $d, 0, 90)
    $path.AddArc($X, [float]($Y + $Height - $d), $d, $d, 90, 90)
    $path.CloseFigure()
    return $path
}

function New-MuGenAIBitmap {
    param([int]$Size)

    $bmp = New-Object System.Drawing.Bitmap($Size, $Size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)

    $s = [float]$Size
    $pad = [float]([Math]::Max(1.0, $s * 0.045))
    $rectSize = [float]($s - ($pad * 2.0))
    $radius = [float]($s * 0.22)

    $pt1 = New-Object System.Drawing.PointF($pad, $pad)
    $pt2 = New-Object System.Drawing.PointF([float]($pad + $rectSize), [float]($pad + $rectSize))
    # GitHub Dark background gradient (#161b22 -> #0d1117)
    $cTop = [System.Drawing.Color]::FromArgb(255, 22, 27, 34)
    $cBot = [System.Drawing.Color]::FromArgb(255, 13, 17, 23)

    $bgPath = New-RoundedRectPath -X $pad -Y $pad -Width $rectSize -Height $rectSize -Radius $radius
    $bgBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush($pt1, $pt2, $cTop, $cBot)
    $g.FillPath($bgBrush, $bgPath)

    # Subtle ambient glow (GitHub Blue #58a6ff)
    $glowPath = New-Object System.Drawing.Drawing2D.GraphicsPath
    $glowPath.AddEllipse($pad, $pad, [float]($rectSize * 0.85), [float]($rectSize * 0.85))
    $glowBrush = New-Object System.Drawing.Drawing2D.PathGradientBrush($glowPath)
    $glowBrush.CenterColor = [System.Drawing.Color]::FromArgb(52, 88, 166, 255)
    $glowBrush.SurroundColors = @([System.Drawing.Color]::FromArgb(0, 88, 166, 255))
    $g.SetClip($bgPath)
    $g.FillPath($glowBrush, $glowPath)
    $g.ResetClip()

    # Border (#30363d)
    $borderWidth = [float]([Math]::Max(1.0, $s * 0.032))
    $borderPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 48, 54, 61), $borderWidth)
    $g.DrawPath($borderPen, $bgPath)

    # Dual-pane AI emblem: split rounded panes + central spark
    $stroke = [float]([Math]::Max(1.4, $s * 0.058))
    $bluePen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 88, 166, 255), $stroke)
    $bluePen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $bluePen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $bluePen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round

    $purplePen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 188, 140, 255), $stroke)
    $purplePen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $purplePen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $purplePen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round

    # Outer split frame
    $boxX = [float]($s * 0.21)
    $boxY = [float]($s * 0.24)
    $boxW = [float]($s * 0.58)
    $boxH = [float]($s * 0.52)
    $boxR = [float]([Math]::Max(1.5, $s * 0.09))
    $framePath = New-RoundedRectPath -X $boxX -Y $boxY -Width $boxW -Height $boxH -Radius $boxR
    $g.DrawPath($bluePen, $framePath)

    # Vertical split divider
    $midX = [float]($s * 0.50)
    $g.DrawLine($bluePen, $midX, $boxY, $midX, [float]($boxY + $boxH))

    # Left node (Muse - blue fill dot)
    $dotR = [float]([Math]::Max(1.6, $s * 0.068))
    $leftCx = [float]($s * 0.355)
    $centerY = [float]($s * 0.50)
    $blueFill = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 88, 166, 255))
    $g.FillEllipse($blueFill, [float]($leftCx - $dotR), [float]($centerY - $dotR), [float]($dotR * 2.0), [float]($dotR * 2.0))

    # Right 4-point star (Gemini - purple spark)
    $rightCx = [float]($s * 0.645)
    $starR = [float]([Math]::Max(2.2, $s * 0.095))
    $starInner = [float]($starR * 0.34)
    $starPts = @(
        (New-Object System.Drawing.PointF($rightCx, [float]($centerY - $starR))),
        (New-Object System.Drawing.PointF([float]($rightCx + $starInner), [float]($centerY - $starInner))),
        (New-Object System.Drawing.PointF([float]($rightCx + $starR), $centerY)),
        (New-Object System.Drawing.PointF([float]($rightCx + $starInner), [float]($centerY + $starInner))),
        (New-Object System.Drawing.PointF($rightCx, [float]($centerY + $starR))),
        (New-Object System.Drawing.PointF([float]($rightCx - $starInner), [float]($centerY + $starInner))),
        (New-Object System.Drawing.PointF([float]($rightCx - $starR), $centerY)),
        (New-Object System.Drawing.PointF([float]($rightCx - $starInner), [float]($centerY - $starInner)))
    )
    $purpleFill = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 188, 140, 255))
    $g.FillPolygon($purpleFill, $starPts)

    $purpleFill.Dispose()
    $blueFill.Dispose()
    $framePath.Dispose()
    $purplePen.Dispose()
    $bluePen.Dispose()
    $borderPen.Dispose()
    $glowBrush.Dispose()
    $glowPath.Dispose()
    $bgBrush.Dispose()
    $bgPath.Dispose()
    $g.Dispose()

    return $bmp
}

function Write-MultiSizeIco {
    param(
        [string]$IcoPath,
        [int[]]$Sizes
    )

    $pngBuffers = New-Object System.Collections.ArrayList
    foreach ($sz in $Sizes) {
        $bmp = New-MuGenAIBitmap -Size $sz
        $ms = New-Object System.IO.MemoryStream
        $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
        [void]$pngBuffers.Add(@($sz, $ms.ToArray()))
        $ms.Dispose()
        $bmp.Dispose()
    }

    $fs = [System.IO.File]::Open($IcoPath, [System.IO.FileMode]::Create, [System.IO.FileAccess]::Write)
    $bw = New-Object System.IO.BinaryWriter($fs)

    $bw.Write([UInt16]0)
    $bw.Write([UInt16]1)
    $bw.Write([UInt16]$pngBuffers.Count)

    $offset = 6 + (16 * $pngBuffers.Count)
    foreach ($entry in $pngBuffers) {
        $sz = [int]$entry[0]
        $bytes = [byte[]]$entry[1]
        $dim = if ($sz -ge 256) { [byte]0 } else { [byte]$sz }
        $bw.Write($dim)
        $bw.Write($dim)
        $bw.Write([byte]0)
        $bw.Write([byte]0)
        $bw.Write([UInt16]1)
        $bw.Write([UInt16]32)
        $bw.Write([UInt32]$bytes.Length)
        $bw.Write([UInt32]$offset)
        $offset += $bytes.Length
    }

    foreach ($entry in $pngBuffers) {
        $bytes = [byte[]]$entry[1]
        $bw.Write($bytes)
    }

    $bw.Flush()
    $bw.Dispose()
    $fs.Dispose()
}

New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null
New-Item -ItemType Directory -Force -Path $RootAssetsDir | Out-Null

$resolvedOut = (Resolve-Path $OutputDir).Path
$resolvedRoot = (Resolve-Path $RootAssetsDir).Path

$pngPath = Join-Path $resolvedOut 'appicon.png'
$icoPath = Join-Path $resolvedOut 'icon.ico'
$rootPngPath = Join-Path $resolvedRoot 'appicon.png'

$mainBmp = New-MuGenAIBitmap -Size 256
$mainBmp.Save($pngPath, [System.Drawing.Imaging.ImageFormat]::Png)
$mainBmp.Save($rootPngPath, [System.Drawing.Imaging.ImageFormat]::Png)
$mainBmp.Dispose()

Write-MultiSizeIco -IcoPath $icoPath -Sizes @(16, 24, 32, 48, 64, 128, 256)

Write-Host "Generated PNG: $pngPath"
Write-Host "Generated PNG: $rootPngPath"
Write-Host "Generated ICO: $icoPath"
