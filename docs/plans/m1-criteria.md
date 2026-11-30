# M1 判据清单：11/27 三故障 → 可机器判定的验收标准

本文是 M1（一条龙）的**直接输入**，不是 M1 的设计文档。它只做一件事：把 2026-11-27 那晚真出过的三条故障，逐条转写成「什么叫修好了」的判定标准，让 M1 开工时手上有一杆秤，而不是凭感觉判断「主链通了」。

三条故障的历史出处是 [`v2-test-inventory.md`](v2-test-inventory.md) 的 X-05 / X-06 / X-07（该表第 130–140 行，一节叫「已知坑（X-01 … X-07，当前没有自动化保护）」）。本文对每条按五段结构展开：症状 → 根因假设 → 判定标准 → 测试场景 → 涉及代码。

**这份清单本身不含新机制**。凡是判定标准需要「新服务 / 新事件 / 新配置字段」才成立的，一律标 **需产品确认**，不在本文自行发明。

## 关于「确定度」的标注规则

每条根因假设都标一个确定度，含义固定：

| 标注 | 含义 | 依据强度 |
|---|---|---|
| **已证实** | 在 v1 代码里能指出确切的实现缺陷，且该缺陷足以单独解释症状 | 能指到文件:行，逻辑闭合 |
| **高度怀疑** | 代码里有能解释症状的机制，但没法证明当晚走的就是这条路径 | 能指到文件:行，路径有分叉 |
| **仅猜测** | 只是在症状层面吻合，代码里找不到对应机制 | 无代码证据 |

标「待取证确认」的条目，指的是需要 11/27 当晚的日志、DecisionLog、消息中心记录才能定论。**11/27 取证材料尚未到位**，本文在需要处留了回填位。

---

## X-05 定时未触发

### ① 症状

2026-11-27 晚，用户设了定时一条龙。当晚到点没有开跑，用户在早上才发现整晚什么都没跑。

历史记录原文（`v2-test-inventory.md:138`）：「**定时未触发**：功能写对了但没人调用，收进托盘那一晚静默错过（v1.46.0 修，即 S2 的实例）」。

### ② 根因假设

**已证实（v1.46.0 之前）**：判定逻辑 `SchedulePlanner.Decide` 写对了，但驱动它的定时器挂在窗口生命周期上，窗口收进托盘后没人再调。修复后该定时器改为 `App` 级的 `DispatcherTimer`，与主窗存在与否解耦：

- `Dragon Butler/App.xaml.cs:29` — `private readonly DispatcherTimer _scheduleTimer = new() { Interval = TimeSpan.FromSeconds(30) };`
- `Dragon Butler/App.xaml.cs:129` — `_scheduleTimer.Tick += (_, _) => ScheduleTrigger.Check(DateTime.Now);`
- `Dragon Butler/App.xaml.cs:130` — `_scheduleTimer.Start();`

驱动链：`ScheduleTrigger.Check`（`Dragon Butler/ScheduleTrigger.cs:11`）→ 读 `AppState.Settings` → `CheckSchedule`（`ScheduleTrigger.cs:23`）→ `SchedulePlanner.Decide`（`Dragon Butler/SchedulePlanner.cs:50`）→ 判定通过则写 `LastScheduleRunAt` 再 `QueueService.StartAsync(QueueTrigger.Timer)`。

**高度怀疑（仍存在的隐患）**：`ScheduleTrigger.Check` 里 `ScheduleEnabled` 与 `AwayStartEnabled` 是 `if / else if` 互斥（`ScheduleTrigger.cs:14-15`）——打开「你走开就跑」会让定时一条龙整条失效，而界面上两个开关看起来是独立的。这条**没有**直接证据证明是 11/27 当晚的原因，列在这里是因为它与 X-05 属同一族（「功能写对了但没人调用」），M2 落地规则引擎时必须处理。

**待取证确认**：当晚的 `AppSettings` 快照（`ScheduleEnabled` / `ScheduleWeekdays` 的实际值）、`LastScheduleRunAt` 的值、以及日志里有没有 `定时：…触发队列` 这一行。三样任一缺失都无法排除「用户其实没勾选今天」这类非缺陷情况。

### ③ M1 判定标准

