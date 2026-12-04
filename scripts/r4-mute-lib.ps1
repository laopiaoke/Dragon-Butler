#Requires -Version 5.1
<#
.SYNOPSIS
    R4 静音取证的公共件：系统音量读写、窗口与 UIA 小工具、启动/停止/开跑。

.DESCRIPTION
    被 r4-mute-self-check.ps1 点对点引入（dot-source），本身不单独跑。
    拆出来的理由只有一条：文件大小闸门上限 20 KB，取证脚本连五条路径一起放就超了。
#>

Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms

# ---------- 系统音量：脚本自己读写，不借 App 的手 ----------
# 用同一套 Core Audio 接口，但由测试脚本来调。这样「开跑前设成 35%」和
# 「结束后读回多少」都不经过被测程序，量出来的才是它真做的事。
if (-not ('R4Audio' -as [type])) {
    Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;

[ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
public class R4MMDeviceEnumerator { }

[ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface R4IMMDeviceEnumerator {
    int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
    int GetDefaultAudioEndpoint(int dataFlow, int role, out R4IMMDevice device);
}

[ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface R4IMMDevice {
    int Activate(ref Guid iid, int clsCtx, IntPtr activationParams,
                 [MarshalAs(UnmanagedType.IUnknown)] out object iface);
}

[ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface R4IAudioEndpointVolume {
    int RegisterControlChangeNotify(IntPtr notify);
    int UnregisterControlChangeNotify(IntPtr notify);
    int GetChannelCount(out uint count);
    int SetMasterVolumeLevel(float level, Guid ctx);
    int SetMasterVolumeLevelScalar(float level, Guid ctx);
    int GetMasterVolumeLevel(out float level);
    int GetMasterVolumeLevelScalar(out float level);
    int SetChannelVolumeLevel(uint channel, float level, Guid ctx);
    int SetChannelVolumeLevelScalar(uint channel, float level, Guid ctx);
    int GetChannelVolumeLevel(uint channel, out float level);
    int GetChannelVolumeLevelScalar(uint channel, out float level);
    int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, Guid ctx);
    int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
}

public static class R4Audio {
    static R4IAudioEndpointVolume Endpoint() {
        var enumerator = (R4IMMDeviceEnumerator)(object)new R4MMDeviceEnumerator();
        R4IMMDevice device;
        int hr = enumerator.GetDefaultAudioEndpoint(0, 1, out device);
        if (hr != 0) throw new COMException("GetDefaultAudioEndpoint 失败", hr);
        Guid iid = typeof(R4IAudioEndpointVolume).GUID;
        object iface;
        hr = device.Activate(ref iid, 1, IntPtr.Zero, out iface);
        if (hr != 0) throw new COMException("Activate 失败", hr);
        return (R4IAudioEndpointVolume)iface;
    }

    public static bool Muted() {
        bool m;
        int hr = Endpoint().GetMute(out m);
        if (hr != 0) throw new COMException("GetMute 失败", hr);
        return m;
    }

    public static float Volume() {
        float v;
        int hr = Endpoint().GetMasterVolumeLevelScalar(out v);
        if (hr != 0) throw new COMException("GetMasterVolumeLevelScalar 失败", hr);
        return v;
    }

    public static void SetVolume(float level) {
        int hr = Endpoint().SetMasterVolumeLevelScalar(level, Guid.Empty);
        if (hr != 0) throw new COMException("SetMasterVolumeLevelScalar 失败", hr);
    }

    public static void SetMute(bool mute) {
        int hr = Endpoint().SetMute(mute, Guid.Empty);
        if (hr != 0) throw new COMException("SetMute 失败", hr);
    }
}
"@ -Language CSharp
}

if (-not ('R4Win' -as [type])) {
    Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public struct R4Rect { public int Left, Top, Right, Bottom; }
public class R4Win {
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out R4Rect r);
    [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr ctx);
}
"@ -Language CSharp
}

$script:Evidence = Join-Path $env:LOCALAPPDATA 'DragonButler\v2\r4-evidence'
if (-not (Test-Path $script:Evidence)) { New-Item -ItemType Directory -Path $script:Evidence -Force | Out-Null }
$script:Timeline = Join-Path $script:Evidence 'timeline.jsonl'
$script:Step = 0
$script:Failures = New-Object System.Collections.ArrayList
$script:SettingsPath = Join-Path $env:LOCALAPPDATA 'DragonButler\v2\shell.json'

function Note([string]$text) {
    $line = '{0}  {1}' -f (Get-Date -Format 'HH:mm:ss'), $text
    Write-Host $line
    $obj = [ordered]@{ at = (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'); step = $text }
    Add-Content -Path $script:Timeline -Value ($obj | ConvertTo-Json -Compress) -Encoding UTF8
}

function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if ($ok) {
        Note ('PASS  ' + $name + $(if ($detail) { ' :: ' + $detail } else { '' }))
    } else {
        Note ('FAIL  ' + $name + $(if ($detail) { ' :: ' + $detail } else { '' }))
        [void]$script:Failures.Add($name)
    }
}

# 读一次声音，返回一行说明。带原始数值，方便核对「是 35% 还是 36%」。
function Sound() {
    $muted = [R4Audio]::Muted()
    $vol = [R4Audio]::Volume()
    return [pscustomobject]@{
        Muted   = $muted
        Volume  = $vol
        Percent = [int][Math]::Round($vol * 100, [MidpointRounding]::AwayFromZero)
        Text    = $(if ($muted) { '静音' } else { '{0}%' -f [int][Math]::Round($vol * 100) })
    }
}

function Set-Sound([int]$percent, [bool]$mute) {
    [R4Audio]::SetMute($false)
    [R4Audio]::SetVolume($percent / 100.0)
    [R4Audio]::SetMute($mute)
    Start-Sleep -Milliseconds 250
    $s = Sound
    Note ('设成 ' + $percent + '%（mute=' + $mute + '）→ 读回 ' + $s.Text)
    return $s
}

function Shot([string]$tag) {
    $script:Step++
    $name = 'r4-{0:D2}-{1}.png' -f $script:Step, $tag
    $path = Join-Path $script:Evidence $name
    [void][R4Win]::SetThreadDpiAwarenessContext([IntPtr](-4))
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

function Find-ById($root, [string]$id, [int]$timeoutMs = 8000) {
    $cond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $id)
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    while ($sw.ElapsedMilliseconds -lt $timeoutMs) {
        $found = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
        if ($found) { return $found }
        Start-Sleep -Milliseconds 250
    }
    throw ('找不到控件 ' + $id)
}

function Find-OrNull($root, [string]$id) {
    if (-not $root) { return $null }
    $cond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $id)
    return $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
}

function Text-Of($el) {
    if (-not $el) { return '' }
    try {
        $vp = $el.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
        if ($null -ne $vp) { return $vp.Current.Value }
    } catch { }
    return $el.Current.Name
}

function Invoke-El($el) {
    try {
        $p = $el.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
        $p.Invoke()
        return
    } catch { }
    try {
        $p = $el.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
        $p.Toggle()
        return
    } catch { }
    throw '这个控件既不能点也不能勾'
}

function Top-Window([string]$title) {
    $cond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::NameProperty, $title)
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    while ($sw.ElapsedMilliseconds -lt 40000) {
        $w = [System.Windows.Automation.AutomationElement]::RootElement.FindFirst(
            [System.Windows.Automation.TreeScope]::Children, $cond)
        if ($w) { return $w }
        Start-Sleep -Milliseconds 400
    }
    throw ('等不到窗口「' + $title + '」')
}

function Start-Butler() {
    Get-Process -Name 'DragonButler.App' -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Sleep -Milliseconds 600

    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $script:Exe
    $psi.WorkingDirectory = Split-Path $script:Exe
    $psi.UseShellExecute = $false
    $proc = [System.Diagnostics.Process]::Start($psi)
    Note ('启动器 pid=' + $proc.Id)

    $launcher = Top-Window '一条龙管家'
    Invoke-El (Find-ById $launcher 'Launcher_Card_Dragon')
    Start-Sleep -Milliseconds 1200
    $dragon = Top-Window '一条龙'
    return [pscustomobject]@{ Process = $proc; Launcher = $launcher; Dragon = $dragon }
}

function Stop-Butler($shell) {
    # 只杀主人，别按进程名扫。
    #
    # 按进程名强杀会把静音/关屏的看门狗一起杀掉——它们是同一个 exe 起的另一个
    # 进程。看门狗一没，现场（mute-guard.json / screen-guard.json）就没人收，
    # 声音和屏幕停在「被关掉」的状态上。
    #
    # 2026-12-04 实测：原来这里就按进程名扫，E 路径跑完留下了一份 mute-guard.json
    # 加系统静音。原因是 E 只关屏幕开关、没关静音开关，那一趟照样静音了，然后被
    # 这一行连看门狗一起杀掉。脚本自己制造的残留，会让下一次跑出假结果。
    #
    # 所以：只杀主人 → 等两秒让看门狗看见主人没了、自己收尾 → 再兜底清漏网的。
    try { if ($shell -and $shell.Process -and -not $shell.Process.HasExited) { $shell.Process.Kill() } } catch { }
    Start-Sleep -Seconds 2
    $left = @(Get-Process -Name 'DragonButler.App' -ErrorAction SilentlyContinue)
    if ($left.Count -gt 0) {
        $left | Stop-Process -Force
        Start-Sleep -Milliseconds 500
    }
}

# 点开始跑，等到真的进运行态。静音就在这一步发生，所以这里读一次声音。
function Start-Run($dragon) {
    Invoke-El (Find-ById $dragon 'Bgi_Start')
    Note '已点「开始跑」'

    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    while ($sw.Elapsed.TotalMinutes -lt 3) {
        Start-Sleep -Milliseconds 800
        $s = Text-Of (Find-OrNull $dragon 'Bgi_StateText')
        if ($s -and $s -ne '还没开始') {
            Note ('状态：' + $s)
            return $s
        }
    }
    throw '点了开始跑，三分钟都没进运行态'
}

# 等这一趟结束（已完成/已失败/已停止）。
function Wait-Run($dragon) {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    while ($sw.Elapsed.TotalMinutes -lt $script:WaitMinutes) {
        Start-Sleep -Milliseconds 900
        $s = Text-Of (Find-OrNull $dragon 'Bgi_StateText')
        if ($s -match '已完成|已失败|已停止') {
            Note ('这一趟结束：' + $s)
            return $s
        }
    }
    throw ('等了 ' + $script:WaitMinutes + ' 分钟还没结束')
}

# 每条路径都从「开关开着」这个出厂状态起跑。上一条 E 会故意把它关掉，
# 不复位的话后面每一条都会读到「没静音」——那是夹具污染，不是代码问题。
function Reset-MuteSwitch() {
    if (-not (Test-Path $script:SettingsPath)) { return }
    $raw = [System.IO.File]::ReadAllText($script:SettingsPath, (New-Object System.Text.UTF8Encoding($false)))
    try { $obj = $raw | ConvertFrom-Json } catch { return }
    if ($obj.MuteEnabled -eq $true) { return }
    $obj.MuteEnabled = $true
    $json = $obj | ConvertTo-Json -Depth 6
    [System.IO.File]::WriteAllText($script:SettingsPath, $json, (New-Object System.Text.UTF8Encoding($false)))
    Note '已把静音开关复位成开（上一条把它关掉了）'
}
