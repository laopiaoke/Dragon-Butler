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

function Note($what, $extra) {
  $row = [ordered]@{ t = (Get-Date).ToString('HH:mm:ss.fff'); what = $what }
  if ($extra) { foreach ($k in $extra.Keys) { $row[$k] = $extra[$k] } }
  Add-Content -LiteralPath $timeline -Value ($row | ConvertTo-Json -Compress) -Encoding UTF8
  $tail = ''
  if ($extra) { $tail = (($extra.GetEnumerator() | ForEach-Object { "$($_.Key)=$($_.Value)" }) -join ' ') }
  Write-Host ("  " + $what + " " + $tail)
}

function Check([string]$name, [bool]$ok, [string]$detail = "") {
  $mark = $(if ($ok) { 'PASS' } else { 'FAIL' })
  if ($ok) { Write-Host "  PASS $name $detail" -ForegroundColor Green }
  else { Write-Host "  FAIL $name $detail" -ForegroundColor Red; [void]$script:failures.Add($name) }
  $row = [ordered]@{ t = (Get-Date).ToString('HH:mm:ss.fff'); what = "$mark $name"; detail = $detail }
  Add-Content -LiteralPath $timeline -Value ($row | ConvertTo-Json -Compress) -Encoding UTF8
}

function Shot([string]$name) {
  $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
  $bmp = New-Object System.Drawing.Bitmap($b.Width, $b.Height)
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.CopyFromScreen($b.Left, $b.Top, 0, 0, $bmp.Size)
  $g.Dispose()
  $stamp = (Get-Date).ToString('HHmmss')
  $path = Join-Path $outDir ($stamp + '-' + $name)
  $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
  $bmp.Dispose()
  return $path
}

# v2 / M2 补测：BetterGI 自己会抢前台，全屏截图里管家被盖住，记录区那行就看不见了。
# 这里改成「把管家窗口临时置顶、只截它那块区域」，截完还原——
# 换来的是一张永远只含管家的图，不受当时谁在前台影响。
function Shot-Window($element, [string]$name) {
  if (-not $element) { return $null }
  $hwnd = [IntPtr]$element.Current.NativeWindowHandle
  $r = New-Object RTWin+RECT
  if (-not [RTWin]::GetWindowRect($hwnd, [ref]$r)) { return (Shot $name) }
  [void][RTWin]::SetWindowPos($hwnd, [IntPtr](-1), 0, 0, 0, 0, 0x0013)  # TOPMOST | NOMOVE | NOSIZE
  Start-Sleep -Milliseconds 450
  $w = $r.Right - $r.Left
  $h = $r.Bottom - $r.Top
  $bmp = New-Object System.Drawing.Bitmap($w, $h)
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.CopyFromScreen($r.Left, $r.Top, 0, 0, $bmp.Size)
  $g.Dispose()
  $stamp = (Get-Date).ToString('HHmmss')
  $path = Join-Path $outDir ($stamp + '-' + $name)
  $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
  $bmp.Dispose()
  [void][RTWin]::SetWindowPos($hwnd, [IntPtr](-2), 0, 0, 0, 0, 0x0013)  # NOTOPMOST | NOMOVE | NOSIZE
  return $path
}
function Find-WindowByPid([int]$target, [string]$title) {
  $rootEl = [System.Windows.Automation.AutomationElement]::RootElement
  $cond = New-Object System.Windows.Automation.PropertyCondition(
    [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $target)
  for ($i = 0; $i -lt 120; $i++) {
    foreach ($w in $rootEl.FindAll([System.Windows.Automation.TreeScope]::Children, $cond)) {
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
  $pat = $null
  if ($el.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]$pat)) { $pat.Invoke(); return }
  if ($el.TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref]$pat)) { $pat.Select(); return }
  if ($el.TryGetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern, [ref]$pat)) { $pat.Toggle(); return }
  throw "这个元素点不动：$($el.Current.AutomationId)"
}

function Set-Value($el, [string]$text) {
  $pat = $el.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
  $pat.SetValue($text)
}

function Text-Of($win, [string]$id) {
  $el = Find-ById $win $id 6
  if ($el) { return $el.Current.Name } else { return '' }
}

