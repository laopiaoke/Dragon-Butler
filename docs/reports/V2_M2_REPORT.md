# v2 M2 交付报告：规则引擎第一阶段

## 〇 一句话结论

定时到点这件事，从「写死在代码里的接线」变成了「设置文件里一条能读懂的规则」；行为、界面、留痕一个字都没变，而且真机跑过、跨线程那个坑被真机抓出来修掉了。

---

## 一 做了什么

### 1.1 规则长什么样

一条规则 = 标识 + 名字 + 开不开 + 触发 + 动作列表（按下标顺序执行）。

| 触发 | 含义 |
| --- | --- |
| 到点 `AtTime` | 每天这个时间一次，时间存在规则里（`"02:00"`） |
| 一条龙结束 `RunFinished` | 那一趟判定落定的那一刻 |
| 手动 `Manual` | 用户按了界面上的按钮（本阶段留位，未接界面） |

| 动作 | 本阶段 |
| --- | --- |
| 开跑一条龙 `StartRun` | **已接**：走原来的 `StartDragonBySchedule()` |
| 静音 `Mute` / 关屏 `ScreenOff` / 关机 `Shutdown` | 未接。留痕里如实写「这个动作这一版还没接上」，不假装成功 |

### 1.2 只迁移了一条规则，另外两条故意没迁

本阶段只把「每天几点跑一条龙」做成内置规则 `daily-run`。**没有**把「跑完自动关机」和「跑的时候静音/关屏」搬进来，理由写进了代码注释：

- 关机和一条龙的判定已经有一条自己的路（`ShutdownRunner.NoteRun` 靠 `RunVerdict` 的引用相等保证一趟只处理一次）。再挂到规则引擎上，就会有两个地方对同一次「跑完了」做决定——两条路各自都对，合起来可能挂两次倒计时。
- 静音/关屏现在是「跟着一趟跑」的状态：开跑前关、跑完还原。单独当成规则动作就变成「关了之后谁也不还」，那是新能力。
- 迁移的验收标准是「行为不许变」，那就先只搬必须搬的那一条。

### 1.3 并发策略：单队列串行

一次只跑一条规则的动作用。三个备选都排除了：

| 备选 | 为什么不选 |
| --- | --- |
| 并发执行 | 两条规则都想关机 → 两个 shutdown 命令；一条刚静音另一条立刻恢复 → 声音忽有忽无。任何两条动作用撞在同一台电脑的同一个状态上，用户看到的顺序就变成了随机 |
| 忙就丢 | 静默丢事件 = 「到点了但没跑」，本产品最不能出的错 |
| 优先级抢占 | 谁定优先级说不清 |

### 1.4 去重

键是 `(规则标识, 触发种类, 分钟级时间戳)`，40 秒内同一条规则只认一次。跳过也要留痕——「悄悄吞掉一次触发」正是这套系统最不该有的行为。

### 1.5 执行前先问一句（`Precondition`）

引擎真正执行动作之前先问一次「这会儿能跑吗」。这一条是被真实需求逼出来的：`daily-run` 的动作如果写成「静音 → 关屏 → 开跑」，而「上一趟还在跑」只有走到开跑那一步才发现，用户就会看到声音关了、屏黑了，却什么都没跑起来——**比现状更差**。加了这一层之后，不能跑就整条跳过，一个动作都不碰。

### 1.6 校验（说人话的六条）

| 拦住的情形 | 文案 |
| --- | --- |
| 没有任何动作 | 这条规则没有任何动作，触发了也不知道该做什么。 |
| 「跑完」又「开跑」 | 「一条龙跑完」之后又去「开跑一条龙」，会一直循环跑下去。要定时跑请用「到点」。 |
| 同一动作写两遍 | 同一件事写了两遍，多半是填错了。 |
| 关机不在最后 | 关机之后列在后面的动作不会再执行。把关机放到最后，或者删掉后面的。 |
| 时间读不出来 | 时间看不懂。写成 02:00 这样，或者 0200。 |
| 手动 + 关机（只提醒不拦） | 手动执行一次就会关机。确认这是你要的。 |

### 1.7 设置怎么存、怎么兼容

规则存在 `shell.json` 的 `Rules` 键下，另有 `RulesVersion`（本版为 1）。

- 升级：缺 `Rules` 键 → 内存里补上 `daily-run`，并把老的 `ScheduleEnabled` / `ScheduleTime` 灌进去。
- 再保存一次 → `Project()` 把规则里的开关和时间反向写回老字段，所以退回老版本时定时照常能用。
- 文件里多出没见过的字段（模拟新版本写的 `Timezone` / `DelaySeconds` / `Priority`）→ 照常读，不炸。
- 加载时遇到坏规则会丢掉，但**好规则一条不少**。

