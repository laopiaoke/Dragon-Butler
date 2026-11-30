#Requires -Version 5.1
<#
Dragon Butler v2 · 把显示器恢复成原生状态

为什么要有这个脚本：
    capture-resolution-matrix.ps1 与 capture-dpi-matrix.ps1 会真的改这台机器的
    分辨率和缩放，还原写在 finally 里。正常结束没问题；但如果中途关窗口、断电，
    或者还原时读到的「原始值」本身就是上一轮的残留，状态就会留下来——
    实测就留下过一次 175%（DpiValue=3，屏幕只剩 1097×617）。

    这个脚本不看「启动时是什么」，直接恢复成一个确定的目标状态，
    所以它可以反复跑，跑多少次结果都一样。

用法
    .\scripts\reset-display.ps1                      # 原生最大分辨率 + 125%
    .\scripts\reset-display.ps1 -Scale 100           # 原生最大分辨率 + 100%
    .\scripts\reset-display.ps1 -Resolution 1920x1080 -Scale 150

退出码 0 = 已恢复到目标状态；1 = 切不动（多为驱动或远程会话限制），屏幕没变。
#>

param(
    [string]$Resolution = '',
    [int]$Scale = 125
)

$ErrorActionPreference = 'Stop'

. "$PSScriptRoot\display-native.ps1"
if (-not ('DisplayNative' -as [type])) { Add-Type -Language CSharp -TypeDefinition $script:DisplayNativeSource }

$regRoot = 'HKCU:\Control Panel\Desktop\PerMonitorSettings'

function Get-DpiRegPath {
    $keys = @(Get-ChildItem $regRoot -ErrorAction SilentlyContinue)
    if ($keys.Count -eq 0) { return $null }
    return (Join-Path $regRoot $keys[0].PSChildName)
}

# 反推当前缩放：脚本进程可能是任意 DPI 感知模式，所以新起一个 UNAWARE 子进程量逻辑宽度。
$logicalProbe = Join-Path $env:TEMP 'dragon-butler-v2\_logical-probe-reset.ps1'
$logicalDir = Split-Path $logicalProbe -Parent
if (-not (Test-Path $logicalDir)) { $null = New-Item -ItemType Directory -Path $logicalDir -Force }
$probeBody = @'
Add-Type -AssemblyName System.Windows.Forms
[System.Windows.Forms.Screen]::PrimaryScreen.Bounds.Width
'@
[System.IO.File]::WriteAllText($logicalProbe, $probeBody, (New-Object System.Text.UTF8Encoding($false)))

function Get-Scale {
    try {
        $w = & powershell -NoProfile -ExecutionPolicy Bypass -File $logicalProbe 2>$null | Select-Object -Last 1
        $lw = [int]$w
        if ($lw -le 0) { return 0 }
        return [int][math]::Round(100.0 * [DisplayNative]::PhysicalWidth() / $lw)
    } catch { return 0 }
}

try {
    $before = [DisplayNative]::ModeString()
    $beforeScale = Get-Scale
    Write-Host "当前：$before　缩放 $beforeScale%" -ForegroundColor DarkGray

    # ── 分辨率 ────────────────────────────────────────────────
    $all = [DisplayNative]::All()
    $target = $Resolution
    if ([string]::IsNullOrWhiteSpace($target)) {
        $target = $all[0]   # All() 已按宽降序，第一个就是原生最大
        Write-Host "未指定分辨率，取这台机器最大的一档：$target" -ForegroundColor DarkGray
    }
    if ($all -notcontains $target) {
        Write-Host "这台机器没有 $target 这个模式。可用：$($all -join '、')" -ForegroundColor Red
        exit 1
    }
    $parts = $target.Split('x')
    if ([DisplayNative]::SetResolution([int]$parts[0], [int]$parts[1]) -ne 0) {
        Write-Host "切到 $target 失败——多为驱动或远程会话限制，屏幕没动。" -ForegroundColor Red
        exit 1
    }
    Start-Sleep -Milliseconds 1200
    Write-Host "分辨率 → $([DisplayNative]::ModeString())" -ForegroundColor Green

    # ── 缩放 ──────────────────────────────────────────────────
    # DpiValue 是「相对当前分辨率推荐缩放的偏移」，不是绝对档位，
    # 所以扫一遍取值，找出真正等于目标百分比的那一个。
    $found = $null
    foreach ($level in @(-5, -4, -3, -2, -1, 0, 1, 2, 3, 4, 5, 6, 7, 8)) {
        $path = Get-DpiRegPath
        if (-not $path) { break }
        Set-ItemProperty -LiteralPath $path -Name DpiValue -Value $level -Type DWord
        $null = [DisplayNative]::SetDpiLevel($level)
        Start-Sleep -Milliseconds 900
        $now = Get-Scale
        Write-Host ("  level {0,2} → {1}%" -f $level, $now) -ForegroundColor DarkGray
        if ($now -eq $Scale) { $found = $level; break }
    }

    if ($null -eq $found -and $Scale -ne (Get-Scale)) {
        Write-Host "这台机器在 $target 下没有 $Scale% 这一档，停在 $(Get-Scale)%。" -ForegroundColor Yellow
    }

    Start-Sleep -Milliseconds 600
    $afterScale = Get-Scale
    Write-Host ''
    Write-Host "结果：$([DisplayNative]::ModeString())　缩放 $afterScale%" -ForegroundColor Cyan
    if ($afterScale -eq $Scale) {
        Write-Host '已恢复到目标状态。' -ForegroundColor Green
        exit 0
    }
    exit 1
}
finally {
    Remove-Item -LiteralPath $logicalProbe -ErrorAction SilentlyContinue
}