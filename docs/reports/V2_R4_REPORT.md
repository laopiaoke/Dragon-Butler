# v2 R4 交付报告：一条龙运行时静音，结束照原样恢复

任务书：`#R4 一条龙运行时静音（可选开关）`
分支：`feat/v2-r4-mute` → `main`
tag：`r4`

---

## 〇 一句话结论

开跑静音、结束恢复都做完了，恢复的是**开跑前那一档**而不是一律取消静音；五条真机路径全部实测通过（35% 去 35% 回、本来就静音的人结束时仍然静音、手动停 1 秒内恢复、强杀管家由看门狗 1 秒内恢复、开关关着全程一次都没碰）。过程中抓到一个真 bug：恢复成功了却没记账。

---

## 一 做了什么

### 1.1 三条路都想过，选了第三条

| 方案 | 为什么不选 |
| --- | --- |
| 按程序静音 | 游戏是多进程（启动器、本体、反作弊、语音），要一个个挑，漏一个就半夜响；进程标识游戏更新后还会变 |
| 模拟按静音键 | 改的是「当前前台程序」收到的键，全屏可能收不到；而且没法知道按下前的状态，恢复只能猜 |
| 改系统音量端点 | 一条 COM 调用，能读回「原来静没静、原来多少」，恢复精确 |

采第三条：`IAudioEndpointVolume`（`src/DragonButler.App/M1/SystemAudio.cs`）。

恢复的语义写死在 `MuteRules.Plan`：开跑前静着音 → `KeepMuted`（保持静音，不替用户开）；开跑前有声音且知道音量 → `UnmuteAndRestoreVolume`；有声音但读不到音量 → `UnmuteOnly`。用户本来静着音，替他打开等于替他做决定。

### 1.2 落盘 + 看门狗

内存记不住「开跑前 35%」，进程一没就丢。所以：

1. 静音**之前**先把现场写进 `%LOCALAPPDATA%\DragonButler\v2\mute-guard.json`（写不进就这次不静，并说明原因）；
2. 另起一个 `--mute-watchdog` 子进程盯主人 pid；
3. 主人正常结束 → 先恢复、再删现场、再看门狗自己发现现场没了就退；
4. 主人被强杀 → 看门狗读现场恢复，然后删现场、退出，不留常驻进程。

### 1.3 顺序铁律：先恢复声音，再挂关机倒计时

`MainWindow.Schedule.cs` 的 `OnBgiChanged()` 改成先 `if (_bgi?.Supervisor.IsDecided == true) RestoreAfterRun();`，再 `NoteRunForShutdown();`。

反了的话，用户在 60 秒反悔期点取消，会遇到「关机取消了，但声音还没回来」。

### 1.4 界面上的话

| AutomationId | 内容 |
| --- | --- |
| `Mute_Enabled` | 复选框「一条龙运行时静音」，默认勾上 |
| `Mute_Hint` | 开跑前是什么样，结束就恢复成什么样：本来有声音就恢复音量，本来就静着音就继续静着。 |
| `Mute_Limits` | 声音是整台电脑一起静的，不是只静游戏……如果管家被强行结束……会由一个配套的看门狗进程替你恢复；连它也一起被杀掉的话，手动按一下键盘上的静音键就行，音量值我们没动过。恢复失败不会瞒着你，会写在下面那行。 |
| `Mute_ActiveText` | 静音中 —— 声音是管家关的，一条龙结束就恢复（开跑前是 35%）。不静音时整条藏起来。 |
| `Mute_LastNote` | 还没动过你的声音。 / 已恢复到开跑前音量（35%） / 恢复失败原因（红字） |

---

## 二 验收逐条自查

| 要求 | 结果 | 证据 |
| --- | --- | --- |
| 开跑静音 | ✅ | 路径 A/B/C/D 四条都量到「跑起来就是静音」 |
| 结束恢复到开跑前一档 | ✅ | A：35% → 跑完 → 35%；D：45% → 强杀 → 45% |
| 本来就静音的人不许被打开 | ✅ | B：设 35%+mute → 跑完 → 仍静音、音量仍 35% |
| 手动停立刻恢复 | ✅ | C：点停下到读回 40%，**1 秒** |
| 强杀管家能恢复 | ✅ | D：`Stop-Process -Force` 后 **1 秒**回到 45%，现场文件已清，无残留进程 |
| 开关关着全程不碰 | ✅ | E：50% → 关开关 → 跑起来 50% → 停下 50% |
| 恢复失败要说出来 | ✅ | `MuteRunner.OnRunEnded` 把 `problem` 写进 `Mute_LastNote`（红字），单测 `保持静音的留痕说得清楚`、`读不懂的现场当作没有` 覆盖分支 |
| 静音失败不拦开跑 | ✅ | `MuteBeforeRun` 只记 `_muteLastProblem`，不 return |
| 边界写在界面上不藏起来 | ✅ | `Mute_Limits`，UI 测试 `静音_边界写在界面上不藏起来` |
| 死字符串 / 魔法数字 | ✅ | 画面比例、路径、看门狗参数全走常量与 `MuteGuard`；没有第二处写死秒数 |

