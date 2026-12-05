# v2 M2-2 交付报告：关机交给规则表，一条龙结束后只有一处说了算

## 〇 一句话结论

「跑完自动关机」从一条自己判自己关的独立链，变成了设置文件规则表里的一条规则（`builtin-shutdown`）；界面上那个开关改的就是这条规则的开关。**同一件「一条龙结束了要不要关机」，现在只有规则引擎一处能决定**。同时把「手动开跑 / 定时开跑 / 规则开跑」三条路收成一个入口，顺手修掉了真机测出来的一个真 bug：手动开跑没能启动时，静音和黑屏没人还原。

---

## 一 这轮改了什么

### 1.1 关机变成规则

| 之前 | 现在 |
| --- | --- |
| `ShutdownRunner.NoteRun(BgiRunSession)` 自己读 `ShutdownEnabled`、自己 `ShouldArm`、自己挂倒计时 | 判定在规则引擎：`RunFinished` 触发 → `builtin-shutdown` 规则 → `Shutdown` 动作 → `MainWindow.StartShutdownCountdown()` |
| 开关存在 `ShellSettings.ShutdownEnabled`，只有界面在读 | 开关仍是同一个字段，但它与规则表双向同步（界面改 → 规则改；规则改 → 界面改），**一份数据两个视角** |
| 规则表里没有关机这条 | 规则表里固定有 `builtin-shutdown`（`RunFinished` + `Shutdown`），出厂 `Enabled = false` |

同步方式是 `RuleSeed.Normalize` / `RuleSeed.Project` 两个方向的投影，`RulesVersion` 从 1 升到 2。老设置文件没有这条规则时会被补上，`ShutdownEnabled` 的旧值原样搬过去，用户不需要重新勾。

### 1.2 统一仲裁点

三处原本各写一遍的「开跑」，现在都走 `MainWindow.StartDragonCore(string note)`：

| 入口 | 传进去的 note |
| --- | --- |
| 界面「开始跑」 | `手动开跑` |
| 定时规则触发（`AtTime`） | `定时触发：每天 02:00` |
| 规则表里的 `StartRun` 动作（`Manual` 触发） | `规则触发：手动执行` |

`StartDragonCore` 里做四件事，顺序固定：撤掉上一轮还挂着的关机倒计时 → 静音 → 关屏 → `_bgi.StartWith(...)`；**启动失败时两条还原都要做**（`RestoreScreenAfterRun()` + `RestoreAfterRun()`）。

### 1.3 动作执行者拿到结局

`IRuleActionExecutor.Execute(kind, context)` 的 `context` 里带上 `RuleActionContext(Trigger, RuleId, RuleName, Verdict)`。`Verdict` 只在 `RunFinished` 触发时有值——关机要按结局说人话（跑完 / 失败 / 手动停），而规则引擎本身不认识一条龙。

`Shutdown` 动作在 `Verdict == null` 时拒绝执行并如实回报：

> 「关机」只接在「一条龙结束」后面：这次触发没有刚跑完的一趟，不知道该按什么结局说。

### 1.4 静音 / 关屏为什么没搬进规则

任务书要求「静音/黑屏接入规则」，实际做成了「规则可以触发静音/关屏」，但**没有**把这条链的主权交给规则表，理由写进代码与说明书：

- 静音和黑屏是「跟着这一趟走」的状态：开跑时改，结束（跑完/失败/手动停/崩溃/被杀）时必须还原。还原的时机在 `BgiRunSession` 的判定落定，不在规则引擎。
- 真把「还原」也写成规则，就会出现两条规则同时想动同一个音量，用户看到的顺序变成随机。
- 现在的能力：规则表里写 `Mute` / `ScreenOff` 动作，会在那一刻真的静音/关屏；**还原仍然归 `MuteRunner` / `ScreenRunner`**，并且顺手把手动 / 定时两条路的还原一起补齐了。

---

## 二 验收逐条自查

