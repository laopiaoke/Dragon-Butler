# v2 / E1-R 真机取证：效率模式下两扇窗是一个整体。
#
# 验四件事：
#   ① 效率模式拖功能窗 —— 拖不走（外力挪开就摆回，启动器也不跟着跑）
#   ② 效率模式拖启动器 —— 功能窗全程跟着，接缝始终是 0
#   ③ 经典模式拖功能窗 —— 拖得动，启动器不动
#   ④ 两档来回切 —— 窗口数收敛、位置仍然贴着
#
# 另外拍一张接缝特写，用来肉眼确认「靠接缝那一侧的边框收掉了」。
#
# 产出：%TEMP%\dragon-butler-v2\e1r-evidence\ 下 timeline.jsonl + PNG。

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$exe = Join-Path $root 'src\DragonButler.App\bin\Release\net8.0-windows\DragonButler.App.exe'
if (-not (Test-Path $exe)) { throw "找不到 $exe，先 dotnet build -c Release" }

$outDir = Join-Path $env:TEMP 'dragon-butler-v2\e1r-evidence'
New-Item -ItemType Directory -Force -Path $outDir | Out-Null
$timeline = Join-Path $outDir 'timeline.jsonl'
if (Test-Path $timeline) { Remove-Item $timeline -Force }

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, System.Windows.Forms

if (-not ('E1RWin' -as [type])) {
  Add-Type -Language CSharp -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public static class E1RWin {
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    public const uint NoSize = 0x0001;
    public const uint NoZOrder = 0x0004;
}
"@
}

function Get-Rect([IntPtr]$h) {
  $r = New-Object E1RWin+RECT
  if (-not [E1RWin]::GetWindowRect($h, [ref]$r)) { return $null }
  return [pscustomobject]@{ Left = $r.Left; Top = $r.Top; Width = $r.Right - $r.Left; Height = $r.Bottom - $r.Top }
}

function Shot([string]$name) {
  $bounds = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
  $bmp = New-Object System.Drawing.Bitmap($bounds.Width, $bounds.Height)
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.CopyFromScreen($bounds.Left, $bounds.Top, 0, 0, $bmp.Size)
  $g.Dispose()
  $path = Join-Path $outDir $name
  $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
  $bmp.Dispose()
  return $path
}

# 把接缝那一条竖带裁出来放大：只看「有没有两道线」，不用盯着整屏找。
function Shot-Seam([string]$name, [int]$x, [int]$y, [int]$h, [int]$pad = 40, [int]$zoom = 4) {
  $w = $pad * 2
  $bmp = New-Object System.Drawing.Bitmap(($w * $zoom), ($h * $zoom))
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::NearestNeighbor
  $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::Half
  $g.CopyFromScreen(($x - $pad), $y, 0, 0, (New-Object System.Drawing.Size($w, $h)))
  $big = New-Object System.Drawing.Bitmap($bmp, ($w * $zoom), ($h * $zoom))
  $path = Join-Path $outDir $name
  $big.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
  $g.Dispose(); $bmp.Dispose(); $big.Dispose()
  return $path
}

# 数接缝两侧各 8px 内有多少列是「亮线」，取样点避开标题栏和底部状态行。
# 一个接缝 = 一条线；两扇窗各画一条边框 = 两条并排的线。
function Measure-SeamLines([string]$shot, [int]$seamX, [int]$top, [int]$height) {
  $path = Join-Path $outDir $shot
  $bmp = [System.Drawing.Bitmap]::FromFile($path)
  try {
    $x0 = $seamX - 8
    $counts = @{}
    # 沿竖方向取 24 个采样点，落在正文区（跳过 90px 标题栏与底部 40px）。
    $yStart = $top + 120
    $yEnd = $top + $height - 60
    $step = [Math]::Max(1, [int](($yEnd - $yStart) / 24))
    for ($y = $yStart; $y -lt $yEnd; $y += $step) {
      for ($x = $x0; $x -le $seamX + 8; $x++) {
        $c = $bmp.GetPixel($x, $y)
        if ($c.R -gt 32 -or $c.G -gt 32 -or $c.B -gt 32) {
          if (-not $counts.ContainsKey($x)) { $counts[$x] = 0 }
          $counts[$x] = $counts[$x] + 1
        }
      }
    }
    # 一半以上的采样点都亮的列才算「线」，滤掉文字与图标。
    $threshold = [Math]::Max(2, [int](24 * 0.6))
    return ($counts.Values | Where-Object { $_ -ge $threshold }).Count
  }
  finally {
    $bmp.Dispose()
  }
}

