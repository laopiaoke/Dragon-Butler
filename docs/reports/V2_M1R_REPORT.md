# V2_M1R 交付报告 · 判定机接上真实进程

**Branch** `feat/v2-m1r-realrun` · **对比** `main...HEAD` · **13 文件 +1631 行** · **6 个提交**

## 〇 一句话结论

M1 的判定机原本跑在虚拟时钟上——时间是我们自己拨的，进程是我们编的。这一轮把它接到了**真实进程**与**真实磁盘**上：崩溃、无进展、进度增长三条链全部在真机上跑通，证据是四张 1920×1080 真机截图与三条真机日志，不是「应该没问题」。

## 一 为什么必须做这件事

`#M1` 交付时判定机的逻辑是对的，但它验的是一段被我们摆布的时间线：`DemoRun` 按预设节奏喂信号，喂什么它就判什么。这种情况下「判定正确」与「判定器只会重复我们喂进去的东西」分不开。

`#M1R` 的要求是把它拽到现实里：进程真的会崩、下载真的会卡、磁盘真的会长。**只有现实能证伪判定器。**

## 二 Core 层：两个新件

### `src/DragonButler.Core/M1/ProcessRun.cs`

把 `RunSupervisor` 接到一个真实 `Process` 上。

| 方法 | 做什么 | 关键判断 |
|---|---|---|
| `Start(fileName, args, workDir, now)` | 起一个新进程并盯上 | `Process.Start` 返回 null 也算失败，不当成「起来了」 |
| `Attach(pid, now)` | 盯一个已经在跑的进程 | 换 pid 前先 `DetachProcess()` |
| `FeedProgress(reading, note, now)` | 喂一次磁盘读数 | **判据是「读数变大」，不是「读数存在」** |
| `Tick(now)` | 每拍一次墙钟 | 转给判定机，让它有机会看「多久没进展」 |

`FeedProgress` 那一条是这一轮最要紧的设计判断。卡住的下载照样有文件大小——拿「有读数」当进展，就永远等不到无进展告警。只有读数**变大**才算往前走。

信号源挂不上时（`EnableRaisingEvents` 抛异常），直接 `SignalSourceFailed` 当场判失败，不带「只能等 120 分钟超时」的降级状态开跑。这是 X-06 裁决二的落地位置。

### `src/DragonButler.Core/M1/DirectorySizeProbe.cs`

`Measure(directory)` 每次**重新遍历**全部文件累加长度，不缓存文件清单——缓存了就只看得到老文件增长，新分片全漏。`Describe(bytes)` 做 GB / MB / KB 三档换算。

## 三 App 层：真机面板

`src/DragonButler.App/M1/RealRunSession.cs` + `RealRunPanel.cs`，启动器上多一张「真机」卡。

**刻意没有「按一下模拟崩溃」的按钮。** 想验崩溃就真去杀那个进程——这是这张卡存在的全部意义。

三个联调钩子（只影响这张卡，产品路径不受影响）：

| 环境变量 | 作用 |
|---|---|
| `DRAGONBUTLER_REALRUN_PID` | 盯指定 pid |
| `DRAGONBUTLER_REALRUN_DIR` | 盯指定目录 |
| `DRAGONBUTLER_REALRUN_THRESHOLD_SECONDS` | 临时调小无进展阈值（产品默认仍是 30 分钟） |

## 四 真机证据

### 4.1 跟踪真实下载

盯的是正在跑的原神本体下载（`HYP` 进程 + 落盘目录）。

```
盯谁 = 盯着 pid 27428，盯 games\Genshin Impact Game
[t0] 磁盘 = 29.12 GB     状态 = 运行中
[t8] 磁盘 = 29.57 GB
留痕  Running · 进程已启动，信号源已挂上
      信号 09:46:47 → 留痕 09:46:47（0 毫秒）
喊人记录  还没有喊过
```

`m1r-real-1.png` / `m1r-real-2.png`（1920×1080）

### 4.2 崩溃链

真进程 `cmd /c "timeout /t 8 >nul & exit 9"`，8 秒后以 9 退出。

```
[崩溃前] 状态 = 运行中     盯着 pid 18268
[崩溃后] 状态 = 已失败
[崩溃后] 磁盘 = 磁盘上已经 29.57 GB，进程退出码 9
[崩溃后] 详情 = 进程异常退出，退出码 9
留痕  Failed · 进程异常退出，退出码 9
      信号 09:48:51 → 留痕 09:48:51（0 毫秒）
喊人  工具跑失败了 / v2 M1 还没有接入推送渠道，这条只记在本地留痕里。
```

退出码 9 是进程自己给的，不是我们编的。`m1r-crash-before.png` / `m1r-crash-after.png`

### 4.3 无进展链

真实目录写 2 MB 后不再变 + 真实进程活 40 秒不退出，阈值调成 6 秒。

```
[启动]  运行中 / 磁盘 1.9 MB / 喊过 0
[9s]    状态 = 没进展 · 已喊过一次    喊过 = 1
[19s]   状态 = 没进展 · 已喊过一次    喊过 = 1
留痕  NoProgress · 已经 6 秒没有任何进展
      信号 09:51:25 → 留痕 09:51:31（6.0 秒）
```

19 秒时仍然只有一条——**不重复喊**是这条链的另一半。`m1r-stall-before.png` / `m1r-stall-fired.png`

### 4.4 重新盯上（真机跑出来的三条修复）

| 现象 | 根因 | 修法 |
|---|---|---|
| 点「重新找进程盯上」毫无反应 | `AttachRealTarget` 见上一轮还活着就短路返回 | 手动按一定重扫，并把结果写成一句能看见的话（`AttachNote`） |
| 换 pid 后旧进程的退出码被判成新一轮结论 | 换进程时没退订旧 `Process.Exited` | `Attach` 先 `DetachProcess()` 再 `BeginRun` |
| 扫到同一个 pid 时留痕被清空 | 无脑 `Watch` 会重置判定机 | 同 pid 且未定案时直接返回，不动判定机 |

