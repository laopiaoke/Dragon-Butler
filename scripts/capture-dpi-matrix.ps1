#Requires -Version 5.1
<#
Dragon Butler v2 · DPI 矩阵实测

为什么要有这个脚本：
    交付截图必须是真实运行态（含任务栏）。而 PowerShell 默认是 DPI UNAWARE，
    系统会把屏幕坐标按缩放比压给���——125% 下拿到的是 1536x864，按这个宽度
    CopyFromScreen 正好把任务栏裁在画面外（v2 M0 第一次交付就是栽在这里，
    三轮尝试都以为是「任务栏被合成层挡住」，其实是自己量错了屏幕）。
    所以本脚本第一件事就是把进程切成 PerMonitorV2，拿到真实物理分辨率。

    DPI 档位也是真的能切：改 HKCU\Control Panel\Desktop\PerMonitorSettings
    下那块显示器的 DpiValue，再 SystemParametersInfo(SPI_SETLOGICALDPIOVERRIDE)，
    窗口会立刻按新缩放重排，不需要注销。

用法
    .\scripts\capture-dpi-matrix.ps1                    # 100/125/150/175/200 全跑
    .\scripts\capture-dpi-matrix.ps1 -Levels 100,150    # 只跑两档
    .\scripts\capture-dpi-matrix.ps1 -Exe <exe 路径>    # 指定被测程序

产出
    <OutDir>\m0-dpi-<实际百分比>.png    每档一张真机截图
    <OutDir>\dpi-matrix.md              markdown 表格，可直接贴进交付报告

退出码 0 = 所有能跑的档位都通过；1 = 有档位断言失败或档位不可达。
#>

param(
    [string[]]$Levels = @('100', '125', '150', '175', '200'),
    [string]$OutDir = (Join-Path $env:TEMP 'dragon-butler-v2'),
    [string]$Exe,
    [int]$SettleMs = 1500,
    [switch]$KeepRunning
)

$ErrorActionPreference = 'Continue'
$ProgressPreference = 'SilentlyContinue'

# ---------- 0. 先切 PerMonitorV2，再碰任何屏幕 API ----------
if (-not ('DisplayNative' -as [type])) {
. "$PSScriptRoot\display-native.ps1"
if (-not ('DisplayNative' -as [type])) { Add-Type -Language CSharp -TypeDefinition $script:DisplayNativeSource }
}

$aware = [DisplayNative]::SetProcessDpiAwarenessContext([IntPtr](-4))
$awareness = [DisplayNative]::GetAwarenessFromDpiAwarenessContext([DisplayNative]::GetThreadDpiAwarenessContext())
Write-Host "DPI 感知：SetProcessDpiAwarenessContext=$aware  当前 awareness=$awareness（2=PerMonitor）" -ForegroundColor DarkGray

if (-not ('System.Drawing.Bitmap' -as [type])) { Add-Type -AssemblyName System.Drawing }

# ---------- 1. 找被测 exe ----------
if (-not $Exe) {
    $hit = Get-ChildItem 'src\DragonButler.App\bin\Release' -Recurse -Filter DragonButler.App.exe -ErrorAction SilentlyContinue |
           Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if (-not $hit) {
        Write-Host "找不到 DragonButler.App.exe，先 build 一次，或用 -Exe 指定。" -ForegroundColor Red
        exit 1
    }
    $Exe = $hit.FullName
}
if (-not (Test-Path -LiteralPath $Exe)) { Write-Host "exe 不存在：$Exe" -ForegroundColor Red; exit 1 }
if (-not (Test-Path -LiteralPath $OutDir)) { New-Item -ItemType Directory -Path $OutDir -Force | Out-Null }

# ---------- 2. DPI 档位 ↔ DpiValue ----------
# 实测（这台机器 1920x1080 物理）：-1 → 100%，0 → 125%，1 → 150%，2 → 175%，
# 再往上这台虚拟显示器不给（DpiValue 3..7 一律停在 175%）。
$levelOf = @{ '100' = -1; '125' = 0; '150' = 1; '175' = 2; '200' = 3 }

$regRoot = 'HKCU:\Control Panel\Desktop\PerMonitorSettings'
if (-not (Test-Path $regRoot)) {
    Write-Host "找不到 PerMonitorSettings，这台机器不支持按显示器设 DPI。" -ForegroundColor Red
    exit 1
}
$regKey = (Get-ChildItem $regRoot | Select-Object -First 1).PSChildName
$regPath = Join-Path $regRoot $regKey
$original = (Get-ItemProperty -LiteralPath $regPath).DpiValue
Write-Host "显示器键：$regKey　原始 DpiValue=$original" -ForegroundColor DarkGray
Write-Host "物理分辨率：$([DisplayNative]::PhysicalWidth())x$([DisplayNative]::PhysicalHeight())" -ForegroundColor DarkGray

