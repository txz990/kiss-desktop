# 取词链路端到端测试：
#   1) 编译一个带选中文字的 WinForms 夹具
#   2) 让它成为前台窗口
#   3) 运行 kiss-desktop.exe --capture-test 读取选区
#   4) 断言取到的文字正确
$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $PSScriptRoot
$build = Join-Path $root "build"
$fw = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319"
if (-not (Test-Path $fw)) { $fw = "C:\Windows\Microsoft.NET\Framework\v4.0.30319" }
$csc = Join-Path $fw "csc.exe"

& (Join-Path $PSScriptRoot "build.ps1") | Out-Host
New-Item -ItemType Directory -Force -Path $build | Out-Null

$fixtureExe = Join-Path $build "capture-fixture.exe"
$fixtureSrc = Join-Path $root "tests\SelectionFixture.cs"
& $csc /nologo /target:winexe /r:System.Windows.Forms.dll /r:System.Drawing.dll /out:$fixtureExe $fixtureSrc
if ($LASTEXITCODE -ne 0) { throw "夹具编译失败" }

Add-Type -Namespace UiTest -Name Win -MemberDefinition @'
[DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
[DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int c);
[DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
[DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, System.Text.StringBuilder s, int n);
[DllImport("user32.dll")] public static extern void SwitchToThisWindow(IntPtr h, bool altTab);
[DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
[DllImport("user32.dll")] public static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);
[DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
[StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
[DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
[DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
[DllImport("user32.dll")] public static extern void mouse_event(uint f, uint dx, uint dy, uint d, UIntPtr e);
'@

$fixture = Start-Process -FilePath $fixtureExe -PassThru
try
{
    Start-Sleep -Milliseconds 1500
    $fp = Get-Process -Id $fixture.Id -ErrorAction Stop
    [UiTest.Win]::ShowWindow($fp.MainWindowHandle, 9) | Out-Null

    # 背景进程直接 SetForegroundWindow 会被前台锁拒绝；临时附加到当前前台线程再切换
    $fg = [UiTest.Win]::GetForegroundWindow()
    [uint32]$fgThread = 0
    [UiTest.Win]::GetWindowThreadProcessId($fg, [ref]$fgThread) | Out-Null
    $myThread = [UiTest.Win]::GetCurrentThreadId()
    [UiTest.Win]::AttachThreadInput($myThread, $fgThread, $true) | Out-Null
    [UiTest.Win]::SwitchToThisWindow($fp.MainWindowHandle, $true)
    [UiTest.Win]::SetForegroundWindow($fp.MainWindowHandle) | Out-Null
    [UiTest.Win]::AttachThreadInput($myThread, $fgThread, $false) | Out-Null
    Start-Sleep -Milliseconds 300

    # 有些环境（前台是任务栏/锁屏）只靠 SetForegroundWindow 仍抢不到焦点，
    # 再点一下夹具标题栏，借助真实鼠标输入激活它（不会改变文本框选区）。
    $rect = New-Object 'UiTest.Win+RECT'
    [UiTest.Win]::GetWindowRect($fp.MainWindowHandle, [ref]$rect) | Out-Null
    if ($rect.R -gt $rect.L)
    {
        $cx = [int](($rect.L + $rect.R) / 2)
        $cy = $rect.T + 12
        [UiTest.Win]::SetCursorPos($cx, $cy) | Out-Null
        Start-Sleep -Milliseconds 100
        [UiTest.Win]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero)
        [UiTest.Win]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero)
    }
    Start-Sleep -Milliseconds 800

    $fg = [UiTest.Win]::GetForegroundWindow()
    $title = New-Object System.Text.StringBuilder 256
    [UiTest.Win]::GetWindowText($fg, $title, 256) | Out-Null
    Write-Host "前台窗口：$title"

    $resultPath = Join-Path $build "capture-result.txt"
    Remove-Item $resultPath -ErrorAction SilentlyContinue
    $app = Start-Process -FilePath (Join-Path $build "kiss-desktop.exe") `
        -ArgumentList @("--capture-test", "--out:$resultPath") -PassThru -Wait

    if (-not (Test-Path $resultPath)) { throw "取词没有生成结果文件" }
    $line = (Get-Content $resultPath -Encoding UTF8) -join "`n"
    Write-Host "取词结果：$line"

    if ($line -notmatch "^OK\|") { throw ("取词失败：" + $line) }
    if ($line -notmatch "Hello capture fixture") { throw "取到的文字不正确：$line" }
    Write-Host "取词测试通过" -ForegroundColor Green
}
finally
{
    if ($fixture -and -not $fixture.HasExited)
    {
        Stop-Process -Id $fixture.Id -Force -ErrorAction SilentlyContinue
    }
}
