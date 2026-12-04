#Requires -Version 5.1
<#
.SYNOPSIS
    R4 静音的真机取证：五条路径逐条跑一遍，每一步都把实测音量落盘。

.DESCRIPTION
    这个脚本存在的理由：静音这一档的错法全都是「界面看着对、声音其实没关」或者
    「关了之后没恢复」。单元测试碰不到系统音量，界面测试更碰不到——它们看到的是
    文案。只有真跑一趟、真读一次系统音量，才知道做没做到。

    五条路径：
      A  开跑前 35% → 跑一趟 → 结束回到 35%
      B  开跑前就是静音 → 跑一趟 → 结束还是静音（不许替用户打开）
      C  跑到一半手动停 → 立刻恢复，不等那趟自己结束
      D  静音中把管家强杀 → 看门狗把它恢复回来
      E  开关关着 → 全程一次都不碰声音

    证据写在 %LOCALAPPDATA%\DragonButler\v2\r4-evidence\：
    timeline.jsonl（每一步的实测值）+ 截图。

.PARAMETER Only
    只跑某几条，例如 -Only A,C。不给就全跑。

.PARAMETER WaitMinutes
    等一条龙跑完的上限，默认 20 分钟。

.PARAMETER Exe
    指定要跑的 exe，不给就取最新构建的那个。
#>
param(
    [string[]]$Only = @('A', 'B', 'C', 'D', 'E'),
    [int]$WaitMinutes = 20,
    [string]$Exe = ""
)

$ErrorActionPreference = 'Stop'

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
    try { if ($shell -and $shell.Process -and -not $shell.Process.HasExited) { $shell.Process.Kill() } } catch { }
    Get-Process -Name 'DragonButler.App' -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Sleep -Milliseconds 500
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

# ---------- 准备 ----------
if (-not $Exe) {
    $Exe = (Get-ChildItem 'src\DragonButler.App\bin\Release' -Recurse -Filter 'DragonButler.App.exe' |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1).FullName
}
$script:Exe = $Exe
Note ('要跑的 exe：' + $Exe)
# -File 传参时 -Only A,B 会整串塞进一个元素，先拆开。
$Only = @($Only | ForEach-Object { $_ -split ',' } | Where-Object { $_ } | ForEach-Object { $_.Trim().ToUpperInvariant() })
Note ('跑哪几条：' + ($Only -join ','))

# 每条路径都从「开关开着」这个出厂状态起跑。上一条 E 会故意把它关掉，
# 不复位的话后面每一条都会读到「没静音」——那是夹具污染，不是代码问题。
$settingsPath = Join-Path $env:LOCALAPPDATA 'DragonButler\v2\shell.json'
function Reset-MuteSwitch() {
    if (-not (Test-Path $settingsPath)) { return }
    $raw = [System.IO.File]::ReadAllText($settingsPath, (New-Object System.Text.UTF8Encoding($false)))
    try { $obj = $raw | ConvertFrom-Json } catch { return }
    if ($obj.MuteEnabled -eq $true) { return }
    $obj.MuteEnabled = $true
    $json = $obj | ConvertTo-Json -Depth 6
    [System.IO.File]::WriteAllText($settingsPath, $json, (New-Object System.Text.UTF8Encoding($false)))
    Note '已把静音开关复位成开（上一条把它关掉了）'
}
Reset-MuteSwitch
$startSound = Sound
Note ('脚本开始时的声音：' + $startSound.Text + '（mute=' + $startSound.Muted + '，原始=' + $startSound.Volume.ToString('0.###') + '）')

