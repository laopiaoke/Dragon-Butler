#Requires -Version 5.1
<#
Dragon Butler v2 · 分辨率 × DPI 矩阵

为什么要有这个脚本：
    DPI 一档一档测只能证明「那一个缩放下还行」。真正会出问题的是组合：
    1280×720 这类低分辨率遇上 150% 缩放，逻辑工作区只剩 853×480，
    而主窗是 880×440 DIP——横向就不够了。这类问题在 1920×1080 上永远看不见。

做法：
    逐个切分辨率（ChangeDisplaySettings + CDS_TEST 先试，切不动就跳过），
    逐个切 DPI（PerMonitorSettings 的 DpiValue + SPI_SETLOGICALDPIOVERRIDE），
    每格真起一次 App，量窗口物理尺寸、逻辑工作区、关于页说明文字的包围盒，判「放不放得下」。

用法
    .\scripts\capture-resolution-matrix.ps1
    .\scripts\capture-resolution-matrix.ps1 -Resolutions 1280x720,1920x1080 -Levels 100,150
    .\scripts\capture-resolution-matrix.ps1 -ShotOnFailureOnly   # 只给放不下的格子出图

产出
    <OutDir>\res-<宽>x<高>-dpi<缩放>.png   有问题的格子（或 -ShotOnFailureOnly:$false 时每格）
    <OutDir>\resolution-matrix.md          markdown 表格

退出码 0 = 所有格子放得下；1 = 有格子放不下或窗口起不来。
#>

param(
    [string[]]$Resolutions = @('1280x720', '1366x768', '1600x900', '1920x1080'),
    [string[]]$Levels = @('100', '125', '150', '175'),
    [string]$OutDir = (Join-Path $env:TEMP 'dragon-butler-v2'),
    [string]$Exe,
    [int]$SettleMs = 1200,
    [switch]$ShotOnFailureOnly
)

$ErrorActionPreference = 'Continue'
$ProgressPreference = 'SilentlyContinue'

# ---------- 0. 原生 ----------
if (-not ('DisplayNative' -as [type])) {
. "$PSScriptRoot\display-native.ps1"
if (-not ('DisplayNative' -as [type])) { Add-Type -Language CSharp -TypeDefinition $script:DisplayNativeSource }
}

$null = [DisplayNative]::SetProcessDpiAwarenessContext([IntPtr](-4))
$awareness = [DisplayNative]::GetAwarenessFromDpiAwarenessContext([DisplayNative]::GetThreadDpiAwarenessContext())
Write-Host "DPI 感知 awareness=$awareness（2=PerMonitor）" -ForegroundColor DarkGray

if (-not ('System.Drawing.Bitmap' -as [type])) { Add-Type -AssemblyName System.Drawing }
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes

# ---------- 1. 找 exe / 输出目录 ----------
if (-not $Exe) {
    $hit = Get-ChildItem 'src\DragonButler.App\bin\Release' -Recurse -Filter DragonButler.App.exe -ErrorAction SilentlyContinue |
           Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if (-not $hit) { Write-Host "找不到 DragonButler.App.exe，先 build。" -ForegroundColor Red; exit 1 }
    $Exe = $hit.FullName
}
if (-not (Test-Path -LiteralPath $OutDir)) { New-Item -ItemType Directory -Path $OutDir -Force | Out-Null }

# ---------- 2. DPI 档位 ----------
$regRoot = 'HKCU:\Control Panel\Desktop\PerMonitorSettings'

# 显示器键会因为改分辨率而变（不同模式可能挂在不同的子键下），
# 所以不能只在开头查一次——每次切完分辨率都重新解析一遍。
function Get-DpiRegPath {
    $keys = @(Get-ChildItem $regRoot -ErrorAction SilentlyContinue)
    if ($keys.Count -eq 0) { return $null }
    return (Join-Path $regRoot $keys[0].PSChildName)
}

$regPath = Get-DpiRegPath
$originalDpi = if ($regPath) { (Get-ItemProperty -LiteralPath $regPath).DpiValue } else { 0 }
$originalMode = [DisplayNative]::CurrentMode()
Write-Host "原始：$([DisplayNative]::ModeString())，DpiValue=$originalDpi" -ForegroundColor DarkGray

