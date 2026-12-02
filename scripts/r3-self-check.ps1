#Requires -Version 5.1
<#
.SYNOPSIS
    R3 定时关机的真机自检：跑完会倒数、倒数能取消、失败也会倒数、手动停按开关来。

.DESCRIPTION
    倒计时与留痕走的是真实代码，唯一被替换的是最后那一下 shutdown 命令——
    DRAGONBUTLER_SHUTDOWN_DRYRUN 指到一个文件，那一行会写进去，机器不关。
    这样五条路径能在同一台开发机上跑完，而「命令到底发没发」仍然有据可查。

    五条路径：
      done      跑完 → 倒数 → 取消（验证横条、秒数在走、取消后不再倒）
      fire      跑完 → 倒数到零 → 真发命令（自检模式下记账）→ 看记录文件
      fail      杀 BGI → 判失败 → 同样要倒数
      manual    手动停下 → 默认不倒数；勾上「手动停止也关机」后再停 → 要倒数
      off       开关关着 → 跑完什么都不发生

    用 DRAGONBUTLER_SHELL_SETTINGS 把设置文件指到临时目录，不碰用户自己那份。
#>
[CmdletBinding()]
param(
    [ValidateSet('done', 'fire', 'fail', 'manual', 'off')]
    [string] $Mode = 'done',

    [string] $Exe = '',

    # 自检把倒计时缩到几秒，省时间。正式默认是 60。
    [int] $Seconds = 60,

    # 改设置之后最多等多久看结果。
    [int] $WaitSeconds = 180
)

$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
Add-Type -AssemblyName System.Windows.Forms

Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;

public struct RECT { public int Left, Top, Right, Bottom; }

public static class W
{
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr ctx);
    public static void Dpi() { try { SetThreadDpiAwarenessContext((IntPtr)(-4)); } catch { } }
}
'@

[W]::Dpi()

$shot = Join-Path $env:TEMP 'dragon-butler-v2'
New-Item -ItemType Directory -Force -Path $shot | Out-Null

if ([string]::IsNullOrWhiteSpace($Exe)) {
    $Exe = Join-Path (Split-Path $PSScriptRoot -Parent) '发布\v2\DragonButler-v2-v0.1-win-x64\DragonButler.App.exe'
}
if (-not (Test-Path $Exe)) { throw "找不到程序：$Exe" }

$settingFile = Join-Path $shot 'r3-settings.json'
$dryFile = Join-Path $shot 'r3-shutdown-dryrun.log'
$journalFile = Join-Path $shot 'r3-shutdown-journal.log'

foreach ($f in @($settingFile, $dryFile, $journalFile)) {
    if (Test-Path $f) { Remove-Item $f -Force }
}

$env:DRAGONBUTLER_SHELL_SETTINGS = $settingFile
$env:DRAGONBUTLER_SHUTDOWN_DRYRUN = $dryFile
$env:DRAGONBUTLER_SHUTDOWN_LOG = $journalFile

function Shot([string] $name, [IntPtr] $hwnd) {
    $null = [W]::SetWindowPos($hwnd, [IntPtr](-1), 0, 0, 0, 0, 0x0001 -bor 0x0002 -bor 0x0040)
    $null = [W]::SetForegroundWindow($hwnd)
    Start-Sleep -Milliseconds 700
    $r = New-Object RECT
    $null = [W]::GetWindowRect($hwnd, [ref] $r)
    $w = $r.Right - $r.Left
    $h = $r.Bottom - $r.Top
    $bmp = New-Object System.Drawing.Bitmap $w, $h
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($r.Left, $r.Top, 0, 0, $bmp.Size)
    $g.Dispose()
    $bmp.Save((Join-Path $shot $name), [System.Drawing.Imaging.ImageFormat]::Png)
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
        Start-Sleep -Milliseconds 200
    }
    return $null
}

function TextOf([IntPtr] $hwnd, [string] $automationId) {
    $el = Find $hwnd $automationId 4
    if (-not $el) { return '<找不到>' }
    return $el.Current.Name
}

# 点一下。按钮走 InvokePattern，勾选框只支持 TogglePattern——
# 硬用 Invoke 会在 CheckBox 上抛「不支持该模式」，而报错信息里只写模式名，看不出是哪个控件。
function Press([IntPtr] $hwnd, [string] $automationId) {
    $el = Find $hwnd $automationId 10
    if (-not $el) { throw "找不到控件：$automationId" }
    $invoke = $null
    if ($el.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref] $invoke)) {
        $null = $invoke.Invoke()
        return
    }
    $toggle = $null
    if ($el.TryGetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern, [ref] $toggle)) {
        $toggle.Toggle()
        return
    }
    throw "这个控件既不能点也不能勾：$automationId"
}

