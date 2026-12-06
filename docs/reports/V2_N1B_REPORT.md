# v2 N1-补 交付报告：仓库改名 J-Simple-Tool

> 合并点 `0251c39` · 分支 `chore/repo-rename-jsimpletool` · 新仓库地址 <https://github.com/laopiaoke/J-Simple-Tool>

## 一句话结论

GitHub 仓库已从 `laopiaoke/Dragon-Butler` 改名为 `laopiaoke/J-Simple-Tool`，本地 remote、全仓文档里的仓库地址、随包说明里的包名一起跟上；旧地址 301 到新地址，点老链接不会断。任务栏与任务管理器显示的名字本来就是「J的简单工具」，不需要再改代码。

## 一 干了什么

1. **GitHub 仓库改名**：`PATCH /repos/laopiaoke/Dragon-Butler` → `name = J-Simple-Tool`。GitHub 会保留全部 issue、Release、Actions 历史，旧路径自动 301。
2. **本地 remote**：`git remote set-url origin https://github.com/laopiaoke/J-Simple-Tool.git`，`git fetch origin --tags` 通。
3. **全仓旧地址替换**（`laopiaoke/Dragon-Butler` → `laopiaoke/J-Simple-Tool`，13 个文件、28 增 28 删）：
   `AGENTS.md`（1 处，远端那一行）、`README.md`（5 处：徽章、Releases 链接、clone 命令）、`README.en.md`（5 处）、`RELEASE_NOTES.md`（11 处历史「已发布」行）、`docs/archive/BUILD_REPORT.md`（1）、`docs/reports/V141_REPORT.md`（1）、`V2_E1_REPORT.md`（1）、`V2_E1R_REPORT.md`（1）、`V2_M1R2_REPORT.md`（1）、`V2_N1_REPORT.md`（1，原写「仓库名与地址没改」那句已更新）、`V2_UI01B_REPORT.md`（2）、`scripts/download-ci-artifact.ps1`（2，注释里的用法示例）。
4. **随包说明包名同步**：`docs/使用说明-v2.txt` 里两处 `DragonButler-v2-v0.1-win-x64` → `JSimpleTool-v2-v0.2-win-x64`（v0.1 目录名在 N1 改名后就已不存在，属于上一轮漏改）。
5. **删掉一个误推的 tag**：`v2-n1`（`v` 开头会触发 CI 的「版本号与 tag 一致」闸门，而 csproj 里 v1 是 1.47.1、v2 是 0.2.0，对不上必红）。已在本地与远端删除。CI 只用裸名 tag（`m0` / `n1` / `r4` 这类）。

## 二 没动的地方（以及为什么）

| 位置 | 内容 | 为什么不动 |
| --- | --- | --- |
| `Dragon Butler/UpdateCheck.cs:27/30/119` | `api.github.com/repos/laopiaoke/Dragon-Butler/releases/latest`、`ReleasesUrl`、`User-Agent: Dragon-Butler-UpdateCheck` | v1 冻结区，本次任务书明确不许动。旧 URL 301 到新仓库，检查更新实际仍能工作 |
| `tests/CoordinatorProbe/Program.QueueFlow.cs:178` | `Check("边界/URL 写死仓库", src.Contains("laopiaoke/Dragon-Butler"))` | 探针断言的是 v1 `UpdateCheck.cs` 里写死的就是旧仓库名，改 v1 才需要改它 |
| `Dragon Butler/McpServer.cs:69`、`SettingsBackup.cs:27`、`docs/plugin-samples/miyoushe/MiyousheBbs.cs:212` | `dragon-butler` 内部标识 / 备份目录前缀 / seed 字符串 | 不是仓库地址，是内部标识。改了会让老备份认不出来 |
| `RELEASE_NOTES.md` 里的 `Dragon-Butler-v1.xx-win-x64-portable.zip` | 历史产物文件名 | 与已发布的资产名必须一致，改了反而对不上 |
| `scripts/package.ps1:47` `$Product = 'Dragon-Butler'` | v1 打包产物名 | v1 冻结区 |
| `%TEMP%\dragon-butler-v2` 等临时目录名 | `UiDiagnostics.cs:66`、`UiSmokeTests.Screen.cs:27`、多个 `scripts/capture-*.ps1` | 内部路径，不出现在用户视野里 |
| `AutoStart.ValueName = "DragonButler"` | 注册表 `HKCU\...\Run` 的键名 | 已经在用户机器上登记过，改了会让老条目变孤儿、自启静默失效 |

## 三 验证过什么

### 3.1 旧地址不会断

