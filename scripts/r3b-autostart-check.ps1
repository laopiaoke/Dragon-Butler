#Requires -Version 5.1
<#
.SYNOPSIS
    自启开关的三小步真机验证（不需要重启电脑）。

.DESCRIPTION
    1) 现在的进程杀掉、重开 → 开关还是开的，注册表项还在
    2) 关掉开关 → 注册表项被删掉
    3) 再打开 → 注册表项写回来

    这三步验的是「状态记得住」「关得掉」「开得回来」。
    「关掉之后重启电脑不再自启」那一步必须真重启，不在这个脚本里。
#>
param()

$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes

function Find-ById($root, [string]$id, [int]$timeoutMs = 10000) {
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

function Invoke-El($el) {
    try {
        $p = $el.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern); $p.Invoke(); return
    } catch { }
    try {
        $p = $el.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern); $p.Toggle(); return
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

function ToggleState-Of($el) {
    return $el.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState
}

function RunKey() {
    return (Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name DragonButler -ErrorAction SilentlyContinue).DragonButler
}

function Start-Launcher() {
    $exe = (Get-ChildItem 'src\DragonButler.App\bin\Release' -Recurse -Filter 'DragonButler.App.exe' |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1).FullName
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $exe
    $psi.WorkingDirectory = Split-Path $exe
    $psi.UseShellExecute = $false
    $p = [System.Diagnostics.Process]::Start($psi)
    Start-Sleep -Milliseconds 800
    return $p
}

$fails = 0
function Check([string]$name, [bool]$ok, [string]$detail) {
    $mark = if ($ok) { 'PASS' } else { 'FAIL'; }
    if (-not $ok) { $script:fails++ }
    Write-Host ("[{0}] {1}  {2}" -f $mark, $name, $detail)
}

# ---------- 第 1 步：杀掉重开，开关还在 ----------
Get-Process -Name 'DragonButler.App' -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 600
$proc = Start-Launcher
$launcher = Top-Window '一条龙管家'
Invoke-El (Find-ById $launcher 'Launcher_Card_Settings')
Start-Sleep -Milliseconds 1200
$settings = Top-Window '设置'
$toggle1 = Find-ById $settings 'AutoStart_Enabled'
$on = ToggleState-Of $toggle1
$reg1 = RunKey
Check '重开之后开关还记得' ($on -eq 'On') "开关=$on"
Check '重开之后注册表项还在' ([bool]$reg1) "注册表=$reg1"

# ---------- 第 2 步：关掉，注册表项要删 ----------
Invoke-El $toggle1
Start-Sleep -Milliseconds 900
$off = ToggleState-Of (Find-ById $settings 'AutoStart_Enabled')
$reg2 = RunKey
Check '关掉之后开关变关' ($off -eq 'Off') "开关=$off"
Check '关掉之后注册表项被删' (-not $reg2) "注册表=$(if ($reg2) { $reg2 } else { '（没有这一项）' })"

# 磁盘也要跟着改
$s = Get-Content (Join-Path $env:LOCALAPPDATA 'DragonButler\v2\shell.json') -Encoding UTF8 -Raw | ConvertFrom-Json
Check '关掉之后磁盘记的是关' ($s.AutoStartEnabled -eq $false) "shell.json AutoStartEnabled=$($s.AutoStartEnabled)"

# ---------- 第 3 步：再打开，注册表项写回来 ----------
Invoke-El (Find-ById $settings 'AutoStart_Enabled')
Start-Sleep -Milliseconds 900
$back = ToggleState-Of (Find-ById $settings 'AutoStart_Enabled')
$reg3 = RunKey
Check '再打开之后注册表项回来' ([bool]$reg3) "注册表=$reg3"
Check '再打开之后开关是开的' ($back -eq 'On') "开关=$back"

$s2 = Get-Content (Join-Path $env:LOCALAPPDATA 'DragonButler\v2\shell.json') -Encoding UTF8 -Raw | ConvertFrom-Json
Check '再打开之后磁盘记的是开' ($s2.AutoStartEnabled -eq $true) "shell.json AutoStartEnabled=$($s2.AutoStartEnabled)"

Get-Process -Name 'DragonButler.App' -ErrorAction SilentlyContinue | Stop-Process -Force
Write-Host ''
Write-Host ("RESULT autostart fails={0}" -f $fails)
exit $(if ($fails -eq 0) { 0 } else { 1 })