> 在应用常驻、且**主窗口不可见**（最小化到托盘或已 `Hide()`）的状态下，跨过一个已配置的计划点后，`LogService` 日志里出现含该计划点时间戳的触发记录（形如 `定时：到点（计划 HH:mm），触发队列`），且队列确实进入运行态；同一计划点在补跑窗口内不重复触发第二次。

拆成三条可机器判定的子标准：

1. **不依赖窗口可见性**：主窗 `IsVisible == false` 时，计划点仍触发。
2. **有留痕**：触发时刻写一条含计划点与触发原因的日志/留痕，不是静默开跑。
3. **不重复**：同一计划点只触发一次，`LastScheduleRunAt` 在触发前就写好（现有实现在 `ScheduleTrigger.cs:30-32`，先写状态再起队列，起失败也不重试同一点）。

### ④ 对应测试场景

| 场景 | 层 | 先红可证 |
|---|---|---|
| 计划点判定：`SchedulePlanner.Decide` 在 `enabled=true / running=false / 星期命中 / now 落在补跑窗口内` 时返回 `ShouldRun=true` | Core 单测（xUnit，CI 跑） | 把 `Decide` 的 `ShouldRun` 结果取反，CI 红 |
| 窗口不可见仍触发：主窗 `Hide()` 之后跨过计划点，日志出现触发记录 | UIA + 真机（**仅本地**） | 把 `_scheduleTimer.Start()` 注释掉，真机不触发 |
| 不重复触发：连续两次 `Check` 只产生一次 `StartAsync` | Core 单测（xUnit，CI 跑） | 删掉 `LastScheduleRunAt` 的写入，`Check` 两次会触发两次 |

现成探针入口：`schedule`（`tests/CoordinatorProbe/Program.Schedule.cs`，CI 已跑，见 `.github/workflows/build.yml` 的 `schedule = "F1 定时补跑窗口"`），覆盖的是 `Decide` 的纯函数判定；**「窗口不可见仍触发」目前没有自动化保护**，这正是 X-05 的缺口。

### ⑤ 涉及探针入口 / 服务类

| 类型 | 名称 | 位置 |
|---|---|---|
| 服务类 | `ScheduleTrigger`（`internal static`，`Check` / `CheckSchedule` / `CheckAway`） | `Dragon Butler/ScheduleTrigger.cs:7` / `:11` / `:23` / `:43` |
| 服务类 | `SchedulePlanner`（`public static`，`Decide` / `NextDueAfter` / `WeekdayBit`） | `Dragon Butler/SchedulePlanner.cs:26` / `:50` / `:120` / `:141` |
| 服务类 | `ScheduleDecision`（`record`，`ShouldRun` / `Reason` / `IsCatchUp` / `DueAt` / `NextDue`） | `Dragon Butler/SchedulePlanner.cs`（同文件，`Decide` 返回类型） |
| 定时器挂载 | `App._scheduleTimer`（30 秒一跳） | `Dragon Butler/App.xaml.cs:29` / `:129` / `:130` |
| 探针入口 | `schedule` | `tests/CoordinatorProbe/Program.Schedule.cs` |

---

## X-06 崩溃未判定

### ① 症状

2026-11-27 晚，被托管的工具进程已经死了（崩溃或被外部结束），但管家界面上状态仍停在「运行中」，队列没有推进。守护（`SentinelService`）的前置条件因此失效，整晚空转。

历史记录原文（`v2-test-inventory.md:139`）：「**崩溃未判定**：进程死了但状态停在「运行中」，守护前置条件失效，整晚空转」。

### ② 根因假设

**已证实（v1.43 前）**：`RunCoordinator.OnSignal` 只看「信号种类是不是主信号」，非主信号一律忽略，非零退出也当「非主信号」忽略掉，于是崩溃不留任何证据，后面任意一个副信号到达就把状态推成 `Done`。这与 `SIGNATURES.md` 的 **S10 完成判定误报**、`v2-test-inventory.md` 的 **X-02 假成功**是同一个病根。

**已证实（v1.43 后已加固的地方）**：现在的实现先看退出码再看主副：

