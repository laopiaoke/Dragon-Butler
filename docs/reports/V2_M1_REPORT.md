# v2 M1 交付报告：一条龙闭环重做

基线 `01713c4`（M1-PRE 合并后）。分支 `feat/v2-m1`。

## 〇 一句话结论

11/27 的三个故障在判定层已经不可能「静默发生」：非零退出 1 秒内定案并喊人、信号源挂不上当场判失败、无进展超过 30 分钟主动喊一次。三条链各有断言守着，界面把四种结局如实写出来。**但 v2 还没有真的跑一条龙，也没有真的推送通道**——本轮做的是判定与留痕，不是把 BetterGI 接上；这一点第六节说清。

## 一 修改清单

| 文件 | 性质 | 做了什么 |
|---|---|---|
| `src/DragonButler.Core/M1/RunModel.cs` | 新增 | 七个阶段的 `RunPhase`、五类 `RunSignalKind`、`RunSignal` / `RunVerdict` / `RunRecord`。`RunRecord` 记三个时刻（信号发生 / 判定 / 落账），`LatchedWithinOneSecond` 由它派生 |
| `src/DragonButler.Core/M1/RunJudge.cs` | 新增 | 判定机。事实锁存：一旦定案，后来的信号不翻案；`ProcessExit` 非零立刻 `Failed`，零只进 `WaitingAfterExit`；无进展按阈值报警且同一段只报一次 |
| `src/DragonButler.Core/M1/NotifyLedger.cs` | 新增 | 喊人账本。`Sent` / `ChannelUnavailable` / `Failed` 三态都落账，`BlockedReason()` 供唯一出口判定 |
| `src/DragonButler.Core/M1/ResumeHonesty.cs` | 新增 | 续跑诚实化：`LooksLikeFullRestart` 与 `DescribeRestart`，只出文案，不改行为 |
| `src/DragonButler.Core/M1/PushSink.cs` | 新增 | `IPushSink` 接口 + `NoChannelPushSink`。把「判定」（可测）与「本机有没有通道」（环境事实）分开 |
| `src/DragonButler.Core/M1/RunSupervisor.cs` | 新增 | 门面：四入口 + `Tick` + 唯一推送出口 `Push`。所有喊人都经过它，通道不可用时只留痕不发送 |
| `tests/DragonButler.Core.Tests/RunJudgeCrashTests.cs` | 新增 | 崩溃链 8 条 |
| `tests/DragonButler.Core.Tests/RunJudgeNoProgressTests.cs` | 新增 | 无进展链 10 条 |
| `tests/DragonButler.Core.Tests/NotifyLedgerTests.cs` | 新增 | 账本 6 条 + 续跑文案 6 条 |
| `tests/DragonButler.Core.Tests/RunSupervisorTests.cs` | 新增 | 门面与喊人 12 条（含三种通道结局） |
| `src/DragonButler.App/M1/DemoRun.cs` | 新增 | 演示用的虚拟时钟与五种故障重放。判定一旦定案不翻案，所以每轮重新开一局 |
| `src/DragonButler.App/M1/DragonRunPanel.cs` | 新增 | 功能窗内容：状态行、详情、阈值说明、重跑告知、五个按钮、留痕区、喊人记录 |
| `src/DragonButler.App/MainWindow.xaml` | 改 | 启动器第一张卡「一条龙」（`Launcher_Card_Dragon`） |
| `src/DragonButler.App/MainWindow.xaml.cs` | 改 | `CardDragon_Click` 打开演示面板；字段 `_demo` / `_dragonRefresh` |
| `scripts/capture-m1.ps1` | 新增 | 真机自测：起 App → 点一条龙 → 逐个重放 → 读 UIA 状态文本 → 截图 → 退出并核对进程已结束 |
| `docs/proto/v2-m1-1..5-*.png` | 新增 | 五张真机截图 |

未改动：`Dragon Butler/` 全目录（冻结区）、`AppState`、`QueueService`、`MorningReport`、120 分钟硬顶、`ScheduleEnabled`×`AwayStartEnabled` 互斥。

## 二 三故障逐一对照表

### X-06 崩溃未判定

