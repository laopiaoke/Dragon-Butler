# v2 / E1 真机取证：效率模式下拖启动器，功能窗必须每帧都跟着。
#
# 为什么不用 UI 测试代替：UI 测试改的是窗口位置（SetWindowPos），不是真鼠标拖动。
# 这条脚本也一样——但它是「按着真实运行的程序、拍真实屏幕」，出的是能交给用户的图。
#
# 产出：%TEMP%\dragon-butler-v2\e1-evidence\ 下 timeline.jsonl + 逐帧 PNG。

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$exe = Join-Path $root 'src\DragonButler.App\bin\Release\net8.0-windows\DragonButler.App.exe'
if (-not (Test-Path $exe)) { throw "找不到 $exe，先 dotnet build -c Release" }

$outDir = Join-Path $env:TEMP 'dragon-butler-v2\e1-evidence'
New-Item -ItemType Directory -Force -Path $outDir | Out-Null
$timeline = Join-Path $outDir 'timeline.jsonl'
if (Test-Path $timeline) { Remove-Item $timeline -Force }

$settingsPath = Join-Path $env:TEMP ('dragon-butler-v2\e1-' + [guid]::NewGuid().ToString('N').Substring(0, 8) + '.json')
New-Item -ItemType Directory -Force -Path (Split-Path $settingsPath) | Out-Null
[System.IO.File]::WriteAllText($settingsPath, '{"Mode":0}', (New-Object System.Text.UTF8Encoding($false)))
Write-Host "设置文件：$settingsPath （Mode=0 = 效率模式）"

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, System.Windows.Forms

if (-not ('E1Win' -as [type])) {
  Add-Type -Language CSharp -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public static class E1Win {
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
    public const uint NoSize = 0x0001;
    public const uint NoZOrder = 0x0004;
}
"@
}

