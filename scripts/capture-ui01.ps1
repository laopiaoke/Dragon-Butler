# v2 / UI01 真机截图：五张图 + 一张接缝放大。
#
# 和 capture-window.ps1 的分工：那个是通用「拍一个窗口」，这个知道 UI01 的
# 交互顺序（开卡 → 切模式 → 拖动 → 换跟随），一次跑完把整组图拍齐。
# 全部走真实进程 + 真实 HWND + 屏幕截图，不用无头渲染。
param(
    [string]$OutDir = (Join-Path $env:TEMP 'dragon-butler-v2'),
    [string]$Exe = '',
    [int]$WaitMs = 1400
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$src = @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
public static class Ui01Native {

    public delegate bool EnumProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr p);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowTextW(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassNameW(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr h, uint cmd);
    [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int idx);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool BringWindowToTop(IntPtr h);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr ctx);
    [DllImport("user32.dll")] public static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] public static extern int GetDeviceCaps(IntPtr dc, int index);

    public const uint GwOwner = 4;
    public const int GwlStyle = -16;
    public const int WsMinimizeBox = 0x00020000;
    public const int SwMinimize = 6;
    public const int SwRestore = 9;
    public const uint SwpNoSize = 0x0001;
    public const uint SwpNoMove = 0x0002;
    public const uint SwpNoZOrder = 0x0004;
    public const uint SwpShowWindow = 0x0040;
    public const int Desktophorzres = 118;
    public const int Desktopvertres = 117;

    public static string Title(IntPtr h) {
        var sb = new StringBuilder(512);
        GetWindowTextW(h, sb, sb.Capacity);
        return sb.ToString();
    }

    public static string ClassOf(IntPtr h) {
        var sb = new StringBuilder(256);
        GetClassNameW(h, sb, sb.Capacity);
        return sb.ToString();
    }

    public static List<IntPtr> TopLevel(uint pid) {
        var list = new List<IntPtr>();
        EnumWindows((h, _) => {
            uint p; GetWindowThreadProcessId(h, out p);
            if (p == pid && IsWindowVisible(h)) list.Add(h);
            return true;
        }, IntPtr.Zero);
        return list;
    }

    public static List<IntPtr> Others(uint keepPid) {
        var list = new List<IntPtr>();
        EnumWindows((h, _) => {
            uint p; GetWindowThreadProcessId(h, out p);
            if (p == keepPid || !IsWindowVisible(h)) return true;
            if (GetWindow(h, GwOwner) != IntPtr.Zero) return true;
            if ((GetWindowLong(h, GwlStyle) & WsMinimizeBox) == 0) return true;
            if (Title(h).Length == 0) return true;
            list.Add(h);
            return true;
        }, IntPtr.Zero);
        return list;
    }

    public static int PhysicalWidth() {
        IntPtr dc = GetDC(IntPtr.Zero);
        try { return GetDeviceCaps(dc, Desktophorzres); } finally { ReleaseDC(IntPtr.Zero, dc); }
    }

    public static int PhysicalHeight() {
        IntPtr dc = GetDC(IntPtr.Zero);
        try { return GetDeviceCaps(dc, Desktopvertres); } finally { ReleaseDC(IntPtr.Zero, dc); }
    }
}
'@

if (-not ('Ui01Native' -as [type])) {
    Add-Type -Language CSharp -TypeDefinition $src
}

$null = [Ui01Native]::SetProcessDpiAwarenessContext([IntPtr](-4))

if (-not [System.IO.Directory]::Exists($OutDir)) {
    $null = [System.IO.Directory]::CreateDirectory($OutDir)
}

if ([string]::IsNullOrWhiteSpace($Exe)) {
    $Exe = (Get-ChildItem -Path (Join-Path $PSScriptRoot '..\src\DragonButler.App\bin') -Recurse -Filter 'DragonButler.App.exe' |
        Where-Object { $_.FullName -match '\\Release\\' } |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1).FullName
}
if (-not $Exe) { throw '找不到 DragonButler.App.exe' }

Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes

function Start-App([string]$mode, [bool]$follow) {
    $path = Join-Path $OutDir ('shot-' + [guid]::NewGuid().ToString('N').Substring(0, 8) + '.json')
    $json = '{"Mode":"' + $mode + '","FollowLauncher":' + $follow.ToString().ToLower() + '}'
    [System.IO.File]::WriteAllText($path, $json, (New-Object System.Text.UTF8Encoding($false)))

    $psi = New-Object System.Diagnostics.ProcessStartInfo($Exe)
    $psi.UseShellExecute = $false
    $psi.WorkingDirectory = Split-Path $Exe
    $psi.Environment['DRAGONBUTLER_SHELL_SETTINGS'] = $path

    $p = [System.Diagnostics.Process]::Start($psi)
    $h = [IntPtr]::Zero
    for ($i = 0; $i -lt 80 -and $h -eq [IntPtr]::Zero; $i++) {
        Start-Sleep -Milliseconds 200
        $p.Refresh()
        $h = $p.MainWindowHandle
    }
    if ($h -eq [IntPtr]::Zero) { throw '主窗没出现' }

    $root = [System.Windows.Automation.AutomationElement]::FromHandle($h)
    for ($i = 0; $i -lt 40; $i++) {
        $card = $root.FindFirst(
            [System.Windows.Automation.TreeScope]::Descendants,
            (New-Object System.Windows.Automation.PropertyCondition(
                [System.Windows.Automation.AutomationElement]::AutomationIdProperty, 'Launcher_Card_Demo')))
        if ($card) { break }
        Start-Sleep -Milliseconds 200
    }
    Start-Sleep -Milliseconds 600

    return [pscustomobject]@{ Process = $p; Handle = $h; Root = $root; SettingsPath = $path }
}

function Element-Of($root, [string]$id) {
    $cond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $id)
    for ($i = 0; $i -lt 40; $i++) {
        $found = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
        if ($found) { return $found }
        Start-Sleep -Milliseconds 150
    }
    throw "找不到 $id"
}

function Invoke-Element($root, [string]$id) {
    $e = Element-Of $root $id
    $pattern = $null
    if ($e.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]$pattern)) {
        $pattern.Invoke()
    } else {
        $e.SetFocus()
        Start-Sleep -Milliseconds 120
    }
}

function Select-Element($root, [string]$id) {
    $e = Element-Of $root $id
    $pattern = $null
    if ($e.TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref]$pattern)) {
        $pattern.Select()
    } else {
        throw "$id 不支持 SelectionItem"
    }
}

function Toggle-Element($root, [string]$id) {
    $e = Element-Of $root $id
    $pattern = $null
    if ($e.TryGetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern, [ref]$pattern)) {
        $pattern.Toggle()
        return $pattern.Current.ToggleState
    }
    throw "$id 不支持 Toggle"
}

function Find-Window($process, [string]$title) {
    $cond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $process.Id)
    $desktop = [System.Windows.Automation.AutomationElement]::RootElement
    for ($i = 0; $i -lt 50; $i++) {
        foreach ($c in $desktop.FindAll([System.Windows.Automation.TreeScope]::Children, $cond)) {
            if ($c.Current.Name -eq $title) { return $c }
        }
        Start-Sleep -Milliseconds 150
    }
    return $null
}

function Move-Window($handle, [int]$x, [int]$y) {
    $null = [Ui01Native]::SetWindowPos($handle, [IntPtr]::Zero, $x, $y, 0, 0,
        ([Ui01Native]::SwpNoSize -bor [Ui01Native]::SwpNoZOrder))
}

$minimized = New-Object System.Collections.ArrayList

