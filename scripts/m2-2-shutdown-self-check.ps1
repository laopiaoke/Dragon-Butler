<#
.SYNOPSIS
    v2 / M2-2 真机取证：真实一条龙跑完之后，关机由<b>规则表</b>决定，倒计时能取消，取消之后电脑还在。

.DESCRIPTION
    这一条验的是「统一裁决点」在真实链路上的样子：
      1. 一条龙真的跑完（日志出现完成锚点，判定链给出「已完成」）；
      2. 关机规则开着 → 界面上真的出现倒计时，而且写着「秒后关机」；
      3. 点取消 → 倒计时收起、记录里写明「用户取消」；
      4. 取消之后系统里没有待执行的关机（再用 shutdown /a 探一次，报「没有关机计划」）；
      5. 声音回到开跑前那档，静音现场文件没留下。

    关屏这一项<b>故意关着</b>：显示器一黑，截图全是黑的，出了岔子也看不清界面。
    「跑完先亮屏」那一步的顺序由 m2-2-failpath 与单测守着，这里不重复。
#>
[CmdletBinding()]
param(
    [int]$WaitSeconds = 900,
    [string]$Tag = "shutdown"
)

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$app = Join-Path $root 'src\DragonButler.App\bin\Release\net8.0-windows\DragonButler.App.exe'
if (-not (Test-Path $app)) { throw ("缺少 " + $app) }

$bgiExe = 'C:\APP\BetterGI\BetterGI.exe'
$bgiConfig = '默认配置'
if (-not (Test-Path $bgiExe)) { throw ("缺少 " + $bgiExe) }

$settings = Join-Path $env:TEMP ("dragon-m22-shutdown-" + [Guid]::NewGuid().ToString('N').Substring(0, 7) + ".json")
$outDir = Join-Path $env:TEMP 'dragon-butler-v2\m22-shutdown'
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
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
}
"@
}

. (Join-Path $PSScriptRoot 'm2-realtest-lib.ps1')

# ---- 自己读音量（不经被测程序） ----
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

    public static bool IsMuted() { bool m; Volume().GetMute(out m); return m; }

    public static int Percent()
    {
        float level;
        Volume().GetMasterVolumeLevelScalar(out level);
        return (int)Math.Round(level * 100, MidpointRounding.AwayFromZero);
    }
}
'@
}

# 跑一条龙期间绝对不能碰窗口的 z 序和焦点。
# 真机踩过一次：用 Shot-Window（SetWindowPos TOPMOST）截图之后，BetterGI 的日志
# 从那一秒起一直在写「当前获取焦点的窗口为: DragonButler.App，不是原神，暂停」——
# 游戏拿不到前台，整趟就停在那儿，等 15 分钟也等不到完成锚点。
# 所以运行期间只用 PrintWindow 把窗口内容画出来：不移动、不置顶、不抢焦点。
function Shot-Passive($element, [string]$name) {
    $hwnd = [IntPtr]$element.Current.NativeWindowHandle
    $r = New-Object RTWin+RECT
    if (-not [RTWin]::GetWindowRect($hwnd, [ref]$r)) { return }
    $w = $r.Right - $r.Left
    $h = $r.Bottom - $r.Top
    if ($w -le 0 -or $h -le 0) { return }
    $bmp = New-Object System.Drawing.Bitmap($w, $h)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $hdc = $g.GetHdc()
    try {
        # PW_RENDERFULLCONTENT = 2：WPF 用 DirectX 合成，不带这个标志会被画成空白。
        [void][RTWin]::PrintWindow($hwnd, $hdc, 2)
    }
    finally { $g.ReleaseHdc($hdc) }
    $g.Dispose()
    $stamp = (Get-Date).ToString('HHmmss')
    $path = Join-Path $outDir ($stamp + '-' + $name + '.png')
    $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    Write-Host ("  " + $path)
}

# Find-ById 给回来的是原生 AutomationElement，没有 FlaUI 那层 AsCheckBox()。
# 复选框的当前状态只能自己问 TogglePattern。
function Toggle-State($element) {
    if (-not $element) { return 'Missing' }
    $pattern = $null
    if ($element.TryGetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern, [ref]$pattern)) {
        return [string]$pattern.Current.ToggleState
    }
    return 'Missing'
}

function Measure-Sound([string]$what) {
    $muted = $false; $pct = -1
    try { $muted = [R4Audio]::IsMuted(); $pct = [R4Audio]::Percent() } catch { }
    Note $what ([ordered]@{ muted = $muted; percent = $pct })
    return [ordered]@{ muted = $muted; percent = $pct }
}

# 探一次「系统里有没有待执行的关机」。没有的时候 shutdown /a 会返回 1116，
# 有的话返回 0 并且真的把它取消掉——两种结果都算安全，这里只用来取证。
function Test-ShutdownPending() {
    $psi = New-Object System.Diagnostics.ProcessStartInfo('shutdown', '/a')
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $p = [System.Diagnostics.Process]::Start($psi)
    [void]$p.WaitForExit(5000)
    return [ordered]@{ exit = $p.ExitCode; pending = ($p.ExitCode -eq 0) }
}

