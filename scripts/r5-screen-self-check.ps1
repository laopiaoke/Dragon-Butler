#Requires -Version 5.1
<#
.SYNOPSIS
    R5 真机取证：一条龙运行时关屏、结束后亮屏，五条路径逐条跑。

.DESCRIPTION
    对着已经编译好的 DragonButler.App.exe 真启动、真点、真看显示器电源状态。
    显示器状态从 Windows 的 GUID_CONSOLE_DISPLAY_STATE 通知里读，
    不是靠截图猜——黑屏时截图本来就分辨不出来。

    五条路径：
      A 开跑 → 屏幕真黑 → 跑完 → 自动亮
      B 黑屏中动鼠标 → 立刻亮，一条龙不被打断
      C 运行中点「停下」 → 屏幕立刻亮
      D 运行中强杀管家 → 看门狗救亮
      E 开关关着 → 全程不碰屏幕

    用法：
      powershell -File scripts\r5-screen-self-check.ps1
      powershell -File scripts\r5-screen-self-check.ps1 -Only B,C,D -WaitMinutes 12
#>
param(
    [string[]]$Only = @(),
    [int]$WaitMinutes = 20,
    [string]$Exe = ""
)

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)

$script:WaitMinutes = $WaitMinutes

# r4 那套库已经把关窗口、找控件、点按钮、等状态全做好了，r5 只补关屏相关的。
. (Join-Path $PSScriptRoot 'r4-mute-lib.ps1')
. (Join-Path $PSScriptRoot 'r5-screen-lib.ps1')

if (-not $Exe) {
    $candidate = Join-Path (Split-Path $PSScriptRoot -Parent) 'src\DragonButler.App\bin\Release\net8.0-windows\DragonButler.App.exe'
    if (-not (Test-Path $candidate)) { throw ('没找到 exe：' + $candidate) }
    $Exe = $candidate
}
$script:Exe = (Resolve-Path $Exe).Path
Note ('被测程序：' + $script:Exe)

# -Only 'B,C,D' 传进来是一整个字符串，得自己拆。
$Only = @($Only | ForEach-Object { $_ -split ',' } | Where-Object { $_ } | ForEach-Object { $_.Trim().ToUpperInvariant() })
function Want([string]$name) {
    if ($Only.Count -eq 0) { return $true }
    return ($Only -contains $name)
}

# ---------- 替身：一个只会睡一会儿的假 BGI ----------
# 不去真跑一条龙：本机游戏没开，BGI 会一直等进场，量不到「运行时屏幕是黑的」。
# 但「黑屏会不会影响识图」这件事另有硬证据——见 Probe-CaptureUnchanged。
$stubDir = Join-Path $env:TEMP 'r5-stub'
if (-not (Test-Path $stubDir)) { New-Item -ItemType Directory -Path $stubDir -Force | Out-Null }
$stubExe = Join-Path $stubDir 'R5Stub.exe'

# 替身必须真的写出完成锚点，否则判定机会一直停在「等完成信号」——
# 那不是跑完了，只是我们的假程序没给证据。锚点文字取自 BgiRunPlan.DefaultPattern。
if (-not (Test-Path $stubExe)) {
    Add-Type -TypeDefinition @'
public static class R5StubMain
{
    public static void Main(string[] a)
    {
        string dir = System.IO.Path.Combine(System.AppDomain.CurrentDomain.BaseDirectory, "log");
        System.IO.Directory.CreateDirectory(dir);
        string log = System.IO.Path.Combine(dir, "better-genshin-impact" + System.DateTime.Now.ToString("yyyyMMdd") + ".log");
        Logger.Write(log, "[R5Stub] start");
        for (int i = 0; i < 3; i++)
        {
            System.Threading.Thread.Sleep(5000);
            Logger.Write(log, "[R5Stub] progress " + i);
        }
        Logger.Write(log, "[R5Stub] 一条龙和配置组任务结束");
        System.Threading.Thread.Sleep(800);
        Logger.Write(log, "[R5Stub] done");
    }
}

public static class Logger
{
    public static void Write(string path, string line)
    {
        using (var fs = new System.IO.FileStream(path, System.IO.FileMode.Append, System.IO.FileAccess.Write, System.IO.FileShare.ReadWrite))
        using (var sw = new System.IO.StreamWriter(fs))
        {
            sw.WriteLine(System.DateTime.Now.ToString("HH:mm:ss.fff") + " " + line);
            sw.Flush();
        }
    }
}
'@ -OutputAssembly $stubExe -OutputType ConsoleApplication -Language CSharp
    Note ('造了个替身：' + $stubExe)
}
$env:DRAGONBUTLER_BGI_EXE = $stubExe
Note ('一条龙指向替身：' + $env:DRAGONBUTLER_BGI_EXE)

