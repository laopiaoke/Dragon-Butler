# v2 / M2 补测用的公共件：UIA 定位、截图、进程快照、滚动。
# 入口脚本 m2-realtest-self-check.ps1 先准备好 $outDir/$timeline 再 dot-source 本文件，
# 所以这里的函数直接读那些变量，不需要传参。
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