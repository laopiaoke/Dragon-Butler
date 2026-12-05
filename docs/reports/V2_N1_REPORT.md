# v2 / N1 改名交付报告

版本：`0.2.0`（`FileVersion` / `AssemblyVersion` 同步为 `0.2.0.0`）
分支：`feat/v2-n1-rename` → 合并点并入 `main`

## 〇 第 0 步结论（CI 产物下载）

任务书前置问题：上次拆包下载慢到不可用，先摸清加速方式与可用的标准命令。

### Steam++ 到底怎么加速的

两种手段同时在做，都能看到痕迹：

1. **改 hosts**。`C:\Windows\System32\drivers\etc\hosts` 有 8,878 字符 / 274 行，把 `github.com`、`api.github.com`、`objects.githubusercontent.com`、`release-assets.githubusercontent.com` 等 30 个域名全部指到 `127.0.0.1`。
2. **本机 MITM**。`Steam++.Accelerator.exe`（pid 8976）监听 `0.0.0.0:443`，用自签证书接管 `127.0.0.1:443` 的 TLS，再转发到真实 IP。

系统代理是关的（`ProxyEnable=0`，`ProxyServer=http://127.0.0.1:65533` 且该端口无人监听），也没有代理环境变量——所以**流量走向完全由 hosts 决定**，跟「有没有设代理」无关。这也解释了为什么清掉代理设置一点用都没有。

### 实测：加速反而更慢

在同一台机器上，对同一个 GitHub 产物反复测：

| 走法 | 实测速度 |
| --- | --- |
| hosts → Steam++（默认状态） | 41.4 KB/s |
| `--resolve api.github.com:443:20.205.243.168`（绕过 hosts 直连） | 41.5 KB/s |
| 直连 blob 存储（`productionresultssa17.blob.core.windows.net`） | 43 KB/s |
| 8 路并行各 1 MB | 37 KB/s（总速不涨） |
| blob 经 Steam++ MITM（`--resolve …:127.0.0.1` + `-k`） | 34 KB/s |
| 单连接 20 MB 持续 400 秒 | 39 KB/s（15,908,864 B / 400.0 s） |

**对照**：同一时刻从国内 npm CDN 拉包 4.17 MB / 0.7 秒，**5,465 KB/s**。机器带宽没问题，慢的是国际链路这一段。

公共镜像也试过，全都更差或不通：`gh-proxy.com` 22 KB/s、`ghproxy.cfd` 16 KB/s，`ghfast.top` / `ghproxy.cc` / `gh.llkk.cc` / `mirror.ghproxy.com` / `ghp.ci` / `cdn.jsdelivr.net` 要么超时要么空响应。

结论：**没有能让它变快的走法**，包括 Steam++ 自己。所以第 0 步的落点不是「加速」，是「让慢变成可以等的」。

### 定下的标准下载命令

GitHub 的产物下载会 302 跳到 `productionresultssa17.blob.core.windows.net`，支持 Range 请求。断点续传实测有效（先 `-r 0-3145727` 拿到 1,522,612 B，再 `-C -` 续上 1,522,604 B）。据此定标准：

```
curl -sL --ssl-no-revoke -C - \
     --retry 3 --retry-delay 2 --retry-all-errors \
     --connect-timeout 15 --max-time 180 \
     -H "Accept: application/vnd.github+json" \
     -H "Authorization: Bearer <token>" \
     -o <本地文件> <artifact 或 release asset 的 API 地址>
```

要点：`-C -` 断点续传（连接断了从断点接着来，不重头）；`--retry-all-errors` 让浏览器不把断流当致命错误；`--max-time 180` 每轮给个上限，卡死就重来；`--ssl-no-revoke` 绕开本机证书吊销检查（`CRYPT_E_NO_REVOCATION_CHECK`）。外面再套一层循环直到字节数达标。

已固化成 `scripts/download-ci-artifact.ps1`（两个入口：`-ArtifactId` 走 Actions 产物，`-ReleaseTag` 走 Release 资源），用法：

```powershell
powershell -NoProfile -File scripts\download-ci-artifact.ps1 -ArtifactId 15944805825 -Out "$env:TEMP\ci.zip"
powershell -NoProfile -File scripts\download-ci-artifact.ps1 -ReleaseTag v1.47.1 -AssetName '*runtime-dependent*' -Out "$env:TEMP\r.zip"
```

### 实测速度（用这套命令跑出来的）

- 2,868,096 B 用时 1 分 15 秒，平均 **37 KB/s**
- 66,918,187 B 用时 **19 分 43 秒**，平均 **58 KB/s**

所以一个 66 MB 的包按 20–30 分钟估，不再当它是「下载失败」。

## 一 这次改了什么

对外名从「一条龙管家 / Dragon-Butler」换成 **J的简单工具**（英文 **J's Simple Tool**，按字面直译）。

