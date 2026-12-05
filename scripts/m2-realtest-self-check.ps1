# v2 / M2 补测：真实 BetterGI 定时链路。
# 本轮不碰任何替身：BGI 用的就是 C:\APP\BetterGI\BetterGI.exe，配置就是它自己选中的那条。
# 证据（截图 / 时间线 / 日志片段）落在 %TEMP%\dragon-butler-v2\m2-real-evidence\。
param(
  [int]$WaitSeconds = 600,
  [string]$Only = "",
  [string]$Tag = "run"
)

$ErrorActionPreference = 'Continue'
$root = Split-Path -Parent $PSScriptRoot
$app = Join-Path $root 'src\DragonButler.App\bin\Release\net8.0-windows\DragonButler.App.exe'
$bgiExe = 'C:\APP\BetterGI\BetterGI.exe'
$bgiConfig = '默认配置'
foreach ($p in @($app, $bgiExe)) { if (-not (Test-Path $p)) { throw "缺少 $p" } }

$outDir = Join-Path $env:TEMP 'dragon-butler-v2\m2-real-evidence'
New-Item -ItemType Directory -Force -Path $outDir | Out-Null
$timeline = Join-Path $outDir "timeline-$Tag.jsonl"
if (Test-Path $timeline) { Remove-Item $timeline -Force }
$script:failures = New-Object System.Collections.ArrayList

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, System.Windows.Forms
if (-not ('RTWin' -as [type])) {
  Add-Type -Language CSharp -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public static class RTWin {
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
}
"@
}

# 公共件在 m2-realtest-lib.ps1：UIA 定位、截图、进程快照、滚动都在那边。
# 这里只留参数、准备段和三段取证流程。
. (Join-Path $PSScriptRoot 'm2-realtest-lib.ps1')

$settingsPath = Join-Path $env:TEMP ('dragon-butler-v2\m2real-' + $Tag + '.json')
New-Item -ItemType Directory -Force -Path (Split-Path $settingsPath) | Out-Null

$wantA = ($Only -eq '' -or $Only -like '*A*')
$wantB = ($Only -eq '' -or $Only -like '*B*')
$wantC = ($Only -eq '' -or $Only -like '*C*')

Write-Host ("BGI：" + $bgiExe + " (" + ([System.Diagnostics.FileVersionInfo]::GetVersionInfo($bgiExe)).FileVersion + ")")
Write-Host ("配置：" + $bgiConfig)
Write-Host ("证据目录：" + $outDir)