function ValueOf([IntPtr] $hwnd, [string] $automationId) {
    $el = Find $hwnd $automationId 4
    if (-not $el) { return '<找不到>' }
    try { return $el.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value }
    catch { return $el.Current.Name }
}

# 往输入框里写字，然后按一次 TAB 让它失焦。
#
# 光 SetValue 不够：面板把「提交」挂在 LostFocus 上，而 ValuePattern 不会动键盘焦点，
# 失焦事件永远不来，值看着改了、磁盘上是旧的——这种假成功比报错难查得多。
function SetBox([IntPtr] $hwnd, [string] $automationId, [string] $text) {
    $el = Find $hwnd $automationId 10
    if (-not $el) { throw "找不到输入框：$automationId" }
    $el.SetFocus()
    Start-Sleep -Milliseconds 250
    $null = $el.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($text)
    Start-Sleep -Milliseconds 250
    [System.Windows.Forms.SendKeys]::SendWait("{TAB}")
    Start-Sleep -Milliseconds 700
}

function ToggleOf([IntPtr] $hwnd, [string] $automationId) {
    $el = Find $hwnd $automationId 10
    if (-not $el) { throw "找不到勾选框：$automationId" }
    $state = $el.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState
    return $state -eq [System.Windows.Automation.ToggleState]::On
}