| 判据（`docs/plans/m1-criteria.md`） | 实现 | 测试 | 证据 |
|---|---|---|---|
| 非零退出后 1 秒内产生含退出码与时间戳的留痕 | `RunJudge.Accept` → `OnProcessExit`（`src/DragonButler.Core/M1/RunJudge.cs:152`）：`int code = signal.ExitCode ?? -1;` 非 0 就 `Decide(Failed, …)`，`Record` 把 `signal.At` 原样带进 `RunRecord.SignalAt` | `RunJudgeCrashTests.非零退出_一秒内落账`（断言 `record.SignalAt == exited` 且 `LatchedWithinOneSecond`） | 43 条 Core 断言全绿；真机 `m1-1-crash.png` 状态行「已失败」 |
| 状态推进到 Failed，不许停在「运行中」 | `RunJudge.IsDecided` 之后 `Phase` 冻结，`Accept` 直接 `return null` | `非零退出_判失败并带退出码`、`非零退出之后_再来的信号不翻案`（`Assert.Same`） | 同上 |
| 信号源挂不上 → 启动即判失败 | `RunSupervisor.SignalSourceFailed`（`:66`）：`_judge.LaunchFailed(reason, now)` + `Push(...)`，文案「带着一个盯不住的进程继续跑，等于赌它不会崩」 | `信号源挂不上_启动即判失败`（断言 `Records` 里**没有任何** `Running` 记录）、`信号源挂不上_之后的进展信号不能把它救回来` | 真机 `m1-2-attachfail.png` |
| 挂载失败必须喊人 | 同一入口调 `Push` | `信号源挂不上_喊人并说清为什么` | 喊人记录区可见 |

### X-07 七小时盲区

| 判据 | 实现 | 测试 | 证据 |
|---|---|---|---|
| 运行期间无进展超过 T=30 分钟 → 留痕 + 推送一次 | `RunJudge.CheckNoProgress`（`:190`）按 `_noProgressAlerted` 闸住，`RunSupervisor.Tick`（`:105`）负责喊人 | `阈值默认三十分钟`、`超过阈值_喊一次并落账`、`无进展超过阈值_喊一次且不重复` | 真机 `m1-3-noprogress.png`「没进展 · 已喊过一次」 |
| 不重复轰炸 | 同一段停滞只报一次，进展到达后复位 | `同一段停滞只喊一次`、`喊过之后再出现进展_下一段停滞还能再喊`（`== 2`） | — |
| 进程死了不等 T | `OnProcessExit` 不经过无进展闸门 | `进程死了不等阈值_立刻走崩溃判定`、`进程死了不等无进展阈值` | 真机 `m1-1-crash.png` |
| 两条链互不依赖 | `Accept` 与 `CheckNoProgress` 是两个入口，共享同一份 `_phase` | `进程正常退出后卡在等信号_无进展照样能喊` | — |
| T 是同一个值，不许界面另写 | `RunSupervisor.NoProgressThreshold` 既是判定值也被界面读 | `阈值写进配置项供界面显示` | 面板 `Dragon_ThresholdText` 与判定同源 |
| 推送通道不可用不得静默 | `Push` 先查 `BlockedReason()`，非空记 `ChannelUnavailable` 不发送 | `通道不可用_喊不出去也要留痕`、`通道失败也留痕说明没喊通` | 账本区可见 |

### X-05 定时未触发

v1 的定时器已经挂在 `App` 上（`Dragon Butler/App.xaml.cs:129-130`），不是窗口生命周期，这一条在 v1 已修。M1 的职责是**回归防护**：证明「窗口不可见时仍然触发」。本轮**没有**在 v2 里放定时器（v2 还没有调度层，那是 M2 的活），所以这一条按任务书「M1 只做回归防护」的处理，落成两条断言守住 v1 侧不被改回去，并在第六节如实标注「v2 侧待 M2 落地时补」。

| 判据 | 实现 | 测试 | 证据 |
|---|---|---|---|
| 定时器不挂在窗口生命周期上 | v1 `App.xaml.cs:129` `_scheduleTimer.Tick += …` / `:130` `_scheduleTimer.Start()`，字段声明在 `App`（`:29`） | v1 探针 `schedule` 组（CI 已跑，27 组里的 `F1 定时补跑窗口`） | 见 `verify.ps1` 输出 |
| 开关互斥不得复刻 | 不修（产品裁决 3），记入 M2 需求 | — | 第六节「已知限制」 |

### 续跑诚实化（裁决 4）

| 判据 | 实现 | 测试 | 证据 |
|---|---|---|---|
| 上一轮崩 + 当天零完成 → 必须说清「从第 1 个工具重跑」 | `ResumeHonesty.LooksLikeFullRestart` + `DescribeRestart` | `ResumeHonestyTests` 6 条（含「不是接着上次的位置继续」「断点续跑还没做」） | 真机 `m1-5-restart.png` 橙色告知条 |
| 告知本身要留痕 | `DemoRun.TriggerRestart` 里写一条 `Notifications.Record("本次是整队重跑", Sent, …)` | `重跑告知走同一份文案` | 喊人记录区 |
| 不是重跑时不显示 | 面板只在 `demo.IsRestart && RestartNotice.Length > 0` 时可见 | — | 其余四张截图里该条不存在 |

