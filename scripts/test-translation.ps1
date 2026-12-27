$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$fw = Join-Path $env:WINDIR "Microsoft.NET\Framework64\v4.0.30319"
if (-not (Test-Path $fw)) { $fw = Join-Path $env:WINDIR "Microsoft.NET\Framework\v4.0.30319" }
$build = Join-Path $root "build"
New-Item -ItemType Directory -Force -Path $build | Out-Null
$exe = Join-Path $build "translation-tests.exe"
$sources = @(
    "tests\TranslationTests.cs", "app\Translate\Translator.cs", "app\NetFactory.cs",
    "app\Config.cs", "app\NativeMethods.cs", "app\Hotkey.cs", "app\Log.cs", "app\UI\Theme.cs"
) | ForEach-Object { Join-Path $root $_ }
& (Join-Path $fw 'csc.exe') /nologo /codepage:65001 /target:exe /out:$exe `
    /r:System.Net.Http.dll /r:System.Web.Extensions.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll @sources
if ($LASTEXITCODE -ne 0) { throw "Translation test compilation failed" }
& $exe
if ($LASTEXITCODE -ne 0) { throw "Translation tests failed" }