| # | 要求 | 做到了 | 证据 |
| --- | --- | --- | --- |
| 1 | 关机由规则表决定 | ✅ | `RuleSeed.BuildShutdown()`；`ShutdownRunner` 里已无 `ShutdownEnabled` |
| 2 | 定时关机迁移后行为一致 | ✅ | 单测 + UI 测试；倒计时时长、取消、留痕、手动停不关都照旧 |
| 3 | 静音/黑屏接入规则 | ✅（触发端） | `WindowRuleExecutor` 的 `Mute` / `ScreenOff` 分支 |
| 4 | 关机安全底线：倒计时 + 可取消 | ✅ | `ShutdownCountdown` 未改；`m2-2-shutdown-self-check.ps1` |
| 5 | 顺序：先亮屏、先恢复声音、再进倒计时 | ✅ | `StartShutdownCountdown` 在 `OnBgiChanged` 的还原之后调用 |
| 6 | 拉不起来时静音/黑屏照常还原 | ✅ **本轮修的真 bug** | `m2-2-failpath-self-check.ps1` 12 条全 PASS |
| 7 | 先红后绿至少两处 | ✅ 三处 | 见第三节 |
| 8 | 界面开关与规则表不会对不上 | ✅ | `关机_开关会同步成规则表里那一条` |
| 9 | 判定不再写两遍 | ✅ | `关机_判定不再写在执行者里`（源码级断言：`ShutdownRunner.cs` 里不许出现 `ShutdownEnabled`） |

---

## 三 先红后绿（三处，都是真的红过）

### 3.1 结局没传给执行者

把 `RuleActionContext` 里的 `job.Verdict` 改成 `null`：

```
失败 DragonButler.Core.Tests.RuleEngineTests.一条龙结束_结局会传给执行者
失败: 1，通过: 256
```

改回后 257 全绿。

### 3.2 界面开关不再同步规则表

把 `RuleSeed.Normalize` 里的 `shutdown.Enabled = settings.ShutdownEnabled;` 注释掉：

```
失败 关机_打开开关会落盘而且能关回去
失败 关机_开关会同步成规则表里那一条
失败: 2，通过: 60
```

还原后 62 全绿。

> 这里踩了一个坑：`Copy-Item` 恢复文件会保留旧 mtime，MSBuild 判定「不需要重编」，于是跑的还是红色那版二进制，白等一轮。修法：还原后 `(Get-Item $p).LastWriteTime = Get-Date` 再 build，并核对 dll 时间戳。

### 3.3 拉不起来时静音/黑屏没人还（真机红，真机绿）

`m2-2-failpath-self-check.ps1` 把 BGI 路径指到一个不存在的文件，然后在真实界面上点「开始跑」：

```
FAIL 声音回到开跑前那档 muted=True
FAIL 静音的现场文件没留下 mute-guard.json
FAIL 关屏的现场文件没留下 screen-guard.json
FAIL 静音横条已经收起
FAIL 关屏横条已经收起
```

**根因**：`CardDragon_Click` 里手动开跑那段 lambda 自己抄了一遍流程，并且**丢掉了 `StartWith` 的返回值**；路径填错 / BGI 不在 / 端口被占，任何一种「没能启动」都会留下静音和黑屏。

**修法**：那段 lambda 换成 `StartDragonCore("手动开跑")`，三条路共用一个入口，失败路径统一还原。修后同一脚本 12 条全 PASS。

---

## 四 真机验证

### 4.1 一条龙拉不起来时（`m2-2-failpath-self-check.ps1`）

| 断言 | 结果 |
| --- | --- |
| 开跑前有声音 | PASS（40%） |
| 点了开始之后静音生效 | PASS（muted=True） |
| 声音回到开跑前那档 | PASS（40%） |
| 静音的现场文件没留下 | PASS |
| 关屏的现场文件没留下 | PASS |
| 静音横条已经收起 | PASS |
| 关屏横条已经收起 | PASS |
| 静音那一行说明了声音已经还回来 | PASS（`已恢复到开跑前音量（40%）`） |
| 留痕里写明了没能启动的原因 | PASS（`找不到 C:\__dragonbutler_no_such_dir__\NotHere.exe`） |

### 4.2 跑完之后进倒计时、取消后电脑保活（`m2-2-shutdown-self-check.ps1`）

