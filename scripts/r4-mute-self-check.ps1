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

    音量读写、UIA 小工具、启动与开跑在 r4-mute-lib.ps1 里（点对点引入）。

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
$script:WaitMinutes = $WaitMinutes

. (Join-Path $PSScriptRoot 'r4-mute-lib.ps1')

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
