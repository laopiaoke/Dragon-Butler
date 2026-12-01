Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms, System.Drawing
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class DpiY { [DllImport("user32.dll")] public static extern bool SetProcessDPIAware(); }
'@ -Language CSharp
[DpiY]::SetProcessDPIAware() | Out-Null

$ErrorActionPreference = 'Stop'
$exe = 'C:\Desktop\Dragon-Butler\src\DragonButler.App\bin\Release\net8.0-windows\DragonButler.App.exe'
$shotDir = Join-Path $env:TEMP 'dragon-butler-v2'
New-Item -ItemType Directory -Force -Path $shotDir | Out-Null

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

# 造一个会挂 8 秒再以退出码 9 结束的真实进程，让 App 去盯它
$target = Start-Process -FilePath "$env:SystemRoot\System32\cmd.exe" `
    -ArgumentList '/c "timeout /t 8 >nul & exit 9"' -PassThru -WindowStyle Hidden
Write-Output ("被盯的进程 pid=" + $target.Id + "（8 秒后以 9 退出）")

$env:DRAGONBUTLER_REALRUN_PID = "$($target.Id)"
$env:DRAGONBUTLER_REALRUN_DIR = ''

$p = Start-Process -FilePath $exe -PassThru
$h = Wait-Window $p 30
if ($h -eq [IntPtr]::Zero) { Write-Output 'FAIL 主窗没出现'; $p.Kill(); exit 1 }
Start-Sleep -Milliseconds 900

$root = $AE::FromHandle($h)
$card = Find-ById $root 'Launcher_Card_RealRun' 10
if ($card -eq $null) { Write-Output 'FAIL 没找到「真机」卡'; $p.Kill(); exit 1 }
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

Write-Output ("[崩溃前] 状态 = " + (Read-Label 'Real_StateText'))
Write-Output ("[崩溃前] 盯谁 = " + (Read-Label 'Real_WatchedText'))
Shot 'm1r-crash-before.png' | ForEach-Object { Write-Output ("截图 " + $_) }

# 等它自然退出（真实退出码 9）
$target.WaitForExit(20000) | Out-Null
Write-Output ("被盯进程真实退出码 = " + $target.ExitCode)

Start-Sleep -Seconds 4
Write-Output ("[崩溃后] 状态 = " + (Read-Label 'Real_StateText'))
Write-Output ("[崩溃后] 磁盘 = " + (Read-Label 'Real_BytesText'))
Write-Output ("[崩溃后] 详情 = " + (Read-Label 'Real_DetailText'))
$rec = $feature.FindAll($TS::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
$lines = @()
foreach ($e in $rec) { if ($e.Current.Name -and $e.Current.Name -match 'Failed|留痕|毫秒') { $lines += $e.Current.Name } }
Write-Output '--- 留痕行 ---'
$lines | Select-Object -Unique | ForEach-Object { Write-Output $_ }
Shot 'm1r-crash-after.png' | ForEach-Object { Write-Output ("截图 " + $_) }

$exitBtn = Find-ById $root 'Launcher_ExitButton' 5
if ($exitBtn -ne $null) { $exitBtn.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() }
$gone = $p.WaitForExit(15000)
Write-Output ("App 进程已退出 = " + $gone)
if (-not $gone) { $p.Kill() }

Remove-Item Env:\DRAGONBUTLER_REALRUN_PID -ErrorAction SilentlyContinue
Remove-Item Env:\DRAGONBUTLER_REALRUN_DIR -ErrorAction SilentlyContinue