| 位置 | 改前 | 改后 |
| --- | --- | --- |
| Launcher 窗口标题 / 顶部标题 / `AutomationProperties.Name` | 一条龙管家 | J的简单工具 |
| 关于页标题 | Dragon-Butler 一条龙管家 | J的简单工具 |
| 程序集名 / 产物 | `DragonButler.App.exe` | `JSimpleTool.exe` |
| 进程名 | `DragonButler.App` | `JSimpleTool` |
| 包名 / 发布目录 | `DragonButler-v2-v0.1-win-x64` | `JSimpleTool-v2-v0.2-win-x64` |
| CI artifact 名 | `dragonbutler-v2-<run>` | `jsimpletool-v2-<run>` |
| csproj 产品名 / 标题 / 说明 | 空 / 空 / 空 | J的简单工具 / J的简单工具 / 替你在挂机软件里按下开始… |
| 版本号 | 0.1.0 | 0.2.0 |
| 《怎么用》标题、正文里的双击对象 | 一条龙管家 / `DragonButler.App.exe` | J的简单工具 / `JSimpleTool.exe` |

### 刻意没改的三处，以及理由

1. **命名空间 `DragonButler.*` 与源码目录 `src/DragonButler.App/` 不动。** v1（`Dragon Butler/`）与 v2 共用 `DragonButler` 前缀，改命名空间必然要动 v1 的 `namespace DragonButler;`——那是冻结区。
2. **`AutoStart.ValueName` 保持 `"DragonButler"`**（`src/DragonButler.App/M1/AutoStart.cs:27`）。这一项是注册表 `HKCU\...\Run` 里已登记条目的键。改名等于让老版本登记的那一条变孤儿：设置里显示「已开」、系统里那条却删不掉，而且新旧两名并存会开机拉起两个进程。已在代码里补 `<remarks>` 说明它是数据格式的一部分。
3. **v1 的 `README.md` / `RELEASE_NOTES.md` / `docs/使用说明.txt` 里的旧名保持原样**——那描述的是 v1 这个产品。v2 自己的说明在 `docs/使用说明-v2.txt`，那里面的旧名已改（只剩第 274 行「v1 老版本的『一条龙管家』还在」，说的是 v1，故意保留）。

## 二 验收逐条自查

| 项 | 结果 | 实际做了什么 |
| --- | --- | --- |
| 全仓搜旧名零残留（冻结区除外） | ✅ | `DragonButler.App.exe` 在非冻结区 **0 命中**；`一条龙管家` 只剩 v1 文档、v1 探针断言、`docs/使用说明-v2.txt:274`（说的是 v1） |
| 编译 0 警告 | ✅ | `dotnet build DragonButler.sln -c Release` → `0 个警告 0 个错误` |
| UI 测试全过 | ✅ | `失败: 0，通过: 62，总计: 62`（2m42s） |
| Core 测试全过 | ✅ | `失败: 0，通过: 257` |
| 真机打开确认标题 | ✅ | 见下（截图 `docs/proto/v2n1_01_title.png`） |
| CI 包下载核对照做 | 见第四节 | |

### 真机确认

启动 `src\DragonButler.App\bin\Release\net8.0-windows\JSimpleTool.exe` 后：

- 进程名 `JSimpleTool`，pid 常态
- 窗口标题 `J的简单工具`（`GetWindowText` 读到，非猜测）
- 界面顶部「J的简单工具」+ 副标题「点一张卡，开一扇窗」
- 卡片：一条龙 / 真机 / 演示 / 设置 / 关于
- 底部「窗口摆法 · [效] [经] · 退出」
- 关掉后残留进程 0

截图是真机 `PrintWindow`（`PW_RENDERFULLCONTENT`）拍的 400×840，能看见真实窗口镶边与字体渲染。

## 三 自我修复日志

### 3.1 批量替换把 `namespace DragonButler.App;` 也改了

- **现象**：跑完批量替换后 Solution 无法编译，12 个 `.cs` 的命名空间变成 `namespace JSimpleTool;`。
- **定位**：我用的正则是 `DragonButler\.App(?![\\.])`，它对 `namespace DragonButler.App;` 也命中（后面是分号，不是点、不是反斜杠）。
- **改动**：把 `namespace JSimpleTool;` 全量还原成 `namespace DragonButler.App;`（12 个文件），并把剩余替换改成带明确边界的字符串对（`"DragonButler.App.exe"` → `"JSimpleTool.exe"`、`Get-Process ... DragonButler.App` → `JSimpleTool`），不再用宽正则。
- **复测**：solution 编译 0/0，Core 257 + UI 62 全绿。

### 3.2 同一批替换污染了源码路径

