# v2 / UI01 窄屏截图：把分辨率压到最小的几档，拍启动器不越界、关于页文字不被裁掉。
#
# 复用 scripts/display-native.ps1 的 P/Invoke（切换分辨率 / 量工作区）。
# 窄屏上桌面图标更占地方，所以截图前先把别的顶层窗最小化，拍完还原。
param(
    [string]$OutDir = (Join-Path $env:TEMP 'dragon-butler-v2'),
    [string]$Exe = '',
    [string[]]$Resolutions = @('1024x768', '800x600'),
    [int]$WaitMs = 1500
)

$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot 'display-native.ps1')
if (-not ('DisplayNative' -as [type])) {
    Add-Type -Language CSharp -TypeDefinition $script:DisplayNativeSource
}

$hideSrc = @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
public static class HideNative {
    public delegate bool EnumProc(IntPtr h, IntPtr p);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr p);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowTextW(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr h, uint cmd);
    [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int idx);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
    public static List<IntPtr> Others(uint keep) {
        var list = new List<IntPtr>();
        EnumWindows((h, _) => {
            uint p; GetWindowThreadProcessId(h, out p);
            if (p == keep || !IsWindowVisible(h)) return true;
            if (GetWindow(h, 4) != IntPtr.Zero) return true;
            if ((GetWindowLong(h, -16) & 0x00020000) == 0) return true;
            var sb = new StringBuilder(512); GetWindowTextW(h, sb, sb.Capacity);
            if (sb.Length == 0) return true;
            list.Add(h);
            return true;
        }, IntPtr.Zero);
        return list;
    }
}
'@
if (-not ('HideNative' -as [type])) {
    Add-Type -Language CSharp -TypeDefinition $hideSrc
}

Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes

if (-not [System.IO.Directory]::Exists($OutDir)) {
    $null = [System.IO.Directory]::CreateDirectory($OutDir)
}
if ([string]::IsNullOrWhiteSpace($Exe)) {
    $Exe = (Get-ChildItem -Path (Join-Path $PSScriptRoot '..\src\DragonButler.App\bin') -Recurse -Filter 'DragonButler.App.exe' |
        Where-Object { $_.FullName -match '\\Release\\' } |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1).FullName
}

# 本脚本自己也要 PerMonitorV2，否则 UIA 的 BoundingRectangle 和工作区都是
# 按缩放虚拟化过的数值，量 1024x768 会读出 1280x960 这种对不上的数。
$null = [DisplayNative]::SetProcessDpiAwarenessContext([IntPtr](-4))

$original = [DisplayNative]::ModeString()
Write-Output "原始分辨率：$original"
$minimized = New-Object System.Collections.ArrayList

function Hide-Others([uint32]$keep) {
    foreach ($h in [HideNative]::Others($keep)) {
        if ([HideNative]::ShowWindow($h, 6)) { $null = $minimized.Add($h) }
    }
    Start-Sleep -Milliseconds 400
}

function Restore-Others {
    foreach ($h in $minimized) { $null = [HideNative]::ShowWindow($h, 9) }
    $minimized.Clear()
}

function Measure-Scale([int]$physicalWidth) {
    $probe = 'Add-Type -AssemblyName System.Windows.Forms; [Console]::Out.Write(([System.Windows.Forms.Screen]::PrimaryScreen.Bounds.Width))'
    $temp = Join-Path $env:TEMP ('scale-' + [guid]::NewGuid().ToString('N').Substring(0, 6) + '.ps1')
    [System.IO.File]::WriteAllText($temp, $probe, (New-Object System.Text.UTF8Encoding($true)))
    try {
        $logical = [int](& powershell -NoProfile -ExecutionPolicy Bypass -File $temp)
    } finally {
        Remove-Item $temp -ErrorAction SilentlyContinue
    }
    if ($logical -le 0) { return 0 }
    return [int][Math]::Round($physicalWidth / $logical * 100)
}

