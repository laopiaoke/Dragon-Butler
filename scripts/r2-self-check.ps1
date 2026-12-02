#Requires -Version 5.1
<#
.SYNOPSIS
    R2 定时启动的真机自检：到点自己跑、设置留得住、取消就不跑、忙的时候不双开。

.DESCRIPTION
    自己设计时、自己等到点、自己看结果。不做任何模拟——面板上那个「下一次」是程序
    按真实时钟算出来的，到点那一刻真的会去开 BetterGI。

    四条路径：
      fire     设一分钟后的时间 → 等它自己跑起来 → 看留痕里是不是「定时触发」→ 停下收尾
      persist  设 03:07 → 关掉功能窗 → 从启动器重新点开 → 时间和「下一次」都还在
      cancel   设一分钟后的时间 → 取消 → 等过那个点 → 一次都不该跑
      busy     先手动开跑 → 再设一分钟后的时间 → 到点时该跳过，不该开第二趟

    用 DRAGONBUTLER_SHELL_SETTINGS 把设置文件指到临时目录，不碰用户自己那份。
#>
[CmdletBinding()]
param(
    [ValidateSet('fire', 'persist', 'cancel', 'busy')]
    [string] $Mode = 'fire',

    [string] $Exe = '',

    # 设成「现在 + 这么多分钟」。1 分钟最省时间，但跨分钟边界的概率也最高，所以默认 2。
    [int] $LeadMinutes = 2,

    # 到点之后最多等多久（秒）。BGI 在等游戏进场时可能拖一分钟以上。
    [int] $Seconds = 240
)

$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes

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

# 设置文件指到临时目录：这一轮会往里写定时，不能污染用户自己那份。
$settingFile = Join-Path $shot 'r2-settings.json'
if (Test-Path $settingFile) { Remove-Item $settingFile -Force }
$env:DRAGONBUTLER_SHELL_SETTINGS = $settingFile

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

function Press([IntPtr] $hwnd, [string] $automationId) {
    $el = Find $hwnd $automationId 10
    if (-not $el) { throw "找不到按钮：$automationId" }
    $null = $el.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
}