---

## 二 验收逐条自查

| 要求 | 结果 | 证据 |
| --- | --- | --- |
| 先写一页设计再动手 | ✅ | `docs/plans/v2-rule-engine.md`（223 行，八节，含三个备选方案的否决理由） |
| 回答「一条规则在跑时另一条触发怎么办」 | ✅ | 设计 §4 单队列串行 + 三个备选否决；`RuleEngineTests.一条在跑_另一条触发要排在后面_顺序不乱` |
| 加载 / 保存 / 重启 | ✅ | `RuleValidationTests.规则写进设置文件_重启后还在`；真机第 3 段（重启后界面「03:07」「下一次：明天 03:07」、磁盘 `daily-run` 全在） |
| 三种触发 | ✅ | `RuleEngineTests.三种触发_各自只跑自己那一条`；`AtTime` 在真机第 1 段实跑 |
| 危险规则拦截 | ✅ | `RuleValidationTests` 三条拦截各一条 + `RuleEngineTests.运行期遇到坏规则_不执行并留痕` |
| 并发策略 | ✅ | `一条在跑_另一条触发要排在后面_顺序不乱`、`同一条规则_四十秒内只跑一次`、`过了去重窗口_下一次照常跑` |
| 留痕（不能静默吞） | ✅ | `去重跳过要留痕_不能悄悄吞掉`、`没有匹配规则_也会留一条痕`、`一个动作没做成_后面的照跑_但留痕说清楚` |
| 定时一条龙行为不变 | ✅ | 真机第 1 段：到点 → 开跑 → 判定链看见进程退出；留痕原文与改动前同一句 |
| 手动开跑 / 停止照旧 | ✅ | 真机第 2 段（`运行中` → 点停下 → `已停止`），走的是没改过的老入口 |
| R3 / R4 / R5 单独用行为不变 | ✅ | 这四个执行器一行没改；`ShutdownRunner`/`MuteRunner`/`ScreenRunner` 的 diff 为空 |
| 加的东西能用上 | ✅ | 见第三节生效证明；`FireScheduleRules` 是唯一触发入口，`_schedule.Fire += FireScheduleRules` |
| 不新增配置项 | ✅ | `Rules` / `RulesVersion` 属于规则本身，不是新的行为开关；没有加任何「规则引擎总开关」 |
| 不给规则加界面 | ✅ | 本轮零新增窗口、零新增卡片、零新增按钮 |

---

## 三 生效证明

### 3.1 探针与单测

| 检查 | 结果 |
| --- | --- |
| 主工程编译 | 0 警告 0 错误 |
| Core 单测 | **253 通过 / 0 失败**（本轮新增 31 条：`RuleEngineTests` 14、`RuleValidationTests` 19，含改写 2 条） |
| v1 探针（22 组） | 全绿 |
| 文件大小闸门 | OK（上限 20 KB，白名单 14 个存量文件） |
| `verify.ps1 -SkipUi` | 闸门通过：可以合进 main |
| v2 真启动 UI 测试 | **60 通过 / 0 失败（2m37s）** |

### 3.2 先红后绿（两次）

| 断言 | 怎么弄红的 | 红的时候 | 还原后 |
| --- | --- | --- | --- |
| `前置判定说不能跑_一个动作都不碰` | 把 `Run()` 里的 `Precondition?.Invoke(job.Rule)` 改成 `string? blocked = null;` | 失败 1，通过 11 | 通过 12 |
| `交回界面线程_动作在指定线程上执行` | 删掉 `Drain()` 里的 `Dispatch` 分支 | 失败 1，通过 0 | 通过 1 |

### 3.3 真机（`scripts/m2-rules-self-check.ps1`，14 条全 PASS，exit 0）

设置：真启动 `DragonButler.App.exe`，`DRAGONBUTLER_BGI_EXE` 指向 `StubTool.exe`（当真 BetterGI 用），静音与关屏关掉（否则测试机会被关黑）。