# 如果开工时这台机器就已经是被改过的样子（例如上一轮中途被杀），
# 那么「还原」只会把那个残留再还原一遍——还原成它不是「恢复原状」。
# 这里只提醒，不擅自改：脚本无法判断原本应该是多少。
if ($originalMode.dmPelsWidth -lt 1920 -or $originalMode.dmPelsHeight -lt 1080) {
    Write-Host "  注意：开工时分辨率是 $([DisplayNative]::ModeString())，不是常见的 1920x1080。" -ForegroundColor Yellow
    Write-Host "  结束时只会还原到它；想回到原生状态，跑：.\scripts\reset-display.ps1" -ForegroundColor Yellow
}

function Set-Dpi([int]$value) {
    # 必须在每次重解析之后调用：切分辨率会把 DpiValue 打回默认，
    # 写在一个已经失效的键上等于没写。
    $path = Get-DpiRegPath
    if (-not $path) { return }
    Set-ItemProperty -LiteralPath $path -Name DpiValue -Value $value -Type DWord
    $null = [DisplayNative]::SetDpiLevel($value)
    Start-Sleep -Milliseconds $SettleMs
}

function Set-DpiVerified([int]$value, [int]$wantPct) {
    # 写 DpiValue 之后系统是**异步**重排的：紧接着读只会读到上一个值
    # （实测写 125% 读到 100%、写 150% 读到 125%，永远慢一拍）。
    # 所以这里写一次，然后轮询等它追上来，最多 10 秒。
    $path = Get-DpiRegPath
    if ($path) {
        Set-ItemProperty -LiteralPath $path -Name DpiValue -Value $value -Type DWord
    }
    $null = [DisplayNative]::SetDpiLevel($value)

    $deadline = (Get-Date).AddSeconds(10)
    while ((Get-Date) -lt $deadline) {
        Start-Sleep -Milliseconds 400
        $got = Get-Scale
        if ($got -eq $wantPct) { return $got }
    }
    return (Get-Scale)
}

function Get-DpiMap {
    # DpiValue 不是绝对档位，而是**相对当前分辨率推荐缩放的偏移**：
    # 1920×1080 下 0 = 125%，1366×768 下 0 = 100%。
    # 所以同一批 level 值在不同分辨率上落到的百分比不一样，只能每个分辨率扫一遍。
    # 返回 百分比 → level 的映射；同一个百分比只记第一次命中的那个 level。
    $map = @{}
    foreach ($lv in @(-8, -7, -6, -5, -4, -3, -2, -1, 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14)) {
        $path = Get-DpiRegPath
        if ($path) { Set-ItemProperty -LiteralPath $path -Name DpiValue -Value $lv -Type DWord }
        $null = [DisplayNative]::SetDpiLevel($lv)
        Start-Sleep -Milliseconds 900
        $pct = [int](Get-Scale)
        if ($pct -gt 0 -and -not $map.ContainsKey($pct)) { $map[$pct] = $lv }
    }
    Write-Host ("  DPI 映射：" + (($map.GetEnumerator() | Sort-Object Name | ForEach-Object { "$($_.Key)%←lv$($_.Value)" }) -join '　')) -ForegroundColor DarkGray
    return $map
}

function Get-Scale {
    $tmp = Join-Path $env:TEMP 'dragon-butler-v2\_logical-probe.ps1'
    if (-not (Test-Path -LiteralPath $tmp)) {
        @'
Add-Type -AssemblyName System.Windows.Forms
$b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
"{0}x{1}" -f $b.Width, $b.Height
'@ | Set-Content -LiteralPath $tmp -Encoding ASCII
    }
    $line = ((& powershell -NoProfile -ExecutionPolicy Bypass -File $tmp) | Select-Object -Last 1)
    if (-not $line) { return 0 }
    $logicalW = [int]($line -split 'x')[0]
    if ($logicalW -le 0) { return 0 }
    $phys = [DisplayNative]::PhysicalWidth()
    if ($phys -le 0) { return 0 }
    return [math]::Round($phys / $logicalW * 100)
}