产品路径实测：

```
产品路径应当盯上 pid=27428
[开卡]   状态 = 运行中     盯谁 = 盯着 pid 27428，盯 games\Genshin Impact Game
[开卡]   留痕条数 = 1
[重扫后] 提示 = 重新扫过：还是 pid 27428，没换。
[重扫后] 留痕条数 = 1        留痕没被清掉 = True
```

`m1r-reattach-note.png`

## 五 测试

**新增 12 条断言**：`ProcessRunTests` 10 条 + `ProcessRunReattachTests` 2 条。

覆盖：真进程非零退出判失败带真实退出码 / 零退出只进 `WaitingAfterExit` 不判成功 / 起不来的进程当场判失败 / 不存在的 pid 当场判失败 / 读数变大才算进展（100→100 false、100→50 false、100→200 true）/ 读数不变超阈值喊一次且只喊一次 / 进程退出后不等阈值 / 目录测量含子目录 / 目录不存在返回 0 / `Describe` 四种换算 / **换进程后旧进程的退出不再影响这一轮** / **换进程后这一轮的退出码是新的那个**。

### 写测试时踩的三处

1. `Assert.Equal(0, sup.Notifications.Records.Count)` → `xUnit2013: Do not use Assert.Equal() to check for collection size`。改 `Assert.Empty`。
2. `读数一直不变_超过阈值就喊一次` 断言 `sup.IsDecided` 失败。**根因是测试写错了**：`RunJudge.CheckNoProgress` 只把 `_phase` 切到 `NoProgress` 并记一条，**刻意不写 `_verdict`**——无进展是「叫人过来看看」，跑本身继续，后面真跑成了照样算成功。改成断言 `Phase == NoProgress` + `IsDecided == false` + `Single(Records)`。
3. 重扫测试里 `DateTimeOffset deadline = Now.AddSeconds(20)` 用了夹具的 09:00，而实际时间是 10:00 → 循环第一轮就退出、`IsDecided` 为 false。改成 `DateTimeOffset.Now.AddSeconds(20)`。

## 六 验证总账

```
主工程编译          警告 0 / 错误 0
v1 功能断言         22 组全绿
v2 Core 单测        55 条全绿（原 43 + 新 12）
v2 FlaUI 真启动     13 条全绿
文件大小闸门        OK（白名单 14 个存量文件）
收起态零滚动        fold summary=True start=True add=True
```

## 七 施工中发现但没动手

1. **推送渠道还是空的**：`NoChannelPushSink` 让所有喊人都落成「只记在本地留痕里」。M3 会接真渠道，这一轮不碰。
2. **盯谁靠进程名猜**：`HYP,launcher` 是硬编码的进程名。启动器改名就得改代码——`RealRunProcessNames` 这个常量该进设置，但那是 UI01b 之后的事。
3. **产品路径下找不到进程时不会自动重试**：只会在面板上写「启动器现在没在跑」，要用户手动再点。自动轮询扫进程属于「顺手做」，不在 M1R 范围。
4. **一条龙端到端真跑还没做，卡在登录**：原神本体已经下完（140.04 GB / 2975 文件，`chunk`、`staging` 已清空），`YuanShen.exe` 能启动、6 秒出主窗、标题「原神」，说明 `installPath` 填对了。但游戏停在登录界面——`AppData\LocalLow\miHoYo\原神\SDKCache` 不存在，说明这台机器从没登录过。**登录要账号密码，这一步我不碰**：不做、不代填、不读取任何凭据。所以在用户自己登录之前，「下载完成 → 一条龙真跑 → 收尾无残留」这一段端到端**没有跑过**。

## 八 原神本体下载与启动验证（补充）

| 项 | 结果 |
|---|---|
| 下载总量 | 140.04 GB / 2975 文件（`chunk`、`staging` 归零，`Audio_Chinese_pkg_version` 已落） |
| 峰值速率 | 约 27 MB/s（19 分钟下了约 30 GB 的稳定段） |
| 磁盘余量 | 下载完成后剩 231.5 GB |
| `installPath` | `C:\Program Files\miHoYo Launcher\games\Genshin Impact Game`（写进 `C:\APP\BetterGI\User\config.json`，原文件备份为 `config.json.bak-m1r`） |
| 启动验证 | `YuanShen.exe` 直接跑起来，**6 秒出主窗**，`MainWindowTitle = 原神`，无崩溃（`m1r-game-launched.png`） |
| 登录态 | **没有**。`SDKCache` 不存在，游戏停在登录界面 |
| 关闭 | `CloseMainWindow()` 后进程归零，无残留 |

原神本体装的是 `140 GB` 而不是先前估的 105 GB——这个数字本身值得记下来，以后估下载时间别再按 105 算。

## 九 改动清单

**新增（11）**：`src/DragonButler.Core/M1/ProcessRun.cs`、`DirectorySizeProbe.cs`、`src/DragonButler.App/M1/RealRunSession.cs`、`RealRunPanel.cs`、`tests/DragonButler.Core.Tests/ProcessRunTests.cs`、`ProcessRunReattachTests.cs`、`scripts/capture-m1r-real.ps1`、`capture-m1r-crash.ps1`、`capture-m1r-stall.ps1`、`capture-m1r-reattach.ps1`、`capture-m1r-reattach2.ps1`

**改动（2）**：`src/DragonButler.App/MainWindow.xaml`（「真机」卡）、`MainWindow.xaml.cs`（接线 + 三个联调钩子 + `AttachRealTarget`）