- `Dragon Butler/RunCoordinator.cs:128` — `private void OnSignal(CompletionSignal signal)`
- `RunCoordinator.cs:137-143` — `bool primary = signal.Kind == _profile.PrimarySignal; bool exited = signal.Kind == CompletionSignalKind.ProcessExit0; if (exited && signal.ExitCode != 0) { to = ToolRunState.Failed; reason = $"进程异常退出 exit={signal.ExitCode ?? -1}"; }`
- 信号来源：`Dragon Butler/CompletionSignalSources.cs:35` — `private void OnExited(object? sender, EventArgs e)`，靠 `_proc.EnableRaisingEvents = true` + `_proc.Exited += OnExited`（`CompletionSignalSources.cs:27-28`），退出时读 `_proc.ExitCode` 抛 `CompletionSignalKind.ProcessExit0`。

**高度怀疑（仍存在的隐患，这是 M1 要接的核心）**：`QueueService.RunOnceAsync` 的等待循环是**轮询**而不是事件驱动：

- `Dragon Butler/QueueService.cs:1013` — `while (!coord.IsFinished)`
- `QueueService.cs:1021` — `try { await Task.Delay(400, ct).ConfigureAwait(false); }`

这条轮询本身没问题（400ms 后就会看到状态变了）。真正的问题在于**信号源是否真的被挂上**：`ProcessExitSignalSource.Start` 里 `EnableRaisingEvents = true` 若抛异常，只记一条日志就返回（`CompletionSignalSources.cs:29-32`），此后该次运行**没有任何进程退出信号**，只能等 `MaxDurationMinutes` 超时（默认 120 分钟，`RunCoordinator.cs:189`）。在 120 分钟里，界面就是「运行中」。这条能解释「状态停在运行中」，但**不能解释「整晚」**——整晚意味着连超时都没发生，所以还需要夜间的日志才能定论。

**待取证确认**：当晚日志里有没有 `进程退出信号源启动失败：…` 这一行；有没有 `超过硬顶 120 分钟`；`RunCoordinator` 的 `Transition` 日志（`SetState` 里写的那条）最后一条是什么状态。

### ③ M1 判定标准

> 被托管进程异常退出（退出码非 0）后，**在 N 秒内**（N 取轮询周期 400ms 的两倍以内，即 ≤ 1 秒）产生一条含退出码与时间戳的留痕记录，并把该工具状态推进到 `Failed`；若该次运行根本没挂上进程退出信号源，则必须在启动阶段就把它当成失败处理，而不是静默降级成「只能等超时」。

拆成三条可机器判定的子标准：

1. **非零退出必然判失败**：`ProcessExit0` 且 `ExitCode != 0` → 状态为 `Failed`（不是 `Done`、不是 `Resolving`），理由串里带退出码。
2. **留痕可见**：该次转换写进日志（`RunCoordinator.SetState` 里的 `Transition`）与 `DecisionLog`（用户在「今日运行」看得到），不是只在内存里改状态。
3. **信号源缺失不得静默**：`ProcessExitSignalSource.Start` 失败时，该次运行不能继续「假装在跑」，要么判 `Failed`，要么至少进 `Halted` 并通知。

### ④ 对应测试场景

| 场景 | 层 | 先红可证 |
|---|---|---|
| 主信号是 LogPattern 时进程 exit=3 → `Failed` | 探针 `signals`（CI 已跑） | 把 `exited && ExitCode != 0` 分支删掉，`signals` 组红 |
| 主信号到过之后进程崩溃 → 仍是 `Failed`（不被翻成 Done） | 探针 `signals` | 同上；另有一条专测「锁存后副信号不翻完成」 |
| 进程被杀但状态停在 Running 超过 1 秒 | UIA + 真机（**仅本地**），需要能真启动一个会被杀的替身进程 | 把 `EnableRaisingEvents = true` 注释掉，状态会停在 Running |
| 信号源挂载失败 → 不静默 | 目前**无**覆盖 | 需要先决定「静默降级的正确出口是什么」（见下节「需产品确认」） |

现成探针入口：`signals`（`tests/CoordinatorProbe/Program.Signals.cs`，CI 已跑，`signals = "v1.43 信号仲裁（崩溃不许当成功）"`）已有 8 条断言，覆盖 `RunCoordinator` 的状态机。**「进程真死了」这一层是 UIA/真机范围，探针没有覆盖**——这是 X-06 与 X-02 的区别：X-02 是判定逻辑写错（探针可证），X-06 是信号源可能没挂上（探针证不了）。

### ⑤ 涉及探针入口 / 服务类

