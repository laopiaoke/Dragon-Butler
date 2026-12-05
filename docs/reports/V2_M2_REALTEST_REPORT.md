# v2 M2 真实链路补测报告

## 〇 一句话结论

把替身拿掉，用真的 BetterGI 重跑了「定时到点 → 拉起一条龙 → 跑完 → 记录区出账」这条链，**上一轮那个「活干了、界面没记」的跨线程 bug 在真实链路上被原样重现，恢复 `Dispatch` 之后同一条链全绿**；手动开跑/停下、改时间重启保留也都过了一遍，所有证据都来自真实进程。

## 一 这次补测是干嘛的

上一轮 M2 的验收用的是 StubTool 替身。替身只会被启动、立刻退出，**永远不会真的跑一条龙，也不会产生任何界面回写的时机差**——所以那个「动作在后台线程跑、改控件抛异常被吞掉」的 bug，在替身上测不出来：替身那趟根本走不到 `_scheduleRefresh` 那一步，或者走到了也没人在看。

这一轮把替身整个撤掉，换成：
- 真实 `C:\APP\BetterGI\BetterGI.exe`（0.67.0.0）
- 真实一条龙配置「默认配置」（`C:\APP\BetterGI\User\OneDragon\默认配置.json`）
- 真实原神（`C:\Program Files\miHoYo Launcher\games\Genshin Impact Game\YuanShen.exe`）
- 真实日志 `C:\APP\BetterGI\log\better-genshin-impact20261205.log`

验收只有一条：**BetterGI 真被管家拉起来、真跑完一趟、记录区如实写下这趟的账。**

## 二 我怎么测的

脚本 `scripts/m2-realtest-self-check.ps1`（新增，UTF-8 带 BOM + CRLF）。三段由 `-Only` 选：

| 段 | 做什么 |
|---|---|
| **A** | 开测前强杀残留 → 记日志字节基线 → 界面把定时设成 2 分钟后并点「每天这个点跑」→ 每秒采样进程/日志/界面文字 → 到点后断言五件事 |
| **B** | 界面点「开始跑」→ 等真实 `BetterGI` 进程 → 断言界面「运行中」→ 点「停下」→ 断言进程消失、界面「已停止」 |
| **C** | 界面改成 `03:07` → 关程序 → 重开 → 对照界面、「下一次」、磁盘 `Rules` 三处 |

环境隔离：`DRAGONBUTLER_SHELL_SETTINGS` 指临时 `shell.json`、`DRAGONBUTLER_AUTOSTART_OFF=1`、`DRAGONBUTLER_BGI_EXE`/`DRAGONBUTLER_BGI_CONFIG` 指真实路径与「默认配置」、夹具里 `MuteEnabled=false` / `ScreenOffEnabled=false`（真静音/关屏会把测试机弄黑）。**全脚本零处引用 StubTool。**

证据图三件事都齐：**记录区截图（文件名自带 `HHmmss` 时间戳）+ 时间线 `timeline-<Tag>.jsonl` + 真实进程列表截图**（`Get-Process` / `Get-CimInstance Win32_Process`，与任务管理器同源，图里带 pid、起始时间、真实命令行）。

## 三 我测过什么

### 3.1 A 段（绿，`-Tag green13`，2026-12-05 19:31）

我亲自看着 BetterGI 被拉起来：

```
A/记录区出现规则触发      elapsed=72   procs=BetterGI=1(17760) YuanShen=0
A/记录区出现开跑一条龙 ✓  elapsed=72
A/BetterGI 进程出现       pid=17760    elapsed=74
A/BGI 日志开始增长        bytes=23735  elapsed=74
A/原神进程出现            pid=17928    elapsed=76
A/日志出现完成锚点        elapsed=149
A/落定 state=已完成
PASS 真实 BetterGI 被拉起来了
PASS 原神被拉起来了
PASS 记录区在跑的过程中就出了「规则触发」
PASS 记录区写着「开跑一条龙 ✓」
PASS 日志出现完成锚点（这一趟真跑完了）
PASS 判定链给出了结论 已完成
PASS 留痕里有「执行完成」
```

