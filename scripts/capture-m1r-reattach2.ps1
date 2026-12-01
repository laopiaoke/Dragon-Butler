Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms, System.Drawing
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class DpiS { [DllImport("user32.dll")] public static extern bool SetProcessDPIAware(); }
'@ -Language CSharp
[DpiS]::SetProcessDPIAware() | Out-Null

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

# 走产品路径：不设任何联调钩子，让它自己去找启动器（HYP）。
Remove-Item Env:\DRAGONBUTLER_REALRUN_PID -ErrorAction SilentlyContinue
Remove-Item Env:\DRAGONBUTLER_REALRUN_DIR -ErrorAction SilentlyContinue
Remove-Item Env:\DRAGONBUTLER_REALRUN_THRESHOLD_SECONDS -ErrorAction SilentlyContinue

$hyp = Get-Process -Name HYP -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowHandle -ne 0 } | Select-Object -First 1
if (-not $hyp) { Write-Output 'SKIP 启动器没在跑，这条要真机有 HYP 才能验'; exit 0 }
Write-Output ("产品路径应当盯上 pid=" + $hyp.Id)

$p = Start-Process -FilePath $exe -PassThru
$h = Wait-Window $p 30
if ($h -eq [IntPtr]::Zero) { Write-Output 'FAIL 主窗没出现'; $p.Kill(); exit 1 }
$root = $AE::FromHandle($h)
$card = Find-ById $root 'Launcher_Card_RealRun' 10
$card.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
Start-Sleep -Milliseconds 1400

$wins = $AE::RootElement.FindAll($TS::Children, (New-Object System.Windows.Automation.PropertyCondition($AE::ProcessIdProperty, $p.Id)))
$feat = $null
foreach ($w in $wins) { if ($w.Current.NativeWindowHandle -ne [int]$h) { $feat = $w; break } }
if (-not $feat) { Write-Output 'FAIL 功能窗没开'; $p.Kill(); exit 1 }
function L($id) { $e = Find-ById $feat $id 5; if ($e) { return $e.Current.Name } else { return '<缺失>' } }
function Rows($title) {
    $n = 0
    $all = $feat.FindAll($TS::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
    foreach ($e in $all) { if ($e.Current.Name -eq $title) { $n++ } }
    $n
}

Write-Output ("[开卡] 状态 = " + (L 'Real_StateText'))
Write-Output ("[开卡] 盯谁 = " + (L 'Real_WatchedText'))
Write-Output ("[开卡] 提示 = " + (L 'Real_AttachNote'))
$before = Rows 'Running · 进程已启动，信号源已挂上'
Write-Output ("[开卡] 留痕条数 = " + $before)

# 按一次「重新找进程盯上」：还是同一个进程，应当只回一句话，不许把留痕清掉。
$btn = Find-ById $feat 'Real_Reattach' 5
$btn.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
Start-Sleep -Milliseconds 900

$after = Rows 'Running · 进程已启动，信号源已挂上'
Write-Output ("[重扫后] 提示 = " + (L 'Real_AttachNote'))
Write-Output ("[重扫后] 留痕条数 = " + $after)
Write-Output ("[重扫后] 状态 = " + (L 'Real_StateText'))
Write-Output ("留痕没被清掉 = " + ($after -ge $before))
Shot 'm1r-reattach-note.png' | ForEach-Object { Write-Output ("截图 " + $_) }

$exitBtn = Find-ById $root 'Launcher_ExitButton' 5
if ($exitBtn) { $exitBtn.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() }
$gone = $p.WaitForExit(15000)
Write-Output ("App 进程已退出 = " + $gone)
if (-not $gone) { $p.Kill() }
