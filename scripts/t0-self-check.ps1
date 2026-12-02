#Requires -Version 5.1
<#
T0 真机自测：把 v2 从双击到跑完一条龙完整走一遍，每一步都截图。

用法
    .\scripts\t0-self-check.ps1                 # 全流程
    .\scripts\t0-self-check.ps1 -Seconds 240    # 等更久

它会做四件事：
    1. 双击发布目录里的 exe（不是 bin/Release 里那个）
    2. 点「一条龙」卡片，点「开始跑」
    3. 轮询状态，直到「已完成 / 已失败 / 没进展」，或超时
    4. 每一步截图，最后打印一份逐步记录
#>

[CmdletBinding()]
param(
    [string] $Exe = '',
    [int] $Seconds = 300
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing

Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class W {
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr ctx);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr l);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern int GetWindowTextW(IntPtr h, System.Text.StringBuilder s, int n);
    [DllImport("user32.dll")] public static extern int GetWindowThreadProcessId(IntPtr h, out int pid);
    public delegate bool EnumProc(IntPtr h, IntPtr l);
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }

    /// <summary>按标题找一个进程的可见顶层窗口。一个进程有两个窗口时，MainWindowHandle 只给其中一个。</summary>
    public static IntPtr HwndByTitle(int pid, string title) {
        IntPtr found = IntPtr.Zero;
        EnumWindows((h, l) => {
            int p; GetWindowThreadProcessId(h, out p);
            if (p != pid || !IsWindowVisible(h)) return true;
            var sb = new System.Text.StringBuilder(256);
            GetWindowTextW(h, sb, 256);
            if (sb.ToString() == title) { found = h; return false; }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    /// <summary>
    /// 让这个进程按真实像素说话。
    ///
    /// 不声明 DPI 感知的话，Windows 会把坐标虚拟化：系统缩放 125% 时，
    /// 一个 400x840 的窗口在 GetWindowRect 眼里只有 320x672，
    /// CopyFromScreen 也只截到左上角那一块——底部按钮会凭空「消失」，
    /// 看起来像是程序漏画了。
    /// </summary>
    public static void BeDpiAware() {
        try { SetThreadDpiAwarenessContext((IntPtr)(-4)); } catch { }
    }
}
'@ -Language CSharp

[W]::BeDpiAware()

$root   = Split-Path -Parent $PSScriptRoot
$shot   = Join-Path $env:TEMP 'dragon-butler-v2'
$null   = New-Item -ItemType Directory -Force -Path $shot

if ($Exe -eq '') {
    $cand = Get-ChildItem (Join-Path $root '发布\v2') -Directory -ErrorAction SilentlyContinue |
            ForEach-Object { Join-Path $_.FullName 'DragonButler.App.exe' } |
            Where-Object { Test-Path $_ } |
            Select-Object -First 1
    if (-not $cand) { throw '找不到发布目录里的 exe，先跑 scripts\package-v2.ps1' }
    $Exe = $cand
}

function Shot([string] $name, [IntPtr] $hwnd) {
    # 提到最前再拍，否则拍到的是压在它上面的窗口
    $null = [W]::SetWindowPos($hwnd, [IntPtr](-1), 0, 0, 0, 0, 0x0001 -bor 0x0002 -bor 0x0040)
    $null = [W]::SetForegroundWindow($hwnd)
    Start-Sleep -Milliseconds 700
    $r = New-Object W+RECT
    $null = [W]::GetWindowRect($hwnd, [ref] $r)
    $w = $r.Right - $r.Left
    $h = $r.Bottom - $r.Top
    $bmp = New-Object System.Drawing.Bitmap $w, $h
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($r.Left, $r.Top, 0, 0, $bmp.Size)
    $g.Dispose()
    $path = Join-Path $shot $name
    $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    $null = [W]::SetWindowPos($hwnd, [IntPtr](-2), 0, 0, 0, 0, 0x0001 -bor 0x0002 -bor 0x0010)
    Write-Host ("   截图 " + $name + "  " + $w + "x" + $h)
}

function Find([IntPtr] $hwnd, [string] $automationId, [int] $timeoutSec = 10) {
    $win = [System.Windows.Automation.AutomationElement]::FromHandle($hwnd)
    $cond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $automationId)
    $deadline = (Get-Date).AddSeconds($timeoutSec)
    while ((Get-Date) -lt $deadline) {
        $el = $win.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
        if ($el) { return $el }
        Start-Sleep -Milliseconds 250
    }
    return $null
}

function TextOf([IntPtr] $hwnd, [string] $automationId) {
    $el = Find $hwnd $automationId 3
    if (-not $el) { return '<找不到>' }
    return $el.Current.Name
}

Write-Host ''
Write-Host '=== T0 自测：从双击到跑完 ===' -ForegroundColor Cyan
Write-Host "exe: $Exe"

Get-Process -Name DragonButler.App -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Seconds 1

Write-Host ''
Write-Host '[1] 双击 exe'
$proc = Start-Process -FilePath $Exe -WorkingDirectory (Split-Path $Exe) -PassThru
$hwnd = [IntPtr]::Zero
$deadline = (Get-Date).AddSeconds(30)
while ((Get-Date) -lt $deadline) {
    $proc.Refresh()
    if ($proc.HasExited) { throw "程序起来了又退了，退出码 $($proc.ExitCode)" }
    if ($proc.MainWindowHandle -ne 0) { $hwnd = $proc.MainWindowHandle; break }
    Start-Sleep -Milliseconds 300
}
if ($hwnd -eq [IntPtr]::Zero) { throw '30 秒内没等到主窗口' }
Write-Host "    窗口出来了：pid $($proc.Id)，标题「$($proc.MainWindowTitle)」"
Shot 't0-1-launcher.png' $hwnd

Write-Host ''
Write-Host '[2] 点「一条龙」卡片'
$card = Find $hwnd 'Launcher_Card_Dragon' 20
if (-not $card) { throw '找不到「一条龙」卡片（等满 20 秒）' }
$null = $card.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
Start-Sleep -Seconds 2

# 功能窗是独立窗口。同一个进程有两个窗口时，MainWindowHandle 只会给其中一个，
# 而且 WPF 的无边框窗口跨进程读 GetWindowText 拿到的是空串——
# 所以走 UIA：按进程序号筛出这个程序的所有顶层窗口，再看名字。
function TopWindow([int] $processId, [string] $name) {
    $cond = New-Object System.Windows.Automation.AndCondition(
        (New-Object System.Windows.Automation.PropertyCondition(
            [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $processId)),
        (New-Object System.Windows.Automation.PropertyCondition(
            [System.Windows.Automation.AutomationElement]::NameProperty, $name)))
    $el = [System.Windows.Automation.AutomationElement]::RootElement.FindFirst(
        [System.Windows.Automation.TreeScope]::Children, $cond)
    if ($el) { return $el }
    return $null
}

$fhwnd = [IntPtr]::Zero
$deadline = (Get-Date).AddSeconds(15)
while ((Get-Date) -lt $deadline) {
    $el = TopWindow $proc.Id '一条龙'
    if ($el) { $fhwnd = [IntPtr] $el.Current.NativeWindowHandle; break }
    Start-Sleep -Milliseconds 300
}
if ($fhwnd -eq [IntPtr]::Zero) { throw '点了卡片但「一条龙」窗口没出来' }
Write-Host "    功能窗出来了：标题「一条龙」"
Shot 't0-2-panel.png' $fhwnd

Write-Host ''
Write-Host '[3] 开跑之前的计划那一行'
Write-Host ("    计划：" + (TextOf $fhwnd 'Bgi_PlanText'))

Write-Host ''
Write-Host '[4] 点「开始跑」'
$start = Find $fhwnd 'Bgi_Start' 10
if (-not $start) { throw '找不到「开始跑」按钮' }
$null = $start.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
Start-Sleep -Seconds 4
Write-Host ("    状态：" + (TextOf $fhwnd 'Bgi_StateText'))
Shot 't0-3-running.png' $fhwnd

Write-Host ''
Write-Host '[5] 等它跑完（最多 ' + $Seconds + ' 秒）'
$last = ''
$done = $false
$deadline = (Get-Date).AddSeconds($Seconds)
while ((Get-Date) -lt $deadline) {
    $state = TextOf $fhwnd 'Bgi_StateText'
    if ($state -ne $last) {
        $stamp = (Get-Date).ToString('HH:mm:ss')
        Write-Host "    [$stamp] $state"
        $last = $state
    }
    if ($state -match '已完成|已失败') { $done = $true; break }
    Start-Sleep -Seconds 3
}

Write-Host ''
Write-Host '[6] 收尾'
$state = TextOf $fhwnd 'Bgi_StateText'
$detail = TextOf $fhwnd 'Bgi_DetailText'
$evid = TextOf $fhwnd 'Bgi_EvidenceText'
Write-Host "    状态：$state"
Write-Host "    结论：$detail"
Write-Host "    依据：$evid"
Shot 't0-4-done.png' $fhwnd

Start-Sleep -Seconds 3
$bgi = @(Get-Process -Name BetterGI -ErrorAction SilentlyContinue).Count
$ys  = @(Get-Process -Name YuanShen -ErrorAction SilentlyContinue).Count
Write-Host "    残留：BetterGI $bgi 个，原神 $ys 个"

Write-Host ''
Write-Host '=== 结果 ==='
if (-not $done) { Write-Host '超时，没等到终态' -ForegroundColor Yellow }
elseif ($state -match '已完成') { Write-Host '跑成了' -ForegroundColor Green }
else { Write-Host '跑砸了（这条要如实报）' -ForegroundColor Yellow }
Write-Host "截图在：$shot"
Write-Host "程序还开着，pid $($proc.Id)。看完手动关，或者运行：Stop-Process -Id $($proc.Id)"