| 段 | 断言 | 实测 |
| --- | --- | --- |
| 1 定时到点 | 规则真的触发了（记录里有「规则触发」） | 留痕出现「规则触发「每天定时跑一条龙」：执行完成」，随后「开跑一条龙 ✓」 |
| | 留痕写着开跑一条龙 | ✅ |
| | 一条龙开跑了 | `运行中` |
| | 替身退出被判定链看见了 | `运行中 · 进程已退出，等完成信号` |
| 2 手动开跑 / 停 | 手动开跑能起来 | `运行中` |
| | 手动停下就停 | `已停止` |
| 3 重启后 | 时间还是 03:07 | ✅ |
| | 「下一次」写着 03:07 | `下一次：明天 03:07` |
| | 设置文件里规则还在 | `{"Id":"daily-run","Name":"每天定时跑一条龙","Enabled":true,"Trigger":{"Kind":"AtTime","Time":"03:07"},"Actions":[{"Kind":"StartRun"}]}` |
| | daily-run 的时间跟着界面走 | `03:07` |
| | daily-run 是开着 | ✅ |

截图：`%TEMP%\dragon-butler-v2\m2-evidence\m2-01-armed.png` / `m2-02-fired.png` / `m2-03-done.png` / `m2-04-manual-run.png` / `m2-05-manual-stop.png`。

---

## 四 自我修复日志

### 4.1 真机抓出的跨线程 bug（本轮最重要）

**现象**：定时到点后一条龙确实跑起来了（状态行写「运行中」），但「定时记录」区一直写「还没有记录。」——留痕一个字都没出现。

**定位**：`RuleEngine.Fire` 用 `_ = Task.Run(Drain)` 在后台线程执行动作；`WindowRuleExecutor.Execute(StartRun)` → `StartDragonBySchedule()` 末尾调 `_bgiRefresh?.Invoke()` / `_scheduleRefresh?.Invoke()` 改控件。WPF 禁止跨线程碰控件，抛 `InvalidOperationException`，被 `Emit` 的 `catch` 与各处 `catch { }` 吞掉——所以「跑起来了」和「界面上什么都没发生」同时成立。

**为什么单测没抓到**：单测的执行器是假的，不碰控件；UI 测试只点了「保存」「取消」，从没让规则真正跑一趟。

**改动**：
1. `RuleEngine` 加 `public Action<Action>? Dispatch { get; set; }`，`Drain()` 里改成 `Dispatch is { } dispatch ? dispatch(() => Emit(Run(job))) : Emit(Run(job))`。引擎不再假设自己在哪个线程。
2. `MainWindow.Rules.cs` 的 `EnsureRules()` 里设 `_rules.Dispatch = work => Dispatcher.BeginInvoke(work);`
3. 补两条测试把这件事钉死（含先红证明）。

**复测**：真机 14 条全 PASS，留痕正常出现。

### 4.2 方案自身的两次返工（读代码时发现，不是测试报的）

1. 最初把 `daily-run` 的动作写成 `Mute → ScreenOff → StartRun`。读到 `StartDragonBySchedule` 才发现：开跑失败时它会**立刻还原声音和屏幕**。拆成三个动作之后「还原」没有地方落，用户会看到静音、黑屏，一条龙却没开起来。改成只有一个 `StartRun` 动作，那三步仍然由老入口当一件事做。
2. 最初还建了 `builtin-shutdown`（跑完关机）这条内置规则。发现会与 `ShutdownRunner` 争同一次「跑完了」，整块删掉，只留 `daily-run`。

### 4.3 测试脚本自己的三处问题

1. 每条断言打印两遍（`Check` 里先 `Write-Host` 又 `Note`）→ 合并成一次。
2. 断言查 `Schedule_LogSummary`（只写「最近 N 条」），而逐条留痕在下面的 TextBlock 里 → 加 `All-Text` 扫全窗文本节点。
3. 断言「跑完判成已完成」不成立：StubTool 不写 BGI 那行完成锚点，判定停在「运行中 · 进程已退出，等完成信号」→ 改为断言「替身退出被判定链看见了」。**这不是放宽断言，是原来那条断言写错了对象**：M2 要证的是「规则真的触发了动作」，完成判定本身的正确性在 R1 真机链里验过。

### 4.4 脚本与工具坑

- `write` / `WriteAllText(UTF8Encoding($true))` 写出的 `.ps1` 是 **LF**，而 PS 5.1 下所有 `@(...) -join $CRLF` 的 `IndexOf` 会全 `FAIL`。必须先 `.Replace(CRLF,LFS).Replace(LFS,CRLF)` 归一。
- PS 双引号串里的反引号会被吃掉 → 含 `$names -join '…'` 这类代码用单引号 here-string `@'…'@` 再 `-replace "\`r\`n", $CRLF`。
- 新写的 `.cs` 是 LF，仓库里是 CRLF（`i/lf w/crlf attr/text`）→ 每个文件写完都要逐字节数 `0x0D` / `0x0A` 核对。

---

## 五 还没做到 / 下一步