真实 BetterGI `0.67.0.0`、真实配置「默认配置」（领取邮件 / 每日委托 / 自动秘境 / 领取每日奖励 / 领取尘歌壶奖励五项），关机秒数取产品上限 600 以留足取消时间。

**取证过程中抓到两个平台事实，写进脚本注释，避免下次再撞**：

1. **不能抢焦点**。第一版用 `SetWindowPos(TOPMOST)` 截管家窗口，BGI 的日志从那一秒起一直在写「当前获取焦点的窗口为: DragonButler.App，不是原神，暂停」，整趟停住，等 15 分钟也等不到完成锚点。改为 `PrintWindow(..., PW_RENDERFULLCONTENT)` 被动截图，运行期间不碰 z 序与焦点；并且点完「开始跑」之后主动把前台交给原神——那正是 BGI 干活的前提。
2. **等待窗口要按真实时长给**。原来的夹具只有「领取邮件」一项，几分钟就完；用户把配置改成五项之后单趟要二三十分钟。脚本默认从 900 秒提到 3000 秒。

| 断言 | 结果 |
| --- | --- |
| 开测前没有残留的管家进程 / BetterGI | PASS |
| 开测前系统里没有待执行的关机 | PASS（`shutdown /a` 返回 1116） |
| 开跑前的状态记下来了 | PASS（muted=True，40%） |
| 关机开关是开着的 | PASS |
| 点了开始之后 BetterGI 起来了 | PASS |
| 一条龙真的跑完了（日志出现完成锚点） | PASS（elapsed=1647 秒） |
| 跑完之后真的挂上了倒计时 | PASS |
| 倒计时写的是「秒后关机」 | PASS |
| 倒计时期间没有第二个倒计时（系统里还没排） | PASS（`shutdown /a` 返回 1116） |
| 点了取消之后倒计时收起 | PASS |
| 取消之后电脑不会关机 | PASS（再探 `shutdown /a` 返回 1116） |
| 界面上写明这次取消了 | PASS |
| 磁盘上留下了「用户取消」这一笔 | PASS（`shutdown.log`） |
| 声音回到开跑前那档 | PASS |
| 静音的现场文件没留下 | PASS |

> 脚本的 `finally` 里另有一道兜底：无论断言怎么走，退出前都再探一次并撤掉关机计划。测试机绝不能被自己的测试关掉。

### 4.3 真实启动耗时（用户点名要报）

| 项 | 实测 |
| --- | --- |
| 点「开始跑」→ BetterGI 进程出现 | 约 1–2 秒（管家直接拉起 BGI，不等游戏） |
| BetterGI 进程出现 → 日志开始增长 | 约 10–15 秒（ONNX 模型加载） |
| 日志出「当前不在游戏主界面」→ 进入主界面 | 30 秒左右（BGI 自己的等待与兜底） |
| 整趟五项任务 | 20–40 分钟（随每日委托的随机任务与秘境刷取浮动） |

---

## 五 有什么还没做到、要注意的

1. **规则还没有编辑界面**。这一轮所有规则都是内置的，用户能改的只有开关与时间（通过原来的控件）。任务书里「不做编辑界面」是这一阶段的范围，下一阶段再说。
2. **`RunFinished` / `Manual` 两种触发，界面上还没有入口**。`Manual` 只在规则表里手写才生效；界面上没有「规则」页。
3. **`Mute` / `ScreenOff` 作为独立动作时，没有对应的「还原」动作**。如果你在规则表里手写一条「到点 → 静音」，它会一直静着，直到你自己取消。这是刻意的：还原的责任在「跑一趟」这件事上，不在一瞬间的动作上。
4. **关机秒数上限 600**。产品允许 1–600，测试用 600 是为了留足取证时间，不代表默认值变了（默认仍是 60）。
5. **规则表的顺序就是执行顺序**，但目前没有界面能改顺序；内置两条的顺序由 `RuleSeed` 决定。
6. **一条龙跑完的判定依赖日志锚点**（`一条龙和配置组任务结束`）。如果 BetterGI 改了这行文案，判定会退到「进程已退出等完成信号」并最终超时——这不是本轮引入的，但会影响「跑完自动关机」能不能被触发。
7. **多显示器仍未验证**。`WorkBox()` 用的是主屏工作区，功能窗与倒计时横条都只在主屏上验证过。