Check '开测前没有残留的管家进程' ((Proc-Count 'DragonButler.App') -eq 0) ("count=" + (Proc-Count 'DragonButler.App'))
Check '开测前没有残留的 BetterGI' ((Proc-Count 'BetterGI') -eq 0) ("count=" + (Proc-Count 'BetterGI'))

$leftover = Test-ShutdownPending
Check '开测前系统里没有待执行的关机' (-not $leftover.pending) ("exit=" + $leftover.exit)

# 关机秒数用 600（产品允许的上限）：真的挂倒计时，但留足十年来取消的时间。
$obj = [ordered]@{
    Mode                 = 'Efficiency'
    NoProgressMinutes    = 10
    ScheduleEnabled      = $false
    ScheduleTime         = '02:00'
    AutoStartEnabled     = $false
    ShutdownEnabled      = $true
    ShutdownOnManualStop = $false
    ShutdownSeconds      = 600
    MuteEnabled          = $true
    ScreenOffEnabled     = $false
}
[System.IO.File]::WriteAllText($settings, ($obj | ConvertTo-Json -Depth 8), (New-Object System.Text.UTF8Encoding($false)))

$before = Measure-Sound '开跑前'
# 这里不能要求「开跑前一定是响着的」：用户可能本来就静着音，测试机上一轮也可能留下静音。
# 能验证的是「开跑前的状态被如实记下来」，结尾再拿它比对是否原样还回去。
Check '开跑前的状态记下来了' ($before.percent -ge 0) ("muted=" + $before.muted + " percent=" + $before.percent)

$logPath = Join-Path (Split-Path -Parent $bgiExe) ('log\better-genshin-impact' + (Get-Date).ToString('yyyyMMdd') + '.log')
$logBefore = 0
if (Test-Path $logPath) { $logBefore = (Get-Item $logPath).Length }
Note 'BGI 日志基线' ([ordered]@{ path = $logPath; bytes = $logBefore })

