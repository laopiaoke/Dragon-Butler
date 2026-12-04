#Requires -Version 5.1
<#
.SYNOPSIS
    R3-B+ 的联合实测：跑一趟一条龙 → 等倒计时 → 让它真关机。

.DESCRIPTION
    这个脚本存在的理由：关机那一刻本进程会跟着一起没了，所以每走一步都要
    先把「这一刻看到了什么」落盘，再往下走。重开机后靠这份 jsonl 和截图回看。

    时间线写在 %LOCALAPPDATA%\DragonButler\v2\r3b-evidence\timeline.jsonl，
    截图也放同一目录。这两个位置关机重启后都还在。

.PARAMETER DryRun
    演习：给 App 设 DRAGONBUTLER_SHUTDOWN_DRYRUN，命令不会真发出去。
    只用来验证脚本自己能走通，不算验收。

.PARAMETER WaitMinutes
    等一条龙跑完的上限，默认 20 分钟。
#>
param(
    [switch]$DryRun,
    [int]$WaitMinutes = 20,
    [string]$Exe = ""
)

$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms

if (-not ('R3bRect' -as [type])) {
    Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public struct R3bRect { public int Left, Top, Right, Bottom; }
public class R3bWin {
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out R3bRect r);
    [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr ctx);
}
"@ -Language CSharp
}

$script:Evidence = Join-Path $env:LOCALAPPDATA 'DragonButler\v2\r3b-evidence'
if (-not (Test-Path $script:Evidence)) { New-Item -ItemType Directory -Path $script:Evidence -Force | Out-Null }
$script:Timeline = Join-Path $script:Evidence 'timeline.jsonl'
$script:Step = 0

function Note([string]$text) {
    $line = '{0}  {1}' -f (Get-Date -Format 'HH:mm:ss'), $text
    Write-Host $line
    $obj = [ordered]@{ at = (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'); step = $text }
    Add-Content -Path $script:Timeline -Value ($obj | ConvertTo-Json -Compress) -Encoding UTF8
}

function Shot([string]$tag) {
    $script:Step++
    $name = 'r3b-{0:D2}-{1}.png' -f $script:Step, $tag
    $path = Join-Path $script:Evidence $name
    $r = New-Object R3bRect
    [void][R3bWin]::SetThreadDpiAwarenessContext([IntPtr](-4))
    $screen = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $bmp = New-Object System.Drawing.Bitmap $screen.Width, $screen.Height
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($screen.X, $screen.Y, 0, 0, $bmp.Size)
    $g.Dispose()
    $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    Note "截图 $name"
    return $path
}

function Find-ById($root, [string]$id, [int]$timeoutMs = 8000) {
    $cond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $id)
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    while ($sw.ElapsedMilliseconds -lt $timeoutMs) {
        $found = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
        if ($found) { return $found }
        Start-Sleep -Milliseconds 300
    }
    throw "找不到控件 $id"
}

function Find-OrNull($root, [string]$id) {
    $cond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $id)
    return $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
}

function Text-Of($el) {
    if (-not $el) { return '' }
    # 先试 ValuePattern：TextBox 的 Current.Name 拿到的是 AutomationProperties.Name
    # （我们给它设了「关机前等几秒」这种标签），真值在 ValuePattern 里。
    try {
        $vp = $el.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
        if ($null -ne $vp) { return $vp.Current.Value }
    } catch { }
    return $el.Current.Name
}

function Invoke-El($el) {
    try {
        $p = $el.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
        $p.Invoke()
        return
    } catch { }
    try {
        $p = $el.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
        $p.Toggle()
        return
    } catch { }
    throw '这个控件既不能点也不能勾'
}

function Top-Window([string]$title) {
    $cond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::NameProperty, $title)
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    while ($sw.ElapsedMilliseconds -lt 40000) {
        $w = [System.Windows.Automation.AutomationElement]::RootElement.FindFirst(
            [System.Windows.Automation.TreeScope]::Children, $cond)
        if ($w) { return $w }
        Start-Sleep -Milliseconds 400
    }
    throw "等不到窗口「$title」"
}

# ---------- 0. 前置：确认游戏已经在主界面 ----------
$logPath = Join-Path $env:USERPROFILE 'AppData\LocalLow\miHoYo\原神\output_log.txt'
Note ('游戏日志：' + $logPath + '（存在=' + (Test-Path $logPath) + '）')
$uidFile = Join-Path $env:USERPROFILE 'AppData\LocalLow\miHoYo\原神\UidInfo.txt'
if (Test-Path $uidFile) { Note ('已登录过的 UID=' + (Get-Content $uidFile -Encoding UTF8 -Raw).Trim()) }

$game = Get-Process -Name YuanShen -ErrorAction SilentlyContinue
Note ('开跑前：原神进程 ' + @($game).Count + ' 个，BetterGI ' + @(Get-Process -Name BetterGI -ErrorAction SilentlyContinue).Count + ' 个')

# ---------- 1. 起管家 ----------
Get-Process -Name 'DragonButler.App' -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 500