---

## 六 产物与两处比对

合并点 `32bc8c5`，tag `m2-2`。本地产物由 `scripts\package-v2.ps1` 出到 `发布\v2\`；CI 产物是 run `47548149949` 的 `dragonbutler-v2-167`，用 `scripts\download-ci-artifact.ps1` 断点续传下载（66,918,187 B，19 分 43 秒，平均 58 KB/s），再逐项比对。

| 项目 | 本地 | CI | 结论 |
| --- | --- | --- | --- |
| `DragonButler.App.exe` 字节 | 72,370,281 | 72,358,160 | 本地大 12,121 B（单文件包重新压缩的固定差额） |
| exe SHA256 | `3D2E91387CF10D304607B6AF97A38EDE53637C70BE3967C313FA3C254A520197` | `4CD1314FC9127A4C68E16DBB6FE3085EDBB3220BBBB0D4BC7E023B09F3C19B70` | 随字节数一起变 |
| `ProductVersion` | `0.1.0+32bc8c5b97cb7481c2d6662947d5b959926053ac` | 同左 | 一致 |
| `怎么用.txt` 字节 | 14,292 | 14,292 | 一致 |
| `怎么用.txt` SHA256 | — | 与本地相同（`same=True`） | 一致 |
| zip 字节 | 66,770,545 | 66,918,187 | CI 的 zip 比本地大 147,642 B（压缩方式不同） |

本地产物另外跑了 `--mute-read`：`muted=False 音量=40%`，退出码 0，跑完无残留进程。

### 4.4 证据图

`docs/proto/` 下四张，都是真实运行态（窗口镶边、任务栏、可辨识文字）：

| 文件 | 拍的是什么 |
| --- | --- |
| `v2m22_01_countdown.png` | 记录区两行：「01:09:46 规则触发「一条龙跑完就关机」：执行完成 ｜ 关机 ✓」，下面是橙色横条「电脑将在 600 秒后关机」 |
| `v2m22_02_cancelled.png` | 点过取消之后：横条收起，下面写「已取消本次关机。电脑照常开着，什么都不受影响。」 |
| `v2m22_03_running.png` | 跑的过程中：静音横条亮着，记录区还没有关机那一行 |
| `v2m22_04_failpath.png` | 一条龙路径填错点「开始跑」之后：声音已还回、两条横条都收起、留痕写明原因 |


---

## 七 改动清单

新增：

- `scripts/m2-2-failpath-self-check.ps1`（拉不起来时的还原取证）
- `scripts/m2-2-shutdown-self-check.ps1`（跑完关机 + 取消取证）
- `docs/reports/V2_M2_2_REPORT.md`（本文件）

修改：

- `src/DragonButler.Core/M2/RuleEngine.cs`（`RuleActionContext`、`Fire(..., verdict)`、`RuleJob`）
- `src/DragonButler.Core/M2/RuleSeed.cs`（`ShutdownId`、`RulesVersion` 2、`BuildShutdown`、两个方向的投影）
- `src/DragonButler.App/MainWindow.Rules.cs`（`FireRunFinishedRules`、`WindowRuleExecutor` 四个分支、同一趟只抛一次）
- `src/DragonButler.App/MainWindow.Schedule.cs`（`StartDragonCore` 三路合一、失败还原）
- `src/DragonButler.App/MainWindow.Shutdown.cs`（`StartShutdownCountdown`、`JournalShutdown`、`AbortShutdownIfRunning`）
- `src/DragonButler.App/MainWindow.Mute.cs` / `MainWindow.Screen.cs`（`MuteBeforeRun` / `ScreenBeforeRun` 返回问题串）
- `src/DragonButler.App/M1/ShutdownRunner.cs`（删 `NoteRun`，加 `StartCountdown` / `Note`）
- `tests/DragonButler.Core.Tests/RuleEngineTests.cs`、`RuleValidationTests.cs`
- `tests/DragonButler.App.UiTests/SchedulePanelTests.cs`、`ShutdownPanelTests.cs`
- `docs/使用说明-v2.txt`（关机那节改成「规则表里的一条规则」）