# ---------------------------------------------------------------- A 真实定时链路
if ($wantA) {
  Write-Host "`n[A] 定时到点 → 规则引擎 → 真实拉起 BetterGI" -ForegroundColor Cyan
  Clear-Leftovers 'A'
  Check 'A/开测前没有 BetterGI 在跑' ((Proc-Count 'BetterGI') -eq 0)
  Check 'A/开测前没有原神在跑' ((Proc-Count 'YuanShen') -eq 0)

  $logDir = Join-Path (Split-Path -Parent $bgiExe) 'log'
  $logPath = Join-Path $logDir ('better-genshin-impact' + (Get-Date).ToString('yyyyMMdd') + '.log')
  $logBefore = 0
  if (Test-Path $logPath) { $logBefore = (Get-Item $logPath).Length }
  Note 'A/日志基线' ([ordered]@{ path = $logPath; bytesBefore = $logBefore })

  $target = (Get-Date).AddMinutes(2)
  $timeText = $target.ToString('HH:mm')
  Save-Settings $settingsPath $timeText $true
  Write-Host ("目标时间：" + $timeText)
  $proc = Start-App $settingsPath
  try {
    $launcher = Find-WindowByPid $proc.Id '一条龙管家'
    Check 'A/启动器起来了' ($null -ne $launcher)
    if (-not $launcher) { throw '启动器没起来' }
    Open-Dragon $launcher
    $feature = Find-WindowByPid $proc.Id '一条龙'
    Check 'A/一条龙窗口开了' ($null -ne $feature)

    # 任务书要求「界面上设时间」，所以通过界面控件写，不直接改文件。
    $box = Find-ById $feature 'Schedule_TimeBox'
    Set-Value $box $timeText
    $save = Find-ById $feature 'Schedule_Save'
    Invoke-El $save
    Start-Sleep -Milliseconds 900
    $next = Text-Of $feature 'Schedule_NextText'
    Check 'A/界面接受了这个时间' ($next -like "*$timeText*") $next
    Shot 'A-armed.png' | Out-Null

    $t0 = Get-Date
    $seenBgi = $false; $tBgi = $null
    $seenGame = $false; $tGame = $null
    $seenLog = $false; $tLog = $null
    $seenRule = $false; $tRule = $null
    $seenStart = $false
    $script:seenAnchor = $false; $tAnchor = $null
    $shotTick = 0
    $deadline = $t0.AddSeconds($WaitSeconds)

    while ((Get-Date) -lt $deadline) {
      Start-Sleep -Milliseconds 1000
      $now = Get-Date
      $bgiN = Proc-Count 'BetterGI'
      $gameN = Proc-Count 'YuanShen'
      if (-not $seenBgi -and $bgiN -gt 0) { $seenBgi = $true; $tBgi = $now; Note 'A/BetterGI 进程出现' ([ordered]@{ pid = (Proc-Info 'BetterGI'); elapsed = [int]($now - $t0).TotalSeconds }); Shot 'A-bgi-started.png' | Out-Null; Proc-Shot $feature 'A-proc-list.png' | Out-Null }
      if (-not $seenGame -and $gameN -gt 0) { $seenGame = $true; $tGame = $now; Note 'A/原神进程出现' ([ordered]@{ pid = (Proc-Info 'YuanShen'); elapsed = [int]($now - $t0).TotalSeconds }) }

      $grew = $false
      if (Test-Path $logPath) {
        $lenNow = (Get-Item $logPath).Length
        if ($lenNow -gt $logBefore) {
          $grew = $true
          if (-not $seenLog) { $seenLog = $true; $tLog = $now; Note 'A/BGI 日志开始增长' ([ordered]@{ bytes = $lenNow; elapsed = [int]($now - $t0).TotalSeconds }) }
          if (-not $script:seenAnchor) {
            $fs = [System.IO.File]::Open($logPath, 'Open', 'Read', 'ReadWrite')
            try {
              [void]$fs.Seek($logBefore, 'Begin')
              $buf = New-Object byte[] ($fs.Length - $logBefore)
              [void]$fs.Read($buf, 0, $buf.Length)
              $added = [System.Text.Encoding]::UTF8.GetString($buf)
            } finally { $fs.Dispose() }
            if ($added -match '一条龙和配置组任务结束') { $script:seenAnchor = $true; $tAnchor = $now; Note 'A/日志出现完成锚点' ([ordered]@{ elapsed = [int]($now - $t0).TotalSeconds }) }
          }
        }
      }

      try { $feature = Find-WindowByPid $proc.Id '一条龙' } catch { }
      $allText = ''
      if ($feature) { $allText = All-Text $feature }
      if (-not $seenRule -and $allText -like '*规则触发*') {
        $seenRule = $true; $tRule = $now
        Note 'A/记录区出现规则触发' ([ordered]@{ elapsed = [int]($now - $t0).TotalSeconds; procs = (Proc-List 'BetterGI,YuanShen') })
        Focus-App $proc.Id
        [void](Scroll-To-Text $feature '定时启动')
        Shot-Window $feature 'A-rule-fired.png' | Out-Null
      }
      if (-not $seenStart -and $allText -like '*开跑一条龙*✓*') {
        $seenStart = $true
        Note 'A/记录区出现开跑一条龙 ✓' ([ordered]@{ elapsed = [int]($now - $t0).TotalSeconds })
      }

      $shotTick++
      if ($shotTick % 30 -eq 0) {
        Note 'A/进行中' ([ordered]@{ bgi = $bgiN; game = $gameN; state = (Text-Of $feature 'Bgi_StateText') })
        Shot 'A-progress.png' | Out-Null
      }
      if ($script:seenAnchor -and $seenRule -and $seenStart) { break }
    }

    $stateNow = Text-Of $feature 'Bgi_StateText'
    $allNow = All-Text $feature
    Note 'A/落定' ([ordered]@{ state = $stateNow; procs = (Proc-List 'BetterGI,YuanShen') })
    Focus-App $proc.Id
    [void](Scroll-To-Text $feature '定时启动')
    Shot-Window $feature 'A-settled.png' | Out-Null

    Check 'A/真实 BetterGI 被拉起来了' $seenBgi
    Check 'A/原神被拉起来了' $seenGame
    Check 'A/记录区在跑的过程中就出了「规则触发」' $seenRule
    Check 'A/记录区写着「开跑一条龙 ✓」' $seenStart
    Check 'A/日志出现完成锚点（这一趟真跑完了）' $script:seenAnchor

    if ($tBgi) { Note 'A/启动耗时' ([ordered]@{ bgiSeconds = [int]($tBgi - $t0).TotalSeconds; logSeconds = $(if ($tLog) { [int]($tLog - $t0).TotalSeconds } else { -1 }); anchorSeconds = $(if ($tAnchor) { [int]($tAnchor - $t0).TotalSeconds } else { -1 }) }) }

    # 落定之后等判定链把结论写出来（BGI 会自己退出）。
    for ($i = 0; $i -lt 40; $i++) {
      $stateNow = Text-Of $feature 'Bgi_StateText'
      if ($stateNow -like '*已完成*' -or $stateNow -like '*失败*' -or $stateNow -like '*进程已退出*') { break }
      Start-Sleep -Milliseconds 1500
    }
    Note 'A/判定' ([ordered]@{ state = $stateNow })
    Check 'A/判定链给出了结论' ($stateNow -like '*已完成*' -or $stateNow -like '*进程已退出*' -or $stateNow -like '*失败*') $stateNow
    Focus-App $proc.Id
    Shot 'A-judged.png' | Out-Null
    Note 'A/判定截图时进程' ([ordered]@{ procs = (Proc-List 'BetterGI,YuanShen') })

    $finalText = All-Text $feature
    Check 'A/留痕里有「执行完成」' ($finalText -like '*执行完成*') ''
  } finally {
    Stop-App $proc
    Start-Sleep -Milliseconds 1200
  }
}

