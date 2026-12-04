#Requires -Version 5.1
<#
    v2 / R3-B+：重启之后自己跑一次的取证脚本。

    为什么要有它：真关机之后这台机器上的会话就没了，等用户回来再问「四条都验了吗」，
    中间那几分钟窗口里的东西（进程起来了没、日志写没写）已经过去了。这个脚本由
    计划任务在登录时触发，落地就抓，写完自己把任务删掉。

    它只读不写业务数据：不启动管家、不碰注册表里的自启项、不改任何设置。
#>

$ErrorActionPreference = 'Continue'
$out = Join-Path $env:LOCALAPPDATA 'DragonButler\v2\r3b-evidence'
New-Item -ItemType Directory -Force -Path $out | Out-Null
$path = Join-Path $out 'at-logon.json'

function Note([string]$text) { Write-Output ("[{0:HH:mm:ss}] {1}" -f (Get-Date), $text) }

$boot = (Get-CimInstance Win32_OperatingSystem).LastBootUpTime
$report = [ordered]@{
    capturedAt   = (Get-Date).ToString('s')
    lastBootUp   = $boot.ToString('s')
    secondsSince = [int]((Get-Date) - $boot).TotalSeconds
}

# 1) 管家自己起来了没：进程启动时间要晚于开机时间，且差得不多。
$app = Get-Process -Name 'DragonButler.App' -ErrorAction SilentlyContinue |
       Sort-Object StartTime | Select-Object -First 1
if ($app) {
    $lag = [int]($app.StartTime - $boot).TotalSeconds
    $report.app = [ordered]@{
        pid        = $app.Id
        startedAt  = $app.StartTime.ToString('s')
        lagSeconds = $lag
        # 一句话结论，人不用自己算
        verdict    = if ($lag -ge 0 -and $lag -lt 900) { '自己开了' } else { '在跑，但不是开机时自己起来的' }
        title      = $app.MainWindowTitle
    }
} else {
    $report.app = [ordered]@{ pid = 0; verdict = '没在跑' }
}

# 2) 关机前落盘的留痕还在不在。
$log = Join-Path $env:LOCALAPPDATA 'DragonButler\v2\shutdown.log'
if (Test-Path $log) {
    $lines = Get-Content -LiteralPath $log -Encoding UTF8 -ErrorAction SilentlyContinue
    $report.shutdownLog = [ordered]@{
        path    = $log
        lines   = @($lines).Count
        fired   = @($lines | Where-Object { $_ -match '执行关机|关机已发出' }).Count
        last    = if ($lines) { $lines[-1] } else { '' }
    }
} else {
    $report.shutdownLog = [ordered]@{ path = $log; lines = 0; fired = 0; last = '文件不存在' }
}

# 3) 三个设置还记不记得。
$cfg = Join-Path $env:LOCALAPPDATA 'DragonButler\v2\shell.json'
if (Test-Path $cfg) {
    try { $s = Get-Content -LiteralPath $cfg -Raw -Encoding UTF8 | ConvertFrom-Json } catch { $s = $null }
    $report.settings = [ordered]@{
        autoStart   = if ($s) { [bool]$s.AutoStartEnabled } else { $null }
        shutdown    = if ($s) { [bool]$s.ShutdownEnabled } else { $null }
        onManual    = if ($s) { [bool]$s.ShutdownOnManualStop } else { $null }
        seconds     = if ($s) { [int]$s.ShutdownSeconds } else { $null }
        schedule    = if ($s) { [bool]$s.ScheduleEnabled } else { $null }
        scheduleAt  = if ($s) { [string]$s.ScheduleTime } else { $null }
        mode        = if ($s) { [string]$s.Mode } else { $null }
    }
} else {
    $report.settings = [ordered]@{ error = 'shell.json 不存在' }
}

# 4) 自启登记项。
$run = Get-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'DragonButler' -ErrorAction SilentlyContinue
$report.autoStartKey = if ($run) { [string]$run.DragonButler } else { '' }

# 5) 有没有偷偷跑一条龙：看今天 BGI 日志里「启用一条龙」出现几次、文件什么时候动的。
$today = (Get-Date).ToString('yyyyMMdd')
$bgi = Join-Path 'C:\APP\BetterGI\log' ("better-genshin-impact{0}.log" -f $today)
# 判据不能拿「开机时间」当基准：关机前那一趟本来就会写日志，拿开机时间比，
# 每条都会显示「开机之后动过」，等于没判。真正要比的是「关机前存的那份基线」——
# 重开之后日志还是那个长度、那个时间，就说明开机以来没人写过它。
$baseline = Join-Path $out 'before-shutdown.json'
if (Test-Path $bgi) {
    $text = Get-Content -LiteralPath $bgi -Encoding UTF8 -ErrorAction SilentlyContinue
    $hits = @($text | Where-Object { $_ -match '启用一条龙|参数指定的一条龙|启用任务总数量' })
    $mtime = (Get-Item $bgi).LastWriteTime
    $length = (Get-Item $bgi).Length

    $after = 'unknown'
    $delta = 0
    if (Test-Path $baseline) {
        try {
            $b0 = Get-Content -LiteralPath $baseline -Raw -Encoding UTF8 | ConvertFrom-Json
            $delta = [long]$length - [long]$b0.length
            $after = if ($delta -eq 0 -and $mtime.ToString('s') -eq [string]$b0.mtime) { '没动过' } else { "开机之后被写过（多了 $delta 字节）" }
        } catch { $after = '基线读不出来' }
    }

    $report.dragonStart = [ordered]@{
        log       = $bgi
        hits      = $hits.Count
        logMtime  = $mtime.ToString('s')
        length    = $length
        baseline  = if (Test-Path $baseline) { '有' } else { '没有' }
        changed   = $delta
        verdict   = $after
    }
} else {
    $report.dragonStart = [ordered]@{ log = $bgi; hits = 0; verdict = '今天还没有日志文件' }
}

# 6) 顺手记一下此刻还有哪些相关进程活着。
$report.processes = @(
    Get-Process -Name 'DragonButler.App','BetterGI','YuanShen','YuanShen_B' -ErrorAction SilentlyContinue |
    ForEach-Object { [ordered]@{ name = $_.ProcessName; pid = $_.Id } }
)

$report | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $path -Encoding UTF8
$report | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $path -Encoding UTF8
Note "取证写好了：$path"
Get-Content -LiteralPath $path -Encoding UTF8 | Write-Output

# 只跑一次：写完把自己这个计划任务删掉，别让它每次开机都弹一下。
try { schtasks.exe /Delete /TN "DragonButler-v2-R3B-capture" /F 2>$null | Out-Null } catch { }