![真实进程列表与记录区同一刻](proto/v2m2real_01_proc_list.png)

上图是 BetterGI 刚起来那一刻的同屏证据：pid `17760`、`C:\APP\BetterGI\BetterGI.exe`、命令行 `startOneDragon "默认配置"`，以及管家窗口里已经出现的「规则触发『每天定时跑一条龙』：执行完成 ｜ 开跑一条龙 ✓」。

![跑完之后记录区两条](proto/v2m2real_02_green_record.png)

**跑的过程中就出账**（不是跑完才补）：下图是到点后三十秒左右拍的，那时状态还是「运行中 已经跑了 5 秒」，而记录区已经在最底下写了那一行。

![运行中记录区已出账](proto/v2m2real_04_realtime_log.png)

### 3.2 真实链路上的先红后绿

**红**：把 `src/DragonButler.App/MainWindow.Rules.cs` 里 `_rules.Dispatch = work => Dispatcher.BeginInvoke(work);` 这一行拆掉（动作回到后台线程执行），强制重新编译（`(Get-Item $p).LastWriteTime = Get-Date` 之后 build，确认 dll 时间戳变了），再用同一版脚本跑 A：

```
A/日志出现完成锚点 elapsed=177
A/判定 state=已完成
FAIL A/记录区在跑的过程中就出了「规则触发」
FAIL A/记录区写着「开跑一条龙 ✓」
FAIL A/留痕里有「执行完成」
失败条数：3
```

![红：留痕有 Succeeded，记录区空着](proto/v2m2real_03_red_blank.png)

上图就是用户要看的那个状态：左边「留痕」清楚写着 `Succeeded · 收到完成信号 LogPattern`，跑完了；右边「定时记录」写着「还没有记录。」。**活干了，账没记**。

**绿**：`Copy-Item` 恢复文件 → touch → 重建 → 同一版脚本再跑 A → 上面 3.1 那段全 PASS。红与绿两张图锚在同一个位置（都滚到「定时启动」小标题），可以直接左右对比。

### 3.3 B 段（手动链路）

```
PASS B/手动开跑真的拉起了 BetterGI
B/手动开跑 bgi=16612@42373 seconds=1
PASS B/界面写着运行中 运行中
PASS B/手动停下之后 BetterGI 没了
PASS B/界面如实写着停下了 已停止
```

![手动开跑运行中](proto/v2m2real_05_manual_running.png)
![手动开跑时的真实进程](proto/v2m2real_06_manual_proc.png)

### 3.4 C 段（重启保留）

```
PASS C/重开后界面还是 03:07 03:07
PASS C/「下一次」也是 03:07 下一次：明天 03:07
PASS C/磁盘上的 daily-run 时间是 03:07 03:07
PASS C/磁盘上的 daily-run 是开着的
```

### 3.5 真实启动耗时（用户点名要报）

| 轮次 | 到点 → BetterGI 进程出现 | → 日志开始增长 | → 完成锚点出现 |
|---|---|---|---|
| green4 | 74 s | 74 s | 149 s |
| green6 | 108 s | 114 s | 184 s |
| green9 | 67 s | 73 s | 139 s |
| green12 | 101 s | 105 s | 178 s |
| **green13** | **74 s** | **74 s** | **149 s** |
| red3 | 63 s | 64 s | 139 s |

- **到点 → BetterGI 进程出现：63–109 秒。** 这一段绝大多数花在原神启动和加载上（BGI 要先等游戏进场），不是管家慢。
- **进程出现 → 完成锚点：65–80 秒。** 这就是「领取邮件」这一条一条龙任务的实际耗时（当前「默认配置」的 `TaskOrder` 只有一项）。
- 每次原神真的被拉起来了（`YuanShen` pid 出现在采样里），不是 BGI 空转。

## 四 有什么还没做到 / 要注意的