| 类型 | 名称 | 位置 |
|---|---|---|
| 状态机 | `RunCoordinator`（`OnSignal` / `SetState` / `Move`） | `Dragon Butler/RunCoordinator.cs:128` / `:181` / `:221` |
| 状态枚举 | `ToolRunState`（`Idle/Launching/Running/Resolving/Done/Failed/Timeout/Halted/Stalled`） | `Dragon Butler/RunCoordinator.cs` 顶部 |
| 信号源 | `ProcessExitSignalSource`（`Start` / `OnExited` / `Stop`） | `Dragon Butler/CompletionSignalSources.cs:9` / `:18` / `:35` / `:48` |
| 等待循环 | `QueueService.RunOnceAsync` | `Dragon Butler/QueueService.cs:973`，轮询在 `:1013-1023` |
| 硬顶 | `RunCoordinator.StartMaxTimer`（默认 120 分钟） | `Dragon Butler/RunCoordinator.cs:186-190` |
| 证据组装 | `RunEvidence.Describe` | `Dragon Butler/RunEvidence.cs:68` |
| 现场包 | `IncidentBundle.Capture` | `Dragon Butler/IncidentBundle.cs:70` |
| 探针入口 | `signals` | `tests/CoordinatorProbe/Program.Signals.cs` |

---

## X-07 七小时盲区

### ① 症状

2026-11-27 晚，从头到尾没有收到任何一条推送。用户第二天早上打开电脑才知道整晚的情况。故障期间「没跑完」这件事本身不产生任何事件，所以推送链一次都没被触发。

历史记录原文（`v2-test-inventory.md:140`）：「**七小时盲区**：整晚没有一次推送，因为「没跑完」不产生任何事件；用户早上才发现」。

### ② 根因假设

**已证实**：v1 的推送全部是**事件驱动**的，而且事件点都在「一趟跑完」这个位置：

- 队列收尾通知在 `Dragon Butler/QueueService.cs:1283` 的 `FinishQueue` 里组装，只在这一条路径上 `NotifyService.Show`。整晚停在中途 → 永远走不到 `FinishQueue`。
- 失败推送同理：`FinishQueue` 里 `anyFailed` 时才组现场包与通知。
- 早报是**默认关闭**的：`Dragon Butler/AppState.cs:342` — `public bool MorningReportEnabled { get; set; } = false;`，`MorningReport.cs:34` 第一句 `if (!s.MorningReportEnabled) return;`。所以「早上给一句话」这条兜底默认不生效。

**已证实（这是最关键的一条）**：唯一可能在中途喊人的机制是挂起检测，但它**只在一个窄条件下生效**：

- `Dragon Butler/SentinelService.cs:126` — `public static TimeSpan StallThreshold { get; set; } = TimeSpan.FromMinutes(3);`
- `SentinelService.cs:355` — `if (DateTime.Now - _stallSince < StallThreshold) return;`，随后 `SentinelService.cs:362` — `QueueService.HandleStall(profile, "疑似挂起（" + detail + "）")`
- 挂起判定要求「进程还活着但 CPU 低且日志不增长」。**进程已经死了的情况它判不出来**（那是 X-06），而「进程活着但一条龙卡在某个界面」它才管。11/27 如果是前者，挂起检测永远不会触发。

**待取证确认**：当晚进程是死是活、有没有 `疑似挂起` 的日志/留痕、`NotifyMode` 配置的是什么值（`Off` 的话任何推送都不会发生，那是配置而非缺陷）。

### ③ M1 判定标准

> 队列进入运行态后，**只要超过阈值 T 没有任何进展信号**（无论进程是死是活、无论是否卡在某个状态），就必须产生一条用户可见的留痕 + 一次推送；这条兜底不依赖「一趟跑完」这个事件。

拆成四条可机器判定的子标准：

1. **兜底独立于收尾**：心跳/超时检查不挂在 `FinishQueue` 上，而是在运行态期间周期性检查。
2. **死与活都要覆盖**：进程已退出（X-06）与进程活着但无进展，两个来源都能触发同一条兜底。
3. **有留痕 + 有推送**：兜底触发时写 `DecisionLog`（用户在「今日运行」看得到），并按 `NotifyMode` 推一条。
4. **阈值可说明**：阈值 T 用一个具名常量/设置项，不许在文案里硬写数字（`SIGNATURES.md` 的 D28 精神：阈值只在一处定义，文案插值）。