# ---------------------------------------------------------------- B 手动开跑 / 停止
if ($wantB) {
  Write-Host "`n[B] 手动开跑 / 手动停下" -ForegroundColor Cyan
  Clear-Leftovers 'B'
  Save-Settings $settingsPath '02:00' $false
  $proc = Start-App $settingsPath
  try {
    $launcher = Find-WindowByPid $proc.Id '一条龙管家'
    Open-Dragon $launcher
    $feature = Find-WindowByPid $proc.Id '一条龙'
    $t0 = Get-Date
    Invoke-El (Find-ById $feature 'Bgi_Start')
    $started = $false
    for ($i = 0; $i -lt 60; $i++) {
      Start-Sleep -Milliseconds 1000
      if ((Proc-Count 'BetterGI') -gt 0) { $started = $true; break }
    }
    Check 'B/手动开跑真的拉起了 BetterGI' $started
    Note 'B/手动开跑' ([ordered]@{ bgi = (Proc-Info 'BetterGI'); seconds = [int]((Get-Date) - $t0).TotalSeconds })
    $state = Text-Of $feature 'Bgi_StateText'
    Check 'B/界面写着运行中' ($state -like '*运行中*') $state
    Shot 'B-manual-running.png' | Out-Null

    Invoke-El (Find-ById $feature 'Bgi_Stop')
    $stopped = $false
    for ($i = 0; $i -lt 30; $i++) {
      Start-Sleep -Milliseconds 1000
      if ((Proc-Count 'BetterGI') -eq 0) { $stopped = $true; break }
    }
    $state2 = Text-Of $feature 'Bgi_StateText'
    Check 'B/手动停下之后 BetterGI 没了' $stopped
    Check 'B/界面如实写着停下了' ($state2 -like '*停下*' -or $state2 -like '*失败*' -or $state2 -like '*已停止*') $state2
    Shot 'B-manual-stopped.png' | Out-Null
  } finally {
    Stop-App $proc
    Start-Sleep -Milliseconds 1200
  }
}

# ---------------------------------------------------------------- C 重启后设置还在
if ($wantC) {
  Write-Host "`n[C] 改时间 → 重开 → 界面和磁盘同一份值" -ForegroundColor Cyan
  Clear-Leftovers 'C'
  Save-Settings $settingsPath '02:00' $false
  $proc = Start-App $settingsPath
  try {
    $launcher = Find-WindowByPid $proc.Id '一条龙管家'
    Open-Dragon $launcher
    $feature = Find-WindowByPid $proc.Id '一条龙'
    Set-Value (Find-ById $feature 'Schedule_TimeBox') '03:07'
    Invoke-El (Find-ById $feature 'Schedule_Save')
    Start-Sleep -Milliseconds 900
  } finally {
    Stop-App $proc
    Start-Sleep -Milliseconds 1200
  }

  $proc = Start-App $settingsPath
  try {
    $launcher = Find-WindowByPid $proc.Id '一条龙管家'
    Open-Dragon $launcher
    $feature = Find-WindowByPid $proc.Id '一条龙'
    $box = Find-ById $feature 'Schedule_TimeBox'
    $val = $box.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value
    Check 'C/重开后界面还是 03:07' ($val -eq '03:07') $val
    $next = Text-Of $feature 'Schedule_NextText'
    Check 'C/「下一次」也是 03:07' ($next -like '*03:07*') $next
    Shot 'C-after-restart.png' | Out-Null
  } finally {
    Stop-App $proc
    Start-Sleep -Milliseconds 1200
  }

  $saved = [System.IO.File]::ReadAllText($settingsPath) | ConvertFrom-Json
  $daily = @($saved.Rules) | Where-Object { $_.Id -eq 'daily-run' } | Select-Object -First 1
  Check 'C/磁盘上的 daily-run 时间是 03:07' ($daily -and $daily.Trigger.Time -eq '03:07') $(if ($daily) { $daily.Trigger.Time } else { 'missing' })
  Check 'C/磁盘上的 daily-run 是开着的' ($daily -and $daily.Enabled -eq $true) ''
}

if ($wantA -and -not $script:seenAnchor) {
  # 等满整个窗口还没看到锚点也是一种结论：这一趟没跑完，不能算通过。
  Check 'A/等满了整段窗口' $false '没等到完成锚点'
}

Write-Host ""
Write-Host ("证据目录：" + $outDir)
if ($script:failures.Count -eq 0) { Write-Host "全部通过。" -ForegroundColor Green }
else { Write-Host ("失败条数：" + $script:failures.Count) -ForegroundColor Red; $script:failures | ForEach-Object { Write-Host ("  - " + $_) } }
exit ([int](($script:failures.Count -gt 0)))
