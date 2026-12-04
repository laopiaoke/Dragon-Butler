#Requires -Version 5.1
<#
.SYNOPSIS
    R3-B+ 联调：把「开机自启」和「跑完自动关机」都打开，然后起跑一条龙。

.DESCRIPTION
    三步，每步都停下验证，不靠猜：
      1. 启动包里的 exe（真实双击等价）
      2. 打开「一条龙」卡，勾上「一条龙结束后自动关机」与「手动停止也关机」之外的那个
      3. 回到「设置」卡，勾上「开机后自动打开管家」，并读注册表确认真写进去了
      4. 回「一条龙」卡，点「开始跑」
    之后脚本就不再操作电脑：一条龙跑完约 80 秒，倒计时 60 秒，然后真关机。

.PARAMETER Exe
    要启动的 exe 路径。
#>
param(
    [string]$Exe = 'C:\Desktop\Dragon-Butler\发布\v2\DragonButler-v2-v0.1-win-x64\DragonButler.App.exe'
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes

function Note([string]$text) { Write-Host "  $text" }

function Get-AppWindow([int]$processId, [int]$waitSeconds = 30) {
    $root = [System.Windows.Automation.AutomationElement]::RootElement
    $cond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $processId)
    $deadline = (Get-Date).AddSeconds($waitSeconds)
    while ((Get-Date) -lt $deadline) {
        $wins = $root.FindAll([System.Windows.Automation.TreeScope]::Children, $cond)
        foreach ($w in $wins) {
            if ($w.Current.Name -eq '一条龙管家') { return $w }
        }
        Start-Sleep -Milliseconds 300
    }
    throw "等不到启动器主窗（进程 $processId）"
}

function Find-ById($window, [string]$id, [int]$waitMs = 8000) {
    $cond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $id)
    $deadline = (Get-Date).AddMilliseconds($waitMs)
    while ((Get-Date) -lt $deadline) {
        $el = $window.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
        if ($el) { return $el }
        Start-Sleep -Milliseconds 200
    }
    throw "找不到 $id"
}

function Invoke-El($el) {
    if ($el.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]$null)) {
        $el.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        return
    }
    $tp = $null
    if ($el.TryGetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern, [ref]$tp)) {
        $tp.Toggle()
        return
    }
    throw "这个控件既不能点也不能勾：$($el.Current.AutomationId)"
}

function Set-Toggle($el, [bool]$on) {
    $tp = $el.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
    $now = ($tp.Current.ToggleState -eq [System.Windows.Automation.ToggleState]::On)
    if ($now -ne $on) { $tp.Toggle() }
    Start-Sleep -Milliseconds 600
    $tp2 = $el.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
    return ($tp2.Current.ToggleState -eq [System.Windows.Automation.ToggleState]::On)
}

function Find-FeatureWindow([int]$processId, [int]$waitSeconds = 20) {
    $root = [System.Windows.Automation.AutomationElement]::RootElement
    $cond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $processId)
    $deadline = (Get-Date).AddSeconds($waitSeconds)
    while ((Get-Date) -lt $deadline) {
        $wins = $root.FindAll([System.Windows.Automation.TreeScope]::Children, $cond)
        foreach ($w in $wins) {
            if ($w.Current.Name -ne '一条龙管家') { return $w }
        }
        Start-Sleep -Milliseconds 300
    }
    return $null
}

Write-Host '== R3-B+ 联调准备 =='
if (-not (Test-Path $Exe)) { throw "找不到 $Exe" }

Get-Process -Name 'DragonButler.App' -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 500

$proc = Start-Process -FilePath $Exe -PassThru
Note "启动器 pid = $($proc.Id)"
$launcher = Get-AppWindow $proc.Id
Note "主窗出来了：'$($launcher.Current.Name)'"

# ---- 1. 「一条龙」卡：勾上跑完自动关机 ----
Invoke-El (Find-ById $launcher 'Launcher_Card_Dragon')
$feature = Find-FeatureWindow $proc.Id
if (-not $feature) { throw '一条龙窗没有出来' }
Note "功能窗：'$($feature.Current.Name)'"

$shutdownToggle = Find-ById $feature 'Shutdown_Enabled'
$on = Set-Toggle $shutdownToggle $true
Note "「一条龙结束后自动关机」= $on"
if (-not $on) { throw '关机开关没勾上' }

# 反悔时间保持默认 60 秒：让用户看得见倒计时
$secBox = Find-ById $feature 'Shutdown_Seconds'
$vp = $secBox.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
Note "反悔时间 = $($vp.Current.Value) 秒"

# ---- 2. 「设置」卡：勾上开机自启 ----
Invoke-El (Find-ById $launcher 'Launcher_Card_Settings')
Start-Sleep -Milliseconds 900
$settingsWin = Find-FeatureWindow $proc.Id
if (-not $settingsWin) { throw '设置窗没有出来' }
Note "设置窗：'$($settingsWin.Current.Name)'"

$autoToggle = Find-ById $settingsWin 'AutoStart_Enabled'
$autoOn = Set-Toggle $autoToggle $true
Note "「开机后自动打开管家」= $autoOn"
if (-not $autoOn) { throw '自启开关没勾上' }

Start-Sleep -Milliseconds 500
$reg = (Get-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'DragonButler' -ErrorAction SilentlyContinue).DragonButler
Note "注册表 Run 项 = $reg"
if (-not $reg) { throw '自启没写进注册表' }

# ---- 3. 回到「一条龙」卡，准备起跑 ----
Invoke-El (Find-ById $launcher 'Launcher_Card_Dragon')
Start-Sleep -Milliseconds 900
$dragonWin = Find-FeatureWindow $proc.Id
if (-not $dragonWin) { throw '一条龙窗没有回来' }

$start = Find-ById $dragonWin 'Bgi_Start'
$stateText = Find-ById $dragonWin 'Bgi_StateText'
Note "起跑前状态：$($stateText.Current.Name)"

Invoke-El $start
Note '已点「开始跑」。'

Start-Sleep -Seconds 3
$stateText2 = Find-ById $dragonWin 'Bgi_StateText'
Note "3 秒后状态：$($stateText2.Current.Name)"

Write-Host ''
Write-Host '== 接下来会自动发生 =='
Write-Host '  一条龙跑完（约 80 秒）→ 界面出现 60 秒倒计时 → 电脑关机'
Write-Host '  想取消：在倒计时里点「取消关机」。'
Write-Host "  关机后请按电源键开机；开机后管家应自己打开。"