try {
    # ==========================================================================
    # A  开跑前 35% → 跑一趟 → 结束回到 35%
    # ==========================================================================
    if ($Only -contains 'A') {
        Note '========== A 有声音的一趟：35% → 静音 → 回到 35% =========='
        Set-Sound 35 $false | Out-Null

        $shell = Start-Butler
        try {
            $dragon = $shell.Dragon
            Shot 'a-armed' | Out-Null
            Start-Run $dragon | Out-Null

            Start-Sleep -Seconds 3
            $during = Sound
            Note ('跑起来了，声音现在是：' + $during.Text)
            Shot 'a-running' | Out-Null
            Check 'A/跑起来就静音' $during.Muted ('实测 ' + $during.Text)

            $bar = Find-OrNull $dragon 'Mute_ActiveText'
            Note ('横条：' + (Text-Of $bar))
            Shot 'a-bar' | Out-Null

            Wait-Run $dragon | Out-Null
            Start-Sleep -Seconds 2

            $after = Sound
            Note ('结束后声音：' + $after.Text + '（mute=' + $after.Muted + '，原始=' + $after.Volume.ToString('0.###') + '）')
            Shot 'a-after' | Out-Null

            Check 'A/结束后不再静音' (-not $after.Muted) ('实测 ' + $after.Text)
            Check 'A/音量回到 35%' ($after.Percent -eq 35) ('实测 ' + $after.Percent + '%')
        } finally {
            Stop-Butler $shell
        }
    }

    # ==========================================================================
    # B  开跑前就是静音 → 结束还是静音
    # ==========================================================================
    if ($Only -contains 'B') {
        Note '========== B 本来就静音的人：结束之后不许替他打开 =========='
        Set-Sound 35 $true | Out-Null

        $shell = Start-Butler
        try {
            $dragon = $shell.Dragon
            Shot 'b-armed' | Out-Null
            Start-Run $dragon | Out-Null
            Start-Sleep -Seconds 2
            Wait-Run $dragon | Out-Null
            Start-Sleep -Seconds 2

            $after = Sound
            Note ('结束后声音：' + $after.Text + '（mute=' + $after.Muted + '）')
            Shot 'b-after' | Out-Null
            Check 'B/本来就静音_结束后仍然静音' $after.Muted ('实测 ' + $after.Text)
            Check 'B/音量没被改动' ($after.Percent -eq 35) ('实测 ' + $after.Percent + '%')
        } finally {
            Stop-Butler $shell
            Set-Sound 35 $false | Out-Null
        }
    }

    # ==========================================================================
    # C  跑到一半手动停 → 立刻恢复
    # ==========================================================================
    if ($Only -contains 'C') {
        Note '========== C 手动停：不等那趟自己结束，立刻恢复 =========='
        Set-Sound 40 $false | Out-Null

        $shell = Start-Butler
        try {
            $dragon = $shell.Dragon
            Start-Run $dragon | Out-Null
            Start-Sleep -Seconds 3

            $during = Sound
            Check 'C/跑起来就静音' $during.Muted ('实测 ' + $during.Text)

            Invoke-El (Find-ById $dragon 'Bgi_Stop')
            Note '已点「停下」'

            # 给恢复留三秒：停下的链路要杀进程、判状态、再恢复声音。
            $sw = [System.Diagnostics.Stopwatch]::StartNew()
            $restored = $false
            while ($sw.Elapsed.TotalSeconds -lt 15) {
                Start-Sleep -Milliseconds 500
                $s = Sound
                if (-not $s.Muted) { $restored = $true; break }
            }
            $after = Sound
            Note ('停下之后声音：' + $after.Text + '（用时 ' + [int]$sw.Elapsed.TotalSeconds + ' 秒）')
            Shot 'c-after-stop' | Out-Null
            Check 'C/手动停立刻恢复' $restored ('实测 ' + $after.Text)
            Check 'C/音量回到 40%' ($after.Percent -eq 40) ('实测 ' + $after.Percent + '%')
        } finally {
            Stop-Butler $shell
        }
    }

    # ==========================================================================
    # D  静音中把管家强杀 → 看门狗恢复
    # ==========================================================================
    if ($Only -contains 'D') {
        Note '========== D 强杀管家：看门狗照现场恢复 =========='
        Set-Sound 45 $false | Out-Null

        $shell = Start-Butler
        try {
            $dragon = $shell.Dragon
            Start-Run $dragon | Out-Null
            Start-Sleep -Seconds 3

            $during = Sound
            Check 'D/跑起来就静音' $during.Muted ('实测 ' + $during.Text)
            Note ('杀之前声音：' + $during.Text)
            Shot 'd-running' | Out-Null

            # 强杀：不给它走 ExitButton_Click、不给它走 OnRunEnded。
            # 这一下之后唯一还知道「开跑前是 45%」的就是落盘那份现场。
            $pid2 = $shell.Process.Id
            Note ('强杀管家 pid=' + $pid2)
            Stop-Process -Id $pid2 -Force
            Note '已强杀'

            $sw = [System.Diagnostics.Stopwatch]::StartNew()
            $restored = $false
            while ($sw.Elapsed.TotalSeconds -lt 40) {
                Start-Sleep -Milliseconds 700
                $s = Sound
                if (-not $s.Muted) { $restored = $true; break }
            }
            $after = Sound
            Note ('强杀之后声音：' + $after.Text + '（用时 ' + [int]$sw.Elapsed.TotalSeconds + ' 秒）')
            Shot 'd-after-kill' | Out-Null
            Check 'D/看门狗恢复了声音' $restored ('实测 ' + $after.Text)
            Check 'D/音量回到 45%' ($after.Percent -eq 45) ('实测 ' + $after.Percent + '%')

            # 现场文件该被删掉：留着会让下次启动误以为还在静音。
            $statePath = Join-Path $env:LOCALAPPDATA 'DragonButler\v2\mute-guard.json'
            Check 'D/看门狗把现场清掉了' (-not (Test-Path $statePath)) $statePath
            Check 'D/看门狗自己退出了' (@(Get-Process -Name 'DragonButler.App' -ErrorAction SilentlyContinue).Count -eq 0) '不该留下常驻进程'
        } finally {
            Stop-Butler $shell
        }
    }

    # ==========================================================================
    # E  开关关着 → 全程不碰
    # ==========================================================================
    if ($Only -contains 'E') {
        Note '========== E 开关关着：全程一次都不许碰声音 =========='
        Set-Sound 50 $false | Out-Null

        $shell = Start-Butler
        try {
            $dragon = $shell.Dragon
            $toggle = Find-ById $dragon 'Mute_Enabled'
            $state = $toggle.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState
            Note ('静音开关 = ' + $state)
            if ($state -ne 'Off') { Invoke-El $toggle; Note '已把它关掉' }
            Start-Sleep -Milliseconds 800

            Shot 'e-armed' | Out-Null
            Start-Run $dragon | Out-Null
            Start-Sleep -Seconds 3

            $during = Sound
            Note ('跑起来了，声音现在是：' + $during.Text)
            Check 'E/开关关着时不静音' (-not $during.Muted) ('实测 ' + $during.Text)
            Check 'E/音量还是 50%' ($during.Percent -eq 50) ('实测 ' + $during.Percent + '%')

            Invoke-El (Find-ById $dragon 'Bgi_Stop')
            Note '已点「停下」'
            Start-Sleep -Seconds 4

            $after = Sound
            Note ('停下之后声音：' + $after.Text)
            Check 'E/全程没碰过声音' ((-not $after.Muted) -and ($after.Percent -eq 50)) ('实测 ' + $after.Text)
        } finally {
            Stop-Butler $shell
            # 开关复位成出厂默认（开着）。不能在这时候去点那个勾——窗已经被关掉了，
            # 拿一个死窗口的 TogglePattern 只会抛异常。程序停了，直接改设置文件更稳。
            Reset-MuteSwitch
        }
    }
} finally {
    Get-Process -Name 'DragonButler.App' -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Sleep -Milliseconds 500
    $endSound = Sound
    Note ('脚本结束时的声音：' + $endSound.Text + '（mute=' + $endSound.Muted + '）')
    Note ('失败条数：' + $script:Failures.Count)
    if ($script:Failures.Count -gt 0) { Note ('失败项：' + ($script:Failures -join '、')) }
    Note ('证据目录：' + $script:Evidence)
}

if ($script:Failures.Count -gt 0) { exit 1 }
exit 0
