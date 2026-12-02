#Requires -Version 5.1
<#
v2 / R1 真机自测：一条龙的四条路径，每条都截图。

用法
    .\scripts\r1-self-check.ps1 -Mode done        # ① 正常跑完
    .\scripts\r1-self-check.ps1 -Mode stop        # ② 跑一会儿点「停下」
    .\scripts\r1-self-check.ps1 -Mode stall       # ③ 制造卡住，等它报「卡住不动了」
    .\scripts\r1-self-check.ps1 -Mode stall-stop  # ④ 卡住之后点「停下」

    -Seconds    最多等多少秒（默认 300）
    -StopAfter  第几秒点「停下」（stop / stall-stop 用，默认 20 / 25）
    -Threshold  卡住门槛，秒（stall / stall-stop 用，默认 45）
    -SuspendAfter  第几秒把 BetterGI 和游戏一起挂起（制造真卡住，0 表示不挂）

它做的事和用户手动点的一模一样：起真进程、点真按钮、读界面上的字。
唯一不是手点的地方是「点按钮」用 UIA 的 Invoke——和手点的效果相同。
#>

[CmdletBinding()]
param(
    [ValidateSet('done', 'stop', 'stall', 'stall-stop')]
    [string] $Mode = 'done',
    [string] $Exe = '',
    [int] $Seconds = 300,
    [int] $StopAfter = 20,
    [int] $Threshold = 45,
    [int] $SuspendAfter = 0
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type -AssemblyName System.Drawing

Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class W {
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr ctx);
    public struct RECT { public int Left, Top, Right, Bottom; }
    public static void Dpi() { try { SetThreadDpiAwarenessContext((IntPtr)(-4)); } catch { } }
}
'@

[W]::Dpi()

# 制造「真卡住」只有一个办法：把进程挂起。
# 断网不行——BGI 卡住时本来就不写日志，网断了它还是那个样子，分不出是卡住还是正常在等。
Add-Type -TypeDefinition @'
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
public static class Suspender {
    [DllImport("ntdll.dll")] static extern int NtSuspendProcess(IntPtr h);
    [DllImport("ntdll.dll")] static extern int NtResumeProcess(IntPtr h);

    public static int Suspend(params string[] names) {
        int n = 0;
        foreach (string name in names) {
            foreach (Process p in Process.GetProcessesByName(name)) {
                try { if (NtSuspendProcess(p.Handle) == 0) n++; } catch { }
            }
        }
        return n;
    }

    public static int Resume(params string[] names) {
        int n = 0;
        foreach (string name in names) {
            foreach (Process p in Process.GetProcessesByName(name)) {
                try { if (NtResumeProcess(p.Handle) == 0) n++; } catch { }
            }
        }
        return n;
    }
}
'@

$suspended = $false
function Unsuspend {
    if (-not $script:suspended) { return }
    $n = [Suspender]::Resume('BetterGI', 'YuanShen')
    Write-Host "    已恢复 $n 个挂起的进程"
    $script:suspended = $false
}

$shot = Join-Path $env:TEMP 'dragon-butler-v2'
New-Item -ItemType Directory -Force -Path $shot | Out-Null

if ([string]::IsNullOrWhiteSpace($Exe)) {
    $Exe = Join-Path (Split-Path $PSScriptRoot -Parent) '发布\v2\DragonButler-v2-v0.1-win-x64\DragonButler.App.exe'
}
if (-not (Test-Path $Exe)) { throw "找不到程序：$Exe" }

