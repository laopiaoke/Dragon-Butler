# v2 / M2 真机回归：定时到点 → 规则引擎 → 开跑一条龙 → 留痕，以及手动开跑/停止、重启后设置还在。
# 用 StubTool 当 BetterGI 的替身：真开一个进程跑几秒，判定链、静音/关屏开关都按真路径走（测试里把两者关掉）。
param([int]$WaitSeconds = 150, [string]$Only = "")

$ErrorActionPreference = 'Continue'
$root = Split-Path -Parent $PSScriptRoot
$app = Join-Path $root 'src\DragonButler.App\bin\Release\net8.0-windows\DragonButler.App.exe'
$stub = Join-Path $root 'tests\StubTool\bin\Release\net8.0\StubTool.exe'
foreach ($p in @($app, $stub)) { if (-not (Test-Path $p)) { throw "缺少 $p" } }

$outDir = Join-Path $env:TEMP 'dragon-butler-v2\m2-evidence'
New-Item -ItemType Directory -Force -Path $outDir | Out-Null
$timeline = Join-Path $outDir 'timeline.jsonl'
if (Test-Path $timeline) { Remove-Item $timeline -Force }
$script:failures = New-Object System.Collections.ArrayList

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, System.Windows.Forms
if (-not ('M2Win' -as [type])) {
  Add-Type -Language CSharp -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public static class M2Win {
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
}
"@
}

function Note([string]$what, $extra) {
  $row = [ordered]@{ t = (Get-Date).ToString('HH:mm:ss.fff'); what = $what }
  if ($extra) { foreach ($k in $extra.Keys) { $row[$k] = $extra[$k] } }
  Add-Content -LiteralPath $timeline -Value ($row | ConvertTo-Json -Compress) -Encoding UTF8
  Write-Host ("  " + $what + " " + (($extra.GetEnumerator() | ForEach-Object { "$($_.Key)=$($_.Value)" }) -join ' '))
}

function Check([string]$name, [bool]$ok, [string]$detail = "") {
  if ($ok) { Write-Host "  PASS $name $detail" -ForegroundColor Green }
  else { Write-Host "  FAIL $name $detail" -ForegroundColor Red; [void]$script:failures.Add($name) }
  $row = [ordered]@{ t = (Get-Date).ToString('HH:mm:ss.fff'); what = $(if ($ok) { "PASS $name" } else { "FAIL $name" }); detail = $detail }
  Add-Content -LiteralPath $timeline -Value ($row | ConvertTo-Json -Compress) -Encoding UTF8
}

function Shot([string]$name) {
  $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
  $bmp = New-Object System.Drawing.Bitmap($b.Width, $b.Height)
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.CopyFromScreen($b.Left, $b.Top, 0, 0, $bmp.Size)
  $g.Dispose()
  $path = Join-Path $outDir $name
  $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
  $bmp.Dispose()
  return $path
}

function Find-WindowByPid([int]$pid_, [string]$title) {
  $root_ = [System.Windows.Automation.AutomationElement]::RootElement
  $cond = New-Object System.Windows.Automation.PropertyCondition(
    [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $pid_)
  for ($i = 0; $i -lt 120; $i++) {
    foreach ($w in $root_.FindAll([System.Windows.Automation.TreeScope]::Children, $cond)) {
      if ($title -eq "" -or $w.Current.Name -eq $title) { return $w }
    }
    Start-Sleep -Milliseconds 250
  }
  return $null
}

function Find-ById($win, [string]$id, [int]$tries = 40) {
  $cond = New-Object System.Windows.Automation.PropertyCondition(
    [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $id)
  for ($i = 0; $i -lt $tries; $i++) {
    $el = $win.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
    if ($el) { return $el }
    Start-Sleep -Milliseconds 250
  }
  return $null
}

function Invoke-El($el) {
  $p = $null
  if ($el.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]$p)) { $p.Invoke(); return }
  if ($el.TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref]$p)) { $p.Select(); return }
  if ($el.TryGetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern, [ref]$p)) { $p.Toggle(); return }
  throw "这个元素点不动：$($el.Current.AutomationId)"
}

function Save-Settings([string]$path, $obj) {
  [System.IO.File]::WriteAllText($path, ($obj | ConvertTo-Json -Depth 8), (New-Object System.Text.UTF8Encoding($false)))
}

