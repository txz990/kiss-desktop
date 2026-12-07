# 编译原生版 kiss-desktop（.NET Framework 4.8，Windows 自带运行时）
# 用法：powershell -ExecutionPolicy Bypass -File scripts/build.ps1
$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $PSScriptRoot
$app = Join-Path $root "app"
$build = Join-Path $root "build"
New-Item -ItemType Directory -Force -Path $build | Out-Null

$fw = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319"
if (-not (Test-Path $fw)) { $fw = "C:\Windows\Microsoft.NET\Framework\v4.0.30319" }
$wpf = Join-Path $fw "WPF"
$csc = Join-Path $fw "csc.exe"
if (-not (Test-Path $csc)) { throw "找不到 .NET Framework 编译器：$csc" }

# ── 生成 exe 图标：把 assets/tray@64.png 包成 ICO（PNG payload，Vista+ 支持）──
$ico = Join-Path $build "app.ico"
try {
    Add-Type -AssemblyName System.Drawing
    $srcPath = Join-Path $root "assets\tray@64.png"
    if (-not (Test-Path $srcPath)) { $srcPath = Join-Path $root "assets\tray.png" }
    $bmp = New-Object System.Drawing.Bitmap 64, 64
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.Clear([System.Drawing.Color]::Transparent)
    if (Test-Path $srcPath) {
        $src = [System.Drawing.Image]::FromFile($srcPath)
        $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $g.DrawImage($src, 0, 0, 64, 64)
        $src.Dispose()
    } else {
        $brush = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(15, 110, 86))
        $g.FillRectangle($brush, 2, 2, 60, 60)
        $brush.Dispose()
    }
    $g.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $png = $ms.ToArray()
    $ms.Dispose()
    $bmp.Dispose()

    $fs = [System.IO.File]::Create($ico)
    $bw = New-Object System.IO.BinaryWriter($fs)
    $bw.Write([UInt16]0)      # reserved
    $bw.Write([UInt16]1)      # type = icon
    $bw.Write([UInt16]1)      # count
    $bw.Write([Byte]64)       # width
    $bw.Write([Byte]64)       # height
    $bw.Write([Byte]0)        # color count
    $bw.Write([Byte]0)        # reserved
    $bw.Write([UInt16]1)      # planes
    $bw.Write([UInt16]32)     # bit count
    $bw.Write([UInt32]$png.Length)
    $bw.Write([UInt32]22)     # image offset
    $bw.Write($png)
    $bw.Close()
    $fs.Close()
} catch {
    Write-Warning "生成图标失败（将使用默认图标）：$($_.Exception.Message)"
    $ico = $null
}

# ── 编译 ──────────────────────────────────────────────────────────────────
$sources = Get-ChildItem -Path $app -Recurse -Filter *.cs |
    Sort-Object FullName | ForEach-Object { $_.FullName }

$refs = @(
    "System.dll",
    "System.Core.dll",
    "System.Windows.Forms.dll",
    "System.Drawing.dll",
    "System.Net.Http.dll",
    "System.Web.Extensions.dll",
    "System.Xml.dll",
    (Join-Path $wpf "UIAutomationClient.dll"),
    (Join-Path $wpf "UIAutomationTypes.dll"),
    (Join-Path $wpf "WindowsBase.dll"),
    (Join-Path $wpf "System.Speech.dll")
) | ForEach-Object { "/r:$_" }

$outExe = Join-Path $build "kiss-desktop.exe"
$compilerArgs = @(
    "/nologo",
    "/target:winexe",
    "/platform:anycpu",
    "/optimize+",
    "/warn:4",
    "/out:$outExe",
    "/win32manifest:$app\app.manifest"
) + $refs + $sources
if ($ico) { $compilerArgs += "/win32icon:$ico" }

& $csc @compilerArgs
if ($LASTEXITCODE -ne 0) { throw "编译失败（退出码 $LASTEXITCODE）" }

$size = (Get-Item $outExe).Length
Write-Host ""
Write-Host "构建完成：$outExe（$([math]::Round($size / 1KB, 1)) KB）" -ForegroundColor Green
Write-Host "运行：$outExe"
Write-Host "自检：$outExe --selftest"