## 三 接线确认

四入口指到方法名，逐条可追：

1. **启动一条龙** → `MainWindow.CardDragon_Click`（`src/DragonButler.App/MainWindow.xaml.cs`）→ 惰性构造 `DemoRun` → `DemoRun.Start()`（`src/DragonButler.App/M1/DemoRun.cs:65`）→ `RunSupervisor.BeginRun(now)`（`RunSupervisor.cs:48`）+ `SignalSourceAttached(now)`（`:60`）→ `RunJudge.BeginLaunch`（`:71`）/ `Launched`（`:85`）。
2. **崩溃退出** → 按钮 `Dragon_Trigger_Crash` → `DemoRun.TriggerCrash(3)`（`:128`）→ `RunSupervisor.OnSignal(new RunSignal(RunSignalKind.ProcessExit, Now, 3), Now)`（`:81`）→ `RunJudge.Accept`（`:115`）→ `OnProcessExit`（`:152`）→ `Decide(Failed, …)` → `Push("工具跑失败了", reason)`（`:146`）。
3. **信号源挂不上** → 按钮 `Dragon_Trigger_AttachFail` → `DemoRun.TriggerSignalSourceFailure()`（`:136`）→ `RunSupervisor.SignalSourceFailed(...)`（`:66`）→ `RunJudge.LaunchFailed`（`:104`）+ `Push`。
4. **无进展** → 按钮 `Dragon_Trigger_NoProgress` → `DemoRun.TriggerNoProgress()`（`:152`）→ `RunSupervisor.Tick(Now)`（`:105`）→ `RunJudge.CheckNoProgress`（`:190`）→ 满足阈值时 `Push`。

界面刷新：`DragonRunPanel.Build(demo, out refresh)`（`DragonRunPanel.cs:28`）返回 `refresh` 回调，五个按钮各自在动作后 `repaint[0]?.Invoke()`；`MainWindow` 把回调存在 `_dragonRefresh` 供后续复用。

**唯一推送出口**：`RunSupervisor.Push`（`:146`）。账本里 `Sent` / `ChannelUnavailable` / `Failed` 三种结局都由这一个方法写，没有第二条路。

## 四 自我修复日志

| # | 现象 | 定位 | 改动 | 复测 |
|---|---|---|---|---|
| 1 | `RunJudgeCrashTests` 引用了不存在的 `RunRecord.LatchedWithinOneSecond`，编译失败 | `RunRecord` 只有 5 个字段，只有 `DecidedAt` 与 `RecordedAt`，无法表达「信号发生时刻 → 判定」这段延迟 | 给 `RunRecord` 加 `SignalAt`，改成 6 字段；`Latency => RecordedAt - SignalAt`，`LatchedWithinOneSecond` 由它派生 | 43 条全过 |
| 2 | `RunJudge.OnProcessExit` 报 `CS8603: 可能返回 null 引用`（`TreatWarningsAsErrors` 把它升成错误） | 零退出分支本来就不该产生判定 | 返回类型改成 `RunVerdict?`，零退出 `return null` | 0 警告 |
| 3 | 三个新测试文件报 60 条 `CS0246: 未能找到"Fact"` | `ImplicitUsings` 不含 `Xunit` | 每个文件首行补 `using Xunit;`，换行统一 CRLF | 0 错误 |
| 4 | 点按钮后界面不刷新（状态停在第一次的样子） | 按钮里只调了 `demo.TriggerX()`，没有重绘 | `Build` 里加 `var repaint = new Action[1];`，按钮末尾 `repaint[0]?.Invoke()`，`Build` 收尾赋值 | 真机五态正确 |
| 5 | `DragonRunPanel` 里 `(string text, Brush brush) = DescribePhase(...)` 与循环变量 `Brush brush` 撞名，`CS0136` | 元组元素名与外部局部变量同名 | 元组元素改 `stateBrush` | 0 错误 |
| 6 | `MainWindow.xaml.cs` 报 `CS1514: 应为 {` | `edit` 把 `CardDemo_Click` 签名整行替换掉，留下孤立表达式体 | 补回签名行 | 0 错误 |
| 7 | 真机脚本第一版每次触发都返回「已失败」 | 判定一旦定案就不翻案——这是**正确**行为，演示却想在同一次运行里连放四种 | 加 `NextRoundIfDecided()`：定案后把留痕收进 `History`、时间前进一分钟、重开一局 | 五态各得其所 |
| 8 | 脚本报「没有找到按钮 `Dragon_Trigger_Crash`」 | 按钮在**功能窗**里，功能窗是独立顶层窗口，不在启动器 UIA 树里 | 先按进程 id 枚举顶层窗口，跳过启动器句柄，得到功能窗再 `FindFirst` | 找到五个按钮 |
| 9 | `[System.Windows.Automation.Automation]::new()` 报「找不到 new 的重载」 | PS 无法这样构造 | 改用 `[System.Windows.Automation.AutomationElement]::FromHandle($h)` | 正常 |