function New-Settings([string]$path, [string]$time, [bool]$enabled) {
  $obj = [ordered]@{
    Mode = "Efficiency"; NoProgressMinutes = 10
    ScheduleEnabled = $enabled; ScheduleTime = $time
    AutoStartEnabled = $false; ShutdownEnabled = $false; ShutdownOnManualStop = $false; ShutdownSeconds = 60
    MuteEnabled = $false; ScreenOffEnabled = $false
  }
  Save-Settings $path $obj
}

function Start-App([string]$settingsPath) {
  $psi = New-Object System.Diagnostics.ProcessStartInfo($app)
  $psi.UseShellExecute = $false
  $psi.WorkingDirectory = Split-Path -Parent $app
  $psi.Environment['DRAGONBUTLER_SHELL_SETTINGS'] = $settingsPath
  $psi.Environment['DRAGONBUTLER_AUTOSTART_OFF'] = '1'
  $psi.Environment['DRAGONBUTLER_BGI_EXE'] = $stub
  $psi.Environment['DRAGONBUTLER_BGI_CONFIG'] = ''
  $p = [System.Diagnostics.Process]::Start($psi)
  Start-Sleep -Milliseconds 1200
  return $p
}

function Stop-App($p) {
  try { if (-not $p.HasExited) { $p.CloseMainWindow() | Out-Null; Start-Sleep -Milliseconds 800; if (-not $p.HasExited) { $p.Kill() } } } catch { }
}

function Open-Dragon($launcher) {
  $card = Find-ById $launcher 'Launcher_Card_Dragon'
  if (-not $card) { throw '启动器里没有「一条龙」这张卡' }
  Invoke-El $card
  Start-Sleep -Milliseconds 900
}

function Show-Text($win, [string]$id) {
  $el = Find-ById $win $id 6
  if ($el) { return $el.Current.Name } else { return '' }
}

# 定时记录那条汇总行只写「最近 N 条」，各条留痕在下面的 TextBlock 里。
# 所以查留痕要扫全窗文本节点，而不是只看某一行。
function All-Text($win) {
  $cond = New-Object System.Windows.Automation.PropertyCondition(
    [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
    [System.Windows.Automation.ControlType]::Text)
  $names = New-Object System.Collections.ArrayList
  foreach ($el in $win.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond)) {
    $n = $el.Current.Name
    if ($n) { [void]$names.Add($n) }
  }
  return ($names -join ' | ')
}

$settingsPath = Join-Path $env:TEMP ('dragon-butler-v2\m2-' + [guid]::NewGuid().ToString('N').Substring(0, 8) + '.json')
New-Item -ItemType Directory -Force -Path (Split-Path $settingsPath) | Out-Null

$target = (Get-Date).AddMinutes(1)
$timeText = $target.ToString('HH:mm')
Write-Host "目标时间：$timeText（现在 $((Get-Date).ToString('HH:mm:ss'))）"

# ---------------------------------------------------------------- 1 定时到点
Write-Host "`n[1] 定时到点，走规则引擎开跑" -ForegroundColor Cyan
New-Settings $settingsPath $timeText $true
$proc = Start-App $settingsPath
try {
  $launcher = Find-WindowByPid $proc.Id '一条龙管家'
  Check '启动器起来了' ($null -ne $launcher)
  if (-not $launcher) { throw '启动器没起来' }
  Open-Dragon $launcher
  $feature = Find-WindowByPid $proc.Id '一条龙'
  Check '一条龙窗口开了' ($null -ne $feature)
  $before = (Get-Content -LiteralPath $timeline -ErrorAction SilentlyContinue | Measure-Object).Count
  Shot 'm2-01-armed.png' | Out-Null

  $fired = $false
  $deadline = (Get-Date).AddSeconds($WaitSeconds)
  while ((Get-Date) -lt $deadline) {
    Start-Sleep -Milliseconds 1500
    $log = Show-Text $feature 'Schedule_LogSummary'
    $state = Show-Text $feature 'Bgi_StateText'
    if ($log -like '*规则触发*' -or $state -like '*运行中*') { $fired = $true; break }
    $feature = Find-WindowByPid $proc.Id '一条龙'
  }
  # 留痕是动作全部执行完之后才发出来的，比「运行中」晚一拍，所以要再等一会儿。
  $logText = ''
  for ($i = 0; $i -lt 24; $i++) {
    $logText = All-Text $feature
    if ($logText -like '*规则触发*') { break }
    Start-Sleep -Milliseconds 500
  }
  $stateText = Show-Text $feature 'Bgi_StateText'
  Check '规则真的触发了（记录里有「规则触发」）' ($logText -like '*规则触发*') $logText
  Check '留痕写着开跑一条龙' ($logText -like '*开跑一条龙*') $logText
  Check '一条龙开跑了' ($stateText -like '*运行中*' -or $stateText -like '*已完成*') $stateText
  Shot 'm2-02-fired.png' | Out-Null
  # 替身进程 5 秒后自己退出，但没有写 BGI 那行完成锚点，判定会停在「等完成信号」。
  # 这一条要证的是「退出这件事被判定链看见了」，不是「已判成完成」——后者在 R1 真机链里验过。
  $stateAfter = ''
  for ($i = 0; $i -lt 30; $i++) {
    $stateAfter = Show-Text $feature 'Bgi_StateText'
    if ($stateAfter -like '*进程已退出*' -or $stateAfter -like '*已完成*') { break }
    Start-Sleep -Milliseconds 500
  }
  Check '替身退出被判定链看见了' ($stateAfter -like '*进程已退出*' -or $stateAfter -like '*已完成*') $stateAfter
  Shot 'm2-03-done.png' | Out-Null
} finally { Stop-App $proc; Start-Sleep -Milliseconds 1500 }

