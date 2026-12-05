<#
J的简单工具 v2 · 打包脚本

和 v1 的 package.ps1 是两件事，故意分开：
  v1 打的是 `Dragon Butler/`（老产品，1.x 版本号，发 Release 用）
  v2 打的是 `src/DragonButler.App`（新产品，0.x 版本号，T0 起每次改动都出包）

用法
    .\scripts\package-v2.ps1                 # 构建 + 出包，产物放 发布\v2\
    .\scripts\package-v2.ps1 -ZipOnly        # 跳过 publish，只重新压 zip

产物（都在 发布\v2\ 下，这个目录被 .gitignore 忽略）
    JSimpleTool-v2-<版本>-win-x64\          ← 解开就能双击的那份，固定位置、每次覆盖
    JSimpleTool-v2-<版本>-win-x64.zip       ← 同样的东西压成一个包，发给别人用
    怎么用.txt                                ← 从 docs\使用说明-v2.txt 拷过来

为什么要有「解开的那份」
    T0 的验收标准是「用户能按说明独立找到并打开程序」。只给 zip 不算——
    还要先解压，多一步就可能卡住。所以两边都出：解开的那份给本人直接双击，
    zip 给换台电脑或发给别人时用。
#>

[CmdletBinding()]
param(
    [string] $Runtime = 'win-x64',

    [ValidateSet('Debug', 'Release')]
    [string] $Configuration = 'Release',

    [switch] $ZipOnly
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$Product  = 'JSimpleTool-v2'
$RepoRoot = Split-Path -Parent $PSScriptRoot
$Project  = Join-Path $RepoRoot 'src/DragonButler.App/DragonButler.App.csproj'
$Guide    = Join-Path $RepoRoot 'docs/使用说明-v2.txt'
$OutRoot  = Join-Path $RepoRoot '发布/v2'

if (-not (Test-Path -LiteralPath $Project)) { throw "找不到工程文件：$Project" }
if (-not (Test-Path -LiteralPath $Guide))   { throw "找不到使用说明：$Guide（T0 要求包里必须带怎么用）" }

# ---- 版本号：读 csproj 的 <Version>，去掉补位的 .0（0.1.0 -> v0.1）----
# 必须显式 -Encoding UTF8：csproj 是 UTF-8，PS 5.1 默认按 ANSI 读，
# 读完中文注释变乱码，[xml] 强转会报「Description 起始标记与结束标记不匹配」。
[xml] $xml = Get-Content -LiteralPath $Project -Raw -Encoding UTF8
$node = $xml.SelectSingleNode('//*[local-name()="Version"]')
if ($null -eq $node) { throw 'csproj 里缺少 <Version>' }
$parts = $node.InnerText.Trim().Split('.')
if ($parts.Count -ge 3 -and $parts[-1] -eq '0') { $parts = $parts[0..($parts.Count - 2)] }
$DisplayVersion = 'v' + ($parts -join '.')

$dirName = "$Product-$DisplayVersion-$Runtime"
$zipName = "$Product-$DisplayVersion-$Runtime.zip"
$outDir  = Join-Path $OutRoot $dirName
$zipPath = Join-Path $OutRoot $zipName

Write-Host ''
Write-Host "J的简单工具 v2 打包 · $Product $DisplayVersion · $Runtime" -ForegroundColor Cyan

if (-not $ZipOnly) {
    if (Test-Path -LiteralPath $outDir) {
        Write-Host "   清理旧产物目录：$dirName"
        Remove-Item -LiteralPath $outDir -Recurse -Force
    }

    # 自包含单文件：目标机器不需要装 .NET 8。T0 的对象是「本人的电脑」，
    # 但换台机器、发给别人时也不该因为少个运行时打不开。
    Write-Host "   dotnet publish（自包含单文件）"
    & dotnet publish $Project -c $Configuration -r $Runtime `
        --self-contained true `
        -p:PublishSingleFile=true `
        -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:DebugType=None `
        -p:EnableCompressionInSingleFile=true `
        -o $outDir
    if ($LASTEXITCODE -ne 0) { throw "publish 失败" }
}

if (-not (Test-Path -LiteralPath $outDir)) { throw "产物目录不存在：$outDir" }

# 去掉调试符号，放入使用说明
Get-ChildItem -LiteralPath $outDir -Filter '*.pdb' -Recurse -ErrorAction SilentlyContinue |
    Remove-Item -Force -ErrorAction SilentlyContinue
Copy-Item -LiteralPath $Guide -Destination (Join-Path $outDir '怎么用.txt') -Force

$exe = Join-Path $outDir 'JSimpleTool.exe'
if (-not (Test-Path -LiteralPath $exe)) {
    throw "包里没有 JSimpleTool.exe，这个包发出去也打不开：$outDir"
}

if (Test-Path -LiteralPath $zipPath) { Remove-Item -LiteralPath $zipPath -Force }
Compress-Archive -LiteralPath $outDir -DestinationPath $zipPath -CompressionLevel Optimal

$exeSize  = '{0:N1}' -f ((Get-Item -LiteralPath $exe).Length / 1MB)
$sizeMB   = '{0:N2}' -f ((Get-Item -LiteralPath $zipPath).Length / 1MB)

Write-Host ''
Write-Host "   双击这个：$(Join-Path $outDir 'JSimpleTool.exe')" -ForegroundColor Green
Write-Host "   exe 大小 $exeSize MB"
Write-Host "   压缩包：$zipPath（$sizeMB MB）" -ForegroundColor Green
Write-Host ''