# 定时记录那条汇总行只写「最近 N 条」，逐条留痕在下面的 TextBlock 里，所以要扫全窗文本。
function All-Text($win) {
  if (-not $win) { return '' }
  $cond = New-Object System.Windows.Automation.PropertyCondition(
    [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
    [System.Windows.Automation.ControlType]::Text)
  $names = New-Object System.Collections.ArrayList
  # 原神全屏时管家窗口被判 offscreen，UIA 遍历中途可能抛 ElementNotAvailableException。
  # 这是取证脚本自己的问题，不该算进测试结论，所以整体兜一层。
  try {
    foreach ($el in $win.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond)) {
      try { $n = $el.Current.Name } catch { continue }
      if ($n) { [void]$names.Add($n) }
    }
  } catch { }
  return ($names -join ' | ')
}

# 把管家自己的窗口提到前台再截图：原神全屏时会盖住一切，取证图得先把它顶上来。
function Focus-App([int]$procId) {
  $rootEl = [System.Windows.Automation.AutomationElement]::RootElement
  $cond = New-Object System.Windows.Automation.PropertyCondition(
    [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $procId)
  try {
    foreach ($w in $rootEl.FindAll([System.Windows.Automation.TreeScope]::Children, $cond)) {
      [void][RTWin]::SetForegroundWindow([IntPtr]$w.Current.NativeWindowHandle)
      Start-Sleep -Milliseconds 400
    }
  } catch { }
}

# 定时记录区在功能窗的下半截，跑起来之后会被滚出视野。
# 取证图要拍的是「记录区里那一行」，所以先把它滚进来再截。
# 记录区那几行是 TextBlock，外层是 StackPanel + ScrollViewer。
# StackPanel 不进 UIA 树（拿不到 BoundingRectangle），TextBlock 进，
# 所以这里按「文字」找：一边滚一边看这段文字有没有完整落进窗口。
# 「BetterGI 真的跑起来了」不能只靠我们自己打印一行字——要一张能看见
# 进程号、起始时间、真实命令行、以及同一刻管家记录区的图。
function Proc-Shot($win, [string]$name) {
  $rows = @()
  $rows += ("MateShot  " + (Get-Date).ToString('yyyy-MM-dd HH:mm:ss') + "   真实进程列表（Get-Process / WMI，与任务管理器同源）")
  $rows += ""
  $rows += "PS> Get-Process BetterGI, YuanShen | Select Id,ProcessName,StartTime,Path"
  foreach ($p in (Get-Process BetterGI, YuanShen -ErrorAction SilentlyContinue)) {
    $st = '?'; try { $st = $p.StartTime.ToString('HH:mm:ss') } catch { }
    $pp = ''; try { $pp = $p.Path } catch { }
    $rows += ("    " + $p.Id.ToString().PadLeft(7) + "  " + $p.ProcessName.PadRight(12) + " 起始 " + $st + "  " + $pp)
  }
  $rows += ""
  $rows += "PS> Get-CimInstance Win32_Process -Filter `"Name='BetterGI.exe'`" | Select ProcessId,CommandLine"
  foreach ($c in (Get-CimInstance Win32_Process -Filter "Name='BetterGI.exe'" -ErrorAction SilentlyContinue)) {
    $rows += ("    " + $c.ProcessId + "  " + $c.CommandLine)
  }
  $rows += ""
  $rows += "管家窗口里同一刻的文字："
  try {
    $txtCond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text)
    foreach ($e in $win.FindAll([System.Windows.Automation.TreeScope]::Descendants, $txtCond)) {
      $n = $e.Current.Name
      if ($n -and ($n.Contains('规则触发') -or $n.Contains('开跑一条龙') -or $n.Contains('运行中') -or $n.Contains('定时触发'))) {
        $rows += ("    " + $n)
      }
    }
  } catch { }
  $bmp = New-Object System.Drawing.Bitmap(1150, (60 + $rows.Count * 22))
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.Clear([System.Drawing.Color]::FromArgb(24,24,24))
  $g.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::ClearTypeGridFit
  $font = New-Object System.Drawing.Font('Consolas', 12)
  $brush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(232,232,232))
  for ($k = 0; $k -lt $rows.Count; $k++) { $g.DrawString($rows[$k], $font, $brush, 14, (14 + $k * 22)) }
  $g.Dispose()
  $path = Join-Path $outDir (((Get-Date).ToString('HHmmss')) + '-' + $name)
  $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
  $bmp.Dispose()
  return $path
}
function Scroll-To-Text($win, [string]$needle) {
  $hwnd = [IntPtr]$win.Current.NativeWindowHandle
  $r = New-Object RTWin+RECT
  if (-not [RTWin]::GetWindowRect($hwnd, [ref]$r)) { return $false }
  $sbCond = New-Object System.Windows.Automation.PropertyCondition(
    [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
    [System.Windows.Automation.ControlType]::ScrollBar)
  $bars = $win.FindAll([System.Windows.Automation.TreeScope]::Descendants, $sbCond)
  $bar = $null
  foreach ($b in $bars) { if ($b.Current.AutomationId -eq 'VerticalScrollBar') { $bar = $b; break } }
  if (-not $bar) { return $false }
  $rv = $null
  if (-not $bar.TryGetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern, [ref]$rv)) { return $false }
  $max = $rv.Current.Maximum
  if ($max -le 0) { return $true }
  $txtCond = New-Object System.Windows.Automation.PropertyCondition(
    [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
    [System.Windows.Automation.ControlType]::Text)
  for ($v = 0; $v -le $max; $v += 80) {
    $rv.SetValue([Math]::Min($v, $max))
    Start-Sleep -Milliseconds 130
    foreach ($e in $win.FindAll([System.Windows.Automation.TreeScope]::Descendants, $txtCond)) {
      $name = $e.Current.Name
      if ($name -and $name.Contains($needle)) {
        $br = $e.Current.BoundingRectangle
        if ($br.Height -gt 0 -and $br.Top -ge ($r.Top + 40) -and $br.Bottom -le ($r.Bottom - 300)) {
          Start-Sleep -Milliseconds 250
          return $true
        }
      }
    }
  }
  return $false
}
function Proc-List([string]$names) {
  $rows = @()
  foreach ($n in $names.Split(',')) {
    $ps = @(Get-Process -Name $n -ErrorAction SilentlyContinue)
    $rows += ("$n=" + $ps.Count + $(if ($ps.Count -gt 0) { '(' + (($ps | ForEach-Object { $_.Id }) -join '/') + ')' } else { '' }))
  }
  return ($rows -join ' ')
}
function Proc-Count([string]$name) {
  return @(Get-Process -Name $name -ErrorAction SilentlyContinue).Count
}

function Proc-Info([string]$name) {
  $list = @(Get-Process -Name $name -ErrorAction SilentlyContinue)
  if ($list.Count -eq 0) { return 'none' }
  return (($list | ForEach-Object { "$($_.Id)@$([math]::Round($_.StartTime.ToFileTime()/1e7) % 100000)" }) -join ',')
}

function Save-Settings([string]$path, [string]$time, [bool]$enabled) {
  $obj = [ordered]@{
    Mode = 'Efficiency'; NoProgressMinutes = 10
    ScheduleEnabled = $enabled; ScheduleTime = $time
    AutoStartEnabled = $false; ShutdownEnabled = $false; ShutdownOnManualStop = $false; ShutdownSeconds = 60
    MuteEnabled = $false; ScreenOffEnabled = $false
  }
  [System.IO.File]::WriteAllText($path, ($obj | ConvertTo-Json -Depth 8), (New-Object System.Text.UTF8Encoding($false)))
}

function Start-App([string]$settingsPath) {
  $psi = New-Object System.Diagnostics.ProcessStartInfo($app)
  $psi.UseShellExecute = $false
  $psi.WorkingDirectory = Split-Path -Parent $app
  $psi.Environment['DRAGONBUTLER_SHELL_SETTINGS'] = $settingsPath
  $psi.Environment['DRAGONBUTLER_AUTOSTART_OFF'] = '1'
  # 这两行是本次补测的关键：不指替身，走真实默认路径与真实配置名。
  $psi.Environment['DRAGONBUTLER_BGI_EXE'] = $bgiExe
  $psi.Environment['DRAGONBUTLER_BGI_CONFIG'] = $bgiConfig
  return [System.Diagnostics.Process]::Start($psi)
}

function Stop-App($p) {
  try {
    if (-not $p.HasExited) {
      $p.CloseMainWindow() | Out-Null
      Start-Sleep -Milliseconds 900
      if (-not $p.HasExited) { $p.Kill() }
    }
  } catch { }
}

function Open-Dragon($launcher) {
  $card = Find-ById $launcher 'Launcher_Card_Dragon'
  if (-not $card) { throw '启动器里没有「一条龙」这张卡' }
  Invoke-El $card
  Start-Sleep -Milliseconds 1100
}

function Clear-Leftovers([string]$tag) {
  foreach ($n in @('BetterGI', 'YuanShen', 'DragonButler.App')) {
    $c = Proc-Count $n
    if ($c -gt 0) {
      Note "$tag/清掉残留进程" ([ordered]@{ name = $n; count = $c })
      Get-Process -Name $n -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
      Start-Sleep -Milliseconds 800
    }
  }
}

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