function Force-DisplayOn {
    try { [void][R5Display]::Wake() } catch { }
    if (-not (Wait-Display 1 5000)) { Note '屏幕没能自动亮回来（可能本来就没关）' }
}

function Read-Bar($dragon) {
    $el = Find-OrNull $dragon 'Screen_ActiveText'
    if (-not $el) { return '' }
    return (Text-Of $el)
}

# 黑屏期间抓屏是否还拿得到同一帧——这是「不影响 BGI 识图」的直接证据。
# BGI 认画面读的就是这一份像素；只要它没变，识图就不受影响。
function Probe-CaptureUnchanged {
    $before = Sample-Screen
    $ok1 = Display-Blank
    $blanked = Wait-Display 0 6000
    Start-Sleep -Milliseconds 700
    $during = Sample-Screen
    Force-DisplayOn
    $back = Wait-Display 1 6000
    Note ('采样 关屏前=' + $before.Avg + '/' + $before.Colors + '  关屏中=' + $during.Avg + '/' + $during.Colors)
    Check '证据/关屏命令发得出去' $ok1
    Check '证据/显示器真的关了' $blanked
    Check '证据/关屏期间抓到的还是同一帧' ($during.Avg -eq $before.Avg -and $during.Colors -eq $before.Colors) `
        ('亮度 ' + $during.Avg + ' 颜色数 ' + $during.Colors)
    Check '证据/命令亮屏能亮回来' $back
}

function Display-Blank {
    return [R5Display]::Blank()
}

# ---------- A：开跑 → 黑 → 跑完 → 自动亮 ----------
function Path-A {
    Note '===== A：开跑后关屏，跑完自动亮 ====='
    Reset-ScreenSwitch
    Force-DisplayOn
    $shell = Start-Butler
    try {
        $state = Start-Run $shell.Dragon
        Note ('进运行态：' + $state)
        $dark = Wait-Display 0 10000
        Check 'A/开跑后屏幕真的黑了' $dark ('当前 ' + (Display-Name ([R5Display]::State)))
        $bar = Read-Bar $shell.Dragon
        Check 'A/界面写着屏幕是管家关的' ($bar -like '*管家关的*') $bar
        [void](R5-Shot 'a-blanked')

        $end = Wait-Run $shell.Dragon
        Check 'A/这一趟正常结束' ($end -like '*已完成*') $end
        $lit = Wait-Display 1 10000
        Check 'A/结束后屏幕自动亮了' $lit
        $bar2 = Read-Bar $shell.Dragon
        Check 'A/结束后横条收起' ([string]::IsNullOrEmpty($bar2)) $bar2
        [void](R5-Shot 'a-after')
    }
    finally { Force-DisplayOn; Stop-Butler $shell }
}

# ---------- B：黑屏中动鼠标 → 亮，且不打断 ----------
function Path-B {
    Note '===== B：黑屏时动一下鼠标 ====='
    Reset-ScreenSwitch
    Force-DisplayOn
    $shell = Start-Butler
    try {
        [void](Start-Run $shell.Dragon)
        Check 'B/先黑下来' (Wait-Display 0 10000)
        [void][R5Display]::Nudge()
        $lit = Wait-Display 1 6000
        Check 'B/动一下鼠标屏幕就亮' $lit
        $state = Text-Of (Find-OrNull $shell.Dragon 'Bgi_StateText')
        Check 'B/一条龙没被打断' ($state -notmatch '已完成|已失败|已停止') $state

        # 横条是跟着运行拍子重画的（一秒左右一拍），不是输入事件直接驱动的。
        # 所以给它几秒，别在系统刚亮屏的那一毫秒就去读界面文案。
        $swBar = [System.Diagnostics.Stopwatch]::StartNew()
        $bar = ''
        while ($swBar.Elapsed.TotalSeconds -lt 6) {
            $bar = Read-Bar $shell.Dragon
            if ($bar -like '*碰亮*') { break }
            Start-Sleep -Milliseconds 300
        }
        Check 'B/界面承认是你碰亮的' ($bar -like '*碰亮*') ($bar + ' / ' + [Math]::Round($swBar.Elapsed.TotalSeconds,1) + ' 秒')
        [void](R5-Shot 'b-woken')
        $end = Wait-Run $shell.Dragon
        Check 'B/之后照样正常跑完' ($end -like '*已完成*') $end
    }
    finally { Force-DisplayOn; Stop-Butler $shell }
}

# ---------- C：运行中点停下 → 立刻亮 ----------
function Path-C {
    Note '===== C：运行中点停下 ====='
    Reset-ScreenSwitch
    Force-DisplayOn
    $shell = Start-Butler
    try {
        [void](Start-Run $shell.Dragon)
        Check 'C/先黑下来' (Wait-Display 0 10000)
        $sw = [System.Diagnostics.Stopwatch]::StartNew()
        Invoke-El (Find-ById $shell.Dragon 'Bgi_Stop')
        $lit = Wait-Display 1 8000
        $sec = [Math]::Round($sw.Elapsed.TotalSeconds, 1)
        Check 'C/点停之后屏幕亮了' $lit ($sec.ToString() + ' 秒')
        Check 'C/亮得不慢（十秒内）' ($lit -and $sec -le 10) ($sec.ToString() + ' 秒')
        [void](R5-Shot 'c-stopped')
    }
    finally { Force-DisplayOn; Stop-Butler $shell }
}

# ---------- D：强杀 → 看门狗救亮 ----------
function Path-D {
    Note '===== D：运行中强杀管家 ====='
    Reset-ScreenSwitch
    Force-DisplayOn
    $shell = Start-Butler
    try {
        [void](Start-Run $shell.Dragon)
        Check 'D/先黑下来' (Wait-Display 0 10000)
        $logPath = Join-Path $env:LOCALAPPDATA 'DragonButler\v2\screen.log'
        $before = if (Test-Path $logPath) { ([System.IO.File]::ReadAllLines($logPath)).Count } else { 0 }
        Note ('强杀前 screen.log 有 ' + $before + ' 行')

        # 必须按 pid 杀，不能按进程名杀：看门狗是同一个 exe 起的另一个进程，
        # 名字一样。按名字杀会把看门狗一起带走，那就成了「测兜底的时候把兜底也杀了」，
        # 屏幕上看到的失败到底是谁的错就说不清了。
        $targetPid = $shell.Process.Id
        Stop-Process -Id $targetPid -Force
        Note ('已强杀管家 pid=' + $targetPid + '（看门狗是另一个进程，活着）')

        $lit = Wait-Display 1 15000
        Check 'D/被杀之后屏幕自己亮了' $lit
        [void](R5-Shot 'd-after-kill')

        Start-Sleep -Milliseconds 600
        $after = if (Test-Path $logPath) { [System.IO.File]::ReadAllLines($logPath) } else { @() }
        $tail = ($after | Select-Object -Last 2) -join ' | '
        Check 'D/留痕写着看门狗救的' (($after.Count -gt $before) -and ($tail -like '*看门狗*')) $tail
        $statePath = Join-Path $env:LOCALAPPDATA 'DragonButler\v2\screen-guard.json'
        Check 'D/现场已清，不会反复亮屏' (-not (Test-Path $statePath))
    }
    finally { Force-DisplayOn; Stop-Butler $shell }
}

# ---------- E：开关关着 → 全程不碰 ----------
function Path-E {
    Note '===== E：开关关着 ====='
    Stop-Butler $null
    # 直接改设置文件，模拟用户勾掉这个开关。
    Set-ScreenSwitch $false
    Force-DisplayOn
    $shell = Start-Butler
    try {
        $toggle = Find-OrNull $shell.Dragon 'Screen_Enabled'
        Check 'E/开关显示成关' ($toggle -and $toggle.Current.Name -notlike '') ''
        [void](Start-Run $shell.Dragon)
        Start-Sleep -Seconds 6
        $state = [R5Display]::State
        Check 'E/开着跑也没关屏' ($state -ne 0) (Display-Name $state)
        $bar = Read-Bar $shell.Dragon
        Check 'E/界面没有黑屏横条' ([string]::IsNullOrEmpty($bar)) $bar
        [void](R5-Shot 'e-not-blanked')
    }
    finally { Force-DisplayOn; Stop-Butler $shell; Reset-ScreenSwitch }
}

try {
    Probe-CaptureUnchanged
    if (Want 'A') { Path-A }
    if (Want 'B') { Path-B }
    if (Want 'C') { Path-C }
    if (Want 'D') { Path-D }
    if (Want 'E') { Path-E }
}
catch {
    # 异常必须记下来：被 finally 里的 exit 吞掉的话，脚本会「零失败但一条都没跑」，
    # 那比红更糟——看起来全过，其实什么都没验。
    Check '脚本自身跑完' $false ($_.Exception.Message + ' @ line ' + $_.InvocationInfo.ScriptLineNumber)
    Note (`$_.ScriptStackTrace)
}
finally {
    Force-DisplayOn
    Stop-Butler $null
    Get-Process -Name 'R5Stub' -ErrorAction SilentlyContinue | Stop-Process -Force
    Note ('证据目录：' + $script:R5Evidence)
    Note ('失败条数：' + $script:Failures.Count)
    if ($script:Failures.Count -gt 0) {
        Note ('失败项：' + ($script:Failures -join ' / '))
        exit 1
    }
    exit 0
}