# ---------------------------------------------------------------- 2 手动开跑与停止
Write-Host "`n[2] 手动开跑 / 停下照旧" -ForegroundColor Cyan
New-Settings $settingsPath '02:00' $false
$proc = Start-App $settingsPath
try {
  $launcher = Find-WindowByPid $proc.Id '一条龙管家'
  Open-Dragon $launcher
  $feature = Find-WindowByPid $proc.Id '一条龙'
  $start = Find-ById $feature 'Bgi_Start'
  Invoke-El $start
  Start-Sleep -Seconds 3
  $state = Show-Text $feature 'Bgi_StateText'
  Check '手动开跑能起来' ($state -like '*运行中*') $state
  Shot 'm2-04-manual-run.png' | Out-Null
  $stop = Find-ById $feature 'Bgi_Stop'
  Invoke-El $stop
  Start-Sleep -Seconds 3
  $state2 = Show-Text $feature 'Bgi_StateText'
  Check '手动停下就停' ($state2 -like '*停下*' -or $state2 -like '*中止*' -or $state2 -like '*已停止*' -or $state2 -like '*失败*') $state2
  Shot 'm2-05-manual-stop.png' | Out-Null
} finally { Stop-App $proc; Start-Sleep -Milliseconds 1500 }

# ---------------------------------------------------------------- 3 重启后设置与规则都在
Write-Host "`n[3] 重启后时间与规则都在" -ForegroundColor Cyan
New-Settings $settingsPath '03:07' $true
$proc = Start-App $settingsPath
try {
  $launcher = Find-WindowByPid $proc.Id '一条龙管家'
  Open-Dragon $launcher
  $feature = Find-WindowByPid $proc.Id '一条龙'
  $box = Find-ById $feature 'Schedule_TimeBox'
  Check '时间还是 03:07' ($box.Current.Name -eq '03:07' -or $box.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value -eq '03:07') ''
  $next = Show-Text $feature 'Schedule_NextText'
  Check '「下一次」写着 03:07' ($next -like '*03:07*') $next

  # 设置文件里没有 Rules 键时，加载阶段会在内存里补齐（设计如此），
  # 只有保存过才写进磁盘。所以先点一次「每天这个点跑」，再查文件。
  $save = Find-ById $feature 'Schedule_Save'
  Invoke-El $save
  Start-Sleep -Milliseconds 1200
} finally { Stop-App $proc; Start-Sleep -Milliseconds 1500 }

$saved = Get-Content -LiteralPath $settingsPath -Raw | ConvertFrom-Json
Check '设置文件里规则还在' ($null -ne $saved.Rules -and @($saved.Rules).Count -ge 1) $($saved.Rules | ConvertTo-Json -Compress)
$daily = @($saved.Rules) | Where-Object { $_.Id -eq 'daily-run' } | Select-Object -First 1
Check 'daily-run 的时间跟着界面走' ($daily -and $daily.Trigger.Time -eq '03:07') $($daily.Trigger.Time)
Check 'daily-run 是开着' ($daily -and $daily.Enabled -eq $true) ''

$ok = ($script:failures.Count -eq 0)
Write-Host ""
Write-Host ("证据目录：" + $outDir)
if ($ok) { Write-Host "全部通过。" -ForegroundColor Green } else { Write-Host ("失败条数：" + $script:failures.Count) -ForegroundColor Red }
if ($Only) { }
exit ([int](($script:failures.Count -gt 0)))