function Note([string]$what, $extra) {  $row = [ordered]@{ t = (Get-Date).ToString('HH:mm:ss.fff'); what = $what }
  if ($extra) { foreach ($k in $extra.Keys) { $row[$k] = $extra[$k] } }
  Add-Content -LiteralPath $timeline -Value ($row | ConvertTo-Json -Compress) -Encoding UTF8
  Write-Host ("  " + $what + " " + (($extra.GetEnumerator() | ForEach-Object { "$($_.Key)=$($_.Value)" }) -join ' '))
}

function Find-Window([int]$pid_, [string]$title) {
  $r = [System.Windows.Automation.AutomationElement]::RootElement
  $cond = New-Object System.Windows.Automation.PropertyCondition(
    [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $pid_)
  for ($i = 0; $i -lt 120; $i++) {
    foreach ($w in $r.FindAll([System.Windows.Automation.TreeScope]::Children, $cond)) {
      if ($w.Current.Name -eq $title) { return $w }
    }
    Start-Sleep -Milliseconds 250
  }
  return $null
}

function Find-FeatureWindow([int]$pid_, [string]$launcherTitle) {
  $r = [System.Windows.Automation.AutomationElement]::RootElement
  $cond = New-Object System.Windows.Automation.PropertyCondition(
    [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $pid_)
  for ($i = 0; $i -lt 60; $i++) {
    foreach ($w in $r.FindAll([System.Windows.Automation.TreeScope]::Children, $cond)) {
      if ($w.Current.Name -ne $launcherTitle) { return $w }
    }
    Start-Sleep -Milliseconds 250
  }
  return $null
}

function Count-Windows([int]$pid_) {
  $r = [System.Windows.Automation.AutomationElement]::RootElement
  $cond = New-Object System.Windows.Automation.PropertyCondition(
    [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $pid_)
  return $r.FindAll([System.Windows.Automation.TreeScope]::Children, $cond).Count
}

function Find-ById($win, [string]$id) {
  $cond = New-Object System.Windows.Automation.PropertyCondition(
    [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $id)
  for ($i = 0; $i -lt 60; $i++) {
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
  throw "这个元素点不了：$($el.Current.AutomationId)"
}

function Select-El($el) {
  $p = $null
  if ($el.TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref]$p)) { $p.Select(); return }
  throw "这个元素选不了：$($el.Current.AutomationId)"
}

$failures = New-Object System.Collections.ArrayList
function Check([string]$name, [bool]$ok, [string]$detail = '') {
  if ($ok) { Write-Host "  PASS $name $detail" -ForegroundColor Green }
  else { Write-Host "  FAIL $name $detail" -ForegroundColor Red; [void]$failures.Add($name) }
}

function Move-By([IntPtr]$h, [int]$dx, [int]$dy) {
  $cur = Get-Rect $h
  [E1RWin]::SetWindowPos($h, [IntPtr]::Zero, $cur.Left + $dx, $cur.Top + $dy, 0, 0,
    ([E1RWin]::NoSize -bor [E1RWin]::NoZOrder)) | Out-Null
}

$proc = $null
try {
  Get-Process DragonButler.App -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
  Start-Sleep -Milliseconds 500

  $settingsPath = Join-Path $env:TEMP ('dragon-butler-v2\e1r-' + [guid]::NewGuid().ToString('N').Substring(0, 8) + '.json')
  New-Item -ItemType Directory -Force -Path (Split-Path $settingsPath) | Out-Null
  [System.IO.File]::WriteAllText($settingsPath, '{"Mode":"Efficiency"}', (New-Object System.Text.UTF8Encoding($false)))

  $psi = New-Object System.Diagnostics.ProcessStartInfo($exe)
  $psi.UseShellExecute = $false
  $psi.WorkingDirectory = Split-Path $exe
  $psi.EnvironmentVariables['DRAGONBUTLER_SHELL_SETTINGS'] = $settingsPath
  $psi.EnvironmentVariables['DRAGONBUTLER_AUTOSTART_OFF'] = '1'
  $proc = [System.Diagnostics.Process]::Start($psi)

  $launcher = Find-Window $proc.Id '一条龙管家'
  if (-not $launcher) { throw '启动器没起来' }
  $lh = [IntPtr]$launcher.Current.NativeWindowHandle
  Start-Sleep -Milliseconds 900

  $card = Find-ById $launcher 'Launcher_Card_Demo'
  if (-not $card) { throw '找不到 Launcher_Card_Demo' }
  Invoke-El $card
  $feature = Find-FeatureWindow $proc.Id '一条龙管家'
  if (-not $feature) { throw '功能窗没出现' }
  $fh = [IntPtr]$feature.Current.NativeWindowHandle
  Start-Sleep -Milliseconds 1000

  [E1RWin]::SetForegroundWindow($lh) | Out-Null
  Start-Sleep -Milliseconds 400

  # ---------- ① 效率模式：功能窗拖不走 ----------
  $lr = Get-Rect $lh
  $fr = Get-Rect $fh
  $seam = $fr.Left - ($lr.Left + $lr.Width)
  Note 'efficiency-attached' ([ordered]@{
      launcher = "$($lr.Left),$($lr.Top) $($lr.Width)x$($lr.Height)"
      feature  = "$($fr.Left),$($fr.Top) $($fr.Width)x$($fr.Height)"
      seam     = $seam })
  Check '效率模式/贴在右边' ([Math]::Abs($seam) -le 2) "seam=$seam"
  Check '效率模式/顶端对齐' ([Math]::Abs($fr.Top - $lr.Top) -le 2) "dy=$($fr.Top - $lr.Top)"
  Shot 'e1r-01-attached.png' | Out-Null
  Shot-Seam 'e1r-02-seam.png' ($lr.Left + $lr.Width) $lr.Top 420 | Out-Null

  # 接缝处只该有一条亮线。两扇窗各画一条 1px 边框时，这里会是并排两条——
  # 位置算得再准，读起来仍然是「两个东西靠着」。数一下亮列数，用像素说话。
  $seamLines = Measure-SeamLines 'e1r-01-attached.png' ($lr.Left + $lr.Width) $lr.Top $lr.Height
  Note 'seam-pixels' ([ordered]@{ lines = $seamLines; probe = '亮度>32 的列数（接缝两侧各 8px 内）' })
  Check '接缝/只剩一条边框线' ($seamLines -eq 1) "lines=$seamLines"

  Move-By $fh 150 90
  Start-Sleep -Milliseconds 900
  $fr2 = Get-Rect $fh
  $lr2 = Get-Rect $lh
  Note 'efficiency-feature-drag-attempt' ([ordered]@{
      feature = "$($fr2.Left),$($fr2.Top)"
      moved   = "$($fr2.Left - $fr.Left),$($fr2.Top - $fr.Top)"
      launcher_moved = "$($lr2.Left - $lr.Left),$($lr2.Top - $lr.Top)" })
  Check '效率模式/功能窗拖不走' ([Math]::Abs($fr2.Left - $fr.Left) -le 3 -and [Math]::Abs($fr2.Top - $fr.Top) -le 3) `
    "moved=$($fr2.Left - $fr.Left),$($fr2.Top - $fr.Top)"
  Check '效率模式/拖功能窗不带着启动器跑' ([Math]::Abs($lr2.Left - $lr.Left) -le 3 -and [Math]::Abs($lr2.Top - $lr.Top) -le 3) `
    "launcher_moved=$($lr2.Left - $lr.Left),$($lr2.Top - $lr.Top)"
  Check '效率模式/摆回之后仍然贴着' ([Math]::Abs($fr2.Left - ($lr2.Left + $lr2.Width)) -le 2) `
    "seam=$($fr2.Left - ($lr2.Left + $lr2.Width))"
  Shot 'e1r-03-after-feature-drag.png' | Out-Null

  # ---------- ② 效率模式：拖启动器，功能窗全程跟随 ----------
  $steps = @(@(60, 30), @(50, 25), @(-80, -40))
  $i = 0
  foreach ($s in $steps) {
    $i++
    $before = [pscustomobject]@{
      l = (Get-Rect $lh); f = (Get-Rect $fh)
    }
    $offsetX = $before.f.Left - $before.l.Left
    $offsetY = $before.f.Top - $before.l.Top

    Move-By $lh $s[0] $s[1]
    Start-Sleep -Milliseconds 500
    $afterL = Get-Rect $lh
    $afterF = Get-Rect $fh

    Note "efficiency-launcher-drag-$i" ([ordered]@{
        move   = "$($s[0]),$($s[1])"
        offset = "$($afterF.Left - $afterL.Left),$($afterF.Top - $afterL.Top)"
        seam   = ($afterF.Left - ($afterL.Left + $afterL.Width)) })
    Check "拖动启动器第 $i 段/偏移没变" `
      ([Math]::Abs(($afterF.Left - $afterL.Left) - $offsetX) -le 2 -and
       [Math]::Abs(($afterF.Top - $afterL.Top) - $offsetY) -le 2) `
      "offset=$($afterF.Left - $afterL.Left),$($afterF.Top - $afterL.Top) 原=$offsetX,$offsetY"
  }
  Shot 'e1r-04-after-launcher-drag.png' | Out-Null
  $lrS = Get-Rect $lh
  Shot-Seam 'e1r-05-seam-after-drag.png' ($lrS.Left + $lrS.Width) $lrS.Top 420 | Out-Null

  # ---------- ④ 两档来回切 ----------
  $efficiency = Find-ById $launcher 'Launcher_ModeToggle_Efficiency'
  $classic = Find-ById $launcher 'Launcher_ModeToggle_Classic'
  if (-not $efficiency -or -not $classic) { throw '找不到模式按键' }

  $counts = @()
  for ($round = 1; $round -le 2; $round++) {
    Select-El $classic
    Start-Sleep -Milliseconds 900
    $counts += (Count-Windows $proc.Id)

    # ---------- ③ 经典模式：功能窗能单独拖 ----------
    if ($round -eq 1) {
      $cBefore = Get-Rect $fh
      $clBefore = Get-Rect $lh
      Move-By $fh 130 70
      Start-Sleep -Milliseconds 700
      $cAfter = Get-Rect $fh
      $clAfter = Get-Rect $lh
      Note 'classic-feature-drag' ([ordered]@{
          feature_moved  = "$($cAfter.Left - $cBefore.Left),$($cAfter.Top - $cBefore.Top)"
          launcher_moved = "$($clAfter.Left - $clBefore.Left),$($clAfter.Top - $clBefore.Top)" })
      Check '经典模式/功能窗能单独拖' ([Math]::Abs(($cAfter.Left - $cBefore.Left) - 130) -le 3) `
        "moved=$($cAfter.Left - $cBefore.Left)"
      Check '经典模式/拖功能窗不带启动器' ([Math]::Abs($clAfter.Left - $clBefore.Left) -le 3) `
        "launcher_moved=$($clAfter.Left - $clBefore.Left)"
      Shot 'e1r-06-classic-dragged.png' | Out-Null
    }

    Select-El $efficiency
    Start-Sleep -Milliseconds 900
    $counts += (Count-Windows $proc.Id)

    $lrE = Get-Rect $lh
    $frE = Get-Rect $fh
    Check "第 $round 轮切回效率/又贴上了" ([Math]::Abs($frE.Left - ($lrE.Left + $lrE.Width)) -le 2) `
      "seam=$($frE.Left - ($lrE.Left + $lrE.Width))"
  }

  Note 'mode-round-trips' ([ordered]@{ window_counts = ($counts -join ',') })
  Check '来回切换/窗口数收敛回 2' (($counts | Where-Object { $_ -ne 2 }).Count -eq 0) `
    "counts=$($counts -join ',')"
  Shot 'e1r-07-after-roundtrip.png' | Out-Null

  # ---------- ⑤ QQ 现场：只查已经在跑的进程，不启动新的 ----------
  $qq = Get-Process -Name QQ -ErrorAction SilentlyContinue
  if ($qq) {
    $pids = ($qq | ForEach-Object { $_.Id }) -join ','
    Note 'qq-process-present' ([ordered]@{ count = $qq.Count; pids = $pids })
    Check 'QQ/是已经在跑的（没启新的）' ($qq.Count -gt 0) "count=$($qq.Count) pids=$pids"
  } else {
    Note 'qq-process-absent' ([ordered]@{ count = 0 })
    Check 'QQ/没在跑（如实记录，不启动）' $true 'count=0'
  }
}
catch {
  Write-Host "  FAIL 脚本异常：$($_.Exception.Message)" -ForegroundColor Red
  [void]$failures.Add('脚本异常')
}
finally {
  if ($proc -and -not $proc.HasExited) {
    try { $proc.CloseMainWindow() | Out-Null; Start-Sleep -Milliseconds 600 } catch { }
    if (-not $proc.HasExited) { try { $proc.Kill($true) } catch { } }
  }
}

Write-Host ''
if ($failures.Count -eq 0) {
  Write-Host "全部通过。证据：$outDir" -ForegroundColor Green
  exit 0
} else {
  Write-Host "失败 $($failures.Count) 条：$($failures -join ' / ')" -ForegroundColor Red
  exit 1
}