$proc = $null
try {
    $proc = Start-App $settings
    Start-Sleep -Milliseconds 2600
    $launcher = Find-WindowByPid $proc.Id '一条龙管家'
    if (-not $launcher) { throw '启动器没有出现' }
    Open-Dragon $launcher
    $feature = Find-WindowByPid $proc.Id '一条龙'
    if (-not $feature) { throw '功能窗没有出现' }

    Check '关机开关是开着的' ((Toggle-State (Find-ById $feature 'Shutdown_Enabled')) -eq 'On')
    Shot-Window $feature ($Tag + '-01-armed')

    $start = Find-ById $feature 'Bgi_Start'
    if (-not $start) { throw '找不到「开始跑」' }
    Invoke-El $start
    Start-Sleep -Milliseconds 1200
    Check '点了开始之后 BetterGI 起来了' ((Proc-Count 'BetterGI') -gt 0) ("count=" + (Proc-Count 'BetterGI'))

    # BetterGI 只在原神处于前台时才干活：它的日志里会一直写
    # 「当前获取焦点的窗口为: XXX，不是原神，暂停」。
    # 用户本人跑的时候手就在游戏上，所以测试也得把前台交给游戏，而不是让脚本窗口占着。
    $game = $null
    for ($i = 0; $i -lt 120; $i++) {
        Start-Sleep -Milliseconds 700
        $game = Get-Process -Name 'YuanShen' -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowHandle -ne 0 } | Select-Object -First 1
        if ($game) { break }
    }
    if ($game) {
        [void][RTWin]::SetForegroundWindow([IntPtr]$game.MainWindowHandle)
        Note '把前台交给了原神' ([ordered]@{ pid = $game.Id })
    }
    else { Note '没等到原神窗口，前台交不出去' @{} }

    Note '静音已生效' ([ordered]@{ muted = [R4Audio]::IsMuted() })
    Shot-Passive $feature ($Tag + '-02-running')

    # 等这一趟真的跑完：日志出现完成锚点。
    #
    # 这里必须盯「日志目录」而不是某一个文件：BGI 的日志按日期命名
    # （better-genshin-impact<yyyyMMdd>.log），跨过零点它会另开一个文件。
    # 只盯一个路径的话，零点之后那个文件的长度永远不再变，看上去就像
    # 「一条龙再也没跑完」——真机上就这么白等过一整轮。
    $logDir = Split-Path -Parent $logPath
    $offsets = @{}
    # 先把已经存在的日志都记成「已经读过」，否则会把今天更早几趟的锚点当成这一趟的。
    foreach ($file in Get-ChildItem -LiteralPath $logDir -Filter 'better-genshin-impact*.log' -ErrorAction SilentlyContinue) {
        $offsets[$file.Name] = [long]$file.Length
    }
    $t0 = Get-Date
    $deadline = $t0.AddSeconds($WaitSeconds)
    $seenAnchor = $false
    while ((Get-Date) -lt $deadline) {
        Start-Sleep -Milliseconds 1000
        $chunk = ''
        foreach ($file in Get-ChildItem -LiteralPath $logDir -Filter 'better-genshin-impact*.log' -ErrorAction SilentlyContinue) {
            $key = $file.Name
            if (-not $offsets.ContainsKey($key)) { $offsets[$key] = [long]0 }
            $lenNow = $file.Length
            if ($lenNow -le $offsets[$key]) { continue }
            $fs = [System.IO.File]::Open($file.FullName, 'Open', 'Read', 'ReadWrite')
            try {
                [void]$fs.Seek($offsets[$key], 'Begin')
                $buf = New-Object byte[] ($fs.Length - $offsets[$key])
                [void]$fs.Read($buf, 0, $buf.Length)
                $chunk += [System.Text.Encoding]::UTF8.GetString($buf)
            }
            finally { $fs.Dispose() }
            $offsets[$key] = $lenNow
            if ($chunk -match '一条龙和配置组任务结束') { break }
        }
        if ($chunk -match '一条龙和配置组任务结束') { $seenAnchor = $true; break }
    }
    Check '一条龙真的跑完了（日志出现完成锚点）' $seenAnchor ("elapsed=" + [int]((Get-Date) - $t0).TotalSeconds)

    # 判定链落定 → 规则引擎 → 倒计时。给它一点时间走完这一跳。
    $countText = ''
    $cancel = $null
    for ($i = 0; $i -lt 60; $i++) {
        Start-Sleep -Milliseconds 700
        $countText = Text-Of $feature 'Shutdown_CountdownText'
        if ($countText -ne '') { $cancel = Find-ById $feature 'Shutdown_Cancel' 3; break }
    }
    Note '倒计时那一行' ([ordered]@{ text = $countText })
    Check '跑完之后真的挂上了倒计时' ($countText -ne '') $countText
    Check '倒计时写的是「秒后关机」' ($countText -match '秒后关机') $countText

    # 倒计时期间系统里<b>不该</b>有关机计划：真正的 shutdown /s /t 0 是在我们自己
    # 的倒计时走完那一刻才发的（SystemShutdown.Runner）。如果这会儿系统就已经排上了，
    # 说明有两个倒计时，取消时还得两边撤——那正是代码注释里刻意避开的设计。
    $pending = Test-ShutdownPending
    Note '倒计时期间系统里的关机计划' ([ordered]@{ exit = $pending.exit; pending = $pending.pending })
    Check '倒计时期间没有第二个倒计时（系统里还没排）' (-not $pending.pending) ("exit=" + $pending.exit)

    Shot-Passive $feature ($Tag + '-03-countdown')

    if ($cancel) {
        Invoke-El $cancel
        Start-Sleep -Milliseconds 1200
    }

    $afterCancel = Text-Of $feature 'Shutdown_CountdownText'
    Check '点了取消之后倒计时收起' ($afterCancel -eq '') $afterCancel

    $stillPending = Test-ShutdownPending
    Note '取消之后系统里的关机计划' ([ordered]@{ exit = $stillPending.exit; pending = $stillPending.pending })
    Check '取消之后电脑不会关机' (-not $stillPending.pending) ("exit=" + $stillPending.exit)

    $note = Text-Of $feature 'Shutdown_LastNote'
    Note '关机那一行的留痕' ([ordered]@{ text = $note })
    Check '界面上写明这次取消了' ($note -match '取消') $note

    $shutdownLog = Join-Path $env:LOCALAPPDATA 'DragonButler\v2\shutdown.log'
    $logText = ''
    if (Test-Path $shutdownLog) { $logText = [System.IO.File]::ReadAllText($shutdownLog) }
    Check '磁盘上留下了「用户取消」这一笔' ($logText -match '用户取消') ''
    Shot-Passive $feature ($Tag + '-04-cancelled')

    $after = Measure-Sound '取消之后'
    Check '声音回到开跑前那档' (($after.muted -eq $before.muted) -and ($after.percent -eq $before.percent)) ("before=" + $before.percent + " after=" + $after.percent + " muted=" + $after.muted)

    $muteGuard = Join-Path $env:LOCALAPPDATA 'DragonButler\v2\mute-guard.json'
    Check '静音的现场文件没留下' (-not (Test-Path $muteGuard)) $muteGuard
}
finally {
    if ($proc) { Stop-App $proc }
    Start-Sleep -Milliseconds 700
    Clear-Leftovers $Tag

    # 兜底：万一取消那一步没做成，这里必须把关机计划撤掉，测试机不能被关。
    $safe = Test-ShutdownPending
    if ($safe.pending) { Note '兜底：在 finally 里撤掉了关机计划' ([ordered]@{ exit = $safe.exit }) }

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
    $script:failures | ForEach-Object { Write-Host ("  - " + $_) }
    exit 1
}
Write-Host '全部通过'
exit 0