关于阈值 T 的取值：v1 已有两个可借用的值——挂起判定 3 分钟（`SentinelService.cs:126`）、硬顶 120 分钟（`RunCoordinator.cs:189`）。**M1 该用哪个、要不要新增一个更长的「夜间盲区」阈值（比如 30 分钟），属产品决策，标需产品确认**。

### ④ 对应测试场景

| 场景 | 层 | 先红可证 |
|---|---|---|
| 队列运行中、无任何进展超过 T → 产生留痕 | Core 单测（若把兜底抽成纯函数 `ShouldAlert(lastProgressAt, now, threshold)`） | 把 `ShouldAlert` 恒返回 false，单测红 |
| 进程已死 + 无进展 → 同一条兜底触发 | Core 单测 + 真机 | 同一条 |
| 夜间无人值守：整晚不产生 `FinishQueue` 也要有推送 | 真机（**仅本地**），需要 ≥ T 的等待 | 关掉兜底检查，真机整晚无推送 |
| 阈值文案不硬写数字 | 源码级断言（探针可取） | 把常量改回字面量 `"30 分钟"`，断言红 |

现成探针里**没有**任何覆盖「心跳兜底」的入口：`stall` / `stallkill` 覆盖的是挂起判定（要求进程活着），`afterrun` 覆盖收尾授权，`wrapup` 覆盖收尾倒计时。**这正是 X-07 的缺口**——整条兜底链在 v1 里不存在，所以也没有对应探针。

### ⑤ 涉及探针入口 / 服务类

| 类型 | 名称 | 位置 |
|---|---|---|
| 收尾通知（唯一事件点） | `QueueService.FinishQueue` | `Dragon Butler/QueueService.cs:1283` |
| 挂起判定 | `SentinelService`（`StallThreshold` / `Tick` / `HandleStall`） | `Dragon Butler/SentinelService.cs:126` / `:198` / `:355` / `:362` |
| 推送 | `NotifyService.Show` | `Dragon Butler/NotifyService.cs`（大量调用点） |
| 留痕 | `DecisionLog.Add` / `DecisionSource` | `Dragon Butler/DecisionLog.cs` |
| 早报（默认关） | `MorningReportService.MaybeShow` / `AppSettings.MorningReportEnabled` | `Dragon Butler/MorningReport.cs:29` / `:34`、`Dragon Butler/AppState.cs:342` |
| 探针入口 | 无（`stall` / `stallkill` 覆盖的是「进程活着」那半边） | — |

---

## 需产品确认（本文不自行决定）

1. **X-07 的阈值 T 取多少**。候选：复用挂起阈值 3 分钟（会导致「跑长任务时每 3 分钟报一次」的噪音）、另设夜间盲区阈值（如 30 分钟）、或只在「进程已死」时立刻推、进程活着时用长阈值。三种策略影响推送音量，属产品决策。
2. **X-06 信号源挂载失败时的正确出口**。现实现是记一条日志然后静默降级（只能等超时）。选项：直接判 `Failed`（可能误判「其实跑起来了只是没挂上事件」）、进 `Halted` 并通知、或启动时重试挂载。三条都改变现有语义。
3. **X-05 是否要修 `ScheduleEnabled` 与 `AwayStartEnabled` 的互斥**。现在开「你走开就跑」会让定时失效（`ScheduleTrigger.cs:14-15` 的 `else if`）。修它要动 v1 冻结区的文件，超出 M1 范围；M2 规则引擎会自然消解这件事。是否现在就记为独立缺陷，需产品定。

---

## 候选扩展（不纳入 M1 判据，等产品拍板）

以下是核查过程中发现的**同族隐患**，与三故障有交叉，但不在 11/27 那三条里。列出来供产品选择是否并入 M1。

1. **续跑与崩溃的交叉**：`QueueService` 有「接着跑」机制（探针 `resume` 在跑），但它的判据是「今天跑过哪些工具」（`RunJournal.DoneToolsToday()`）。如果 11/27 是崩溃在第三个工具，当晚没写 `Done`，第二天「接着跑」会从头跑——用户以为续上，实际重跑。属 S5（状态机死态）的变体。
2. **端口冲突与崩溃判定的交叉**：Webhook 监听绑定失败时（`WebhookHub.Start` 返回 `Started=false`）完成判定会退化成纯日志/进程信号。若同时进程也死了，两条链都断。这条在 v1.45 已把绑定结果传出来了，但「绑定失败 → 判定能力下降」这个因果还没在任何地方告知用户。
3. **`MaxDurationMinutes` 默认 120 分钟对夜间任务偏长**：一个挂住的工具会白等两小时。与 X-07 交叉——两小时内不会有任何推送。是否给「长时间无进展」单独一个更短的兜底，与第 1 条需产品确认合并考虑。
4. **早报默认关**：`MorningReportEnabled = false`。若 X-07 的兜底方案依赖早报，则它默认不生效，等于没修。是否改默认值属产品决策（会改变所有现有用户的行为）。

