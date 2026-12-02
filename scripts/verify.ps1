#Requires -Version 5.1
<#
Dragon Butler · 合并前闸门

一条命令把「能不能合进 main」验完：
    1. 主工程 0 警告 0 错误
    2. StubTool / CoordinatorProbe 编译通过
    3. 功能断言全绿
    4. 文件大小闸门（单文件 ≤ 20 KB）
    5. 收起态零滚动契约

用法
    .\scripts\verify.ps1              # 全套，约 2 分钟
    .\scripts\verify.ps1 -Quick       # 只跑 CI 那批，约 1 分钟
    .\scripts\verify.ps1 -SkipUi      # 没有桌面会话时跳过截图那条

退出码 0 = 可以合；非 0 = 别合，先修。
#>

param(
    [switch]$Quick,
    [switch]$SkipUi
)

# 5.1 里对原生命令做 2>&1 会被 $ErrorActionPreference='Stop' 升级成异常，
# 所以这里靠 $LASTEXITCODE 和显式计数判成败，不靠异常。
$ErrorActionPreference = 'Continue'
$ProgressPreference = 'SilentlyContinue'

$repo = Split-Path -Parent $PSScriptRoot
Push-Location $repo

$fail = @()

function Step([string]$title) {
    Write-Host ''
    Write-Host "==> $title" -ForegroundColor Cyan
}

