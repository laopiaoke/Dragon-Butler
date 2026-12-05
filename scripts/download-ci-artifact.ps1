# 下载 GitHub Actions 产物 / Release 资源的标准做法（v2 / CHAIN-1 第 0 步定）
#
# 为什么要有这个脚本：这条链路实测只有 30–45 KB/s，一个 66 MB 的包要下半个多小时。
# 慢的根源不是命令写法，是到 GitHub/Azure 的国际链路（见下方实测数据）：
#   单连接直连 blob            39 KB/s
#   8 路并行各 1 MB            37 KB/s   ← 并行不提速，说明瓶颈是总带宽不是单连接
#   走 Steam++（hosts→本机443） 41 KB/s   ← hosts 加速对命令行没有实际提速
#   绕过 Steam++ 直连真实 IP     39 KB/s
#   国内 npm CDN（对照组）    5,465 KB/s  ← 机器带宽没问题，是国际链路慢
#   gh-proxy.com / ghproxy.cfd   22 / 16 KB/s ← 公共镜像更慢
#
# 结论：既然快不起来，就把「慢」变成可承受——断点续传 + 自动重试，断了不重头再来。
# 一个 66 MB 的包约 30 分钟；中途断线会自动接上，不用人盯着。
#
# 用法：
#   powershell -NoProfile -File scripts\download-ci-artifact.ps1 -ArtifactId 15930944387 -Out C:\tmp\ci.zip
#   powershell -NoProfile -File scripts\download-ci-artifact.ps1 -ReleaseTag v1.47.1 -AssetName '*portable*' -Out C:\tmp\x.zip

param(
    [string]$ArtifactId = "",
    [string]$ReleaseTag = "",
    [string]$AssetName = "*",
    [Parameter(Mandatory = $true)][string]$Out,
    [int]$MaxRounds = 60,
    [int]$RoundSeconds = 180
)

$ErrorActionPreference = "Stop"
$parent = Split-Path -Parent $Out
if ($parent -and -not (Test-Path $parent)) { New-Item -ItemType Directory -Force -Path $parent | Out-Null }

# ---- 解析出真正要下的 URL 与期望字节数 ----
$url = $null
$expect = 0

if ($ArtifactId) {
    $meta = & curl.exe -s --ssl-no-revoke -H "Accept: application/vnd.github+json" `
        -H "Authorization: Bearer $(& gh auth token)" `
        "https://api.github.com/repos/laopiaoke/J-Simple-Tool/actions/artifacts/$ArtifactId" 2>$null
    $node = $meta | ConvertFrom-Json
    $expect = [int64]$node.size_in_bytes
    Write-Host ("产物 {0}，{1:N0} B（{2:N1} MB）" -f $node.name, $expect, ($expect / 1MB))
    $url = "https://api.github.com/repos/laopiaoke/J-Simple-Tool/actions/artifacts/$ArtifactId/zip"
}
elseif ($ReleaseTag) {
    $rel = & gh release view $ReleaseTag --json assets | ConvertFrom-Json
    $asset = $rel.assets | Where-Object { $_.name -like $AssetName } | Select-Object -First 1
    if (-not $asset) { throw "Release $ReleaseTag 里没有名字像 $AssetName 的资源" }
    $expect = [int64]$asset.size
    Write-Host ("资源 {0}，{1:N0} B（{2:N1} MB）" -f $asset.name, $expect, ($expect / 1MB))
    $url = $asset.url
}
else {
    throw "要么给 -ArtifactId，要么给 -ReleaseTag"
}

# ---- 断点续传循环 ----
$sw = [Diagnostics.Stopwatch]::StartNew()
$token = & gh auth token
for ($round = 1; $round -le $MaxRounds; $round++) {
    $have = if (Test-Path $Out) { (Get-Item $Out).Length } else { 0 }
    if ($expect -gt 0 -and $have -ge $expect) { break }

    $pct = if ($expect -gt 0) { $have * 100.0 / $expect } else { 0 }
    Write-Host ("第 {0} 轮：已有 {1:N0}/{2:N0} B（{3:N1}%）" -f $round, $have, $expect, $pct)

    $curlArgs = @(
        '-sL', '--ssl-no-revoke', '-C', '-',
        '--retry', '3', '--retry-delay', '2', '--retry-all-errors',
        '--connect-timeout', '15', '--max-time', "$RoundSeconds",
        '-o', $Out
    )
    if ($ArtifactId) {
        $curlArgs += @('-H', 'Accept: application/vnd.github+json', '-H', "Authorization: Bearer $token")
    }
    $curlArgs += $url

    & curl.exe @curlArgs 2>$null
    $rc = $LASTEXITCODE

    $now = if (Test-Path $Out) { (Get-Item $Out).Length } else { 0 }
    if ($now -le $have) {
        # 这一轮一个字节都没多，说明卡死了；歇一下再来
        Write-Host ("  这一轮没有进展（curl 退出码 {0}），等一会儿再试" -f $rc)
        Start-Sleep -Seconds ([Math]::Min(5 * $round, 30))
    }
}

$sw.Stop()
$n = if (Test-Path $Out) { (Get-Item $Out).Length } else { 0 }
$speed = $n / 1024.0 / [Math]::Max($sw.Elapsed.TotalSeconds, 0.1)
Write-Host ""
Write-Host ("下完了：{0:N0} B，用时 {1:N0} 分 {2:N0} 秒，平均 {3:N0} KB/s" -f $n, $sw.Elapsed.TotalMinutes, $sw.Elapsed.Seconds, $speed)

if ($expect -gt 0 -and $n -ne $expect) {
    Write-Host ("字节数对不上：期望 {0:N0}，实际 {1:N0}，差 {2:N0} B。再跑一次本脚本会接着下。" -f $expect, $n, ($expect - $n))
    exit 2
}

Write-Host "字节数与服务器报的一致"
exit 0