function Shot([string]$name) {
    $w = [Ui01Native]::PhysicalWidth()
    $h = [Ui01Native]::PhysicalHeight()
    $bmp = New-Object System.Drawing.Bitmap($w, $h)
    try {
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        try { $g.CopyFromScreen(0, 0, 0, 0, (New-Object System.Drawing.Size($w, $h))) }
        finally { $g.Dispose() }
        $path = Join-Path $OutDir $name
        $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
        $size = (Get-Item $path).Length
        Write-Output ("    shot {0} {1}x{2} {3} B" -f $name, $w, $h, $size)
        return $path
    } finally { $bmp.Dispose() }
}

function Bring-Front($handle) {
    $null = [Ui01Native]::SetWindowPos($handle, [IntPtr](-1), 0, 0, 0, 0,
        ([Ui01Native]::SwpNoSize -bor [Ui01Native]::SwpNoMove -bor [Ui01Native]::SwpShowWindow))
    $null = [Ui01Native]::SetForegroundWindow($handle)
    Start-Sleep -Milliseconds $WaitMs
}

function Hide-Others([uint32]$keep) {
    foreach ($h in [Ui01Native]::Others($keep)) {
        if ([Ui01Native]::ShowWindow($h, [Ui01Native]::SwMinimize)) { $null = $minimized.Add($h) }
    }
    Start-Sleep -Milliseconds 400
}

function Restore-Others {
    foreach ($h in $minimized) { $null = [Ui01Native]::ShowWindow($h, [Ui01Native]::SwRestore) }
    $minimized.Clear()
}

$results = @()

