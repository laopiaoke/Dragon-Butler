#Requires -Version 5.1
<#
.SYNOPSIS
    R5 关屏取证的公共件：显示器电源状态、开关命令、抓屏采样、开关复位。

.DESCRIPTION
    被 r5-screen-self-check.ps1 点对点引入（dot-source），本身不单独跑。
    拆出来的理由和 r4 一样：文件大小闸门上限 20 KB。
#>

# r5 用自己的证据目录与编号，别跟 r4 混在一起。
# 变量名也分开（R5Evidence / R5Step），否则会覆盖 r4 库里的同名变量，
# 让 r4 的截图编号跳到 r5 那套上去。
$script:R5Evidence = Join-Path $env:LOCALAPPDATA 'DragonButler\v2\r5-evidence'
if (-not (Test-Path $script:R5Evidence)) { New-Item -ItemType Directory -Path $script:R5Evidence -Force | Out-Null }
$script:R5Step = 0

# 截图统一走这里：文件名带 r5 前缀，落在 r5 自己的证据目录里。
function R5-Shot([string]$tag) {
    $script:R5Step++
    $name = 'r5-{0:D2}-{1}.png' -f $script:R5Step, $tag
    $path = Join-Path $script:R5Evidence $name
    if (-not ('R5Dpi' -as [type])) {
        Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class R5Dpi
{
    [DllImport("user32.dll")]
    public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
}
'@ -Language CSharp
    }
    Add-Type -AssemblyName System.Windows.Forms | Out-Null
    [void][R5Dpi]::SetThreadDpiAwarenessContext([IntPtr](-4))
    $screen = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $bmp = New-Object System.Drawing.Bitmap $screen.Width, $screen.Height
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($screen.X, $screen.Y, 0, 0, $bmp.Size)
    $g.Dispose()
    $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    Note ('截图 ' + $name)
    return $path
}