if (-not $Exe) {
    $Exe = (Get-ChildItem 'src\DragonButler.App\bin\Release' -Recurse -Filter 'DragonButler.App.exe' |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1).FullName
}
Note ('启动器：' + $Exe)

$psi = New-Object System.Diagnostics.ProcessStartInfo
$psi.FileName = $Exe
$psi.WorkingDirectory = Split-Path $Exe
$psi.UseShellExecute = $false
if ($DryRun) {
    $psi.Environment['DRAGONBUTLER_SHUTDOWN_DRYRUN'] = (Join-Path $script:Evidence 'dryrun.log')
    Note '演习模式：关机命令只会写进 dryrun.log'
}
$proc = [System.Diagnostics.Process]::Start($psi)
Note ('启动器 pid=' + $proc.Id)

$launcher = Top-Window '一条龙管家'
Note '主窗出来了'
Shot 'launcher' | Out-Null

# ---------- 2. 打开一条龙卡，确认两个开关 ----------
Invoke-El (Find-ById $launcher 'Launcher_Card_Dragon')
Start-Sleep -Milliseconds 1200
$dragon = Top-Window '一条龙'
Note '功能窗：一条龙'

$shutdownToggle = Find-ById $dragon 'Shutdown_Enabled'
$state = $shutdownToggle.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState
Note ('关机开关 = ' + $state)
if ($state -ne 'On') { Invoke-El $shutdownToggle; Note '已把它勾上' }

Note ('反悔时间 = ' + (Text-Of (Find-ById $dragon 'Shutdown_Seconds')) + ' 秒')
Shot 'armed' | Out-Null

$runKey = (Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name DragonButler -ErrorAction SilentlyContinue).DragonButler
Note ('注册表自启项 = ' + $runKey)

# ---------- 3. 点开始跑 ----------
Note ('起跑前状态：' + (Text-Of (Find-ById $dragon 'Bgi_StateText')))
Invoke-El (Find-ById $dragon 'Bgi_Start')
Note '已点「开始跑」'

# 等它进运行态。这里必须轮询：点下去只是把点击投给 UI 线程，
# 真正的 StartWith 要等 BetterGI 起来、信号源挂上才会写「运行中」。
$sw = [System.Diagnostics.Stopwatch]::StartNew()
$running = $false
while ($sw.Elapsed.TotalMinutes -lt 3) {
    Start-Sleep -Seconds 2
    $s = Text-Of (Find-OrNull $dragon 'Bgi_StateText')
    if ($s -and $s -ne '还没开始') { Note ('状态变成：' + $s); $running = $true; break }
}
if (-not $running) {
    Shot 'never-started' | Out-Null
    throw '点了开始跑，三分钟都没进运行态。先查日志，别往下走。'
}
Shot 'running' | Out-Null

# ---------- 4. 等一条龙结束 ----------
$sw.Restart()
$ended = ''
while ($sw.Elapsed.TotalMinutes -lt $WaitMinutes) {
    Start-Sleep -Seconds 3
    $s = Text-Of (Find-OrNull $dragon 'Bgi_StateText')
    if ($s -match '已完成|已失败|已停止') { $ended = $s; break }
    # 顺手把「已经跑了多久」记进时间线，重开机后能看出它跑了多久
    if ($sw.Elapsed.TotalSeconds % 30 -lt 3) {
        Note ('跑着：' + $s + ' / ' + (Text-Of (Find-OrNull $dragon 'Bgi_ElapsedText')))
    }
}
if (-not $ended) {
    Shot 'timeout' | Out-Null
    throw "等了 $WaitMinutes 分钟还没结束"
}
Note ('这一趟结束：' + $ended)
Note ('结论：' + (Text-Of (Find-OrNull $dragon 'Bgi_EvidenceText')))
Shot 'ended' | Out-Null

# ---------- 5. 等倒计时出现，然后看着它数到零 ----------
$bar = $null
$sw.Restart()
while ($sw.Elapsed.TotalSeconds -lt 30) {
    $bar = Find-OrNull $dragon 'Shutdown_CountdownText'
    if ($bar) { break }
    Start-Sleep -Milliseconds 500
}
if (-not $bar) {
    Shot 'no-countdown' | Out-Null
    throw '结束了但没有倒计时。查 shutdown 开关和 ShouldArm 的判据。'
}

Note ('倒计时：' + (Text-Of $bar))
Note ('原因行：' + (Text-Of (Find-OrNull $dragon 'Shutdown_CountdownWhy')))
Shot 'countdown-start' | Out-Null

# 数到零。脚本自身会随关机一起死，所以每 5 秒落一条，最后一条就是它看到的最后状态。
$sw.Restart()
while ($sw.Elapsed.TotalMinutes -lt 3) {
    Start-Sleep -Seconds 5
    $t = Find-OrNull $dragon 'Shutdown_CountdownText'
    if (-not $t) { Note '倒计时的横条不见了（可能已发出关机命令）'; break }
    Note ('倒计时：' + (Text-Of $t))
}
Shot 'before-shutdown' | Out-Null

Note '脚本到这里松手了：关机命令如果真发出去，本会话会在几秒内断开。'
