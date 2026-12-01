Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms, System.Drawing
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class DpiX { [DllImport("user32.dll")] public static extern bool SetProcessDPIAware(); }
'@ -Language CSharp
[DpiX]::SetProcessDPIAware() | Out-Null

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

$p = Start-Process -FilePath $exe -PassThru
$h = Wait-Window $p 30
if ($h -eq [IntPtr]::Zero) { Write-Output 'FAIL 主窗没出现'; exit 1 }
Write-Output ("启动器 hwnd=$h pid=" + $p.Id)
Start-Sleep -Milliseconds 900

$root = $AE::FromHandle($h)
$card = Find-ById $root 'Launcher_Card_RealRun' 10
if ($card -eq $null) { Write-Output 'FAIL 没找到「真机」卡'; $p.Kill(); exit 1 }
$card.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
Write-Output '已点「真机」'
Start-Sleep -Seconds 2

# 功能窗是独立顶层窗口：按 pid 找第二个
$wins = $AE::RootElement.FindAll($TS::Children, (New-Object System.Windows.Automation.PropertyCondition($AE::ProcessIdProperty, $p.Id)))
$feature = $null
foreach ($w in $wins) { if ($w.Current.NativeWindowHandle -ne [int]$h) { $feature = $w; break } }
if ($feature -eq $null) { Write-Output 'FAIL 功能窗没开'; $p.Kill(); exit 1 }
Write-Output ("功能窗: " + $feature.Current.Name)

function Read-Label($id) {
    $e = Find-ById $feature $id 5
    if ($e -eq $null) { return '<缺失>' }
    return $e.Current.Name
}

Write-Output ("[t0] 状态   = " + (Read-Label 'Real_StateText'))
Write-Output ("[t0] 盯谁   = " + (Read-Label 'Real_WatchedText'))
Write-Output ("[t0] 磁盘   = " + (Read-Label 'Real_BytesText'))
Shot 'm1r-real-1.png' | ForEach-Object { Write-Output ("截图 " + $_) }

Start-Sleep -Seconds 8
Write-Output ("[t8] 磁盘   = " + (Read-Label 'Real_BytesText'))
Write-Output ("[t8] 状态   = " + (Read-Label 'Real_StateText'))
Shot 'm1r-real-2.png' | ForEach-Object { Write-Output ("截图 " + $_) }

$exitBtn = Find-ById $root 'Launcher_ExitButton' 5
if ($exitBtn -ne $null) { $exitBtn.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() }
$gone = $p.WaitForExit(15000)
Write-Output ("进程已退出 = " + $gone)
if (-not $gone) { $p.Kill() }