if (-not ('R5Display' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Threading;

public static class R5Display
{
    private static readonly Guid GUID_CONSOLE_DISPLAY_STATE = new Guid("6fe69556-704a-47a0-8f24-c28d936fda47");
    private const int DEVICE_NOTIFY_CALLBACK = 2;
    private const int WM_SYSCOMMAND = 0x0112;
    private const int SC_MONITORPOWER = 0xF170;
    private const int SMTO_ABORTIFHUNG = 0x0002;
    private static readonly IntPtr HWND_BROADCAST = (IntPtr)0xFFFF;

    [StructLayout(LayoutKind.Sequential)]
    private struct DEVICE_NOTIFY_SUBSCRIBE_PARAMETERS { public IntPtr Callback; public IntPtr Context; }

    [StructLayout(LayoutKind.Sequential)]
    private struct POWER_SETTING { public Guid PowerSetting; public uint DataLength; public byte Data; }

    [StructLayout(LayoutKind.Sequential)]
    private struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }

    private delegate uint DeviceNotifyCallbackRoutine(IntPtr context, uint type, IntPtr setting);

    [DllImport("powrprof.dll", SetLastError = true)]
    private static extern uint PowerSettingRegisterNotification(ref Guid setting, int flags, IntPtr recipient, out IntPtr registration);

    [DllImport("powrprof.dll")]
    private static extern uint PowerSettingUnregisterNotification(IntPtr registration);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, uint flags, uint timeout, out IntPtr result);

    [DllImport("user32.dll")]
    private static extern bool GetLastInputInfo(ref LASTINPUTINFO info);

    private static DeviceNotifyCallbackRoutine _callback;
    private static IntPtr _registration = IntPtr.Zero;
    private static volatile int _last = -1;
    private static readonly object Gate = new object();

    private static uint OnNotify(IntPtr context, uint type, IntPtr setting)
    {
        try
        {
            POWER_SETTING s = Marshal.PtrToStructure<POWER_SETTING>(setting);
            lock (Gate) { _last = s.Data; }
        }
        catch { }
        return 0;
    }

    public static bool Start()
    {
        if (_registration != IntPtr.Zero) return true;
        _callback = OnNotify;
        var parameters = new DEVICE_NOTIFY_SUBSCRIBE_PARAMETERS
        {
            Callback = Marshal.GetFunctionPointerForDelegate(_callback),
            Context = IntPtr.Zero,
        };
        IntPtr buffer = Marshal.AllocHGlobal(Marshal.SizeOf<DEVICE_NOTIFY_SUBSCRIBE_PARAMETERS>());
        try
        {
            Marshal.StructureToPtr(parameters, buffer, false);
            Guid g = GUID_CONSOLE_DISPLAY_STATE;
            uint rc = PowerSettingRegisterNotification(ref g, DEVICE_NOTIFY_CALLBACK, buffer, out _registration);
            return rc == 0 && _registration != IntPtr.Zero;
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    public static void Stop()
    {
        if (_registration == IntPtr.Zero) return;
        PowerSettingUnregisterNotification(_registration);
        _registration = IntPtr.Zero;
        _callback = null;
    }

    /// <summary>0=关 1=开 2=变暗 -1=还不知道</summary>
    public static int State { get { lock (Gate) { return _last; } } }

    public static bool Blank()
    {
        IntPtr r;
        return SendMessageTimeout(HWND_BROADCAST, WM_SYSCOMMAND, (IntPtr)SC_MONITORPOWER, (IntPtr)2, SMTO_ABORTIFHUNG, 1000, out r) != IntPtr.Zero;
    }

    public static bool Wake()
    {
        IntPtr r;
        return SendMessageTimeout(HWND_BROADCAST, WM_SYSCOMMAND, (IntPtr)SC_MONITORPOWER, (IntPtr)(-1), SMTO_ABORTIFHUNG, 1000, out r) != IntPtr.Zero;
    }

    /// <summary>最后一次输入距今多少毫秒。</summary>
    public static uint IdleMilliseconds()
    {
        var info = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        if (!GetLastInputInfo(ref info)) return 0;
        return unchecked((uint)((int)Environment.TickCount - (int)info.dwTime));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT { public int dx; public int dy; public uint mouseData; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT { public uint type; public MOUSEINPUT mi; }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, INPUT[] inputs, int size);

    /// <summary>
    /// 动一下鼠标，模拟「用户碰了一下」。
    ///
    /// 这一步不能用 SetCursorPos：那个函数直接把光标挪走，不产生输入事件，
    /// Windows 不认为「有人在用电脑」，屏幕不会亮（实测）。必须走 SendInput，
    /// 它生成的是系统级输入事件，和真的动鼠标是同一条路径。
    ///
    /// 两个方向各 1 像素、立刻复原，光标肉眼看不出来。
    /// </summary>
    public static bool Nudge()
    {
        try
        {
            var inputs = new INPUT[2];
            inputs[0].type = 0; inputs[0].mi.dx = 1; inputs[0].mi.dy = 0; inputs[0].mi.dwFlags = 0x0001;
            inputs[1].type = 0; inputs[1].mi.dx = -1; inputs[1].mi.dy = 0; inputs[1].mi.dwFlags = 0x0001;
            return SendInput(2, inputs, Marshal.SizeOf<INPUT>()) == 2;
        }
        catch { return false; }
    }
}
'@ -Language CSharp
}

$script:DisplayOk = [R5Display]::Start()

function Display-Start {
    if ($script:DisplayOk) { return }
    $script:DisplayOk = [R5Display]::Start()
}

function Display-State {
    return [R5Display]::State
}

function Display-Name([int]$state) {
    switch ($state) {
        0 { return '关' }
        1 { return '开' }
        2 { return '变暗' }
        default { return '未知' }
    }
}

function Wait-Display([int]$wanted, [int]$timeoutMs = 8000) {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    while ($sw.ElapsedMilliseconds -lt $timeoutMs) {
        if ([R5Display]::State -eq $wanted) { return $true }
        Start-Sleep -Milliseconds 150
    }
    return $false
}

# 抓一块屏幕，算平均亮度和颜色数。
# 关屏时若仍抓得到原画面，说明合成器把最后一帧留在显存里——
# 这正是 BetterGI 的图像识别还能工作的前提。
function Sample-Screen {
    $bmp = New-Object System.Drawing.Bitmap 160, 160
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen(400, 300, 0, 0, (New-Object System.Drawing.Size 160, 160))
    $g.Dispose()

    $sum = 0L
    $colors = New-Object 'System.Collections.Generic.HashSet[int]'
    for ($y = 0; $y -lt 160; $y += 4) {
        for ($x = 0; $x -lt 160; $x += 4) {
            $c = $bmp.GetPixel($x, $y)
            [void]$colors.Add(($c.R -shl 16) -bor ($c.G -shl 8) -bor $c.B)
            $sum += ($c.R + $c.G + $c.B) / 3
        }
    }
    $bmp.Dispose()
    $n = [Math]::Floor(160 / 4) * [Math]::Floor(160 / 4)
    return [pscustomobject]@{ Avg = [Math]::Round($sum / $n, 2); Colors = $colors.Count }
}

# 写关屏开关。
# 不能直接 $obj.ScreenOffEnabled = $x：这份 JSON 是旧版本写下的，里面根本没有这个字段，
# PSCustomObject 上没有的属性一赋值就抛「The property ... cannot be found」。先补成员再写。
function Set-ScreenSwitch([bool]$on) {
    if (-not (Test-Path $script:SettingsPath)) { Note '设置文件还没建，跳过'; return }
    $raw = [System.IO.File]::ReadAllText($script:SettingsPath, (New-Object System.Text.UTF8Encoding($false)))
    try { $obj = $raw | ConvertFrom-Json } catch { Note '设置文件读不懂，跳过'; return }
    $has = $null -ne ($obj.PSObject.Properties | Where-Object { $_.Name -eq 'ScreenOffEnabled' })
    if ($has) { $obj.ScreenOffEnabled = $on }
    else { $obj | Add-Member -NotePropertyName 'ScreenOffEnabled' -NotePropertyValue $on -Force }
    $json = $obj | ConvertTo-Json -Depth 6
    [System.IO.File]::WriteAllText($script:SettingsPath, $json, (New-Object System.Text.UTF8Encoding($false)))
    Note ('关屏开关 → ' + $on)
}

# 每条路径都从「开关开着」这个出厂状态起跑。上一条 E 会故意把它关掉，
# 不复位的话后面每一条都会读到「没关屏」——那是夹具污染，不是代码问题。
function Reset-ScreenSwitch { Set-ScreenSwitch $true }

# 读一条龙那一趟的日志尾巴，用来看「屏幕黑着的时候它还在写东西」。
function Butler-LogTail([int]$lines = 6) {
    $path = Join-Path $env:LOCALAPPDATA 'DragonButler\v2\screen.log'
    $state = Join-Path $env:LOCALAPPDATA 'DragonButler\v2\screen-guard.json'
    $parts = @()
    if (Test-Path $state) { $parts += '现场还在' } else { $parts += '现场已清' }
    if (Test-Path $path) {
        $all = [System.IO.File]::ReadAllLines($path)
        $parts += ('日志 ' + $all.Count + ' 行')
        if ($all.Count -gt 0) { $parts += $all[$all.Count - 1] }
    } else {
        $parts += '日志还没建'
    }
    return ($parts -join ' / ')
}