function Capture([string]$path) {
    $w = [DisplayNative]::PhysicalWidth(); $h = [DisplayNative]::PhysicalHeight()
    if ($w -le 0 -or $h -le 0) { return 0 }
    $bmp = New-Object System.Drawing.Bitmap($w, $h)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen(0, 0, 0, 0, (New-Object System.Drawing.Size($w, $h)))
    $g.Dispose()
    $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    return (Get-Item -LiteralPath $path).Length
}

$rows = @()
$problems = @()

try {
    foreach ($res in $Resolutions) {
        $parts = $res -split 'x'
        if ($parts.Count -ne 2) { Write-Host "跳过 $res（格式不对）" -ForegroundColor Yellow; continue }
        $rw = [int]$parts[0]; $rh = [int]$parts[1]

        Write-Host ''
        Write-Host "===== 分辨率 $res =====" -ForegroundColor Cyan
        $code = [DisplayNative]::SetResolution($rw, $rh)
        if ($code -ne 0) {
            Write-Host "  切不过去（ChangeDisplaySettings=$code），跳过" -ForegroundColor Yellow
            continue
        }
        Start-Sleep -Milliseconds ($SettleMs + 600)
        $nowMode = [DisplayNative]::ModeString()
        if ($nowMode -ne "${rw}x${rh}") {
            Write-Host "  系统给的是 $nowMode 而不是 $res，跳过" -ForegroundColor Yellow
            continue
        }

        # 每个分辨率扫一遍 DPI 映射。切分辨率会把 DpiValue 打回默认，
        # 上一轮的映射在这里不成立，必须重扫。
        $dpiMap = Get-DpiMap

        foreach ($want in $Levels) {
            $wantPct = [int]$want
            if (-not $dpiMap.ContainsKey($wantPct)) {
                # 这台机器这个分辨率下没有这一档：如实记，不判失败。
                Write-Host "  ${wantPct}%→不可达（这台机器没有这一档）" -ForegroundColor Yellow
                $rows += [pscustomobject]@{
                    Resolution = $res
                    Want       = "$wantPct%"
                    Scale      = '—'
                    Window     = '—'
                    WorkArea   = '—'
                    Fits       = $false
                    SoulLen    = 0
                    SoulW      = 0
                    WinDpi     = 0
                    Verdict    = '档位不可达'
                    Shot       = ''
                }
                continue
            }

            $pct = Set-DpiVerified $dpiMap[$wantPct] $wantPct
            if ($pct -le 0) { continue }

            $wa = [DisplayNative]::WorkArea()
            $waW = $wa.Right - $wa.Left
            $waH = $wa.Bottom - $wa.Top

            # 每次新起 App 用独立的设置文件，免得上一次跑留下的模式/跟随影响这一次。
            $settingsPath = Join-Path $OutDir ('res-' + [guid]::NewGuid().ToString('N').Substring(0, 6) + '.json')
            [System.IO.File]::WriteAllText($settingsPath, '{"Mode":"Efficiency","FollowLauncher":true}', (New-Object System.Text.UTF8Encoding($false)))
            $psi = New-Object System.Diagnostics.ProcessStartInfo($Exe)
            $psi.UseShellExecute = $false
            $psi.WorkingDirectory = Split-Path $Exe
            $psi.Environment['DRAGONBUTLER_SHELL_SETTINGS'] = $settingsPath
            $proc = [System.Diagnostics.Process]::Start($psi)
            $handle = [IntPtr]::Zero
            for ($i = 0; $i -lt 200; $i++) {
                Start-Sleep -Milliseconds 100
                $proc.Refresh()
                if ($proc.HasExited) { break }
                if ($proc.MainWindowHandle -ne [IntPtr]::Zero) { $handle = $proc.MainWindowHandle; break }
            }
            if ($handle -eq [IntPtr]::Zero) {
                $problems += "$res @ ${pct}%：窗口没起来"
                Write-Host "  ${pct}%  窗口没起来" -ForegroundColor Red
                try { if (-not $proc.HasExited) { $proc.Kill() } } catch { }
                continue
            }
            Start-Sleep -Milliseconds 600

            $rect = New-Object DisplayNative+RECT
            $null = [DisplayNative]::GetWindowRect($handle, [ref]$rect)
            $winW = $rect.Right - $rect.Left
            $winH = $rect.Bottom - $rect.Top
            $dpi = [DisplayNative]::GetDpiForWindow($handle)

            # v2 UI01 起关于页在「关于」窗里，不在启动器上。先点开那张卡，
            # 再去同一进程的顶层窗里找它——找不到就说明卡片或窗口没起来。
            $soulLen = 0; $soulW = 0
            try {
                $root = [System.Windows.Automation.AutomationElement]::FromHandle($handle)
                $cardCond = New-Object System.Windows.Automation.PropertyCondition(
                    [System.Windows.Automation.AutomationElement]::AutomationIdProperty, 'Launcher_Card_About')
                $card = $null
                for ($k = 0; $k -lt 40; $k++) {
                    $card = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cardCond)
                    if ($card) { break }
                    Start-Sleep -Milliseconds 150
                }
                if ($card) {
                    $inv = $null
                    if ($card.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]$inv)) {
                        $inv.Invoke()
                    }
                }

                $desktop = [System.Windows.Automation.AutomationElement]::RootElement
                $pidCond = New-Object System.Windows.Automation.PropertyCondition(
                    [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $proc.Id)
                $soulCond = New-Object System.Windows.Automation.PropertyCondition(
                    [System.Windows.Automation.AutomationElement]::AutomationIdProperty, 'About_StateText')
                for ($k = 0; $k -lt 40 -and $soulLen -eq 0; $k++) {
                    foreach ($top in $desktop.FindAll([System.Windows.Automation.TreeScope]::Children, $pidCond)) {
                        $soul = $top.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $soulCond)
                        if ($soul) {
                            $soulLen = $soul.Current.Name.Length
                            $soulW = [int][math]::Round($soul.Current.BoundingRectangle.Width)
                            break
                        }
                    }
                    if ($soulLen -eq 0) { Start-Sleep -Milliseconds 150 }
                }
            } catch { }

            # 三个判据：
            #  fits   —— 窗口物理尺寸不超过工作区（否则用户看不到关闭按钮）
            #  soul   —— 关于页说明文字量得到、且宽度不超过屏幕（没被裁在外头）
            #  dpi    —— 窗口 DPI 与缩放一致（PerMonitorV2 真生效）
            $fits = ($winW -le $waW) -and ($winH -le $waH)
            # 说明文字的宽度要拿屏幕宽度比，不是启动器；这里只验它量得到、
            # 而且没有被撑到比整块屏还宽（那种情况一定是没换行、被裁掉了）。
            $soulOk = ($soulLen -gt 0) -and ($soulW -gt 0) -and ($soulW -le ($rw * $pct / 100))
            $dpiOk = ($dpi -ge (96 * $pct / 100 - 1))

            # 请求 200% 只拿到 175% 时，不能说「通过」——那会让表格假装验过 200%。
            $reachable = ($pct -eq $wantPct)
            $verdict = if (-not $reachable) { '档位不可达' }
                       elseif ($fits -and $soulOk -and $dpiOk) { '通过' }
                       else { '未通过' }
            if ($verdict -eq '未通过') {
                $why = @()
                if (-not $fits) { $why += "窗口 $winW×$winH 超出工作区 $waW×$waH" }
                if (-not $soulOk) { $why += "说明文字 $soulLen 字 / ${soulW}px" }
                if (-not $dpiOk) { $why += "DPI=$dpi" }
                $problems += "$res @ ${wantPct}%（实得 ${pct}%）：$($why -join '；')"
            }

            $shotName = ''
            if (-not $ShotOnFailureOnly -or $verdict -ne '通过') {
                $shotName = "res-${rw}x${rh}-dpi${wantPct}-actual${pct}.png"
                $null = Capture (Join-Path $OutDir $shotName)
            }

            $mark = switch ($verdict) { '通过' { '✅' } '档位不可达' { '⚠️' } default { '❌' } }
            Write-Host ("  {0,3}%→{1,3}%  窗口 {2}×{3}  工作区 {4}×{5}  说明文字 {6} 字/{7}px  DPI {8}  {9}" -f `
                $wantPct, $pct, $winW, $winH, $waW, $waH, $soulLen, $soulW, $dpi, $mark) -ForegroundColor DarkGray

            $rows += [pscustomobject]@{
                Resolution = $res
                Want       = "$wantPct%"
                Scale      = "$pct%"
                Window     = "$winW×$winH"
                WorkArea   = "$waW×$waH"
                Fits       = $fits
                SoulLen    = $soulLen
                SoulW      = $soulW
                WinDpi     = $dpi
                Verdict    = $verdict
                Shot       = $shotName
            }

            try { [void]$proc.CloseMainWindow() } catch { }
            if (-not $proc.WaitForExit(3000)) { try { $proc.Kill() } catch { } }
        }
    }
}
finally {
    Write-Host ''
    Write-Host '==> 还原' -ForegroundColor Cyan
    # DpiValue 是 DWORD：负数（-1/-2/-3）读回来是 4294967291 这种无符号量。
    # 直接喂给 [int] 参数会溢出，先折回有符号。
    $origLevel = if ($originalDpi -gt 2147483647) { [int]($originalDpi - 4294967296) } else { [int]$originalDpi }
    Set-Dpi $origLevel
    $null = [DisplayNative]::SetResolution($originalMode.dmPelsWidth, $originalMode.dmPelsHeight)
    Start-Sleep -Milliseconds 800
    $finalScale = Get-Scale
    Write-Host "  分辨率 $([DisplayNative]::ModeString())　缩放 $finalScale%" -ForegroundColor DarkGray
    $wantMode = "$($originalMode.dmPelsWidth)x$($originalMode.dmPelsHeight)"
    if (-not [DisplayNative]::ModeString().StartsWith($wantMode)) {
        Write-Host "  还原没到位（应为 $wantMode）。跑 .\scripts\reset-display.ps1 回到原生状态。" -ForegroundColor Yellow
    }

    $left = @(Get-Process DragonButler.App -ErrorAction SilentlyContinue)
    if ($left.Count -gt 0) { $left | ForEach-Object { try { $_.Kill() } catch { } } }
    Remove-Item -LiteralPath (Join-Path $env:TEMP 'dragon-butler-v2\_logical-probe.ps1') -ErrorAction SilentlyContinue
}

Write-Host ''
Write-Host '==> 分辨率 × DPI 矩阵' -ForegroundColor Cyan
$rows | Format-Table -AutoSize | Out-String | Write-Host

$md = Join-Path $OutDir 'resolution-matrix.md'
$sb = New-Object System.Text.StringBuilder
[void]$sb.AppendLine('| 分辨率 | 请求缩放 | 实得缩放 | 窗口（物理） | 工作区（物理） | 放得下 | 说明文字字数 | 说明文字宽 | 窗口 DPI | 判定 |')
[void]$sb.AppendLine('|---|---|---|---|---|---|---|---|---|---|')
foreach ($r in $rows) {
    $fit = if ($r.Fits) { '是' } else { '**否**' }
    [void]$sb.AppendLine("| $($r.Resolution) | $($r.Want) | $($r.Scale) | $($r.Window) | $($r.WorkArea) | $fit | $($r.SoulLen) | $($r.SoulW) | $($r.WinDpi) | $($r.Verdict) |")
}
[System.IO.File]::WriteAllText($md, $sb.ToString(), (New-Object System.Text.UTF8Encoding($false)))
Write-Host "表格：$md" -ForegroundColor DarkGray

if ($problems.Count -gt 0) {
    Write-Host ''
    Write-Host '放不下 / 起不来的格子：' -ForegroundColor Red
    $problems | ForEach-Object { Write-Host "  · $_" -ForegroundColor Red }
    exit 1
}

# 档位不可达不算失败：这台机器就这么多档，如实标出来即可。
# 但一个「通过」都没有，说明测的东西根本没跑起来，那才是失败。
$passed = @($rows | Where-Object { $_.Verdict -eq '通过' })
$unreachable = @($rows | Where-Object { $_.Verdict -eq '档位不可达' })
if ($unreachable.Count -gt 0) {
    Write-Host "$($unreachable.Count) 个格子档位不可达（这台机器上到不了，如实记录）。" -ForegroundColor Yellow
}
if ($passed.Count -eq 0) {
    Write-Host '一个格子都没通过——先确认分辨率与 DPI 切换是否真的生效。' -ForegroundColor Red
    exit 1
}
Write-Host "$($passed.Count)/$($rows.Count) 个格子通过。" -ForegroundColor Green
exit 0