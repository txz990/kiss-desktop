# 完整本地验证：编译 → 自检（热键/翻译/UIA）→ 取词端到端。
# 运行前请先退出正在运行的 kiss-desktop（构建会覆盖 exe）。
$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $PSScriptRoot
$build = Join-Path $root "build"

$running = Get-Process kiss-desktop -ErrorAction SilentlyContinue
if ($running) {
    throw "kiss-desktop 正在运行，请先从托盘退出后再测试。"
}

& (Join-Path $PSScriptRoot "build.ps1") | Out-Host
& (Join-Path $PSScriptRoot "test-translation.ps1") | Out-Host

$selftestPath = Join-Path $env:TEMP "kiss-desktop-selftest.txt"
Remove-Item $selftestPath -ErrorAction SilentlyContinue
$app = Start-Process -FilePath (Join-Path $build "kiss-desktop.exe") `
    -ArgumentList @("--selftest", "--out:$selftestPath") -PassThru -Wait

if (-not (Test-Path $selftestPath)) { throw "自检没有生成结果文件" }
$text = (Get-Content $selftestPath -Encoding UTF8) -join "`n"
Write-Host $text

if ($text -notmatch "hotkey-register=OK") { throw "热键注册测试失败" }
if ($text -notmatch "uia-focus=") { throw "UIA 初始化失败" }
if ($text -notmatch "translate=OK") {
    Write-Warning "翻译接口未通过：可能是网络 / 代理 / 引擎配置问题（不影响编译）"
}

& (Join-Path $PSScriptRoot "test-capture.ps1") | Out-Host
Write-Host "全部测试完成" -ForegroundColor Green