### 未被任务书要求、但我判断必须有的两条

1. **`App.xaml` 删掉 `StartupUri`**。看门狗模式不建窗，留着它会闪一下再退。`App.OnStartup` 认了 `--mute-watchdog` 就**不调 `base.OnStartup`**，直接跑看门狗然后 `Shutdown(0)`。
2. **`--mute-read` 只读入口**。真机取证要反复读音量，`--mute-selftest` 会反过来改被观测的东西。它只 `Capture()` + 打印，不动系统状态。

---

## 三 过程中抓到的真 bug

### 3.1 恢复了，却没记账

**现象**：第一次跑路径 C（手动停），真机声音 1 秒内回到了 40%，但 `mute.log` 里没有任何「已恢复」行。

**定位**：`src/DragonButler.App/M1/MuteRunner.cs` 的 `OnRunEnded` 原顺序是

```
Restore → MuteGuard.Clear() → StopWatchdog()（最多 WaitForExit 3000ms）→ Journal(...)
```

用户点完「停下」就关程序，那三秒把记账挤掉了。

**为什么这是 bug 而不是小事**：「声音改了不记账」正是本项目的红线——用户第二天回看，无从知道昨晚声音被谁动过。

**修法**：把 `MuteGuard.Journal(...)` 提到 `Clear()` 和 `StopWatchdog()` **之前**。修后重跑路径 C，日志出现

```json
{"at":"2026-12-04 18:52:37","what":"已恢复","detail":"已恢复到开跑前音量（40%）；你手动停下了这一趟"}
```

### 3.2 UI 测试三条红，是文案不对而不是测试不对

首轮 `MutePanelTests` 三条红。逐条查下来都是**界面上的话没说到位**：

| 断言 | 原文案 | 问题 | 改成 |
| --- | --- | --- | --- |
| `静音_恢复的是开跑前那档而不是一律取消静音` | 「改完立刻生效，和别的设置一起存在你自己的设置文件里。」 | 说的是「存哪」，不是「恢复什么」 | 「开跑前是什么样，结束就恢复成什么样……」 |
| `静音_边界写在界面上不藏起来` | 限制说明里没有「恢复失败」 | 失败会被说出来这件事没写 | 补「恢复失败不会瞒着你，会写在下面那行。」 |
| `静音_还没跑过时留痕说还没动过` | 「现在没静音。」 | 听起来像刚刚发生过什么又被恢复了 | 「还没动过你的声音。」 |

改的是代码（文案），不是断言。这是这一档的红→绿证据。

---

## 四 测试

| 项 | 结果 |
| --- | --- |
| `src/DragonButler.App` Release 编译 | **0 警告 0 错误** |
| v2 Core xUnit | **175 通过 / 0 失败**（含新增 `MuteRulesTests` 16 条） |
| v2 UI（FlaUI） | **45 通过 / 0 失败**，1m47s（含新增 `MutePanelTests` 7 条） |
| `scripts\verify.ps1 -SkipUi` | 闸门通过：主工程 0/0、探针 22 组、v2 Core 175、文件大小闸门 OK（白名单 14） |
| 文件大小 | 最大 `MainWindow.xaml.cs` 18,117 B，全部低于 20 KB 上限 |

### 4.1 UI 测试为什么不点「开始跑」

点了会真静音，把跑测试这台机器的声音关掉，测试自己的收尾还不一定跑到。真链在 `scripts\r4-mute-self-check.ps1` 里做，那份脚本自己用 COM 读系统音量，不经被测程序。

### 4.2 `--mute-selftest` 一次性真机自检

```
读当前：muted=False 音量=20%
静音：成功
静音后读回：muted=True 音量=静音
判定/静音真的生效=True
恢复：成功
恢复后读回：muted=False 音量=20%
判定/静音标志回到原样=True
判定/音量回到原样=是
```