try {
    foreach ($res in $Resolutions) {
        $parts = $res -split 'x'
        $w = [int]$parts[0]
        $h = [int]$parts[1]
        Write-Output "-> $res"

        if ([DisplayNative]::SetResolution($w, $h) -ne 0) {
            Write-Output '   切换失败，跳过'
            continue
        }
        Start-Sleep -Milliseconds 1200

        # 这个分辨率下能给什么缩放就测什么，不硬凑到 150。
        $scale = 100
        foreach ($lv in @(-5, -4, -3, -2, -1, 0, 1, 2, 3, 4, 5, 6, 7, 8)) {
            $null = [DisplayNative]::SetDpiLevel($lv)
            Start-Sleep -Milliseconds 800
            $pct = Measure-Scale $w
            if ($pct -ge 100 -and $pct -le 200) { $scale = $pct; break }
        }
        Write-Output "   缩放 $scale%"

        $settingsPath = Join-Path $OutDir ('narrow-' + [guid]::NewGuid().ToString('N').Substring(0, 6) + '.json')
        [System.IO.File]::WriteAllText($settingsPath, '{"Mode":"Efficiency","FollowLauncher":true}', (New-Object System.Text.UTF8Encoding($false)))

        $psi = New-Object System.Diagnostics.ProcessStartInfo($Exe)
        $psi.UseShellExecute = $false
        $psi.WorkingDirectory = Split-Path $Exe
        $psi.Environment['DRAGONBUTLER_SHELL_SETTINGS'] = $settingsPath

        $p = [System.Diagnostics.Process]::Start($psi)
        $hwnd = [IntPtr]::Zero
        for ($i = 0; $i -lt 80 -and $hwnd -eq [IntPtr]::Zero; $i++) {
            Start-Sleep -Milliseconds 200
            $p.Refresh()
            $hwnd = $p.MainWindowHandle
        }
        if ($hwnd -eq [IntPtr]::Zero) { Write-Output '   主窗没出现'; continue }

        $root = [System.Windows.Automation.AutomationElement]::FromHandle($hwnd)
        $card = $null
        for ($i = 0; $i -lt 40; $i++) {
            $card = $root.FindFirst(
                [System.Windows.Automation.TreeScope]::Descendants,
                (New-Object System.Windows.Automation.PropertyCondition(
                    [System.Windows.Automation.AutomationElement]::AutomationIdProperty, 'Launcher_Card_About')))
            if ($card) { break }
            Start-Sleep -Milliseconds 200
        }
        Start-Sleep -Milliseconds 700

        if ($card) {
            $pat = $null
            if ($card.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]$pat)) { $pat.Invoke() }
        }
        Start-Sleep -Milliseconds 900

        Hide-Others ([uint32]$p.Id)
        $null = [DisplayNative]::SetWindowPos($hwnd, [IntPtr](-1), 0, 0, 0, 0, 0x0043)
        $null = [DisplayNative]::SetForegroundWindow($hwnd)
        Start-Sleep -Milliseconds $WaitMs

        $physW = [DisplayNative]::PhysicalWidth()
        $physH = [DisplayNative]::PhysicalHeight()
        $bmp = New-Object System.Drawing.Bitmap($physW, $physH)
        try {
            $g = [System.Drawing.Graphics]::FromImage($bmp)
            try { $g.CopyFromScreen(0, 0, 0, 0, (New-Object System.Drawing.Size($physW, $physH))) }
            finally { $g.Dispose() }
            $file = Join-Path $OutDir ('ui01-6-narrow-{0}.png' -f $res)
            $bmp.Save($file, [System.Drawing.Imaging.ImageFormat]::Png)
            Write-Output ('   shot {0} {1}x{2} {3} B' -f (Split-Path $file -Leaf), $physW, $physH, (Get-Item $file).Length)
        } finally { $bmp.Dispose() }

        $win = $root.Current.BoundingRectangle
        $wa = [DisplayNative]::WorkArea()
        $waW = $wa.Right - $wa.Left
        $waH = $wa.Bottom - $wa.Top
        Write-Output ('   window={0}x{1} workarea={2}x{3} fits={4}' -f $win.Width, $win.Height, $waW, $waH,
            ($win.Width -le $waW -and $win.Height -le $waH))

        Restore-Others
        try { $p.Kill($true) } catch { }
        Start-Sleep -Milliseconds 500
    }
} finally {
    Restore-Others
    Get-Process -Name 'DragonButler.App' -ErrorAction SilentlyContinue | ForEach-Object { try { $_.Kill($true) } catch { } }
    $op = $original -split 'x'
    $null = [DisplayNative]::SetResolution([int]$op[0], [int]$op[1])
    Start-Sleep -Milliseconds 800
    Write-Output "已还原：$original"
}