---

## 11/27 取证材料到位后要回填的位置

| 位置 | 要回填什么 |
|---|---|
| X-05 ② 的「待取证确认」段 | 当晚 `AppSettings` 快照（`ScheduleEnabled` / `ScheduleWeekdays` / `LastScheduleRunAt`）、日志里有无 `定时：…触发队列` |
| X-06 ② 的「待取证确认」段 | 日志里有无 `进程退出信号源启动失败`、有无 `超过硬顶 120 分钟`、`Transition` 最后一条 |
| X-07 ② 的「待取证确认」段 | 当晚进程死活、有无 `疑似挂起` 留痕、`NotifyMode` 的实际值 |
| 三处的 ② 段首行 | 确定度标注是否要从「高度怀疑」升级为「已证实」或降级为「仅猜测」 |

---

## 引用核对记录

本文引用的每一处代码位置，都在 2026-11-30 用 `Select-String` 对实际文件核对过。核对方式是查「文件:行」是否真含所引用的符号，不靠记忆。

| 引用 | 文件:行 | 核对到的原文片段 |
|---|---|---|
| `_scheduleTimer` 定义 | `Dragon Butler/App.xaml.cs:29` | `private readonly DispatcherTimer _scheduleTimer = new() { Interval = TimeSpan.FromSeconds(30) };` |
| 定时 Tick 接线 | `Dragon Butler/App.xaml.cs:129` | `_scheduleTimer.Tick += (_, _) => ScheduleTrigger.Check(DateTime.Now);` |
| 定时器启动 | `Dragon Butler/App.xaml.cs:130` | `_scheduleTimer.Start();` |
| `ScheduleTrigger` 类 | `Dragon Butler/ScheduleTrigger.cs:7` | `internal static class ScheduleTrigger` |
| `Check` 入口 | `Dragon Butler/ScheduleTrigger.cs:11` | `internal static void Check(DateTime now)` |
| `ScheduleEnabled` / `AwayStartEnabled` 互斥 | `Dragon Butler/ScheduleTrigger.cs:14-15` | `if (s.ScheduleEnabled) CheckSchedule(s, now);` / `else if (s.AwayStartEnabled) CheckAway(s, now);` |
| 先写状态再起队列 | `Dragon Butler/ScheduleTrigger.cs:30-32` | `s.LastScheduleRunAt = decision.DueAt!.Value.ToString("yyyy-MM-dd HH:mm");` / `AppState.SaveSettings();` / `LogService.LogEvent("定时：" + decision.Reason + "，触发队列");` |
| `CheckAway` | `Dragon Butler/ScheduleTrigger.cs:43` | `private static void CheckAway(AppSettings s, DateTime now)` |
| `SchedulePlanner` 类 | `Dragon Butler/SchedulePlanner.cs:26` | `public static class SchedulePlanner` |
| `Decide` 签名 | `Dragon Butler/SchedulePlanner.cs:50` | `public static ScheduleDecision Decide(` |
| `NextDueAfter` | `Dragon Butler/SchedulePlanner.cs:120` | `public static DateTime? NextDueAfter(int weekdayMask, int scheduleHour, int scheduleMinute, DateTime now)` |
| `WeekdayBit` 转发 | `Dragon Butler/SchedulePlanner.cs:141` | `public static int WeekdayBit(DateTime day) => QueueService.WeekdayBit(day);` |
| `OnSignal` | `Dragon Butler/RunCoordinator.cs:128` | `private void OnSignal(CompletionSignal signal)` |
| 非零退出判失败 | `Dragon Butler/RunCoordinator.cs:137-143` | `bool primary = signal.Kind == _profile.PrimarySignal;` … `if (exited && signal.ExitCode != 0)` … `reason = $"进程异常退出 exit={signal.ExitCode ?? -1}";` |
| `SetState` 调用点 | `Dragon Butler/RunCoordinator.cs:181` / `:221` | `SetState(to);` |
| 硬顶默认 120 分钟 | `Dragon Butler/RunCoordinator.cs:189` | `int minutes = _profile.MaxDurationMinutes > 0 ? _profile.MaxDurationMinutes : 120;` |
| `ProcessExitSignalSource` | `Dragon Butler/CompletionSignalSources.cs:9` | `public sealed class ProcessExitSignalSource : ICompletionSignalSource` |
| `Start` 挂事件 | `Dragon Butler/CompletionSignalSources.cs:27-28` | `_proc.EnableRaisingEvents = true;` / `_proc.Exited += OnExited;` |
| 挂载失败静默降级 | `Dragon Butler/CompletionSignalSources.cs:29-32` | `catch (Exception ex) { LogService.LogEvent("进程退出信号源启动失败：" + ex.Message); }` |
| `OnExited` | `Dragon Butler/CompletionSignalSources.cs:35` | `private void OnExited(object? sender, EventArgs e)` |
| `Stop` | `Dragon Butler/CompletionSignalSources.cs:48` | `public void Stop()` |
| `RunOnceAsync` | `Dragon Butler/QueueService.cs:973` | `private static async Task<SingleOutcome> RunOnceAsync(ToolProfile profile, QueueTrigger trigger, int attempt, CancellationToken ct)` |
| 轮询循环 | `Dragon Butler/QueueService.cs:1013` | `while (!coord.IsFinished)` |
| 400ms 轮询周期 | `Dragon Butler/QueueService.cs:1021` | `try { await Task.Delay(400, ct).ConfigureAwait(false); }` |
| `FinishQueue` | `Dragon Butler/QueueService.cs:1283` | `private static void FinishQueue(QueueTrigger trigger, int finished, string? dependencyAbort, bool isAutomaticRerun)` |
| 挂起阈值默认 | `Dragon Butler/SentinelService.cs:126` | `public static TimeSpan StallThreshold { get; set; } = TimeSpan.FromMinutes(3);` |
| `SentinelService` 类 | `Dragon Butler/SentinelService.cs:63` | `public static class SentinelService` |
| 心跳 Tick | `Dragon Butler/SentinelService.cs:198` | `private static void Tick(object? _)` |
| 阈值比较 | `Dragon Butler/SentinelService.cs:355` | `if (DateTime.Now - _stallSince < StallThreshold) return;` |
| 挂起上报 | `Dragon Butler/SentinelService.cs:362` | `QueueService.HandleStall(profile, "疑似挂起（" + detail + "）");` |
| `RunEvidence.Describe` | `Dragon Butler/RunEvidence.cs:68` | `public static string Describe(string reason, int? exitCode, string? errorLine)` |
| `IncidentBundle.Capture` | `Dragon Butler/IncidentBundle.cs:70` | `public static string? Capture(string reason, ToolProfile? profile = null, bool includeScreenshot = true)` |
| 早报默认关 | `Dragon Butler/AppState.cs:342` | `public bool MorningReportEnabled { get; set; } = false;` |
| 早报直接返回 | `Dragon Butler/MorningReport.cs:29` / `:34` | `public static void MaybeShow()` / `if (!s.MorningReportEnabled) return;` |
| 数值默认值 | `Dragon Butler/ToolCatalog.cs:178` / `:198` / `:217` / `:237` / `:254` | `MaxDurationMinutes = 180` / `= 120` / `= 150` / `= 150` / `= 120` |

探针入口核对（`tests/CoordinatorProbe/Program.cs` 的 `modes` 字典实测注册 **84** 个 key，与 `ExpectedModeCount = 84` 一致；`CiGroups` 21 个）。本文用到的入口均在表中：`schedule`、`signals`、`stall`、`stallkill`、`resume`、`afterrun`、`wrapup` 均存在。

---

## 本文与 M1 任务书的关系

本文只回答「什么算修好了」。M1 任务书回答「怎么修」。两者不合并，因为判据要能被反复拿来验收，而实现方案会在做的时候变。

M1 开工时建议的做法：把本文三条判定标准的子标准逐条抄进任务清单，收工时逐条勾；勾不上就写「本轮未触及」并说明理由，**不许留空**（这条规矩抄自 `v2-test-inventory.md:147`）。