function Set-DpiValue([int]$value) {
    Set-ItemProperty -LiteralPath $regPath -Name DpiValue -Value $value -Type DWord
    $err = [DisplayNative]::SetDpiLevel($value)
    if ($err -ne 0) { Write-Host "  SPI 调用失败，Win32 $err" -ForegroundColor Yellow }
    Start-Sleep -Milliseconds $SettleMs
}

function Get-EffectiveScale {
    # 用「晒到系统给 UNAWARE 进程的逻辑尺寸」反推实际缩放：
    # 新起一个 UNAWARE 进程读 Screen.Bounds，比本进程（PerMonitor）读到的物理宽度。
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

function Capture-Screen([string]$path) {
    $w = [DisplayNative]::PhysicalWidth()
    $h = [DisplayNative]::PhysicalHeight()
    $bmp = New-Object System.Drawing.Bitmap($w, $h)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen(0, 0, 0, 0, (New-Object System.Drawing.Size($w, $h)))
    $g.Dispose()
    $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    return (Get-Item -LiteralPath $path).Length
}

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes

$rows = @()
$failures = @()
$restoreNeeded = $true

try {
    foreach ($want in $Levels) {
        if (-not $levelOf.ContainsKey($want)) {
            Write-Host "跳过未知档位 $want" -ForegroundColor Yellow
            continue
        }
        Write-Host ''
        Write-Host "==> 请求 $want%" -ForegroundColor Cyan
        Set-DpiValue $levelOf[$want]

        $pct = Get-EffectiveScale
        if ($pct -le 0) {
            Write-Host "  量不到缩放比，跳过" -ForegroundColor Yellow
            $failures += "$want%（量不到缩放）"
            continue
        }
        $reachable = ($pct -eq [int]$want)
        Write-Host ("  实际缩放 {0}%{1}" -f $pct, $(if ($reachable) { '' } else { "（这台机器到不了 $want%）" })) -ForegroundColor DarkGray

        # 起 App（每次新起，保证它按当前 DPI 初始化）
        $proc = Start-Process -FilePath $Exe -PassThru
        $handle = [IntPtr]::Zero
        for ($i = 0; $i -lt 200; $i++) {
            Start-Sleep -Milliseconds 100
            $proc.Refresh()
            if ($proc.HasExited) { break }
            if ($proc.MainWindowHandle -ne [IntPtr]::Zero) { $handle = $proc.MainWindowHandle; break }
        }
        if ($handle -eq [IntPtr]::Zero) {
            $failures += "$pct%（窗口没起来）"
            try { if (-not $proc.HasExited) { $proc.Kill() } } catch { }
            continue
        }
        Start-Sleep -Milliseconds 700

        $rect = New-Object DisplayNative+RECT
        [void][DisplayNative]::GetWindowRect($handle, [ref]$rect)
        $winW = $rect.Right - $rect.Left
        $winH = $rect.Bottom - $rect.Top
        $winDpi = [DisplayNative]::GetDpiForWindow($handle)

        # UIA 量「关于」页的说明文字：它必须放得下、不被截断。
        # v2 / UI01b 起关于页不再是一句标语，改成「功能说明 + 当前状态 + 版本号」，
        # 所以这里量的是状态那一行（控件 id 叫 About_StateText），判据是「非空且放得下」，
        # 不再按字数比对——文案会随版本改，控件在不在不会。
        $soulName = ''
        $soulW = 0
        $soulH = 0
        try {
            $root = [System.Windows.Automation.AutomationElement]::FromHandle($handle)
            $cardCond = New-Object System.Windows.Automation.PropertyCondition(
                [System.Windows.Automation.AutomationElement]::AutomationIdProperty, 'Launcher_Card_About')
            $card = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cardCond)
            if ($card) {
                $card.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
                Start-Sleep -Milliseconds 900
                $stateCond = New-Object System.Windows.Automation.PropertyCondition(
                    [System.Windows.Automation.AutomationElement]::AutomationIdProperty, 'About_StateText')
                foreach ($win in [System.Windows.Automation.AutomationElement]::RootElement.FindAll(
                        [System.Windows.Automation.TreeScope]::Children,
                        [System.Windows.Automation.Condition]::TrueCondition)) {
                    if ($win.Current.ProcessId -ne $proc.Id) { continue }
                    $soul = $win.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $stateCond)
                    if ($soul) {
                        $soulName = $soul.Current.Name
                        $bb = $soul.Current.BoundingRectangle
                        $soulW = [int][math]::Round($bb.Width)
                        $soulH = [int][math]::Round($bb.Height)
                        break
                    }
                }
            }
        }
        catch {
            Write-Host "  UIA 读取失败：$($_.Exception.Message)" -ForegroundColor Yellow
        }

        # 前置窗口，保证截图里它是主体
        [void][DisplayNative]::SetWindowPos($handle, [DisplayNative]::HWND_TOPMOST, 0, 0, 0, 0,
            ([DisplayNative]::SWP_NOSIZE -bor [DisplayNative]::SWP_NOMOVE -bor [DisplayNative]::SWP_SHOWWINDOW))
        [void][DisplayNative]::SetForegroundWindow($handle)
        Start-Sleep -Milliseconds 700

        $shot = Join-Path $OutDir ("m0-dpi-{0}.png" -f $pct)
        $bytes = Capture-Screen $shot

        # 断言
        $okName = ($soulName.Length -gt 0)
        $okWidth = ($soulW -gt 0) -and ($soulW -lt $winW)
        $okDpiEnough = ($winDpi -ge (96 * $pct / 100 - 1))
        if (-not $okName) { $failures += "$pct%（关于页说明文字是空的）" }
        if (-not $okWidth) { $failures += "$pct%（说明文字放不下：$soulW > 窗口 $winW）" }
        if (-not $okDpiEnough) { $failures += "$pct%（窗口 DPI=$winDpi 与缩放不符）" }

        $flag = if ($reachable) { '✅' } else { '⚠️' }
        Write-Host ("  窗口 {0}x{1}　DPI={2}　说明文字 {3} 字 / {4}x{5}px　截图 {6:N0} B  {7}" -f `
            $winW, $winH, $winDpi, $soulName.Length, $soulW, $soulH, $bytes, $flag) -ForegroundColor DarkGray

        $rows += [pscustomobject]@{
            Want     = "$want%"
            Actual   = "$pct%"
            Window   = "$winW×$winH"
            WinDpi   = $winDpi
            SoulLen  = $soulName.Length
            SoulBox  = "$soulW×$soulH"
            Shot     = [System.IO.Path]::GetFileName($shot)
            ShotBytes= $bytes
            Verdict  = if ($okName -and $okWidth -and $okDpiEnough -and $reachable) { '通过' }
                       elseif ($okName -and $okWidth -and $okDpiEnough) { '档位不可达' }
                       else { '未通过' }
        }

        if (-not $KeepRunning) {
            try { [void]$proc.CloseMainWindow() } catch { }
            if (-not $proc.WaitForExit(3000)) { try { $proc.Kill() } catch { } }
        }
        else {
            try { $proc.Kill() } catch { }
        }
    }
}
finally {
    if ($restoreNeeded) {
        Write-Host ''
        Write-Host "==> 还原原始 DPI（DpiValue=$original）" -ForegroundColor Cyan
        Set-DpiValue $original
        $back = Get-EffectiveScale
        Write-Host "  还原后实际缩放 ${back}%" -ForegroundColor DarkGray
    }
    $left = @(Get-Process DragonButler.App -ErrorAction SilentlyContinue)
    if ($left.Count -gt 0) {
        Write-Host "清理残留进程 $($left.Count) 个" -ForegroundColor Yellow
        $left | ForEach-Object { try { $_.Kill() } catch { } }
    }
    Remove-Item -LiteralPath (Join-Path $env:TEMP 'dragon-butler-v2\_logical-probe.ps1') -ErrorAction SilentlyContinue
}

# ---------- 3. 输出表格 ----------
Write-Host ''
Write-Host '==> DPI 矩阵' -ForegroundColor Cyan
$rows | Format-Table -AutoSize | Out-String | Write-Host

$md = Join-Path $OutDir 'dpi-matrix.md'
$sb = New-Object System.Text.StringBuilder
[void]$sb.AppendLine('| 请求 | 实际缩放 | 窗口（物理像素） | GetDpiForWindow | 说明文字字数 | 说明文字尺寸 | 判定 | 截图 |')
[void]$sb.AppendLine('|---|---|---|---|---|---|---|---|')
foreach ($r in $rows) {
    [void]$sb.AppendLine("| $($r.Want) | $($r.Actual) | $($r.Window) | $($r.WinDpi) | $($r.SoulLen) | $($r.SoulBox) | $($r.Verdict) | `$($r.Shot)` |")
}
[System.IO.File]::WriteAllText($md, $sb.ToString(), (New-Object System.Text.UTF8Encoding($false)))
Write-Host "表格：$md" -ForegroundColor DarkGray

if ($failures.Count -gt 0) {
    Write-Host ''
    Write-Host ('有问题的档位：' + ($failures -join '；')) -ForegroundColor Red
    exit 1
}
Write-Host '全部档位通过。' -ForegroundColor Green
exit 0