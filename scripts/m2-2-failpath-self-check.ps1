<#
.SYNOPSIS
    v2 / M2-2 真机取证：一条龙<b>拉不起来</b>的时候，静音和关屏必须当场还回去。

.DESCRIPTION
    这一条守的是「点了开始、看到没能启动、声音却没了」那种最让人以为程序坏了的情形。

    做法：把 DRAGONBUTLER_BGI_EXE 指到一个不存在的路径，静音与关屏两个开关都打开，
    在真实界面上点「开始跑」，然后量三件事：
      1. 开跑前记下的音量，点完之后回到原样；
      2. 静音/关屏的现场文件（mute-guard.json / screen-guard.json）没有残留；
      3. 界面上写着没能开起来的原因，而且横条已经收起。

    脚本自己用 COM 读系统音量，不经被测程序——否则观测手段本身会改被观测的东西。
#>
[CmdletBinding()]
param(
    [string]$Tag = "failpath"
)

$ErrorActionPreference = 'Stop'

# 公共件（m2-realtest-lib.ps1）里的函数直接读这几个全局量，所以必须先备好再接进去。
# 其中 $app 是<b>管家的 exe 路径</b>，不是进程对象——这一轮踩过一次：拿它存进程，
# 结果 Start-App 拿到 null，报的错是「Cannot bind argument to parameter 'Path'」，
# 看起来像路径写错，其实是变量被自己覆盖了。进程对象改用 $proc。
$root = Split-Path -Parent $PSScriptRoot
$app = Join-Path $root 'src\DragonButler.App\bin\Release\net8.0-windows\DragonButler.App.exe'
if (-not (Test-Path $app)) { throw ("缺少 " + $app) }

# 这一轮的主角不是一条龙，是一个不存在的路径。绝不碰真实 BetterGI。
$bgiExe = 'C:\__dragonbutler_no_such_dir__\NotHere.exe'
$bgiConfig = ''

$settings = Join-Path $env:TEMP ("dragon-m22-failpath-" + [Guid]::NewGuid().ToString('N').Substring(0, 7) + ".json")
$outDir = Join-Path $env:TEMP 'dragon-butler-v2\m22-failpath'
New-Item -ItemType Directory -Force -Path $outDir | Out-Null
$timeline = Join-Path $outDir ("timeline-" + $Tag + ".jsonl")
if (Test-Path $timeline) { Remove-Item $timeline -Force }
$script:failures = New-Object System.Collections.ArrayList

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, System.Windows.Forms
if (-not ('RTWin' -as [type])) {
    Add-Type -Language CSharp -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public static class RTWin {
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
}
"@
}

. (Join-Path $PSScriptRoot 'm2-realtest-lib.ps1')