```
api  https://api.github.com/repos/laopiaoke/Dragon-Butler/releases/latest
     → 301  https://api.github.com/repositories/1435859602/releases/latest
web  https://github.com/laopiaoke/Dragon-Butler/releases/tag/n1
     → 301  https://github.com/laopiaoke/J-Simple-Tool/releases/tag/n1
new  https://github.com/laopiaoke/J-Simple-Tool/releases/tag/n1  → 200
```

### 3.2 显示名（任务书第四条顺手项）：本来就达标，不需要改代码

- exe 版本资源：`FileDescription = J的简单工具`、`ProductName = J的简单工具`、`CompanyName = JSimpleTool`、`OriginalFilename = JSimpleTool.dll`。
- 真机跑起来后 `Process.Description = [J的简单工具]`、`MainWindowTitle = [J的简单工具]`。
- 整屏截图里标题栏与任务栏都写着「J的简单工具」。

结论：这一条在 N1 改名那一轮就已经满足，本轮只做确认，没有改 `AssemblyTitle` / `Product`，避免为了「看起来更彻底」去动已经正确的东西。

### 3.3 闸门

- `scripts/verify.ps1 -SkipUi`：主工程 0 警告 0 错误 / 探针 22 组 / v2 Core 257 通过 / 文件大小 OK → `闸门通过：可以合进 main。`
- `scripts/verify.ps1 -Quick`（pre-push 钩子那一套）：同上再加 v2 真启动 62 通过（2m42s）→ 退出码 0。
- 推 main 成功，CI run [47585265785](https://github.com/laopiaoke/J-Simple-Tool/actions/runs/47585265785)：构建与验收 ✅（12 个 step 全绿，「版本号与 tag 一致」按预期 skipped——这是 main 推送不是 tag）、v2 程序包 ✅。

### 3.4 产物与 CI 包逐项对照

下载方式：`scripts\download-ci-artifact.ps1 -ArtifactId 15960920292 -Out <本地>` —— 66,918,222 B，用时 4 分 4 秒，平均 **267 KB/s**（比上一轮的 1,502 KB/s 慢，链路本来就抖，脚本会自动续传不用人盯）。

| 项目 | 本地产物 | CI 产物 | 是否一致 |
| --- | --- | --- | --- |
| exe 字节 | 72,370,410 | 72,358,286 | 差 12,124 B（单文件包每次注入的运行时/元数据有差异，长期如此） |
| exe SHA256 | `E036A861AE175A89BD8489C29CC625C6B9BEBA031C4DD9E97C1D91BE66B12C55` | `4898E0DB7011D1C1C0AFC6D4C41101A2EDED9623727AD8A7BA82B4DEE8735907` | 不同（同上，字节差异导致） |
| `FileVersion` | 0.2.0.0 | 0.2.0.0 | 一致 |
| `ProductVersion` | `0.2.0+0251c3920d25cfa9c96b277962c76b4e5f67a956` | `0.2.0+0251c3920d25cfa9c96b277962c76b4e5f67a956` | **一致**（同一提交，说明两边都从 `0251c39` 出发） |
| `ProductName` | J的简单工具 | J的简单工具 | 一致 |
| `怎么用.txt` | 14,242 B | 14,242 B | **字节相同**（SHA256 一致） |
| zip 字节 | 66,770,977 | 66,918,222 | 差 147,245 B |

要点：`ProductVersion` 里的提交号两边都是 `0251c39`，说明 CI 与我本地构建自同一份代码；`怎么用.txt` 逐字节相同，说明随包说明没有在某一侧漏更新（`使用说明-v2.txt` 的包名改对了）。字节差异只来自单文件打包本身的非确定性，按既定规矩以本地产物为准。


## 四 要你注意的

① **发布页新地址**：<https://github.com/laopiaoke/J-Simple-Tool/releases>。老链接（`laopiaoke/Dragon-Butler/releases/tag/n1`）仍然能打开，GitHub 会跳过来，但转发到别处时建议直接用新的。

② **本地 git 目录名没改**：`C:\Desktop\Dragon-Butler` 还是老名字。改目录名会让所有脚本里的绝对路径（探针、打包、取证）一起失效，收益只是「看起来一致」。要改的话单独说，我按整仓路径替换做一次。

③ **v1 冻结区里还留着旧仓库地址**：`Dragon Butler/UpdateCheck.cs` 每次检查更新都会请求 `api.github.com/repos/laopiaoke/Dragon-Butler/releases/latest`。现在它能 301 到新仓库，所以 v1 的检查更新仍然可用；但如果哪天 GitHub 改掉 rename 重定向策略，v1 的检查更新会先失效。按任务书这一条属冻结区，我没动。
