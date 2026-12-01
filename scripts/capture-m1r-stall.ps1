Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms, System.Drawing
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class DpiZ { [DllImport("user32.dll")] public static extern bool SetProcessDPIAware(); }
'@ -Language CSharp
[DpiZ]::SetProcessDPIAware() | Out-Null

$ErrorActionPreference = 'Stop'
$exe = 'C:\Desktop\Dragon-Butler\src\DragonButler.App\bin\Release\net8.0-windows\DragonButler.App.exe'
$shotDir = Join-Path $env:TEMP 'dragon-butler-v2'
$AE = [System.Windows.Automation.AutomationElement]
$TS = [System.Windows.Automation.TreeScope]

function Wait-Window($p, $timeoutSec) {
    $deadline = (Get-Date).AddSeconds($timeoutSec)
    while ((Get-Date) -lt $deadline) {
        $p.Refresh()
        if ($p.MainWindowHandle -ne 0) { return $p.MainWindowHandle }
        Start-Sleep -Milliseconds 200
    }
    return [IntPtr]::Zero
}
function Find-ById($root, $id, $timeoutSec) {
    $cond = New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty, $id)
    $deadline = (Get-Date).AddSeconds($timeoutSec)
    while ((Get-Date) -lt $deadline) {
        $e = $root.FindFirst($TS::Descendants, $cond)
        if ($e -ne $null) { return $e }
        Start-Sleep -Milliseconds 200
    }
    return $null
}
function Shot($name) {
    $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $bmp = New-Object System.Drawing.Bitmap($b.Width, $b.Height)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen(0, 0, 0, 0, $bmp.Size)
    $path = Join-Path $shotDir $name
    $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose(); $bmp.Dispose()
    return $path
}

# 目录：造一个 10 秒内不再增长的真实目录（写一批文件后就不再动它）
$watchDir = Join-Path $env:TEMP 'dragon-stall-probe'
if (Test-Path $watchDir) { Remove-Item $watchDir -Recurse -Force }
New-Item -ItemType Directory -Force -Path $watchDir | Out-Null
[System.IO.File]::WriteAllBytes((Join-Path $watchDir 'a.bin'), (New-Object byte[] 2000000))
Write-Output ("停工目录 = " + $watchDir + "，2 MB，之后不再变")

# 被盯的进程：活 40 秒，绝不退出——无进展该它来说话
$target = Start-Process -FilePath "$env:SystemRoot\System32\cmd.exe" `
    -ArgumentList '/c "timeout /t 40 >nul"' -PassThru -WindowStyle Hidden
Write-Output ("被盯进程 pid=" + $target.Id + "（活 40 秒，不会退出）")

$env:DRAGONBUTLER_REALRUN_PID = "$($target.Id)"
$env:DRAGONBUTLER_REALRUN_DIR = $watchDir
$env:DRAGONBUTLER_REALRUN_THRESHOLD_SECONDS = '6'

$p = Start-Process -FilePath $exe -PassThru
$h = Wait-Window $p 30
if ($h -eq [IntPtr]::Zero) { Write-Output 'FAIL 主窗没出现'; $p.Kill(); exit 1 }
Start-Sleep -Milliseconds 900

$root = $AE::FromHandle($h)
$card = Find-ById $root 'Launcher_Card_RealRun' 10
$card.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
Start-Sleep -Seconds 2

$wins = $AE::RootElement.FindAll($TS::Children, (New-Object System.Windows.Automation.PropertyCondition($AE::ProcessIdProperty, $p.Id)))
$feature = $null
foreach ($w in $wins) { if ($w.Current.NativeWindowHandle -ne [int]$h) { $feature = $w; break } }
if ($feature -eq $null) { Write-Output 'FAIL 功能窗没开'; $p.Kill(); exit 1 }

function Read-Label($id) {
    $e = Find-ById $feature $id 5
    if ($e -eq $null) { return '<缺失>' }
    return $e.Current.Name
}
function Count-Notices {
    $all = $feature.FindAll($TS::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
    $n = 0
    foreach ($e in $all) { if ($e.Current.Name -eq '这条龙卡住了') { $n++ } }
    return $n
}

Write-Output ("[启动] 状态 = " + (Read-Label 'Real_StateText'))
Write-Output ("[启动] 阈值 = " + (Read-Label 'Real_ThresholdText') -replace "`n",' ')
Write-Output ("[启动] 磁盘 = " + (Read-Label 'Real_BytesText'))
Write-Output ("[启动] 喊过 = " + (Count-Notices))
Shot 'm1r-stall-before.png' | ForEach-Object { Write-Output ("截图 " + $_) }

Write-Output '等 9 秒（阈值 6 秒）…'
Start-Sleep -Seconds 9
Write-Output ("[9s] 状态 = " + (Read-Label 'Real_StateText'))
Write-Output ("[9s] 喊过 = " + (Count-Notices))
Shot 'm1r-stall-fired.png' | ForEach-Object { Write-Output ("截图 " + $_) }

Write-Output '再等 10 秒，确认不重复喊…'
Start-Sleep -Seconds 10
Write-Output ("[19s] 状态 = " + (Read-Label 'Real_StateText'))
Write-Output ("[19s] 喊过 = " + (Count-Notices))

$exitBtn = Find-ById $root 'Launcher_ExitButton' 5
if ($exitBtn -ne $null) { $exitBtn.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() }
$gone = $p.WaitForExit(15000)
Write-Output ("App 进程已退出 = " + $gone)
if (-not $gone) { $p.Kill() }
try { $target.Kill() } catch { }

Remove-Item Env:\DRAGONBUTLER_REALRUN_PID, Env:\DRAGONBUTLER_REALRUN_DIR, Env:\DRAGONBUTLER_REALRUN_THRESHOLD_SECONDS -ErrorAction SilentlyContinue
