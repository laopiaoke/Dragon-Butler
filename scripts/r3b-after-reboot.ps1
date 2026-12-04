#Requires -Version 5.1
<#
.SYNOPSIS
    重开机之后跑这一个，把 R3-B+ 要的四项检查一次性取证。

.DESCRIPTION
    关机那一下本会话就断了，所以四项检查不能靠内存里记着的东西，只能靠磁盘和注册表：
    管家进程在不在且是不是开机后自己起来的、关机留痕还在不在、三个设置还记不记得、
    有没有偷偷跑一条龙。每项都打印判定和依据，并写一份 json 到证据目录。
#>
param([string]$OutDir = "")

$ErrorActionPreference = 'Continue'

if (-not $OutDir) { $OutDir = Join-Path $env:LOCALAPPDATA 'DragonButler\v2\r3b-evidence' }
if (-not (Test-Path $OutDir)) { New-Item -ItemType Directory -Path $OutDir -Force | Out-Null }

$settingsPath = Join-Path $env:LOCALAPPDATA 'DragonButler\v2\shell.json'
$shutdownLog = Join-Path $env:LOCALAPPDATA 'DragonButler\v2\shutdown.log'
$bgiLog = Join-Path 'C:\APP\BetterGI\log' ('better-genshin-impact{0}.log' -f (Get-Date -Format 'yyyyMMdd'))

$result = [ordered]@{ at = (Get-Date -Format 'yyyy-MM-dd HH:mm:ss') }

function Show([string]$name, [bool]$ok, [string]$evidence) {
    $mark = if ($ok) { 'PASS' } else { 'FAIL' }
    Write-Host ("[{0}] {1}" -f $mark, $name)
    Write-Host ("       依据：{0}" -f $evidence)
    $result[$name] = [ordered]@{ ok = $ok; evidence = $evidence }
}

# ---------- a. 管家自己开了 ----------
$boot = (Get-CimInstance Win32_OperatingSystem).LastBootUpTime
$app = Get-Process -Name 'DragonButler.App' -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $app) {
    Show 'a. 管家自己打开了' $false "开机时间 $($boot.ToString('HH:mm:ss'))，现在没有 DragonButler.App 进程"
}
else {
    # 「自己开的」判据：进程启动时间晚于开机时间，而且早于本次检查太多、
    # 不是我这只手刚双击出来的（我会在检查前先确保没手动启动它）。
    $started = $app.StartTime
    $afterBoot = ($started - $boot).TotalSeconds
    $ok = $afterBoot -gt 0 -and $afterBoot -lt 900
    Show 'a. 管家自己打开了' $ok ("开机 {0:HH:mm:ss}，管家进程 pid={1} 启动于 {2:HH:mm:ss}（开机后 {3:F0} 秒）" -f $boot, $app.Id, $started, $afterBoot)
}

# ---------- b. 关机留痕还在 ----------
if (Test-Path $shutdownLog) {
    $lines = Get-Content $shutdownLog -Encoding UTF8
    $fired = @($lines | Where-Object { $_ -match '关机已发出|执行关机' })
    $cancel = @($lines | Where-Object { $_ -match '用户取消' })
    $ok = $fired.Count -gt 0
    $tail = ($lines | Select-Object -Last 4) -join ' / '
    Show 'b. 关机留痕还在' $ok ("$shutdownLog 共 $($lines.Count) 行，关机相关 $($fired.Count) 行，取消 $($cancel.Count) 行；最后四行：$tail")
}
else {
    Show 'b. 关机留痕还在' $false "$shutdownLog 不存在"
}

# ---------- c. 三个设置都还记得 ----------
$parts = @()
$allOk = $true
if (Test-Path $settingsPath) {
    $s = Get-Content $settingsPath -Encoding UTF8 -Raw | ConvertFrom-Json
    foreach ($k in 'AutoStartEnabled', 'ShutdownEnabled', 'ScheduleEnabled') {
        $v = $s.$k
        $parts += "$k=$v"
        if ($k -in 'AutoStartEnabled', 'ShutdownEnabled' -and $v -ne $true) { $allOk = $false }
    }
    $parts += "ScheduleTime=$($s.ScheduleTime)"
    $parts += "ShutdownSeconds=$($s.ShutdownSeconds)"
}
else { $allOk = $false; $parts += "shell.json 不存在" }

$runKey = (Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name DragonButler -ErrorAction SilentlyContinue).DragonButler
$parts += "注册表=$runKey"
if (-not $runKey) { $allOk = $false }
Show 'c. 三个设置都还记得' $allOk ($parts -join '，')

# ---------- d. 没有偷偷跑一条龙 ----------
# 判据：今天的 BGI 日志里，开机之后的段落不该出现「启用一条龙配置」这类启动痕迹。
$evidence = ''
$quiet = $true
if (Test-Path $bgiLog) {
    $fi = Get-Item $bgiLog
    $recent = Get-Content $bgiLog -Encoding UTF8 | Where-Object { $_ -match '启用一条龙|参数指定的一条龙|启用任务总数量' } | Select-Object -Last 6
    $evidence = "今日 BGI 日志 $($fi.Length) B，末次修改 $($fi.LastWriteTime.ToString('HH:mm:ss'))；一条龙启动痕迹 $($recent.Count) 条"
    if ($recent.Count -gt 0) {
        $evidence += '：' + ($recent -join ' | ')
        # 开机之后有没有新的启动痕迹：靠文件修改时间与开机时间比
        if ($fi.LastWriteTime -gt $boot) { $quiet = $false }
    }
}
else {
    $evidence = "今天的 BGI 日志还没有（$bgiLog），说明它没被拉起来过"
}
Show 'd. 没有偷偷跑一条龙' $quiet $evidence

# ---------- 顺带记录：过了定时时间怎么处理 ----------
$sched = $null
if (Test-Path $settingsPath) { $sched = (Get-Content $settingsPath -Encoding UTF8 -Raw | ConvertFrom-Json).ScheduleEnabled }
Write-Host ''
Write-Host ("定时开关现在是：{0}；当前时间 {1}。如果它开着且已经过了设定时间，" -f $sched, (Get-Date -Format 'HH:mm')) -NoNewline
Write-Host '看上面 a 项里管家是什么时候起来的、d 项里有没有补跑痕迹。'

$out = Join-Path $OutDir 'after-reboot.json'
$result | ConvertTo-Json -Depth 5 | Set-Content -Path $out -Encoding UTF8
Write-Host ''
Write-Host "四项结果已写入 $out"