---

## 五 真机五条路径（`scripts\r4-mute-self-check.ps1`）

| 路径 | 做什么 | 实测 |
| --- | --- | --- |
| **A** | 35% → 跑完一整趟 → 看恢复 | 18:53:06「运行中 / 静音」→ 18:54:14「已完成」→ 读回 **35%** |
| **B** | 35% + 静音 → 跑完 | 结束后 **仍静音**，音量仍 35% |
| **C** | 40% → 跑起来 → 点「停下」 | **1 秒**内回到 40% |
| **D** | 45% → 跑起来 → `Stop-Process -Force` 强杀 | **1 秒**内回到 45%，`mute-guard.json` 已清，无残留 `DragonButler.App` |
| **E** | 50% → 关掉开关 → 跑起来再停下 | 跑起来 50%、停下 50%，全程未碰 |

`失败条数：0`，`exit 0`。截图与 `timeline.jsonl` 在 `%LOCALAPPDATA%\DragonButler\v2\r4-evidence\`（17 个文件）。

`mute.log` 留痕样例（每条都写清开跑前是什么、为什么结束）：

```json
{"what":"已静音","detail":"已静音（开跑前是 35%）；原因：手动开跑"}
{"what":"已恢复","detail":"已恢复到开跑前音量（35%）；一条龙跑完了"}
{"what":"已恢复","detail":"已恢复：开跑前本来就是静音，保持静音；一条龙跑完了"}
{"what":"崩溃后恢复","detail":"已恢复到开跑前音量（45%）（管家被结束了，看门狗替你恢复的）"}
```

### 5.1 取证脚本本身踩的三个坑（记下来，别再踩）

1. **`.ps1` 必须 UTF-8 **带 BOM**。`write` 工具写出的是无 BOM，`powershell -File` 按 GBK 解释，中文全乱、报 `Unexpected token`。
2. **`-Only 'B,C,D,E'` 用 `-File` 传进来是整串一个元素**，脚本静默什么都不跑（输出「失败条数 0」却一条 PASS 都没有）。脚本里要先 `-split ','` 再 `Trim().ToUpperInvariant()`。
3. **路径 E 会污染后续条**：它故意把开关关掉，`shell.json` 里留下 `"MuteEnabled": false`。修法：脚本开头 `Reset-MuteSwitch` 直接改设置文件复位，E 的 `finally` 也调它——不能去点那个勾，窗这时候已经被关掉了。

---

## 六 产物与验证

### 6.1 本地包

```
发布\v2\DragonButler-v2-v0.1-win-x64\DragonButler.App.exe   72,354,564 B
  FileVersion 0.1.0.0
  ProductVersion 0.1.0+50c5e7c082c24aeba8de78774e4c8ccf224f2835
  SHA256 6E9E3690655C7B42380D13FC2C58C259A051DA26365A1BB297321654A4F995A1
发布\v2\DragonButler-v2-v0.1-win-x64.zip                    66,753,136 B
  SHA256 9015BB21B363C0B26C625FC6312381414D45542DE79232ACB27B0069616239D5