先红证明（本地）：把 `NoProgressThreshold` 默认值从 30 分钟临时改成 5 分钟 → `失败: 2，通过: 41`，红的两条正是 `阈值默认三十分钟` 与 `阈值写进配置项供界面显示`；改回后 43/43。

## 五 基于假设实现项

1. **无进展信号的具体形态**：Core 只有 `RunSignalKind.Progress` 一个抽象，`DemoRun.TriggerSuccess` 用 `LogPattern` 发它也视为进展。假设「M1 之后的真实数据源会把日志增长/进程存活折算成 `Progress`」，本轮没有定义折算规则。
2. **「完成信号」与「零退出」的关系**：`RunJudge` 里零退出只进 `WaitingAfterExit`，必须有第二个信号才判 `Succeeded`。这是按 v1 的「主信号 + 副信号互证」逻辑推的，v2 的完成判定规则要等 M1 之后接 BetterGI 时才定。
3. **喊人渠道**：`NoChannelPushSink` 是唯一实现，所有推送都只会落到本地留痕。真实渠道（端口绑定、局域网面板）留到推送接线那一轮。
4. **`ScheduleEnabled`×`AwayStartEnabled` 互斥的处理时机**：按裁决 3 记入 M2，但 M2 是规则引擎——规则引擎是否完全取代这两个开关，本轮没有决定。

## 六 已知限制与未验项

1. **v2 还没有真的跑一条龙**。本轮只有判定机与演示面板；`DemoRun` 的虚拟时钟是假的，「1 秒内落账」证的是判定延迟，不是真实进程退出到 UIA 刷新的端到端延迟。
2. **没有真实推送通道**。所有喊人都进本地账本。任务书要求的「通道不可用 → 留痕 + 明确提示」在逻辑层做了（`ChannelUnavailable` + `BlockedReason`），但没有一次真实失败可供对照。
3. **X-05 的 v2 侧没做**。v2 还没有调度层，定时回归防护只覆盖 v1 的 `schedule` 探针组。
4. **CI 红段没有链接**。本轮只在本地跑了先红（5 分钟 vs 30 分钟），没有把分支推到远端去取红/绿两个 run；`feat/v2-m1` 合并推送后会得到绿段，红段缺一个远端证据。这一点按任务书「缺证据要如实标注」写在这里，不假装有。
5. **DPI 四档没有重测**。本轮没有改布局尺寸（功能窗沿用 UI01b 的 720×640），所以没重跑矩阵；上一轮 UI01b 的矩阵仍是唯一依据。
6. **`RunJudge.FormatSpan` 只覆盖分钟级**：`0 秒` / `30 分钟` / `1 小时 5 分`，秒级细节被抹平。判定文案用得上，精确耗时要靠 `RunRecord` 的三个时刻。

## 七 下轮预告

M2 规则引擎。开工前需要产品先定三件事（本轮已记在 `docs/plans/m1-criteria.md` 的「需产品确认」段）：

1. 规则引擎是否完全取代 `ScheduleEnabled` / `AwayStartEnabled`，还是并存一段时间。
2. 「一条龙结束 → 关机」里「结束」的判据是不是本轮的 `RunPhase.Succeeded`。
3. 失败推送的三处补位（失败瞬间 / 守卫弹窗状态行 / 早上报告三行）里，早报从多段式收成三行是否与 M3 一起做。

## 截图

| 文件 | 状态 | 说明 |
|---|---|---|
| `v2-m1-1-crash.png` | 已失败 | 非零退出，带退出码 3 |
| `v2-m1-2-attachfail.png` | 已失败 | 信号源挂不上，启动即判失败 |
| `v2-m1-3-noprogress.png` | 没进展 · 已喊过一次 | 30 分钟无进展 |
| `v2-m1-4-success.png` | 已完成 | 对照组：正常跑完不喊人 |
| `v2-m1-5-restart.png` | 运行中 + 橙色告知条 | 第二天接着跑，说清从第 1 个工具重跑 |

五张均为 1920×1080 真机截图，含窗口镶边与系统任务栏。