try {
    # ---------- 1. 主工程 ----------
    Step '主工程编译（0 警告是硬门槛）'
    $out = (dotnet build "Dragon Butler\Dragon Butler.csproj" -c Release -v q 2>&1 | Out-String)
    $buildExit = $LASTEXITCODE
    $warn = ([regex]::Matches($out, 'warning [A-Z]+\d+')).Count
    $err = ([regex]::Matches($out, 'error [A-Z]+\d+')).Count
    Write-Host "  警告 $warn / 错误 $err"
    if ($buildExit -ne 0 -or $err -gt 0 -or $warn -gt 0) {
        $fail += '主工程编译'
        Write-Host ($out -split "`n" | Select-String -Pattern 'warning |error ' | Select-Object -First 20 | Out-String)
    }

    # ---------- 2. 探针与替身 ----------
    Step '探针与替身编译'
    $null = dotnet build "tests\StubTool\StubTool.csproj" -c Release -v q 2>&1
    if ($LASTEXITCODE -ne 0) { $fail += 'StubTool 编译' }
    $null = dotnet build "tests\CoordinatorProbe\CoordinatorProbe.csproj" -c Release -v q 2>&1
    if ($LASTEXITCODE -ne 0) { $fail += 'CoordinatorProbe 编译' }

    # v2 与 v1 是两套工程：这里用解决方案一次带上 v2 的四个项目，
    # 同样要 0 警告——v2 的 csproj 里已经开了 TreatWarningsAsErrors，
    # 所以只要有一条警告，dotnet build 自己就会失败。
    $null = dotnet build "DragonButler.sln" -c Release -v q 2>&1
    if ($LASTEXITCODE -ne 0) { $fail += 'v2 解决方案编译' }

    if ($fail.Count -gt 0) {
        Write-Host ''
        Write-Host '编译没过，后面的断言没有意义。' -ForegroundColor Red
        exit 1
    }
    Write-Host '  OK'

    $stub = (Get-ChildItem "tests\StubTool\bin\Release" -Recurse -Filter StubTool.exe |
             Select-Object -First 1).FullName
    $probe = (Get-ChildItem "tests\CoordinatorProbe\bin\Release" -Recurse -Filter CoordinatorProbe.exe |
              Select-Object -First 1).FullName

    # ---------- 3. 功能断言 ----------
    # CI 点名的这批是「不能只靠人记得跑」的闸门；本地再多跑几条只有这里有意义的分组。
    $groups = [ordered]@{
        schedule  = 'F1 定时补跑窗口'
        resume    = 'F2 接着跑'
        bundle    = 'F3 失败现场包'
        explain   = 'F4 通知说清为什么'
        retry     = 'F5 重试退避可配'
        api       = 'F6/F7 控制 API 与只读面板'
        weekly    = 'F8 周报'
        hotkey    = 'F9 全局热键'
        progress  = 'F10 任务栏进度与托盘'
        command   = 'F15 命令面板'
        dag       = 'P2 依赖编排'
        groups    = 'P2 配置组切片'
        bgiupdate = 'P2 BGI 版本前置检查'
        harvest   = 'G1 收益账本 + G5 晨报补跑提示'
        mcp       = 'G3 MCP 接口'
        uirules   = 'v1.12 观感规则断言'
        signals   = 'v1.43 信号仲裁（崩溃不许当成功）'
        afterrun  = 'v1.43 收尾授权（全跳过/依赖中止不许关机）'
        migrate   = 'v1.43 勾选单源化迁移'
        wrapup    = 'v1.44 收尾倒计时窗口与端口校验'
        backup    = '设置备份、完整与部分恢复'
        m12fix    = 'v1.45 六项行为修缮'
    }
    if (-not $Quick) {
        $groups['pager']      = 'P1 设置页分页'
        $groups['morning']    = 'G5 晨报'
        $groups['recap']      = 'G6 复盘'
        $groups['toolgrid']   = 'v1.32 工具行与设置页（含 v1.47 断言）'
        $groups['logpattern'] = '日志命中完成判定（端到端）'
    }

    Step "功能断言（$($groups.Count) 组）"
    $bad = @()
    foreach ($name in $groups.Keys) {
        $o = (& $probe $name $stub 2>&1 | Out-String)
        if ($LASTEXITCODE -ne 0) {
            $bad += $groups[$name]
            Write-Host "  × $($groups[$name])" -ForegroundColor Red
            Write-Host ($o -split "`n" | Select-String -Pattern 'FAIL|RESULT|CANARY' |
                        Select-Object -Last 8 | Out-String)
        }
        else {
            Write-Host "  · $($groups[$name])"
        }
    }
    if ($bad.Count -gt 0) { $fail += ('探针：' + ($bad -join '、')) }

    # ---------- 3b. v2 xUnit ----------
    # 只跑 Core.Tests。App.UiTests 是 FlaUI 真启动，需要可交互桌面；
    # 这里不放进闸门，它由 .\scripts\verify.ps1 -Ui 单独拉起来。
    Step 'v2 xUnit（Core）'
    $unitOut = (dotnet test "tests\DragonButler.Core.Tests\DragonButler.Core.Tests.csproj" `
                    -c Release --no-build 2>&1 | Out-String)
    $unitExit = $LASTEXITCODE
    $unitLine = ($unitOut -split "`n" | Select-String -Pattern '已通过!|失败!' | Select-Object -First 1)
    if ($unitLine) { Write-Host ('  ' + $unitLine.ToString().Trim()) }
    if ($unitExit -ne 0) {
        $fail += 'v2 xUnit'
        Write-Host ($unitOut -split "`n" | Select-String -Pattern '失败|Assert|Expected|Actual' |
                    Select-Object -First 10 | Out-String)
    }

    # ---------- 3c. v2 真启动（要桌面，-SkipUi 时跳过）----------
    if (-not $SkipUi) {
        Step 'v2 真启动（FlaUI：关于页说明 → 点退出 → 进程退出）'
        # 不带 --no-build：上面只编了主工程和探针，UiTests 自己的程序集如果照旧复用，
        # 它引用的 DragonButler.App.exe 可能是拆分前的旧产物——本地单跑 dotnet test 会重编所以永远绿，
        # 进了闸门就是红的。这一条是实测踩出来的：拆完 partial 推 main 就在这里被拦。
        $uiTestOut = (dotnet test "tests\DragonButler.App.UiTests\DragonButler.App.UiTests.csproj" `
                          -c Release --logger "trx;LogFileName=ui-fail.trx" 2>&1 | Out-String)
        $uiTestExit = $LASTEXITCODE
        $uiTestLine = ($uiTestOut -split "`n" | Select-String -Pattern '已通过!|失败!' | Select-Object -First 1)
        if ($uiTestLine) { Write-Host ('  ' + $uiTestLine.ToString().Trim()) }
        if ($uiTestExit -ne 0) {
            $fail += 'v2 真启动'
            # 控制台摘要只说「找不到 X」，真正的断言长什么样在 trx 里。
            # 不带这一段，红的时候只能靠猜——上一轮就是这么白跑了两趟。
            $trx = Get-ChildItem -Path "tests\DragonButler.App.UiTests" -Filter 'ui-fail.trx' -Recurse -ErrorAction SilentlyContinue |
                   Sort-Object LastWriteTime -Descending | Select-Object -First 1
            if ($trx) {
                try {
                    [xml]$doc = Get-Content $trx.FullName -Raw
                    $doc.SelectNodes('//UnitTestResult[@outcome="Failed"]') | ForEach-Object {
                        Write-Host ('  ✗ ' + $_.testName)
                        Write-Host ('    ' + ($_.Output.ErrorInfo.Message -split "`n" | Select-Object -First 3 | Out-String).Trim())
                        Write-Host ('    ' + ($_.Output.ErrorInfo.StackTrace -split "`n" | Select-Object -First 3 | Out-String).Trim())
                    }
                }
                catch { Write-Host ('  读 trx 失败：' + $_.Exception.Message) }
            }
            else {
                Write-Host ($uiTestOut -split "`n" | Select-String -Pattern '失败|Assert|Expected|Actual' |
                            Select-Object -First 10 | Out-String)
            }
        }
        $left = @(Get-Process DragonButler.App -ErrorAction SilentlyContinue)
        if ($left.Count -gt 0) {
            $fail += 'v2 真启动：残留进程'
            Write-Host "  残留 $($left.Count) 个 DragonButler.App 进程" -ForegroundColor Red
            $left | ForEach-Object { try { $_.Kill() } catch { } }
        }
    }

    # ---------- 4. 文件大小闸门 ----------
    Step '文件大小闸门（单文件 ≤ 20 KB）'
    # 6>&1：check-file-size.ps1 用 Write-Host 输出，那走的是 Information stream，
    # 只写 2>&1 是抓不到的（第一次写这个脚本就踩了，$sizeLine 拿到 null）。
    $sizeOut = (& "$PSScriptRoot\check-file-size.ps1" -All 6>&1 2>&1 | Out-String)
    $sizeExit = $LASTEXITCODE
    $sizeLine = ($sizeOut -split "`n" | Where-Object { $_.Trim() } | Select-Object -Last 1)
    if ($sizeLine) { Write-Host ('  ' + $sizeLine.Trim()) }
    if ($sizeExit -ne 0) { $fail += '文件大小闸门' }

    # ---------- 5. 收起态零滚动 ----------
    if (-not $SkipUi) {
        Step '收起态零滚动（三块必须都在首屏）'
        $uiOut = (& $probe ui rows 2>&1 | Out-String)
        $uiExit = $LASTEXITCODE
        $fold = ($uiOut -split "`n" | Select-String -Pattern 'fold summary' | Select-Object -First 1)
        if ($fold) { Write-Host ('  ' + $fold.ToString().Trim()) }
        if ($uiExit -ne 0) {
            $fail += '收起态零滚动'
            Write-Host ($uiOut -split "`n" | Select-String -Pattern 'ZERO-SCROLL|RENDER' |
                        Select-Object -Last 8 | Out-String)
        }
    }

    # ---------- 汇总 ----------
    Write-Host ''
    if ($fail.Count -eq 0) {
        Write-Host '闸门通过：可以合进 main。' -ForegroundColor Green
        exit 0
    }
    Write-Host ('闸门没过：' + ($fail -join ' / ')) -ForegroundColor Red
    Write-Host '先修，再跑一次。别跳过。' -ForegroundColor Red
    exit 1
}
finally {
    Pop-Location
}