function ValueOf([IntPtr] $hwnd, [string] $automationId) {
    $el = Find $hwnd $automationId 4
    if (-not $el) { return '<找不到>' }
    try {
        return $el.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value
    } catch {
        return $el.Current.Name
    }
}
function SetBox([IntPtr] $hwnd, [string] $automationId, [string] $text) {
    $el = Find $hwnd $automationId 10
    if (-not $el) { throw "找不到输入框：$automationId" }
    $null = $el.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($text)
    Start-Sleep -Milliseconds 200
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

# 把「现在 + N 分钟」格式成界面要的 HH:mm，并且保证离现在至少还有 MinLeadSeconds。
#
# 不保证的话会踩两种坑：19:13:50 设「加一分钟」得到 19:14，只剩 10 秒，
# 手动那趟还没跑起来就到点了；反过来只剩 2 分钟时，手动那趟 80 秒就跑完了，
# 到点早就不忙——「忙就跳过」这条路径根本没被走到。
function Upcoming([int] $plusMinutes, [int] $minLeadSeconds = 55) {
    $now = Get-Date
    $raw = $now.AddMinutes($plusMinutes)
    $t = [datetime]::new($raw.Year, $raw.Month, $raw.Day, $raw.Hour, $raw.Minute, 0)
    while (($t - $now).TotalSeconds -lt $minLeadSeconds) { $t = $t.AddMinutes(1) }
    return $t.ToString('HH:mm')
}

$target = Upcoming $LeadMinutes

Write-Host ''
Write-Host "=== R2 真机自测：$Mode ===" -ForegroundColor Cyan
Write-Host "exe: $Exe"
Write-Host "设置的定时点：$target（现在 $(Get-Date -Format 'HH:mm:ss')）"
Write-Host "设置文件：$settingFile（临时，不碰你自己的）"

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
Write-Host ("    定时初始：" + (TextOf $fhwnd 'Schedule_NextText'))

$result = 'UNKNOWN'
try {
    switch ($Mode) {

        'persist' {
            Write-Host ''
            Write-Host '[2] 设成 03:07 并保存'
            SetBox $fhwnd 'Schedule_TimeBox' '03:07'
            Press $fhwnd 'Schedule_Save'
            Start-Sleep -Seconds 1
            $first = TextOf $fhwnd 'Schedule_NextText'
            Write-Host "    保存后：$first"
            Shot "r2-persist-1-saved.png" $fhwnd

            Write-Host ''
            Write-Host '[3] 关掉功能窗，从启动器重新点开'
            $el = TopWindow $proc.Id '一条龙'
            if ($el) { $null = $el.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close() }
            Start-Sleep -Seconds 2
            OpenDragonCard $hwnd
            $fhwnd = WaitFeatureWindow $proc.Id

            $box = ValueOf $fhwnd 'Schedule_TimeBox'
            $next = TextOf $fhwnd 'Schedule_NextText'
            Write-Host "    重开之后：时间 $box / $next"
            Shot "r2-persist-2-reopened.png" $fhwnd

            $onDisk = if (Test-Path $settingFile) { Get-Content $settingFile -Raw } else { '' }
            $diskOk = $onDisk -match '03:07'
            Write-Host "    磁盘上有 03:07：$diskOk"

            if ($box -eq '03:07' -and $next -match '03:07' -and $diskOk) { $result = 'PASS' } else { $result = 'FAIL' }
        }

        'cancel' {
            Write-Host ''
            Write-Host "[2] 设成 $target 再立刻取消"
            SetBox $fhwnd 'Schedule_TimeBox' $target
            Press $fhwnd 'Schedule_Save'
            Start-Sleep -Seconds 1
            Write-Host ("    保存后：" + (TextOf $fhwnd 'Schedule_NextText'))

            Press $fhwnd 'Schedule_Cancel'
            Start-Sleep -Seconds 1
            $next = TextOf $fhwnd 'Schedule_NextText'
            $box = ValueOf $fhwnd 'Schedule_TimeBox'
            Write-Host "    取消之后：$next / 时间 $box"
            Shot "r2-cancel-1-canceled.png" $fhwnd

            Write-Host ''
            Write-Host "[3] 等到 $target 过点再看（最多等 100 秒）"
            $sw = [System.Diagnostics.Stopwatch]::StartNew()
            $fired = $false
            while ($sw.Elapsed.TotalSeconds -lt 100) {
                $state = TextOf $fhwnd 'Bgi_StateText'
                if ($state -notmatch '还没开始') { $fired = $true; Write-Host "    [!] 竟然跑了：$state" -ForegroundColor Red; break }
                Start-Sleep -Seconds 3
            }
            $sw.Stop()
            $bgi = @(Get-Process -Name BetterGI -ErrorAction SilentlyContinue).Count
            Write-Host "    过点之后状态：" + (TextOf $fhwnd 'Bgi_StateText') + "，BetterGI $bgi 个"
            Shot "r2-cancel-2-after-due.png" $fhwnd

            if (-not $fired -and $next -eq '定时已取消。' -and $box -eq $target -and $bgi -eq 0) { $result = 'PASS' } else { $result = 'FAIL' }
        }

        'busy' {
            Write-Host ''
            Write-Host "[2] 先把定时设到 $target（先设，别先跑）"
            SetBox $fhwnd 'Schedule_TimeBox' $target
            Press $fhwnd 'Schedule_Save'
            Start-Sleep -Seconds 1
            Write-Host ("    保存后：" + (TextOf $fhwnd 'Schedule_NextText'))

            # 手动那趟只跑一分多钟。先跑再设时间的话，等到点时它早跑完了，
            # 「忙就跳过」这条路根本走不到——上一次就是这么假阴性的。
            # 所以反过来：先在快到点的时候手动开跑，让「到点」落在运行中那一段里。
            $due = [datetime]::ParseExact($target, 'HH:mm', $null)
            $startAt = $due.AddSeconds(-20)
            Write-Host ''
            Write-Host ("[3] 等到 {0} 再手动开跑（让到点那一刻它正在跑）" -f $startAt.ToString('HH:mm:ss'))
            while ((Get-Date) -lt $startAt) { Start-Sleep -Milliseconds 500 }

            Press $fhwnd 'Bgi_Start'
            Start-Sleep -Seconds 3
            $state = TextOf $fhwnd 'Bgi_StateText'
            Write-Host ("    手动跑起来之后：" + $state + "（现在 " + (Get-Date -Format 'HH:mm:ss') + "）")
            if ($state -notmatch '运行中') { throw "手动那趟没跑起来：$state" }
            Shot "r2-busy-1-running-and-armed.png" $fhwnd

            Write-Host ''
            Write-Host "[4] 等过 $target，看它是不是跳过了"
            while ((Get-Date) -lt $due.AddSeconds(8)) { Start-Sleep -Milliseconds 500 }

            $sw = [System.Diagnostics.Stopwatch]::StartNew()
            $sawSkip = $false
            $skipLine = ''
            while ($sw.Elapsed.TotalSeconds -lt 30) {
                $win = [System.Windows.Automation.AutomationElement]::FromHandle($fhwnd)
                $all = $win.FindAll([System.Windows.Automation.TreeScope]::Descendants,
                    [System.Windows.Automation.Condition]::TrueCondition)
                foreach ($el in $all) {
                    $n = $el.Current.Name
                    if ($n -and $n.Contains('这一轮跳过。')) { $sawSkip = $true; $skipLine = $n; break }
                }
                if ($sawSkip) { break }
                Start-Sleep -Seconds 2
            }
            $sw.Stop()
            $state = TextOf $fhwnd 'Bgi_StateText'
            $bgi = @(Get-Process -Name BetterGI -ErrorAction SilentlyContinue).Count
            Write-Host "    过点之后：状态 $state，BetterGI $bgi 个"
            Write-Host "    看到跳过：$sawSkip"
            if ($sawSkip) { Write-Host "    那一行：$skipLine" }
            Write-Host ("    定时记录：" + (TextOf $fhwnd 'Schedule_LogSummary'))
            Shot "r2-busy-2-after-due.png" $fhwnd

            Write-Host ''
            Write-Host '[5] 停下这一趟'
            Press $fhwnd 'Bgi_Stop'
            Start-Sleep -Seconds 4
            $stateAfter = TextOf $fhwnd 'Bgi_StateText'
            Write-Host ("    停下之后：" + $stateAfter)
            Shot "r2-busy-3-stopped.png" $fhwnd

            # 判据：到点那一刻确实是「运行中」（说明第一趟还在跑），那一刻真的看到了跳过那句话，
            # 停下之后变成「已停止」，而且整轮只有一趟（$bgi 也就一个进程）。
            # 之前这里拿停下前的 $state 去比「已停止」，必然不成立——是判据写错，不是功能坏。
            if ($sawSkip -and $state -match '运行中' -and $stateAfter -match '已停止' -and $bgi -le 1) {
                $result = 'PASS'
            } else {
                $result = 'FAIL'
            }
        }
        'fire' {
            Write-Host ''
            Write-Host "[2] 把定时设到 $target 并保存"
            SetBox $fhwnd 'Schedule_TimeBox' $target
            Press $fhwnd 'Schedule_Save'
            Start-Sleep -Seconds 1
            $next = TextOf $fhwnd 'Schedule_NextText'
            Write-Host "    保存后：$next"
            Shot "r2-fire-1-armed.png" $fhwnd

            Write-Host ''
            Write-Host '[3] 什么都不做，等它自己到点'
            $sw = [System.Diagnostics.Stopwatch]::StartNew()
            $state = ''
            $last = ''
            while ($sw.Elapsed.TotalSeconds -lt $Seconds) {
                $state = TextOf $fhwnd 'Bgi_StateText'
                if ($state -ne $last) {
                    Write-Host ("    [{0}] {1}  /  {2}" -f (Get-Date).ToString('HH:mm:ss'), $state, (TextOf $fhwnd 'Bgi_ElapsedText'))
                    $last = $state
                }

                if ($state -match '运行中' -and $sw.Elapsed.TotalSeconds -gt 5) {
                    Shot "r2-fire-2-started.png" $fhwnd
                    break
                }
                Start-Sleep -Seconds 2
            }

            $bgi = @(Get-Process -Name BetterGI -ErrorAction SilentlyContinue).Count
            Write-Host "    到点之后：状态 $state，BetterGI $bgi 个"
            Write-Host ("    定时记录：" + (TextOf $fhwnd 'Schedule_LogSummary'))
            Shot "r2-fire-3-started-read.png" $fhwnd

            # 留痕第一行必须写着「定时触发」，否则用户第二天回头看，分不出是手动还是定时。
            $records = ''
            foreach ($id in @('Bgi_StateText', 'Bgi_PlanText', 'Bgi_EvidenceText', 'Bgi_DetailText')) {
                $records += (TextOf $fhwnd $id)
            }
            # 去留痕那个列表里找——它在 BgiRunPanel 里没有单独的 id，改看窗口里所有文本。
            $win = [System.Windows.Automation.AutomationElement]::FromHandle($fhwnd)
            $all = $win.FindAll([System.Windows.Automation.TreeScope]::Descendants,
                [System.Windows.Automation.Condition]::TrueCondition)
            $hit = $false
            foreach ($el in $all) {
                $n = $el.Current.Name
                if ($n -and $n.Contains('定时触发')) { $hit = $true; break }
            }
            Write-Host "    留痕里有「定时触发」：$hit"

            Write-Host ''
            Write-Host '[4] 停下这一趟，收尾'
            Press $fhwnd 'Bgi_Stop'
            Start-Sleep -Seconds 4
            Write-Host ("    停下之后：" + (TextOf $fhwnd 'Bgi_StateText'))
            Shot "r2-fire-4-stopped.png" $fhwnd

            if ($state -match '运行中' -and $hit) { $result = 'PASS' } else { $result = 'FAIL' }
        }
    }
}
finally {
    Start-Sleep -Seconds 3
    $bgi = @(Get-Process -Name BetterGI -ErrorAction SilentlyContinue).Count
    $ys = @(Get-Process -Name YuanShen -ErrorAction SilentlyContinue).Count
    Write-Host ''
    Write-Host "残留：BetterGI $bgi 个，原神 $ys 个"
    Write-Host ''
    Write-Host '=== 结果 ==='
    Write-Host ("$Mode ：$result") -ForegroundColor ($(if ($result -eq 'PASS') { 'Green' } else { 'Red' }))
    Write-Host "截图在：$shot"
    Write-Host "程序还开着，pid $($proc.Id)。收尾：Stop-Process -Id $($proc.Id) -Force"
}

if ($result -ne 'PASS') { exit 1 }