- **现象**：`ReadAppSource(@"src/DragonButler.App/M1/...")` 变成 `src/JSimpleTool/M1/...`，UI 测试会读不到文件；`package-v2.ps1` 的 `$Project` 路径也断了。
- **定位**：`(?![\\.])` 允许 `DragonButler.App/M1` 这种「点后跟斜杠」的命中。
- **改动**：把 `src/JSimpleTool`、`src\JSimpleTool` 全部还原为 `src/DragonButler.App`、`src\DragonButler.App`；`Path.Combine(dir, "src", "JSimpleTool", "bin")` 同理。
- **复测**：`JSimpleTool` 在 `src/` 与 `tests/` 里只剩合法的 exe 文件名。

### 3.3 《怎么用》换行被 `-split` 吃掉

- **现象**：改完标题后文件变成 `cr=487 lf=333`（原本全 CRLF）。
- **定位**：用 `$t -split "`r`n"` 拆行再 `-join` 回来，PS 的 `-split` 对 `"`r`n"` 按字符类处理，把 `\r` 和 `\n` 分别当分隔符，于是部分换行被拆成单独 `\n`。
- **改动**：用 `[regex]::Escape($CRLF)` 做分隔符重新拼；写完用正则分别数 `crlf` / 孤立 `cr` / 孤立 `lf`。
- **复测**：`crlf=291 loneCR=0 loneLF=0 lines=292`，BOM `255,254` 仍在。

## 四 产物与两处比对

合并点 `cc20324`，tag `n1`。CI 产物是 run `47580402370` 的 `jsimpletool-v2-169`，用第 0 步那套命令下载：66,918,238 B，用时 1 分 43 秒，平均 1,502 KB/s（这一趟网络状态好，比第 0 步测的 58 KB/s 快得多，说明那 37–58 KB/s 是链路抖动，不是固定上限）。

| 项目 | 本地 | CI | 结论 |
| --- | --- | --- | --- |
| `JSimpleTool.exe` 字节 | 72,370,406 | 72,358,291 | 本地大 12,115 B（单文件包重新压缩的固定差额，与上一版 12,121 B 同一量级） |
| exe SHA256 | `D57B10E6ED0A23C249507C3A46D19415C5F626FD442CBBDAAAE698DF519FCED6` | `5CAC798810C9AC25868EB42A7786AFBD9788186A5164919D1269ABB8A515EFA9` | 随字节数一起变 |
| `ProductVersion` | `0.2.0+cc20324754c7b5f1c037747459460f93954966f9` | 同左 | **一致** |
| `ProductName` | `J的简单工具` | `J的简单工具` | **一致**（这是改名的直接证据：exe 元数据里读出来的就是新名字） |
| `怎么用.txt` 字节 | 14,246 | 14,246 | 一致 |
| `怎么用.txt` SHA256 | — | 与本地相同 | 一致 |
| zip 字节 | 66,770,984 | 66,918,238 | CI 的 zip 大 147,254 B（压缩方式不同） |

本地产物另跑了 `--mute-read` 冒烟：`muted=False 音量=40%`，退出码 0，跑完无残留进程。

### 这一轮顺带修掉的一个坑

第一次跑 `package-v2.ps1` 直接失败：

```
The 'Description' start tag on line 26 position 6 does not match the end tag of 'PropertyGroup'.
```

根因是 `[xml] $xml = Get-Content -LiteralPath $Project -Raw` —— PS 5.1 的 `Get-Content` 默认按 ANSI（GBK）读，而这个 csproj 是 UTF-8、里面带中文注释，换行字节被误读之后 XML 结构就散了。修法是显式 `-Encoding UTF8`，并留了一行注释说明为什么不能省。v1 的 `package.ps1` 是完全相同的写法，一起补上了——之前它没炸只是因为 v1 的 csproj 那几行注释恰好没触发。

## 五 还没做到 / 要人注意

1. **仓库名与 GitHub 仓库地址没改**（仍是 `laopiaoke/J-Simple-Tool`）。改名会动 git remote、Issues、Release 链接、README 里所有徽章，属于另一件事，本轮没做。
2. **v1 侧三个探针断言仍写「一条龙管家」**（`Program.Backup.cs:182`、`Program.Hotkey.cs:101`、`Program.Weekly.cs:240`、`HomePrototype.xaml:93`）。它们测的是 v1 冻结区的行为，v1 的名字没变，所以保持原样。
3. **Windows 任务栏、Alt+Tab、文件属性和任务管理器里显示的是 `JSimpleTool`**（可执行文件名），不是「J的简单工具」。单文件发布时任务栏显示名取自 exe 文件名，要显示中文得另配 `AssemblyTitle` 之外的东西，本轮按「直译英文名」的指令保留了 `JSimpleTool` 这个文件名。
4. **注册表自启条目名还是 `DragonButler`**（见第一节第 2 条）。
5. 历史报告 `docs/reports/V2_*` 里的旧名一律未改——它们是当时的交付记录。