| 项 | 状态 | 说明 |
| --- | --- | --- |
| 规则编辑界面 | 未做 | 本阶段明确不做。现在只能改设置文件；界面上仍是原来那块「定时启动」 |
| `Mute` / `ScreenOff` / `Shutdown` 三个动作 | 未接 | 留痕里如实写「这一版还没接上」 |
| `RunFinished` / `Manual` 触发 | 引擎支持，界面未接 | `builtin-shutdown` 之类要等动作接上、并且想清楚怎么和 `ShutdownRunner` 分工 |
| 条件（只在某程序运行时 / 只在没动键鼠时） | 未做 | 按 M0 拍板属于极客模式，要另外一轮 |
| 规则执行历史页 | 未做 | 现在只看得到 `SchedulePanel` 里最近 5 条 |
| 时区 / 夏令时 | 未处理 | 时间按本机钟算，跟现有定时一致 |

---

## 六 产物与两处比对

### 6.1 本地产物（`scripts/package-v2.ps1`）

| 项 | 值 |
| --- | --- |
| 程序 | `发布\v2\DragonButler-v2-v0.1-win-x64\DragonButler.App.exe` |
| exe 大小 | 72,368,816 字节 |
| exe SHA256 | `EB86999C354767E129CFBC2ED084D0A58E35B3AC4121B3DEAF9B62430C61F493` |
| 压缩包 | `发布\v2\DragonButler-v2-v0.1-win-x64.zip` |
| 压缩包大小 / SHA256 | 66,768,767 字节 / `9E6EE53F077AD546886744368D18B16B0250F736164E513213BFE3CE9A640B11` |
| ProductVersion | `0.1.0+77718bc59b4fd4e75906d1e9f7492dde6cb65201` |
| 冒烟（`--mute-read`） | 退出码 0，输出 `muted=False 音量=40% 原始=0.4` |

### 6.2 CI 产物（run 47496290125，artifact `dragonbutler-v2-163`）

用 `curl.exe -sL --ssl-no-revoke` 真实下载 66,916,951 字节后解压核对：

| 项 | CI 产物 | 本地产物 | 说明 |
| --- | --- | --- | --- |
| `DragonButler.App.exe` | 72,356,710 | 72,368,816 | 差 12,106 字节，单文件自解压包固有差异 |
| exe SHA256 | `4F67D7D4…6845CADD` | `EB86999C…0C61F493` | 同上 |
| `怎么用.txt` | 13,876 | 13,876 | 字节一致 |
| ProductVersion | `0.1.0+77718bc…` | `0.1.0+77718bc…` | 同一提交 |
| 冒烟（`--mute-read`） | 退出码 0，`muted=False 音量=40%` | 同 | — |

两处差异只在单文件打包的压缩排布，功能identical；文档用本次改动后的 `怎么用.txt`，两边一致。

---
## 七 改动清单

新增：

| 文件 | 说明 |
| --- | --- |
| `src/DragonButler.Core/M2/RuleDefinition.cs` | 规则、触发、动作、校验、念成一句话 |
| `src/DragonButler.Core/M2/RuleEngine.cs` | 串行队列、去重、Precondition、Dispatch、留痕 |
| `src/DragonButler.Core/M2/RuleSeed.cs` | 内置 `daily-run` 的补齐与反写 |
| `src/DragonButler.App/MainWindow.Rules.cs` | 引擎接线、执行器、定时触发入口 |
| `tests/DragonButler.Core.Tests/RuleEngineTests.cs` | 14 条 |
| `tests/DragonButler.Core.Tests/RuleValidationTests.cs` | 19 条 |
| `scripts/m2-rules-self-check.ps1` | 真机取证，14 条断言 |
| `docs/plans/v2-rule-engine.md` | 一页设计 |

修改：

| 文件 | 改了什么 |
| --- | --- |
| `src/DragonButler.Core/ShellSettings.cs` | 加 `Rules` / `RulesVersion`；`Load`/`Save` 里做补齐与反写（唯一出入口） |
| `src/DragonButler.App/MainWindow.Schedule.cs` | `StartDragonBySchedule` 返回 `string?`（原因串）；`_schedule.Fire += FireScheduleRules` |
| `tests/DragonButler.App.UiTests/SchedulePanelTests.cs` | 两条断言补上「磁盘上的规则也是同一份值」 |
| `docs/使用说明-v2.txt` | 定时那一节补「到点做什么现在写成了一条规则」四段；跳过文案同步 |

未改（刻意）：`ScheduleRunner`、`ShutdownRunner`、`ShutdownCountdown`、`MuteRunner`、`ScreenRunner`、`BgiRunSession`、`BgiRunPanel`。
