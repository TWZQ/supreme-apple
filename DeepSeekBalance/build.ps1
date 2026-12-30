$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$refRoot = "C:\Program Files (x86)\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8"
$runtimeRoot = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319"

if (-not (Test-Path -LiteralPath $csc)) {
    throw "Windows .NET Framework C# compiler was not found: $csc"
}
if (-not (Test-Path -LiteralPath $refRoot)) {
    $refRoot = $runtimeRoot
}

Add-Type -AssemblyName System.Drawing

function New-DeepSeekIcon {
    param([string]$Path)

    $sizes = @(16, 32, 48, 256)
    $images = New-Object System.Collections.Generic.List[object]

    foreach ($size in $sizes) {
        $bitmap = New-Object System.Drawing.Bitmap(
            $size,
            $size,
            [System.Drawing.Imaging.PixelFormat]::Format32bppArgb
        )
        $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
        $graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $graphics.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::AntiAliasGridFit
        $graphics.Clear([System.Drawing.Color]::Transparent)

        $radius = [Math]::Max(4, [int]($size * 0.23))
        $pathShape = New-Object System.Drawing.Drawing2D.GraphicsPath
        $pathShape.AddArc(0, 0, $radius * 2, $radius * 2, 180, 90)
        $pathShape.AddArc($size - $radius * 2 - 1, 0, $radius * 2, $radius * 2, 270, 90)
        $pathShape.AddArc($size - $radius * 2 - 1, $size - $radius * 2 - 1, $radius * 2, $radius * 2, 0, 90)
        $pathShape.AddArc(0, $size - $radius * 2 - 1, $radius * 2, $radius * 2, 90, 90)
        $pathShape.CloseFigure()

        $backgroundBrush = New-Object System.Drawing.SolidBrush(
            [System.Drawing.Color]::FromArgb(255, 255, 255, 255)
        )
        $graphics.FillPath($backgroundBrush, $pathShape)

        $borderWidth = [Math]::Max(1, [int]($size * 0.025))
        $borderPen = New-Object System.Drawing.Pen(
            [System.Drawing.Color]::FromArgb(85, 14, 159, 134),
            $borderWidth
        )
        $graphics.DrawPath($borderPen, $pathShape)

        $fontSize = [Math]::Max(9, [int]($size * 0.53))
        $font = New-Object System.Drawing.Font(
            "Microsoft YaHei UI",
            $fontSize,
            [System.Drawing.FontStyle]::Bold,
            [System.Drawing.GraphicsUnit]::Pixel
        )
        $format = New-Object System.Drawing.StringFormat
        $format.Alignment = [System.Drawing.StringAlignment]::Center
        $format.LineAlignment = [System.Drawing.StringAlignment]::Center
        $format.FormatFlags = [System.Drawing.StringFormatFlags]::NoClip
        $textBrush = New-Object System.Drawing.SolidBrush(
            [System.Drawing.Color]::FromArgb(255, 14, 159, 134)
        )
        $textRect = New-Object System.Drawing.RectangleF -ArgumentList @(
            0,
            (-$size * 0.02),
            $size,
            $size
        )
        $graphics.DrawString([char]0x00A5 + "", $font, $textBrush, $textRect, $format)

        $stream = New-Object System.IO.MemoryStream
        $bitmap.Save($stream, [System.Drawing.Imaging.ImageFormat]::Png)
        $images.Add([PSCustomObject]@{
            Size = $size
            Bytes = $stream.ToArray()
        })

        $stream.Dispose()
        $textBrush.Dispose()
        $font.Dispose()
        $borderPen.Dispose()
        $backgroundBrush.Dispose()
        $pathShape.Dispose()
        $graphics.Dispose()
        $bitmap.Dispose()
    }

    $fileStream = [System.IO.File]::Open(
        $Path,
        [System.IO.FileMode]::Create,
        [System.IO.FileAccess]::Write
    )
    $writer = New-Object System.IO.BinaryWriter($fileStream)
    try {
        $writer.Write([UInt16]0)
        $writer.Write([UInt16]1)
        $writer.Write([UInt16]$images.Count)

        $offset = 6 + (16 * $images.Count)
        foreach ($image in $images) {
            $dimension = if ($image.Size -ge 256) { 0 } else { $image.Size }
            $writer.Write([Byte]$dimension)
            $writer.Write([Byte]$dimension)
            $writer.Write([Byte]0)
            $writer.Write([Byte]0)
            $writer.Write([UInt16]1)
            $writer.Write([UInt16]32)
            $writer.Write([UInt32]$image.Bytes.Length)
            $writer.Write([UInt32]$offset)
            $offset += $image.Bytes.Length
        }

        foreach ($image in $images) {
            $writer.Write($image.Bytes)
        }
    }
    finally {
        $writer.Dispose()
        $fileStream.Dispose()
    }
}

$iconPath = Join-Path $root "DeepSeekBalance.ico"
New-DeepSeekIcon -Path $iconPath

$referenceNames = @(
    "System.dll",
    "System.Core.dll",
    "System.Drawing.dll",
    "System.Net.Http.dll",
    "System.Security.dll",
    "System.Web.Extensions.dll",
    "System.Windows.Forms.dll",
    "System.Xml.dll",
    "System.Xml.Linq.dll",
    "System.Xaml.dll",
    "PresentationCore.dll",
    "PresentationFramework.dll",
    "WindowsBase.dll"
)

$references = $referenceNames | ForEach-Object {
    $relativePath = $_
    if ($refRoot -eq $runtimeRoot -and ($_ -like "Presentation*.dll" -or $_ -eq "WindowsBase.dll")) {
        $relativePath = Join-Path "WPF" $_
    }
    $candidate = Join-Path $refRoot $relativePath
    if (-not (Test-Path -LiteralPath $candidate)) {
        throw "Missing .NET Framework reference: $candidate"
    }
    "/reference:$candidate"
}

$exePath = Join-Path $root "DeepSeekBalance.exe"
$manifestPath = Join-Path $root "app.manifest"

$arguments = @(
    "/nologo",
    "/target:winexe",
    "/platform:anycpu",
    "/optimize+",
    "/codepage:65001",
    "/out:$exePath",
    "/win32icon:$iconPath",
    "/win32manifest:$manifestPath"
) + $references + @(
    (Join-Path $root "Program.cs"),
    (Join-Path $root "VersionInfo.cs")
)

Push-Location $root
try {
    & $csc $arguments
    if ($LASTEXITCODE -ne 0) {
        throw "C# compilation failed with exit code $LASTEXITCODE."
    }
}
finally {
    Pop-Location
}

$info = Get-Item -LiteralPath $exePath
Write-Output "Built: $($info.FullName)"
Write-Output "Size:  $($info.Length) bytes"