function SetToggle([IntPtr] $hwnd, [string] $automationId, [bool] $on) {
    $el = Find $hwnd $automationId 10
    if (-not $el) { throw "找不到勾选框：$automationId" }
    $pattern = $el.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
    $now = $pattern.Current.ToggleState -eq [System.Windows.Automation.ToggleState]::On
    if ($now -ne $on) { $pattern.Toggle() }
    Start-Sleep -Milliseconds 400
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

function OpenDragonCard([IntPtr] $launcher) {
    $card = Find $launcher 'Launcher_Card_Dragon' 20
    if (-not $card) { throw '找不到「一条龙」卡片' }
    Start-Sleep -Milliseconds 300
    $null = $card.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Seconds 1
}

function WaitFeatureWindow([int] $processId) {
    $deadline = (Get-Date).AddSeconds(15)
    while ((Get-Date) -lt $deadline) {
        $el = TopWindow $processId '一条龙'
        if ($el) { return [IntPtr] $el.Current.NativeWindowHandle }
        Start-Sleep -Milliseconds 300
    }
    throw '「一条龙」窗口没出来'
}

# 轮询一个条件。条件里现查 UIA，不用缓存的值——秒数每秒都在变。
function WaitFor([scriptblock] $condition, [int] $timeoutSec, [string] $what) {
    $deadline = (Get-Date).AddSeconds($timeoutSec)
    while ((Get-Date) -lt $deadline) {
        if (& $condition) { return $true }
        Start-Sleep -Milliseconds 500
    }
    Write-Host ("   等不到：" + $what) -ForegroundColor Yellow
    return $false
}

Write-Host ''
Write-Host "=== R3 真机自测：$Mode ===" -ForegroundColor Cyan
Write-Host "exe: $Exe"
Write-Host "倒计时：$Seconds 秒（自检缩短，正式默认 60）"
Write-Host "设置文件：$settingFile"
Write-Host "关机命令记录：$dryFile（自检模式，机器不会关）"

Get-Process -Name DragonButler.App -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
Get-Process -Name BetterGI -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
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
Write-Host "    窗口出来了：pid $($proc.Id)"

OpenDragonCard $hwnd
$fhwnd = WaitFeatureWindow $proc.Id
Write-Host '    功能窗出来了'

$log = New-Object System.Collections.ArrayList
function Note([string] $text) {
    Write-Host ("    " + $text)
    $null = $log.Add($text)
}

$result = 'FAIL'
try {
    # ---- 先按 mode 把开关摆好 ----
    Write-Host ''
    Write-Host '[2] 摆开关'
    SetBox $fhwnd 'Shutdown_Seconds' "$Seconds"

    switch ($Mode) {
        'off' {
            SetToggle $fhwnd 'Shutdown_Enabled' $false
            Note ("开关状态：" + (ToggleOf $fhwnd 'Shutdown_Enabled'))
        }
        'manual' {
            SetToggle $fhwnd 'Shutdown_Enabled' $true
            SetToggle $fhwnd 'Shutdown_OnManualStop' $false
            Note ("开关：" + (ToggleOf $fhwnd 'Shutdown_Enabled') + "，手动停也关：" + (ToggleOf $fhwnd 'Shutdown_OnManualStop'))
        }
        default {
            SetToggle $fhwnd 'Shutdown_Enabled' $true
            Note ("开关状态：" + (ToggleOf $fhwnd 'Shutdown_Enabled'))
        }
    }

    $secText = ValueOf $fhwnd 'Shutdown_Seconds'
    Note "倒计时秒数：$secText"
    if ($secText -ne "$Seconds") { throw "秒数没落盘，界面上还是 $secText" }

    Shot "r3-$Mode-1-armed.png" $fhwnd

    # ---- 开跑 ----
    Write-Host ''
    Write-Host '[3] 开跑'
    Press $fhwnd 'Bgi_Start'
    $running = WaitFor { (TextOf $fhwnd 'Bgi_StateText') -like '运行中*' } 60 '进入运行中'
    Note ("跑起来了：" + $running + "  状态=" + (TextOf $fhwnd 'Bgi_StateText'))

    if ($Mode -eq 'fail') {
        Write-Host ''
        Write-Host '[3b] 杀掉 BetterGI，制造失败'
        $bgi = @(Get-Process -Name BetterGI -ErrorAction SilentlyContinue)
        if ($bgi.Count -eq 0) { throw '没找到 BetterGI 进程，杀不了' }
        Note ("杀之前 BetterGI pid=" + (($bgi | ForEach-Object { $_.Id }) -join ','))
        $bgi | Stop-Process -Force
    }

    if ($Mode -eq 'manual') {
        Write-Host ''
        Write-Host '[3c] 等一会儿再手动停下'
        Start-Sleep -Seconds 12
        Press $fhwnd 'Bgi_Stop'
    }

    # ---- 等结束 ----
    Write-Host ''
    Write-Host '[4] 等这一趟结束'
    $ended = WaitFor { @('已完成', '已失败', '已停止') -contains (TextOf $fhwnd 'Bgi_StateText') } $WaitSeconds '进入终态'
    $state = TextOf $fhwnd 'Bgi_StateText'
    Note "终态：$state（等到了：$ended）"
    Shot "r3-$Mode-2-ended.png" $fhwnd

    # ---- 看倒计时 ----
    Write-Host ''
    Write-Host '[5] 看倒计时横条'
    $barUp = $false
    if ($Mode -eq 'off') {
        Start-Sleep -Seconds 3
        $barUp = $null -ne (Find $fhwnd 'Shutdown_CountdownText' 2)
        Note ("开关关着时横条出现：" + $barUp)
        if ($barUp) { throw '开关关着却开始倒数了' }
    }
    elseif ($Mode -eq 'manual') {
        Start-Sleep -Seconds 3
        $barUp = $null -ne (Find $fhwnd 'Shutdown_CountdownText' 2)
        Note ("手动停后横条出现：" + $barUp + "（没勾就该是 False）")
        if ($barUp) { throw '没勾「手动停止也关机」，却开始倒数了' }

        Write-Host ''
        Write-Host '[5b] 勾上「手动停止也关机」，再跑一趟再停'
        SetToggle $fhwnd 'Shutdown_OnManualStop' $true
        Note ("勾上了：" + (ToggleOf $fhwnd 'Shutdown_OnManualStop'))
        Press $fhwnd 'Bgi_Start'
        $null = WaitFor { (TextOf $fhwnd 'Bgi_StateText') -like '运行中*' } 60 '第二趟跑起来'
        Start-Sleep -Seconds 12
        Press $fhwnd 'Bgi_Stop'
        $null = WaitFor { (TextOf $fhwnd 'Bgi_StateText') -eq '已停止' } 60 '第二趟停下'
        $ok = WaitFor { $null -ne (Find $fhwnd 'Shutdown_CountdownText' 1) } 15 '手动停后开始倒数'
        Note ("勾了之后手动停，横条出现：" + $ok)
        if (-not $ok) { throw '勾了「手动停止也关机」，停下却没倒数' }
        $barUp = $true
    }
    else {
        $barUp = WaitFor { $null -ne (Find $fhwnd 'Shutdown_CountdownText' 1) } 20 '开始倒数'
        if (-not $barUp) { throw "终态是 $state，但没有开始倒数" }
        Note ("倒计时文案：" + (TextOf $fhwnd 'Shutdown_CountdownText'))
        Note ("原因一行：" + (TextOf $fhwnd 'Shutdown_CountdownWhy'))
    }

    if ($barUp) {
        Shot "r3-$Mode-3-countdown.png" $fhwnd

        if ($Mode -eq 'done') {
            Write-Host ''
            Write-Host '[6] 点取消关机'
            $before = TextOf $fhwnd 'Shutdown_CountdownText'
            Start-Sleep -Seconds 2
            $after = TextOf $fhwnd 'Shutdown_CountdownText'
            Note ("秒数在走：$before → $after")
            if ($before -eq $after) { throw '倒计时没有在走' }

            Press $fhwnd 'Shutdown_Cancel'
            Start-Sleep -Seconds 1
            $gone = $null -eq (Find $fhwnd 'Shutdown_CountdownText' 3)
            Note ("取消后横条收起：" + $gone)
            Note ("界面说明：" + (TextOf $fhwnd 'Shutdown_LastNote'))
            Shot "r3-$Mode-4-canceled.png" $fhwnd
            if (-not $gone) { throw '取消了横条还在' }

            Start-Sleep -Seconds 4
            $still = $null -ne (Find $fhwnd 'Shutdown_CountdownText' 1)
            $fired = (Test-Path $dryFile) -and ((Get-Content $dryFile -Raw).Length -gt 0)
            Note ("取消之后又自己倒数回来：" + $still + "，命令是否发过：" + $fired)
            if ($still -or $fired) { throw '取消之后还是发了关机命令' }
            $result = 'PASS'
        }
        elseif ($Mode -eq 'fire') {
            Write-Host ''
            Write-Host '[6] 等它数到零'
            $fired = WaitFor { (Test-Path $dryFile) -and ((Get-Content $dryFile -Raw).Length -gt 0) } ($Seconds + 30) '关机命令被发出'
            Note ("命令发出：" + $fired)
            if (Test-Path $dryFile) { (Get-Content $dryFile -Encoding UTF8) | ForEach-Object { Note ("关命令记录：" + $_) } }
            Note ("留痕：" + (TextOf $fhwnd 'Shutdown_LastNote'))
            Shot "r3-$Mode-5-fired.png" $fhwnd
            if (-not $fired) { throw '倒计时到零却没发命令' }
            $result = 'PASS'
        }
        else {
            Press $fhwnd 'Shutdown_Cancel'
            Start-Sleep -Seconds 1
            Note ("已取消，界面：" + (TextOf $fhwnd 'Shutdown_LastNote'))
            Shot "r3-$Mode-4-canceled.png" $fhwnd
            $result = 'PASS'
        }
    }
    elseif ($Mode -eq 'off') {
        Start-Sleep -Seconds 3
        $fired = (Test-Path $dryFile) -and ((Get-Content $dryFile -Raw).Length -gt 0)
        Note ("开关关着时命令是否发过：" + $fired)
        if ($fired) { throw '开关关着却发了关机命令' }
        $result = 'PASS'
    }

    # ---- 留痕落盘 ----
    Write-Host ''
    Write-Host '[7] 关机留痕'
    if (Test-Path $journalFile) {
        # 记录文件是 UTF-8：不指定编码时 Windows PowerShell 按当前代码页读，
        # 中文会变成「鍊掕鏃跺紑濮?」这种，看着像文件坏了，其实只是读错了编码。
        (Get-Content $journalFile -Encoding UTF8) | ForEach-Object { Note ("留痕：" + $_) }
    }
    else {
        Note '留痕文件还没建（只有真的开始倒数之后才会写）'
    }
}
catch {
    # 不打出异常的话，一次 FAIL 只留一行 RESULT，等于什么线索都没给。
    Note ("出错：" + $_.Exception.Message)
    Note ("位置：" + $_.InvocationInfo.PositionMessage)
}
finally {
    Write-Host ''
    Write-Host '[8] 收尾：关掉程序、清场'
    Get-Process -Name DragonButler.App -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    Get-Process -Name BetterGI -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    Start-Sleep -Seconds 2
    $left = @(
        @(Get-Process -Name DragonButler.App -ErrorAction SilentlyContinue).Count,
        @(Get-Process -Name BetterGI -ErrorAction SilentlyContinue).Count,
        @(Get-Process -Name YuanShen -ErrorAction SilentlyContinue).Count
    ) -join '/'
    Write-Host ("    残留 管家/BetterGI/原神 = " + $left)
    Write-Host ''
    $color = if ($result -eq 'PASS') { 'Green' } else { 'Red' }
    Write-Host "RESULT r3-$Mode $result" -ForegroundColor $color
    Write-Host '--- 过程记录 ---'
    $log | ForEach-Object { Write-Host ("  " + $_) }
    Exit $(if ($result -eq 'PASS') { 0 } else { 1 })
}