包内 怎么用.txt                                              11,162 B
```

`ProductVersion` 里那串 `50c5e7c` 是打这个包时的 HEAD。之后 main 上只多了一个改本报告的提交（`09600d8`），`git diff --stat 50c5e7c HEAD` 只有这一份 `.md`，所以包里的程序就是当前 main 的程序。

### 6.2 CI 包（真实下载验证过）

run `47325146942`（`headSha=3a1dd8f`），artifact `dragonbutler-v2-150`，66,900,236 B，SHA256 `949BFC51A8532BA133F4FFBB92E4D7282CC3A3887E25C1C7945A7074ACA93F70`。

下载记一笔：这台机器到 GitHub artifact 接口约 40 KB/s 且每 5 分钟必断，单次 `curl` 拿不完。**用 `-C -` 断点续传循环**，七轮拼完（0 → 12.8 → 16.5 → 26.1 → 39.2 → 52.1 → 65.3 → 66.9 MB），每轮都是 `curl: (28) Operation timed out`，只有最后一轮 `exit=0`。`--retry` 在这里没用，它只重试「连接失败」，超时中断要自己循环。

解压后 `DragonButler-v2-v0.1-win-x64/DragonButler.App.exe` **72,342,414 B**，`ProductVersion=0.1.0+3a1dd8f`——包里的提交号和这一版对得上。`--mute-read` 冒烟 `exit=0`、`muted=False 音量=40%`。包内 `怎么用.txt` 5,580 字符，和本地那份同源。

本地包与 CI 包差 12,150 B（72,354,564 vs 72,342,414）是自包含单文件重打包的正常差异，两边都能双击运行。

### 6.3 发布前冒烟

拿打好的 exe 跑一次只读入口：

```
DragonButler.App.exe --mute-read
muted=False 音量=40% 原始=0.4
exit=0
```

这里故意不用 `--mute-selftest`：那个会真把声音改一下再改回来。发布前只要证明「这个 exe 起得来、音频那层 COM 通」。

---
## 七 还没做到 / 要注意的

1. **只静音，不黑屏**。屏幕还是亮的，任务书范围之外。
2. **看门狗与主人同生共死的前提是「主人被结束」**。如果看门狗也被一起杀掉（任务管理器里结束进程树、硬断电），现场文件还在，下次开管家时会读到并恢复——但这一次没人替你恢复。这条写在 `Mute_Limits` 里，提示用户按静音键。
3. **音量读不到时只能取消静音，恢复不了具体数值**（`UnknownVolume = -1`）。这时留痕写「已恢复：只是取消了静音」，不假装知道原值。
4. **多声卡**：取的是默认多媒体输出设备（`eRender` + `eMultimedia`）。游戏如果走另一张声卡，静的不是它。
5. **挂起判定没碰**。这一档只动声音，`StallThreshold` 那套逻辑原样。
6. **v2 的标签（`m0` / `ui01` / `m1` / `r3` / `r4` …）不建 GitHub Release**。CI 的 release job 只认 `v*` 标签，这些裸名标签只产出 artifact（`.github/workflows/build.yml:289-291` 的 `if` 写死了）。本地产物放在 `发布\v2\`，CI 产物在 run 的 Artifacts 里挂着。要发正式版得另起 `v*` 标签，那一步等用户说。

---

## 八 改动清单

### 新增

| 文件 | 大小 | 内容 |
| --- | --- | --- |
| `src/DragonButler.Core/M1/MuteSnapshot.cs` | 3,775 B | `MuteSnapshot` 记录 + `MuteRules`（`ShouldMute`/`Plan`/`DescribeEnding`）+ `RestoreAction` |
| `src/DragonButler.Core/M1/MuteGuardState.cs` | 2,647 B | 现场文件的模型 + `ToJson`/`TryParse` |
| `src/DragonButler.App/M1/SystemAudio.cs` | 9,966 B | 三个 COM 接口 + `Capture`/`Mute`/`Restore` + 试运行开关 |
| `src/DragonButler.App/M1/MuteGuard.cs` | 8,193 B | 现场落盘/读取/清除、流水账、`RunWatchdog` |
| `src/DragonButler.App/M1/MuteRunner.cs` | 6,809 B | 开跑静音、结束恢复、看门狗生命周期 |
| `src/DragonButler.App/MainWindow.Mute.cs` | 10,566 B | 面板 + `MuteBeforeRun`/`RestoreAfterRun` |
| `tests/DragonButler.Core.Tests/MuteRulesTests.cs` | 6,198 B | 16 条 |
| `tests/DragonButler.App.UiTests/MutePanelTests.cs` | 4,675 B | 7 条 |
| `scripts/r4-mute-self-check.ps1` | 22,816 B | 五条真机路径取证 |

### 修改

| 文件 | 改动 |
| --- | --- |
| `src/DragonButler.Core/ShellSettings.cs` | `+ public bool MuteEnabled { get; set; } = true;` |
| `src/DragonButler.App/MainWindow.Schedule.cs` | 开跑前 `MuteBeforeRun`、起不来时 `RestoreAfterRun`、`OnBgiChanged` 先恢复再挂关机、面板挂到一条龙卡 |
| `src/DragonButler.App/App.xaml` | 删 `StartupUri` |
| `src/DragonButler.App/App.xaml.cs` | `--mute-watchdog` / `--mute-selftest` / `--mute-read` 三个入口 |
| `src/DragonButler.App/MainWindow.xaml.cs` | `ExitButton_Click` 里 `_mute?.ReleaseOnExit();` |
| `docs/使用说明-v2.txt` | 新增「九、跑一条龙的时候把声音关掉（可选）」，后续三节顺延；「还没做什么」删掉「静音」，改为只余黑屏 |