function Shot([string] $name, [IntPtr] $hwnd) {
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

function Press([IntPtr] $hwnd, [string] $automationId) {
    $el = Find $hwnd $automationId 10
    if (-not $el) { throw "找不到按钮：$automationId" }
    $null = $el.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
}

function TopWindow([int] $processId, [string] $name) {
    $cond = New-Object System.Windows.Automation.AndCondition(
        (New-Object System.Windows.Automation.PropertyCondition(
            [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $processId)),
        (New-Object System.Windows.Automation.PropertyCondition(
            [System.Windows.Automation.AutomationElement]::NameProperty, $name)))
    return [System.Windows.Automation.AutomationElement]::RootElement.FindFirst(
        [System.Windows.Automation.TreeScope]::Children, $cond)
}

$tag = $Mode
Write-Host ''
Write-Host "=== R1 真机自测：$Mode ===" -ForegroundColor Cyan
Write-Host "exe: $Exe"

Get-Process -Name DragonButler.App -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
Get-Process -Name BetterGI -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Seconds 1

# stall 那两条要把「多久没动静算卡住」压到很短，否则等十分钟没法测。
# 这是联调钩子，产品默认值仍是设置里那个（10 分钟）。
if ($Mode -eq 'stall' -or $Mode -eq 'stall-stop') {
    $env:DRAGONBUTLER_DRAGON_THRESHOLD_SECONDS = [string] $Threshold
    Write-Host "    卡住门槛压到 $Threshold 秒（联调钩子，出厂默认 10 分钟）"
}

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
Write-Host "    窗口出来了：pid $($proc.Id)"
Shot "r1-$tag-1-launcher.png" $hwnd

Write-Host ''
Write-Host '[2] 点「一条龙」卡片'
$card = Find $hwnd 'Launcher_Card_Dragon' 20
if (-not $card) { throw '找不到「一条龙」卡片' }
$null = $card.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
Start-Sleep -Seconds 2

$fhwnd = [IntPtr]::Zero
$deadline = (Get-Date).AddSeconds(15)
while ((Get-Date) -lt $deadline) {
    $el = TopWindow $proc.Id '一条龙'
    if ($el) { $fhwnd = [IntPtr] $el.Current.NativeWindowHandle; break }
    Start-Sleep -Milliseconds 300
}
if ($fhwnd -eq [IntPtr]::Zero) { throw '「一条龙」窗口没出来' }
Write-Host '    功能窗出来了'
Write-Host ("    开跑之前：" + (TextOf $fhwnd 'Bgi_StateText') + ' / ' + (TextOf $fhwnd 'Bgi_ElapsedText'))
Shot "r1-$tag-2-before.png" $fhwnd

Write-Host ''
Write-Host '[3] 点「开始跑」'
Press $fhwnd 'Bgi_Start'
Start-Sleep -Seconds 4
Write-Host ("    状态：" + (TextOf $fhwnd 'Bgi_StateText'))
Write-Host ("    耗时：" + (TextOf $fhwnd 'Bgi_ElapsedText'))
Shot "r1-$tag-3-running.png" $fhwnd

$stoppedAt = -1
$last = ''
$final = ''
$sw = [System.Diagnostics.Stopwatch]::StartNew()
$deadline = (Get-Date).AddSeconds($Seconds)

while ((Get-Date) -lt $deadline) {
    $state = TextOf $fhwnd 'Bgi_StateText'
    if ($state -ne $last) {
        Write-Host ("    [{0}] {1}  /  {2}" -f (Get-Date).ToString('HH:mm:ss'), $state, (TextOf $fhwnd 'Bgi_ElapsedText'))
        $last = $state
    }

    # 到了设定的秒数就把进程挂起：日志不再长、进程也不退，这就是「真卡住」。
    if ($SuspendAfter -gt 0 -and -not $suspended -and $sw.Elapsed.TotalSeconds -ge $SuspendAfter) {
        $n = [Suspender]::Suspend('BetterGI', 'YuanShen')
        $suspended = $true
        Write-Host ("    [{0}] 挂起了 {1} 个进程（BetterGI / 原神），制造真卡住" -f (Get-Date).ToString('HH:mm:ss'), $n) -ForegroundColor Yellow
        Shot "r1-$tag-4-suspended.png" $fhwnd
    }

    # 到了设定的秒数就点「停下」（只在 stop / stall-stop 这两条路径上）
    if (($Mode -eq 'stop' -or $Mode -eq 'stall-stop') -and $stoppedAt -lt 0 -and $sw.Elapsed.TotalSeconds -ge $StopAfter) {
        Write-Host ("    [{0}] 点「停下」" -f (Get-Date).ToString('HH:mm:ss')) -ForegroundColor Yellow
        Shot "r1-$tag-4-before-stop.png" $fhwnd
        Press $fhwnd 'Bgi_Stop'
        $stoppedAt = [int] $sw.Elapsed.TotalSeconds
        Start-Sleep -Seconds 3
        Write-Host ("    停下之后：" + (TextOf $fhwnd 'Bgi_StateText') + ' / ' + (TextOf $fhwnd 'Bgi_ElapsedText'))
        Shot "r1-$tag-5-stopped.png" $fhwnd
        $final = TextOf $fhwnd 'Bgi_StateText'
        break
    }

    if ($state -match '已完成|已失败|已停止') { $final = $state; break }
    if ($Mode -eq 'stall' -and $state -match '卡住不动了') {
        $final = $state
        Shot "r1-$tag-6-stalled.png" $fhwnd
        break
    }
    Start-Sleep -Seconds 3
}
$sw.Stop()

Write-Host ''
Write-Host '[4] 收尾读数'
Write-Host ("    状态：" + (TextOf $fhwnd 'Bgi_StateText'))
Write-Host ("    耗时：" + (TextOf $fhwnd 'Bgi_ElapsedText'))
Write-Host ("    结论：" + (TextOf $fhwnd 'Bgi_DetailText'))
Write-Host ("    依据：" + (TextOf $fhwnd 'Bgi_EvidenceText'))
Write-Host ("    喊人：" + (TextOf $fhwnd 'Bgi_ThresholdText'))
Shot "r1-$tag-7-final.png" $fhwnd

# 挂起过的进程必须先恢复：挂着的进程杀不干净，残留检查会误报。
Unsuspend

Start-Sleep -Seconds 4
$bgi = @(Get-Process -Name BetterGI -ErrorAction SilentlyContinue).Count
$ys = @(Get-Process -Name YuanShen -ErrorAction SilentlyContinue).Count
Write-Host "    残留：BetterGI $bgi 个，原神 $ys 个"

if ($Mode -eq 'stop' -or $Mode -eq 'stall-stop') {
    $proc.Refresh()
    Write-Host "    管家进程还在（$(-not $proc.HasExited)）——停下只停这一趟，不该把程序一起关掉"
}

Write-Host ''
Write-Host '=== 结果 ==='
Write-Host ("终态：" + $final)
if ($bgi -eq 0 -and $ys -eq 0) { Write-Host '三方无残留' -ForegroundColor Green }
else { Write-Host "还有残留：BetterGI $bgi，原神 $ys" -ForegroundColor Yellow }
Write-Host "截图在：$shot"

Write-Host ''
Write-Host "程序还开着，pid $($proc.Id)。收尾：Stop-Process -Id $($proc.Id) -Force"
