# v2 / M1R-2 真机联调脚本：点「一条龙」卡，让 BetterGI 真的跑一趟。
#
# 为什么不用 UIA 库：FlaUI 只加在 UiTests 工程里，这个脚本在仓库根跑，
# 所以直接用 UI Automation 的 COM 接口（UIAutomationClient 里的 CUIAutomation）。
#
# 用法：
#   .\scripts\probe-m1r2-run.ps1                 # 点卡、盯到判定定案、截两张图
#   .\scripts\probe-m1r2-run.ps1 -KillAfter 25    # 跑起来 25 秒后杀掉 BGI（故障链）
#   .\scripts\probe-m1r2-run.ps1 -WaitSeconds 240 # 最多等多久

param(
    [int]$WaitSeconds = 240,
    [int]$KillAfter = 0,
    [int]$KillExitCode = 0
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type -AssemblyName System.Drawing

Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class W1R2 {
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint dx, uint dy, uint d, UIntPtr e);
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
}
'@ -Language CSharp

$shotDir = Join-Path $env:TEMP 'dragon-butler-v2'
New-Item -ItemType Directory -Force -Path $shotDir | Out-Null

function Save-Shot([string]$name, [IntPtr]$hwnd) {
    $r = New-Object W1R2+RECT
    [void][W1R2]::GetWindowRect($hwnd, [ref]$r)
    $w = $r.Right - $r.Left
    $h = $r.Bottom - $r.Top
    if ($w -le 0 -or $h -le 0) { Write-Output "截图跳过：窗口没有尺寸"; return "" }
    $bmp = New-Object System.Drawing.Bitmap $w, $h
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($r.Left, $r.Top, 0, 0, $bmp.Size)
    $path = Join-Path $shotDir $name
    $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose(); $bmp.Dispose()
    Write-Output ("截图 " + $path + " (" + $w + "x" + $h + ", " + (Get-Item $path).Length + " B)")
    return $path
}

$app = Get-Process -Name DragonButler.App -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $app) { Write-Output "没有在跑的 DragonButler.App，先启动它"; exit 1 }
$app.Refresh()
$hwnd = $app.MainWindowHandle
Write-Output ("App pid=" + $app.Id + " hwnd=" + $hwnd)
[void][W1R2]::SetForegroundWindow($hwnd)
Start-Sleep -Milliseconds 500

$root = [System.Windows.Automation.AutomationElement]::FromHandle($hwnd)
if (-not $root) { Write-Output "拿不到窗口的 UIA 根"; exit 1 }
Write-Output ("根元素 = " + $root.Current.Name)

function Find-ById($root, [string]$id) {
    $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::AutomationIdProperty, $id)
    return $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
}

$card = Find-ById $root 'Launcher_Card_Dragon'
if (-not $card) { Write-Output "找不到「一条龙」卡"; exit 1 }
Write-Output ("卡片 = " + $card.Current.Name)
$card.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
Write-Output "已点「一条龙」卡"
Start-Sleep -Seconds 3

# 功能窗是另一个顶层窗口，重新按标题找。
function Get-FeatureWindow([string]$title) {
    $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, $title)
    return [System.Windows.Automation.AutomationElement]::RootElement.FindFirst([System.Windows.Automation.TreeScope]::Children, $cond)
}

$feat = $null
for ($i = 0; $i -lt 20; $i++) {
    $feat = Get-FeatureWindow '一条龙'
    if ($feat) { break }
    Start-Sleep -Milliseconds 300
}
if (-not $feat) { Write-Output "功能窗没出现"; exit 1 }
Write-Output ("功能窗 = " + $feat.Current.Name)
$fh = [IntPtr]$feat.Current.NativeWindowHandle
[void][W1R2]::SetForegroundWindow($fh)
Start-Sleep -Milliseconds 400

function Read-Text([string]$id) {
    $e = Find-ById $feat $id
    if (-not $e) { return "<没有 $id>" }
    return $e.Current.Name
}

$start = Find-ById $feat 'Bgi_Start'
if (-not $start) { Write-Output "找不到开始按钮"; exit 1 }
Write-Output ("开始前 状态=" + (Read-Text 'Bgi_StateText'))
Write-Output ("开始前 计划=" + (Read-Text 'Bgi_PlanText'))
$start.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
Write-Output "已点「开始跑」"

$t0 = Get-Date
$killed = $false
$lastState = ""
$shotBefore = $false

while (((Get-Date) - $t0).TotalSeconds -lt $WaitSeconds) {
    Start-Sleep -Seconds 2
    $st = Read-Text 'Bgi_StateText'
    $el = [int]((Get-Date) - $t0).TotalSeconds

    if (-not $shotBefore -and $st -notmatch '没有在跑|空闲') {
        # BGI 起来之后会抢前台。SetForegroundWindow 会被系统的前台锁挡住（实测拍到的还是 BGI），
        # 所以改成临时提到最前：SetWindowPos(HWND_TOPMOST)，拍完再还原。
        [void][W1R2]::SetWindowPos($fh, [IntPtr](-1), 0, 0, 0, 0, 0x0001 -bor 0x0002 -bor 0x0040)
        Start-Sleep -Milliseconds 700
        Save-Shot 'm1r2-live-run.png' $fh | Out-Null
        [void][W1R2]::SetWindowPos($fh, [IntPtr](-2), 0, 0, 0, 0, 0x0001 -bor 0x0002 -bor 0x0010)
        $shotBefore = $true
        Write-Output ("[t" + $el + "] 运行中截图已存")
    }

    if ($KillAfter -gt 0 -and -not $killed -and $el -ge $KillAfter) {
        $bgi = Get-Process -Name BetterGI -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($bgi) {
            Write-Output ("[t" + $el + "] 杀掉 BGI pid=" + $bgi.Id)
            Stop-Process -Id $bgi.Id -Force
            $killed = $true
        }
    }

    if ($st -ne $lastState) {
        Write-Output ("[t" + $el + "] 状态 = " + $st)
        $lastState = $st
    }
    if ($st -match '已完成|已成功|已失败|没进展') { break }
}

Write-Output "--- 终态 ---"
Write-Output ("状态   = " + (Read-Text 'Bgi_StateText'))
Write-Output ("计划   = " + (Read-Text 'Bgi_PlanText'))
Write-Output ("进程   = " + (Read-Text 'Bgi_WatchedText'))
Write-Output ("详情   = " + (Read-Text 'Bgi_DetailText'))
Write-Output ("证据   = " + (Read-Text 'Bgi_EvidenceText'))
Write-Output ("阈值   = " + (Read-Text 'Bgi_ThresholdText'))
# 游戏起来之后会盖住我们的窗，终态截图同样要先提到最前。
[void][W1R2]::SetWindowPos($fh, [IntPtr](-1), 0, 0, 0, 0, 0x0001 -bor 0x0002 -bor 0x0040)
Start-Sleep -Milliseconds 700
Save-Shot 'm1r2-verdict.png' $fh | Out-Null
[void][W1R2]::SetWindowPos($fh, [IntPtr](-2), 0, 0, 0, 0, 0x0001 -bor 0x0002 -bor 0x0010)

Write-Output ("BGI 残留 = " + @(Get-Process -Name BetterGI -ErrorAction SilentlyContinue).Count)
Write-Output ("原神残留 = " + @(Get-Process -Name YuanShen -ErrorAction SilentlyContinue).Count)
