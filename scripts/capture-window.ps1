# 真机截图助手：把目标窗口摆到前台（必要时最小化别的顶层窗），整屏截图。
# 存在的理由：SetForegroundWindow 会被前台锁挡住，截出来的是浏览器而不是被测程序。
param(
    [Parameter(Mandatory = $true)][int]$ProcessId,
    [Parameter(Mandatory = $true)][string]$OutFile,
    [int]$Width = 0,
    [int]$Height = 0,
    [int]$Left = -1,
    [int]$Top = -1,
    [int]$WaitMs = 1600
)

$ErrorActionPreference = 'Stop'

$src = @'
using System;
using System.Text;
using System.Collections.Generic;
using System.Runtime.InteropServices;
public static class ShotNative {
    public delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr l);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int c);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool BringWindowToTop(IntPtr h);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr a, int x, int y, int cx, int cy, uint f);
    [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr v);
    [DllImport("user32.dll")] public static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] public static extern int GetDeviceCaps(IntPtr dc, int i);
    [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr h, uint c);
    [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int i);

    public static List<IntPtr> OwnedBy(uint pid) {
        var list = new List<IntPtr>();
        EnumWindows((h, l) => {
            uint p; GetWindowThreadProcessId(h, out p);
            if (p == pid) list.Add(h);
            return true;
        }, IntPtr.Zero);
        return list;
    }

    // 最小化所有「别的」可见顶层窗，返回被最小化的句柄，供事后还原。
    public static List<IntPtr> MinimizeOthers(uint keepPid) {
        var done = new List<IntPtr>();
        EnumWindows((h, l) => {
            if (!IsWindowVisible(h)) return true;
            uint p; GetWindowThreadProcessId(h, out p);
            if (p == keepPid) return true;
            if (GetWindow(h, 4) != IntPtr.Zero) return true;      // 有 owner 的（对话框/弹窗）跳过
            int style = GetWindowLong(h, -16);
            if ((style & 0x00020000) == 0) return true;            // 没有 WS_MINIMIZEBOX 的跳过
            ShowWindow(h, 6);
            done.Add(h);
            return true;
        }, IntPtr.Zero);
        return done;
    }
}
'@

if (-not ('ShotNative' -as [type])) {
    Add-Type -TypeDefinition $src -Language CSharp
}

$null = [ShotNative]::SetProcessDpiAwarenessContext([IntPtr](-4))
Add-Type -AssemblyName System.Drawing

$proc = Get-Process -Id $ProcessId

# 等主窗口句柄出现（WPF 首帧之前句柄是 0）
for ($i = 0; $i -lt 60; $i++) {
    $proc.Refresh()
    if ($proc.MainWindowHandle -ne [IntPtr]::Zero) { break }
    Start-Sleep -Milliseconds 200
}

$h = $proc.MainWindowHandle
if ($h -eq [IntPtr]::Zero) { throw "进程 $ProcessId 没有主窗口句柄" }

$minimized = [ShotNative]::MinimizeOthers([uint32]$ProcessId)
Start-Sleep -Milliseconds 700

# 只有显式给了 Left/Top 才摆位。默认不动窗口——挪动会触发 LocationChanged，
# 效率模式下功能窗会跟着平移，截出来就是两个窗叠在一起。
if ($Left -ge 0 -and $Top -ge 0 -and $Width -gt 0 -and $Height -gt 0) {
    $null = [ShotNative]::SetWindowPos($h, [IntPtr]::Zero, $Left, $Top, $Width, $Height, (0x0004 -bor 0x0040))
} elseif ($Left -ge 0 -and $Top -ge 0) {
    $null = [ShotNative]::SetWindowPos($h, [IntPtr]::Zero, $Left, $Top, 0, 0, (0x0001 -bor 0x0004 -bor 0x0040))
}
$null = [ShotNative]::BringWindowToTop($h)
$null = [ShotNative]::SetForegroundWindow($h)
Start-Sleep -Milliseconds $WaitMs

$dc = [ShotNative]::GetDC([IntPtr]::Zero)
$pw = [ShotNative]::GetDeviceCaps($dc, 118)
$ph = [ShotNative]::GetDeviceCaps($dc, 117)
$null = [ShotNative]::ReleaseDC([IntPtr]::Zero, $dc)

$bmp = New-Object System.Drawing.Bitmap($pw, $ph)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.CopyFromScreen(0, 0, 0, 0, (New-Object System.Drawing.Size($pw, $ph)))
$dir = [System.IO.Path]::GetDirectoryName($OutFile)
if ($dir -and -not (Test-Path $dir)) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }
$bmp.Save($OutFile, [System.Drawing.Imaging.ImageFormat]::Png)
$g.Dispose()
$bmp.Dispose()

foreach ($m in $minimized) { $null = [ShotNative]::ShowWindow($m, 9) }

$fg = [ShotNative]::GetForegroundWindow()
"shot=$OutFile bytes=$((Get-Item $OutFile).Length) screen=${pw}x${ph} minimized=$($minimized.Count) foreground=$fg target=$h"
