Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms, System.Drawing
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class DpiR { [DllImport("user32.dll")] public static extern bool SetProcessDPIAware(); }
'@ -Language CSharp
[DpiR]::SetProcessDPIAware() | Out-Null

$ErrorActionPreference = 'Stop'
$exe = 'C:\Desktop\Dragon-Butler\src\DragonButler.App\bin\Release\net8.0-windows\DragonButler.App.exe'
$shotDir = Join-Path $env:TEMP 'dragon-butler-v2'
$AE = [System.Windows.Automation.AutomationElement]
$TS = [System.Windows.Automation.TreeScope]

function Wait-Window($p, $sec) {
    $d = (Get-Date).AddSeconds($sec)
    while ((Get-Date) -lt $d) { $p.Refresh(); if ($p.MainWindowHandle -ne 0) { return $p.MainWindowHandle }; Start-Sleep -Milliseconds 200 }
    [IntPtr]::Zero
}
function Find-ById($root, $id, $sec) {
    $c = New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty, $id)
    $d = (Get-Date).AddSeconds($sec)
    while ((Get-Date) -lt $d) { $e = $root.FindFirst($TS::Descendants, $c); if ($e) { return $e }; Start-Sleep -Milliseconds 200 }
    $null
}
function Shot($n) {
    $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $bmp = New-Object System.Drawing.Bitmap($b.Width, $b.Height)
    $g = [System.Drawing.Graphics]::FromImage($bmp); $g.CopyFromScreen(0,0,0,0,$bmp.Size)
    $path = Join-Path $shotDir $n
    $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png); $g.Dispose(); $bmp.Dispose(); $path
}

# 第一个进程：活 3 秒后以 7 退出。我们要在它活着时挂上，然后**立刻**换到第二个。
$first = Start-Process -FilePath "$env:SystemRoot\System32\cmd.exe" -ArgumentList '/c "ping -n 4 127.0.0.1 >nul & exit 7"' -PassThru -WindowStyle Hidden
Write-Output ("旧进程 pid=" + $first.Id + "（3 秒后以 7 退出）")
$env:DRAGONBUTLER_REALRUN_PID = "$($first.Id)"

$p = Start-Process -FilePath $exe -PassThru
$h = Wait-Window $p 30
if ($h -eq [IntPtr]::Zero) { Write-Output 'FAIL 主窗没出现'; $p.Kill(); exit 1 }
$root = $AE::FromHandle($h)
$card = Find-ById $root 'Launcher_Card_RealRun' 10
if (-not $card) { Write-Output 'FAIL 找不到真机卡'; $p.Kill(); exit 1 }
$card.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
Start-Sleep -Milliseconds 1200

$wins = $AE::RootElement.FindAll($TS::Children, (New-Object System.Windows.Automation.PropertyCondition($AE::ProcessIdProperty, $p.Id)))
$feat = $null
foreach ($w in $wins) { if ($w.Current.NativeWindowHandle -ne [int]$h) { $feat = $w; break } }
if (-not $feat) { Write-Output 'FAIL 功能窗没开'; $p.Kill(); exit 1 }
function L($id) { $e = Find-ById $feat $id 5; if ($e) { return $e.Current.Name } else { return '<缺失>' } }

Write-Output ("[挂上] 状态 = " + (L 'Real_StateText'))
Write-Output ("[挂上] 盯谁 = " + (L 'Real_WatchedText'))

# 立刻换到第二个进程：活 60 秒，绝不会在测试期间退出。
$second = Start-Process -FilePath "$env:SystemRoot\System32\cmd.exe" -ArgumentList '/c "ping -n 61 127.0.0.1 >nul"' -PassThru -WindowStyle Hidden
Write-Output ("新进程 pid=" + $second.Id + "（活 60 秒，不会退出）")
$env:DRAGONBUTLER_REALRUN_PID = "$($second.Id)"

$reattach = Find-ById $feat 'Real_Reattach' 5
if (-not $reattach) { Write-Output 'FAIL 找不到重新盯上按钮'; $p.Kill(); $second.Kill(); exit 1 }
$reattach.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
Start-Sleep -Milliseconds 900

Write-Output ("[换后] 状态 = " + (L 'Real_StateText'))
Write-Output ("[换后] 盯谁 = " + (L 'Real_WatchedText'))
Write-Output ("[换后] 详情 = " + (L 'Real_DetailText'))
Shot 'm1r-reattach-1.png' | ForEach-Object { Write-Output ("截图 " + $_) }

# 关键：等到旧进程确实退出了（3 秒早过了），再看这一轮有没有被它的退出码污染。
Write-Output '等 6 秒，让旧进程彻底退出…'
Start-Sleep -Seconds 6
Write-Output ("[旧进程死后] 状态 = " + (L 'Real_StateText'))
Write-Output ("[旧进程死后] 详情 = " + (L 'Real_DetailText'))
Write-Output ("[旧进程死后] 磁盘 = " + (L 'Real_BytesText'))
$oldGone = -not (Get-Process -Id $first.Id -ErrorAction SilentlyContinue)
Write-Output ("旧进程确实已退出 = " + $oldGone)
Shot 'm1r-reattach-2.png' | ForEach-Object { Write-Output ("截图 " + $_) }

$exitBtn = Find-ById $root 'Launcher_ExitButton' 5
if ($exitBtn) { $exitBtn.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() }
$gone = $p.WaitForExit(15000)
Write-Output ("App 进程已退出 = " + $gone)
if (-not $gone) { $p.Kill() }
try { $second.Kill() } catch { }
Remove-Item Env:\DRAGONBUTLER_REALRUN_PID -ErrorAction SilentlyContinue
