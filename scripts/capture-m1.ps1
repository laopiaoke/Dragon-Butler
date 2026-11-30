# M1 真机自测：三条故障路径

$ErrorActionPreference = 'Stop'
$root = 'C:\Desktop\Dragon-Butler'
$exe = Join-Path $root 'src\DragonButler.App\bin\Release\net8.0-windows\DragonButler.App.exe'
$shotDir = Join-Path $env:TEMP 'dragon-butler-v2'
New-Item -ItemType Directory -Force -Path $shotDir | Out-Null

if (-not (Test-Path $exe)) { throw "没有找到 $exe" }

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, System.Windows.Forms
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class M1W {
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
}
'@ -Language CSharp

function Wait-Window([System.Diagnostics.Process]$p, [int]$timeoutMs = 30000) {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    while ($sw.ElapsedMilliseconds -lt $timeoutMs) {
        $p.Refresh()
        if ($p.MainWindowHandle -ne [IntPtr]::Zero) { return $p.MainWindowHandle }
        Start-Sleep -Milliseconds 120
    }
    return [IntPtr]::Zero
}

function Shot([string]$path) {
    $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $bmp = New-Object System.Drawing.Bitmap $b.Width, $b.Height
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($b.Location, [System.Drawing.Point]::Empty, $b.Size)
    $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose(); $bmp.Dispose()
    $len = (Get-Item $path).Length
    Write-Output ("  shot -> {0} ({1} B)" -f (Split-Path $path -Leaf), $len)
}

$proc = Start-Process -FilePath $exe -PassThru
try {
    $h = Wait-Window $proc
    if ($h -eq [IntPtr]::Zero) { throw '启动器没出现' }
    Start-Sleep -Milliseconds 1200

    $win = [System.Windows.Automation.AutomationElement]::FromHandle($h)
    Write-Output ("启动器: {0}" -f $win.Current.Name)

    [M1W]::SetForegroundWindow($h) | Out-Null
    Start-Sleep -Milliseconds 400

    # 1) 点「一条龙」卡
    $cardCond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, 'Launcher_Card_Dragon')
    $card = $win.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cardCond)
    if ($null -eq $card) { throw '没有找到一条龙卡片' }
    $card.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Write-Output '已点「一条龙」'
    Start-Sleep -Milliseconds 1500

    # 功能窗是独立的顶层窗口，不在启动器里——从进程的窗口列表里找第二个
    $featureWin = $null
    for ($i = 0; $i -lt 40 -and $null -eq $featureWin; $i++) {
        $proc.Refresh()
        $all = [System.Windows.Automation.AutomationElement]::RootElement.FindAll(
            [System.Windows.Automation.TreeScope]::Children,
            [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $proc.Id))
        foreach ($w in $all) {
            if ($w.Current.NativeWindowHandle -ne [int]$h) { $featureWin = $w; break }
        }
        if ($null -eq $featureWin) { Start-Sleep -Milliseconds 200 }
    }
    if ($null -eq $featureWin) { throw '功能窗没出现' }
    Write-Output ("功能窗: {0}" -f $featureWin.Current.Name)

    Shot (Join-Path $shotDir 'm1-0-open.png')

    # 2) 三种故障形态：每点一次截一张
    $cases = @(
        @{ Id = 'Dragon_Trigger_Crash'; Name = 'm1-1-crash.png'; Label = '崩溃退出' },
        @{ Id = 'Dragon_Trigger_AttachFail'; Name = 'm1-2-attachfail.png'; Label = '信号源挂不上' },
        @{ Id = 'Dragon_Trigger_NoProgress'; Name = 'm1-3-noprogress.png'; Label = '三十分钟没进展' },
        @{ Id = 'Dragon_Trigger_Success'; Name = 'm1-4-success.png'; Label = '正常跑完' },
        @{ Id = 'Dragon_Trigger_Restart'; Name = 'm1-5-restart.png'; Label = '第二天接着跑' }
    )

    foreach ($c in $cases) {
        $cond = New-Object System.Windows.Automation.PropertyCondition(
            [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $c.Id)
        $btn = $featureWin.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
        if ($null -eq $btn) { throw ("没有找到按钮 " + $c.Id) }
        $btn.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        Start-Sleep -Milliseconds 700

        $stateCond = New-Object System.Windows.Automation.PropertyCondition(
            [System.Windows.Automation.AutomationElement]::AutomationIdProperty, 'Dragon_StateText')
        $state = $featureWin.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $stateCond)
        $stateText = if ($state) { $state.Current.Name } else { '(读不到)' }
        Write-Output ("[{0}] 状态 = {1}" -f $c.Label, $stateText)

        $restartCond = New-Object System.Windows.Automation.PropertyCondition(
            [System.Windows.Automation.AutomationElement]::AutomationIdProperty, 'Dragon_RestartText')
        $restartEl = $featureWin.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $restartCond)
        if ($restartEl -and -not $restartEl.Current.IsOffscreen) {
            Write-Output ("  重跑告知 = " + $restartEl.Current.Name)
        }

        Shot (Join-Path $shotDir $c.Name)
    }

    # 3) 退出
    $exitCond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, 'Launcher_ExitButton')
    $exitBtn = $win.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $exitCond)
    if ($exitBtn) {
        $exitBtn.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        Write-Output '已点退出'
    }

    $exited = $proc.WaitForExit(15000)
    Write-Output ("进程已退出 = {0}" -f $exited)
}
finally {
    if (-not $proc.HasExited) { $proc.Kill() }
}