# ---- 自己读音量：和 R4 取证脚本同一套 COM 接口 ----
Add-Type -AssemblyName System.Core
if (-not ('R4Audio' -as [type])) {
    Add-Type -Language CSharp -TypeDefinition @'
using System;
using System.Runtime.InteropServices;

[ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
public class MMDeviceEnumeratorComObject { }

[ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IMMDeviceEnumerator
{
    int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
    int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
}

[ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IMMDevice
{
    int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, out IntPtr iface);
}

[ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IAudioEndpointVolume
{
    int RegisterControlChangeNotify(IntPtr n);
    int UnregisterControlChangeNotify(IntPtr n);
    int GetChannelCount(out uint count);
    int SetMasterVolumeLevel(float level, Guid ctx);
    int SetMasterVolumeLevelScalar(float level, Guid ctx);
    int GetMasterVolumeLevel(out float level);
    int GetMasterVolumeLevelScalar(out float level);
    int SetChannelVolumeLevel(uint ch, float level, Guid ctx);
    int SetChannelVolumeLevelScalar(uint ch, float level, Guid ctx);
    int GetChannelVolumeLevel(uint ch, out float level);
    int GetChannelVolumeLevelScalar(uint ch, out float level);
    int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, Guid ctx);
    int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
}

public static class R4Audio
{
    public static IAudioEndpointVolume Volume()
    {
        var enumerator = (IMMDeviceEnumerator)Activator.CreateInstance(typeof(MMDeviceEnumeratorComObject));
        IMMDevice device;
        enumerator.GetDefaultAudioEndpoint(0, 1, out device);
        Guid iid = typeof(IAudioEndpointVolume).GUID;
        IntPtr ptr;
        device.Activate(ref iid, 1, IntPtr.Zero, out ptr);
        return (IAudioEndpointVolume)Marshal.GetObjectForIUnknown(ptr);
    }

    public static bool IsMuted()
    {
        bool muted;
        Volume().GetMute(out muted);
        return muted;
    }

    public static int Percent()
    {
        float level;
        Volume().GetMasterVolumeLevelScalar(out level);
        return (int)Math.Round(level * 100, MidpointRounding.AwayFromZero);
    }
}
'@
}

function Toggle-State($el) {
    if (-not $el) { return 'Missing' }
    $pat = $null
    if (-not $el.TryGetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern, [ref]$pat)) { return 'NoToggle' }
    return [string]$pat.Current.ToggleState
}

function Measure-Sound([string]$note) {
    $muted = $false; $pct = -1
    try { $muted = [R4Audio]::IsMuted(); $pct = [R4Audio]::Percent() } catch { }
    Note $note ([ordered]@{ muted = $muted; percent = $pct })
    return [ordered]@{ muted = $muted; percent = $pct }
}

function Get-GuardPath([string]$name) {
    return (Join-Path $env:LOCALAPPDATA ("DragonButler\v2\" + $name))
}

Check '开测前没有残留的管家进程' ((Proc-Count 'DragonButler.App') -eq 0) ("count=" + (Proc-Count 'DragonButler.App'))
Check '开测前没有残留的 BetterGI' ((Proc-Count 'BetterGI') -eq 0) ("count=" + (Proc-Count 'BetterGI'))

# 静音与关屏都打开；定时不开。定时关了才不会被别的触发搅进来。
$obj = [ordered]@{
    Mode                 = 'Efficiency'
    NoProgressMinutes    = 10
    ScheduleEnabled      = $false
    ScheduleTime         = '02:00'
    AutoStartEnabled     = $false
    ShutdownEnabled      = $false
    ShutdownOnManualStop = $false
    ShutdownSeconds      = 60
    MuteEnabled          = $true
    ScreenOffEnabled     = $true
}
[System.IO.File]::WriteAllText($settings, ($obj | ConvertTo-Json -Depth 8), (New-Object System.Text.UTF8Encoding($false)))

$before = Measure-Sound '开跑前'
Check '开跑前有声音' ((-not $before.muted) -and ($before.percent -gt 0)) ("percent=" + $before.percent)

$proc = $null
try {
    $proc = Start-App $settings
    Start-Sleep -Milliseconds 2600
    $launcher = Find-WindowByPid $proc.Id '一条龙管家'
    if (-not $launcher) { throw '启动器没有出现' }
    Open-Dragon $launcher

    $feature = $null
    for ($i = 0; $i -lt 30; $i++) {
        $feature = Find-WindowByPid $proc.Id '一条龙'
        if ($feature) { break }
        Start-Sleep -Milliseconds 300
    }
    if (-not $feature) { throw '功能窗没有出现' }

    Check '静音开关是开着的' ((Toggle-State (Find-ById $feature 'Mute_Enabled')) -eq 'On')
    Check '关屏开关是开着的' ((Toggle-State (Find-ById $feature 'Screen_Enabled')) -eq 'On')

    Shot-Window $feature ($Tag + '-01-before-start')

    $start = Find-ById $feature 'Bgi_Start'
    if (-not $start) { throw '找不到「开始跑」' }
    Invoke-El $start

    # 等它把“没能启动”落下来。路径不存在时 Process.Start 失败得很快。
    $text = ''
    for ($i = 0; $i -lt 40; $i++) {
        Start-Sleep -Milliseconds 500
        $text = (All-Text $feature) -join ' '
        if ($text -match '没能开起来|没能启动|启动失败|不存在|找不到') { break }
    }

    Start-Sleep -Milliseconds 800
    Shot-Window $feature ($Tag + '-02-after-start')

    Check '界面上说清没能开起来' ($text -match '没能开起来|没能启动|启动失败|不存在|找不到') ($text.Substring(0, [Math]::Min(160, $text.Length)))
    Check '没有真的拉起 BetterGI' ((Proc-Count 'BetterGI') -eq 0) ("count=" + (Proc-Count 'BetterGI'))

    $after = Measure-Sound '点完之后'
    Check '声音回到开跑前那档' (($after.percent -eq $before.percent) -and ($after.muted -eq $before.muted)) ("before=" + $before.percent + " after=" + $after.percent + " muted=" + $after.muted)

    $muteGuard = Get-GuardPath 'mute-guard.json'
    $screenGuard = Get-GuardPath 'screen-guard.json'
    Check '静音的现场文件没留下' (-not (Test-Path $muteGuard)) $muteGuard
    Check '关屏的现场文件没留下' (-not (Test-Path $screenGuard)) $screenGuard

    # 横条收起 = 界面上不再声称「声音是管家关的」。
    Check '静音横条已经收起' ((Find-ById $feature 'Mute_ActiveText' 3) -eq $null)
    Check '关屏横条已经收起' ((Find-ById $feature 'Screen_ActiveText' 3) -eq $null)

    # 读文字要用 Text-Of：Find-ById 给的是原生 UIA 元素，它的 .Name 取不到 TextBlock 的内容
    # （第一版就是在这里读到空串，而截图里那一行明明写着「已恢复到开跑前音量（40%）」）。
    $muteNote = Text-Of $feature 'Mute_LastNote'
    Note '静音留痕那一行' ([ordered]@{ text = $muteNote })
    Check '静音那一行说明了声音已经还回来' ($muteNote -match '已恢复') $muteNote
}
finally {
    if ($proc) { Stop-App $proc }
    Start-Sleep -Milliseconds 600
    Clear-Leftovers $Tag

    # 无论成败都把声音还回开跑前那档：测试机不能因为一次失败留在静音。
    try {
        $vol = [R4Audio]::Volume()
        $guid = [Guid]::Empty
        $vol.SetMute($false, $guid)
        if ($before -and $before.percent -gt 0) { $vol.SetMasterVolumeLevelScalar([float]($before.percent / 100.0), $guid) }
    } catch { }

    Note '结束后' ([ordered]@{ muted = [R4Audio]::IsMuted(); percent = [R4Audio]::Percent() })
}

Write-Host ''
Write-Host ("证据目录：" + $outDir)
if ($script:failures.Count -gt 0) {
    Write-Host ("失败条数：" + $script:failures.Count)
    exit 1
}
Write-Host '全部通过'
exit 0