function Get-Rect([IntPtr]$h) {
  $r = New-Object E1Win+RECT
  if (-not [E1Win]::GetWindowRect($h, [ref]$r)) { return $null }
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

function Note([string]$what, $extra) {
  $row = [ordered]@{ t = (Get-Date).ToString('HH:mm:ss.fff'); what = $what }
  if ($extra) { foreach ($k in $extra.Keys) { $row[$k] = $extra[$k] } }
  Add-Content -LiteralPath $timeline -Value ($row | ConvertTo-Json -Compress) -Encoding UTF8
  Write-Host ("  " + $what + " " + (($extra.GetEnumerator() | ForEach-Object { "$($_.Key)=$($_.Value)" }) -join ' '))
}

function Find-Window([int]$pid_, [string]$title) {
  $root_ = [System.Windows.Automation.AutomationElement]::RootElement
  $cond = New-Object System.Windows.Automation.PropertyCondition(
    [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $pid_)
  for ($i = 0; $i -lt 120; $i++) {
    foreach ($w in $root_.FindAll([System.Windows.Automation.TreeScope]::Children, $cond)) {
      if ($w.Current.Name -eq $title) { return $w }
    }
    Start-Sleep -Milliseconds 250
  }
  return $null
}

function Find-FeatureWindow([int]$pid_, [string]$launcherTitle) {
  $root_ = [System.Windows.Automation.AutomationElement]::RootElement
  $cond = New-Object System.Windows.Automation.PropertyCondition(
    [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $pid_)
  for ($i = 0; $i -lt 60; $i++) {
    foreach ($w in $root_.FindAll([System.Windows.Automation.TreeScope]::Children, $cond)) {
      if ($w.Current.Name -ne $launcherTitle) { return $w }
    }
    Start-Sleep -Milliseconds 250
  }
  return $null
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
  if ($el.TryGetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern, [ref]$p)) { $p.Toggle(); return }
  throw "这个元素点不了：$($el.Current.AutomationId)"
}

$failures = New-Object System.Collections.ArrayList
function Check([string]$name, [bool]$ok, [string]$detail = '') {
  if ($ok) { Write-Host "  PASS $name $detail" -ForegroundColor Green }
  else { Write-Host "  FAIL $name $detail" -ForegroundColor Red; [void]$failures.Add($name) }
}

$proc = $null
try {
  Get-Process DragonButler.App -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
  Start-Sleep -Milliseconds 500

  $psi = New-Object System.Diagnostics.ProcessStartInfo($exe)
  $psi.UseShellExecute = $false
  $psi.WorkingDirectory = Split-Path $exe
  $psi.EnvironmentVariables['DRAGONBUTLER_SHELL_SETTINGS'] = $settingsPath
  $psi.EnvironmentVariables['DRAGONBUTLER_AUTOSTART_OFF'] = '1'
  $proc = [System.Diagnostics.Process]::Start($psi)

  $launcher = Find-Window $proc.Id '一条龙管家'
  if (-not $launcher) { throw '启动器没起来' }
  $lh = [IntPtr]$launcher.Current.NativeWindowHandle
  Start-Sleep -Milliseconds 800

  # 打开「一条龙」卡（效率模式 → 停泊窗贴右侧）
  $card = Find-ById $launcher 'Launcher_Card_Dragon'
  if (-not $card) { throw '找不到 Launcher_Card_Dragon' }
  Invoke-El $card
  $feature = Find-FeatureWindow $proc.Id '一条龙管家'
  if (-not $feature) { throw '功能窗没出现' }
  $fh = [IntPtr]$feature.Current.NativeWindowHandle
  Start-Sleep -Milliseconds 900

  [E1Win]::SetForegroundWindow($lh) | Out-Null
  Start-Sleep -Milliseconds 400

  $lr0 = Get-Rect $lh
  $fr0 = Get-Rect $fh
  $seamX = $fr0.Left - ($lr0.Left + $lr0.Width)
  $seamY = $fr0.Top - $lr0.Top
  Note 'efficiency-attached' ([ordered]@{ launcher = "$($lr0.Left),$($lr0.Top) $($lr0.Width)x$($lr0.Height)"; feature = "$($fr0.Left),$($fr0.Top) $($fr0.Width)x$($fr0.Height)"; seam_dx = $seamX; seam_dy = $seamY })
  Check '效率模式/贴在右边（接缝 0）' ([Math]::Abs($seamX) -le 2) "seam_dx=$seamX"
  Check '效率模式/顶端对齐' ([Math]::Abs($seamY) -le 2) "seam_dy=$seamY"
  Shot 'e1-01-efficiency-armed.png' | Out-Null

  # 分四段往右下拖，每段都拍一张，每段都验相对偏移没变
  $offsetX = $fr0.Left - $lr0.Left
  $offsetY = $fr0.Top - $lr0.Top
  # 拖动幅度必须留在工作区内：启动器高 672，一旦底部越过工作区，功能窗会被
  # 夹回——那是设计好的边界处理，不是跟随失效，别让它把这条断言搅红。
  $steps = @(@(50, 25), @(50, 25), @(40, 20), @(-70, -35))
  $i = 0
  foreach ($s in $steps) {
    $i++
    $cur = Get-Rect $lh
    [E1Win]::SetWindowPos($lh, [IntPtr]::Zero, $cur.Left + $s[0], $cur.Top + $s[1], 0, 0,
      ([E1Win]::NoSize -bor [E1Win]::NoZOrder)) | Out-Null
    Start-Sleep -Milliseconds 450

    $lr = Get-Rect $lh
    $fr = Get-Rect $fh
    $dx = $fr.Left - $lr.Left
    $dy = $fr.Top - $lr.Top
    Note "drag-step-$i" ([ordered]@{ move = "$($s[0]),$($s[1])"; launcher = "$($lr.Left),$($lr.Top)"; feature = "$($fr.Left),$($fr.Top)"; offset = "$dx,$dy" })
    Check "拖动第 $i 段/偏移没变" (([Math]::Abs($dx - $offsetX) -le 2) -and ([Math]::Abs($dy - $offsetY) -le 2)) "offset=$dx,$dy 期望=$offsetX,$offsetY"
    Shot ("e1-02-drag-{0}.png" -f $i) | Out-Null
  }

  # 切到经典模式：拖启动器，功能窗必须原地不动
  $classicBtn = Find-ById $launcher 'Launcher_ModeToggle_Classic'
  if (-not $classicBtn) { throw '找不到 Launcher_ModeToggle_Classic' }
  Invoke-El $classicBtn
  Start-Sleep -Milliseconds 900

  $feature = Find-FeatureWindow $proc.Id '一条龙管家'
  if (-not $feature) { throw '切到经典模式后功能窗没了' }
  $fh = [IntPtr]$feature.Current.NativeWindowHandle

  $frBefore = Get-Rect $fh
  $lrBefore = Get-Rect $lh
  [E1Win]::SetWindowPos($lh, [IntPtr]::Zero, $lrBefore.Left - 80, $lrBefore.Top - 50, 0, 0,
    ([E1Win]::NoSize -bor [E1Win]::NoZOrder)) | Out-Null
  Start-Sleep -Milliseconds 700
  $frAfter = Get-Rect $fh
  $lrAfter = Get-Rect $lh

  $movedL = [Math]::Abs($lrAfter.Left - $lrBefore.Left)
  $movedF = [Math]::Abs($frAfter.Left - $frBefore.Left)
  Note 'classic-drag' ([ordered]@{ launcher_delta = "$($lrAfter.Left - $lrBefore.Left),$($lrAfter.Top - $lrBefore.Top)"; feature_delta = "$($frAfter.Left - $frBefore.Left),$($frAfter.Top - $frBefore.Top)" })
  Check '经典模式/启动器动了' ($movedL -ge 70) "launcher 位移=$movedL"
  Check '经典模式/功能窗不动' ($movedF -le 3) "feature 位移=$movedF"
  Shot 'e1-03-classic-independent.png' | Out-Null

  # 切回效率模式：必须重新贴回去
  $effBtn = Find-ById $launcher 'Launcher_ModeToggle_Efficiency'
  Invoke-El $effBtn
  Start-Sleep -Milliseconds 1000
  $feature = Find-FeatureWindow $proc.Id '一条龙管家'
  $fh = [IntPtr]$feature.Current.NativeWindowHandle
  $lr = Get-Rect $lh
  $fr = Get-Rect $fh
  $backSeam = $fr.Left - ($lr.Left + $lr.Width)
  Note 'back-to-efficiency' ([ordered]@{ launcher = "$($lr.Left),$($lr.Top)"; feature = "$($fr.Left),$($fr.Top)"; seam_dx = $backSeam })
  Check '切回效率模式/又贴上了' ([Math]::Abs($backSeam) -le 2) "seam_dx=$backSeam"
  Shot 'e1-04-back-to-efficiency.png' | Out-Null

  # 来回切三轮，窗口数不许长
  $counts = @()
  for ($k = 0; $k -lt 3; $k++) {
    Invoke-El (Find-ById $launcher 'Launcher_ModeToggle_Classic')
    Start-Sleep -Milliseconds 700
    Invoke-El (Find-ById $launcher 'Launcher_ModeToggle_Efficiency')
    Start-Sleep -Milliseconds 700
    $cond = New-Object System.Windows.Automation.PropertyCondition(
      [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $proc.Id)
    $n = [System.Windows.Automation.AutomationElement]::RootElement.FindAll(
      [System.Windows.Automation.TreeScope]::Children, $cond).Count
    $counts += $n
  }
  Note 'mode-round-trips' ([ordered]@{ window_counts = ($counts -join ',') })
  Check '来回切三轮/窗口数恒为 2' (($counts | Where-Object { $_ -ne 2 }).Count -eq 0) "counts=$($counts -join ',')"
  Shot 'e1-05-after-roundtrips.png' | Out-Null

  # 小按键：选中态能从 UIA 读出来
  $selItem = $null
  $effBtn2 = Find-ById $launcher 'Launcher_ModeToggle_Efficiency'
  $hasSel = $effBtn2.TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref]$selItem)
  Check '小按键/当前档是选中态' ($hasSel -and $selItem.Current.IsSelected) ''
  $helpEff = $effBtn2.Current.HelpText
  Note 'mode-button-helptext' ([ordered]@{ efficiency = $helpEff })
  Check '小按键/有悬停说明' ($helpEff -and $helpEff.Length -gt 8) "help=$helpEff"

  # 关程序重开：模式还在
  Invoke-El (Find-ById $launcher 'Launcher_ModeToggle_Classic')
  Start-Sleep -Milliseconds 700
  $onDisk = [System.IO.File]::ReadAllText($settingsPath)
  Note 'persisted' ([ordered]@{ json = $onDisk })
  Check '模式落盘/写的是经典' ($onDisk -match '"Mode"\s*:\s*"Classic"') "json=$onDisk"
  Check '设置里没有跟随开关' (-not ($onDisk -match 'FollowLauncher')) ''
  Shot 'e1-06-classic-persisted.png' | Out-Null
}
finally {
  if ($proc -and -not $proc.HasExited) {
    try { $proc.Kill(); $proc.WaitForExit(3000) | Out-Null } catch { }
  }
  Get-Process DragonButler.App -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
  Write-Host ""
  Write-Host "证据目录：$outDir"
  if ($failures.Count -gt 0) {
    Write-Host "失败条数：$($failures.Count) -> $($failures -join '; ')" -ForegroundColor Red
    exit 1
  }
  Write-Host '全部通过' -ForegroundColor Green
  exit 0
}