try {
    # ---- 1) 效率模式：启动器 + 演示 + 设置 三扇并排 ----
    Write-Output '1) 效率模式三扇并排'
    $shell = Start-App 'Efficiency' $true
    Hide-Others ([uint32]$shell.Process.Id)
    Bring-Front $shell.Handle
    Invoke-Element $shell.Root 'Launcher_Card_Demo'
    $null = Find-Window $shell.Process '演示'
    Invoke-Element $shell.Root 'Launcher_Card_Settings'
    $null = Find-Window $shell.Process '设置'
    Start-Sleep -Milliseconds 700
    Bring-Front $shell.Handle
    $results += Shot 'ui01-1-efficiency.png'

    # ---- 2) 接缝放大：只裁启动器右边缘那一竖条 ----
    Write-Output '2) 接缝放大'
    $shot = $results[-1]
    $launcherRect = $shell.Root.Current.BoundingRectangle
    $scale = [Ui01Native]::PhysicalWidth() / 1920.0
    $x = [int](($launcherRect.Right - 40) * ($scale / $scale))
    $src = [System.Drawing.Image]::FromFile($shot)
    try {
        $crop = New-Object System.Drawing.Rectangle(
            [int]($launcherRect.Right * $scale - 60), [int]($launcherRect.Top * $scale + 100), 120, 220)
        $crop.X = [Math]::Max(0, $crop.X)
        $crop.Y = [Math]::Max(0, $crop.Y)
        $piece = New-Object System.Drawing.Bitmap($crop.Width, $crop.Height)
        $g = [System.Drawing.Graphics]::FromImage($piece)
        try {
            $g.DrawImage($src, (New-Object System.Drawing.Rectangle(0, 0, $crop.Width, $crop.Height)), $crop, [System.Drawing.GraphicsUnit]::Pixel)
        } finally { $g.Dispose() }
        $big = New-Object System.Drawing.Bitmap(($crop.Width * 4), ($crop.Height * 4))
        $g2 = [System.Drawing.Graphics]::FromImage($big)
        try {
            $g2.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::NearestNeighbor
            $g2.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::Half
            $g2.DrawImage($piece, 0, 0, $big.Width, $big.Height)
        } finally { $g2.Dispose() }
        $path = Join-Path $OutDir 'ui01-2-seam-zoom.png'
        $big.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
        Write-Output ("    shot ui01-2-seam-zoom.png {0}x{1} {2} B" -f $big.Width, $big.Height, (Get-Item $path).Length)
        $results += $path
        $big.Dispose(); $piece.Dispose()
    } finally { $src.Dispose() }

    # ---- 3) 经典模式 ----
    Write-Output '3) 经典模式'
    Select-Element $shell.Root 'Launcher_ModeToggle_Classic'
    Start-Sleep -Milliseconds 800
    Bring-Front $shell.Handle
    $results += Shot 'ui01-3-classic.png'

    # ---- 4) 跟随：拖动前后对比（效率模式 + 跟随开）----
    Write-Output '4) 跟随对比'
    Select-Element $shell.Root 'Launcher_ModeToggle_Efficiency'
    Start-Sleep -Milliseconds 800
    $launcherRect = $shell.Root.Current.BoundingRectangle
    $move = @{ Dx = 220; Dy = 90 }
    $before = @{}
    foreach ($t in @('演示', '设置')) {
        $w = Find-Window $shell.Process $t
        if ($w) { $before[$t] = $w.Current.BoundingRectangle }
    }
    Bring-Front $shell.Handle
    $results += Shot 'ui01-4a-follow-before.png'

    Move-Window $shell.Handle ([int]$launcherRect.Left + $move.Dx) ([int]$launcherRect.Top + $move.Dy)
    Start-Sleep -Milliseconds 1500
    Bring-Front $shell.Handle
    $results += Shot 'ui01-4b-follow-after.png'

    foreach ($t in @('演示', '设置')) {
        $w = Find-Window $shell.Process $t
        if ($w -and $before.ContainsKey($t)) {
            $after = $w.Current.BoundingRectangle
            Write-Output ("    follow {0}: d=({1:F0},{2:F0})" -f $t, ($after.Left - $before[$t].Left), ($after.Top - $before[$t].Top))
        }
    }

    # ---- 5) 关掉跟随：再拖一次，窗口不动 ----
    Write-Output '5) 关掉跟随'
    Invoke-Element $shell.Root 'Launcher_Card_Settings'
    $setWin = Find-Window $shell.Process '设置'
    if (-not $setWin) { throw '设置窗没出现' }
    $toggled = Toggle-Element $setWin 'Settings_FollowToggle'
    Write-Output "    follow toggle -> $toggled"
    Start-Sleep -Milliseconds 500
    $launcherRect = $shell.Root.Current.BoundingRectangle
    $beforeNoFollow = @{}
    foreach ($t in @('演示')) {
        $w = Find-Window $shell.Process $t
        if ($w) { $beforeNoFollow[$t] = $w.Current.BoundingRectangle }
    }
    Move-Window $shell.Handle ([int]$launcherRect.Left - 120) ([int]$launcherRect.Top - 40)
    Start-Sleep -Milliseconds 1500
    Bring-Front $shell.Handle
    $results += Shot 'ui01-5-follow-off.png'
    foreach ($t in @('演示')) {
        $w = Find-Window $shell.Process $t
        if ($w -and $beforeNoFollow.ContainsKey($t)) {
            $after = $w.Current.BoundingRectangle
            Write-Output ("    nofollow {0}: d=({1:F0},{2:F0})" -f $t, ($after.Left - $beforeNoFollow[$t].Left), ($after.Top - $beforeNoFollow[$t].Top))
        }
    }

    $settingsText = [System.IO.File]::ReadAllText($shell.SettingsPath)
    Write-Output "    persisted: $settingsText"

    try {
        Invoke-Element $shell.Root 'Launcher_ExitButton'
        $shell.Process.WaitForExit(8000) | Out-Null
        Write-Output ("    exit={0}" -f ($shell.Process.HasExited))
    } catch {
        $shell.Process.Kill($true)
    }
} finally {
    Restore-Others
    Get-Process -Name 'DragonButler.App' -ErrorAction SilentlyContinue | ForEach-Object { try { $_.Kill($true) } catch { } }
}

Write-Output '---- files ----'
foreach ($f in $results) { Write-Output $f }
Write-Output "OUTDIR $OutDir"