1. **默认配置只跑「领取邮件」一条任务**。`C:\APP\BetterGI\User\OneDragon\默认配置.json` 的 `TaskOrder` 只有一项，所以整趟 75 秒左右就完了。换成完整一条龙，耗时会更长，但链路一样。
2. **原神在落定后还会残留一会儿**。green13 落定时 `YuanShen=0`，但 green6/green9 落定时还剩一个 pid（随后自行退出）。这是游戏自己的退出时序，管家不杀它。
3. **截图会被游戏和 BetterGI 自己的窗口盖住**。这个问题在真机上是硬伤：`CopyFromScreen` 只截前台。脚本改成「把管家窗口临时置顶、只截它那块」（`SetWindowPos(HWND_TOPMOST)` + 截完还原），所以证据图是 575×800 的窗口图而不是整屏——整屏图里管家被盖住的情况也保留在证据目录里。
4. **记录区那几行在视口下方**。`Schedule_LogHost` 是 `StackPanel`，WPF 不把它放进 UIA 树，按 id 定位拿不到；改成按文字滚（`Scroll-To-Text`：逐格拖竖直滚动条，直到目标文字完整落进窗口）。
5. **顺手补了一个 AutomationId**：`src/DragonButler.App/M1/SchedulePanel.cs` 给记录容器加了 `Schedule_LogHost`（为将来取证方便）。这条不是修 bug，是让下一次取证不必再按文字猜。
6. **替身脚本仍保留**（`scripts/m2-rules-self-check.ps1`），但它现在只算日常快速回归，**不能当验收证据**。这一点已写进报告与脚本头注释。
7. 本轮没碰 M2 第二阶段的任何内容（无编辑界面、无复杂条件、无自定义动作）。

## 五 改动清单

| 文件 | 变更 |
|---|---|
| `scripts/m2-realtest-lib.ps1` | 新增（13.2 KB / 275 行）：UIA 定位、`Shot`/`Shot-Window` 截图、`Proc-Shot` 进程快照、`Scroll-To-Text` 滚动、`Start-App`/`Stop-App`/`Open-Dragon` 等公共件 |
| `scripts/m2-realtest-self-check.ps1` | 新增（13.2 KB / 274 行）：只留参数、准备段与 A/B/C 三段取证流程，公共件靠 dot-source 引入（两个文件各自都在 20 KB 闸门以下） |
| `src/DragonButler.App/M1/SchedulePanel.cs` | 加 `Schedule_LogHost` AutomationId（+5 行） |
| `docs/proto/v2m2real_01..06_*.png` | 新增六张真实证据图 |
| `docs/reports/V2_M2_REALTEST_REPORT.md` | 本文件 |

代码本身**没有功能改动**：`Dispatch` 是先拆后原样恢复的，最终与 v1 提交 `3c65c5c` 一致。

## 六 产物与两处比对

| | 本地 `scripts/package-v2.ps1` | CI `dragonbutler-v2-165` |
|---|---|---|
| `DragonButler.App.exe` | **72,368,826 B** | **72,356,718 B** |
| SHA256 | `1245EDBE…AAAAA7` | `8182DF4F…40C72` |
| `ProductVersion` | `0.1.0+f45d927…` | `0.1.0+f45d927…`（一致） |
| zip / artifact | zip **66,768,791 B** | artifact **66,916,987 B** |
| `怎么用.txt` | 13,876 B | 13,876 B，逐字一致（6,653 字符，SHA256 `BFC390CC…02C3`） |

两处包体差 **12,108 B**，是单文件自包含包在 CI 与本地重新压缩的固有差异；`ProductVersion` 与随包说明书的字节完全相同。两边 exe 各跑一次 `--mute-read`，都是退出码 0、`muted=False 音量=40% 原始=0.4`，跑完无残留进程。

## 七 证据位置

- 全部原始证据：`%TEMP%\dragon-butler-v2\m2-real-evidence\`（`timeline-*.jsonl` + 全部 `HHmmss-*.png`）
- 报告用图：`docs/proto/v2m2real_0{1..6}_*.png`
- 程序本地路径：`发布\v2\DragonButler-v2-v0.1-win-x64\DragonButler.App.exe`（上一版包，本轮代码无功能改动，未重新打包）
