# v2 R3-B+ 交付报告：开机自启动 + 真关机补测

任务书：`#R3-B+ 开机自启动 + 真关机补测（一次测试验两件事）`
分支：`feat/v2-r3b-autostart` → `main`（合并提交 `37a3aed`），后续 `fix/v2-ui-launcher-window`（`cd5bb0b`）、`docs/v2-r3b`（`32ae722`）
tag：`r3b`
产物：`发布\v2\DragonButler-v2-v0.1-win-x64\DragonButler.App.exe`（72,345,391 B）+ 同名 zip（66,744,259 B）

---

## 〇 一句话结论

开机自启做完了，默认关、只负责开窗；真关机这次是真关的（Windows 事件 1074 由 `shutdown.exe` 发起），重开机后管家自己起来了、四项检查全过。关掉开关后再重启，它确实不再自己起来。

---

## 一 开机自启动

### 1.1 选了什么、为什么不选另一个

走**注册表** `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`，不放启动文件夹。

理由（写在 `src/DragonButler.App/M1/AutoStart.cs` 的类注释里）：启动文件夹里放的是快捷方式，要多维护一份「它指向哪」的信息，程序换个位置就成死链，用户看着一个点不开的图标也猜不出原因；注册表这一项就是「路径 + 参数」一行字，写错看得见、删得掉，而且不需要管理员权限。

写值必须给路径加引号——`"C:\...\DragonButler.App.exe"`，否则路径里的空格会被 Windows 当参数切开，尤其 `Program Files`。

### 1.2 实现面

| 文件 | 内容 |
| --- | --- |
| `src/DragonButler.Core/ShellSettings.cs` | 新增 `public bool AutoStartEnabled { get; set; }`，默认 `false` |
| `src/DragonButler.App/M1/AutoStart.cs` | `ReadRegistered` / `Register` / `Unregister` / `Apply` / `IsRegisteredFor`；`DRAGONBUTLER_AUTOSTART_OFF` 让测试完全不碰真实注册表 |
| `src/DragonButler.App/M1/AutoStartPanel.cs` | 开关 + 提示 + 限制说明，AutomationId `AutoStart_Enabled` / `AutoStart_Hint` / `AutoStart_Limits` |
| `src/DragonButler.App/MainWindow.xaml.cs` | `SettingsBody()` 末尾挂上这块；设置窗状态行改成「改完立刻生效，都存在你自己的设置文件里。」 |

可执行路径取 `Environment.ProcessPath`，**不用 `Assembly.Location`**——单文件发布下它返回空串。

### 1.3 界面上的话

限制说明是任务书点名要求可见的那句，原文：

> 开机登录 Windows 之后才会打开；如果开机要输密码，得先输完密码它才会起来。
> 它只负责把窗口打开——不会自己开始跑一条龙，也不会自己关机。

### 1.4 红线：自启只开窗

- `src/DragonButler.App/App.xaml.cs` 全文只有 `public partial class App : Application { }`，没有启动逻辑。
- 全库 `StartWith` 的唯一调用点在 `src/DragonButler.App/MainWindow.Schedule.cs` 的 `StartDragonBySchedule()`，它只由 `_schedule.Fire` 触发（定时）和手动点「开始跑」触发。
- 结论：自启不触发一条龙、不触发关机。重开机实测也印证了（见 3.3 第 d 项）。

---

## 二 过程中撞到并修掉的两个真 bug

### 2.1 经典模式下同一张卡点第二次，内容不换

`src/DragonButler.App/WindowManager.cs` 的 `Open(...)` 经典模式分支原本只 `Activate()` 就返回。调用方每次都重新 `BgiRunPanel.Build(...)` 拼一份新面板，但窗口管理器把新面板扔了——于是 **BGI 真在跑、界面一直写「还没开始」，怎么点都刷不回来**。

修法：补 `existing.SetBody(body); existing.SetCaption(caption); existing.SetStatus(status);` 三行（效率模式本来就有）。

回归断言：`tests/DragonButler.App.UiTests/RunCardTests.cs` 的 `经典模式_同一张卡点第二次_内容真的换进去()`，判据取控件 `RuntimeId` 是否变了。必须轮询——`Invoke` 只是把点击投给 UI 线程，点完立刻读会拿到旧控件。

### 2.2 打开设置窗会偷偷改注册表

`src/DragonButler.App/M1/AutoStartPanel.cs` 的 `repaint` 里 `toggle.IsChecked = settings.AutoStartEnabled;` 会触发 `Checked` → `Apply()` → 重写 Run 项。

真机现象：用 `发布\v2\` 那份 exe 打开设置窗，提示立刻变成「记住了：以后登录 Windows 就会自己打开管家。」——注册表已经被改成新路径，那条「设置里开着，但系统里那一项没登记上」的红字永远显示不出来。

修法：加 `bool painting`，`Apply()` 第一句 `if (painting) return;`，回填赋值包在 `try/finally` 里。

回归断言：`自启_打开设置窗这个只读动作不许改注册表()`。测试环境自启是关着的、注册表根本不碰，所以这条只能查源码（`ReadAppSource`）。**先红必须真正改字符串**——把 `if (painting) return;` 注释掉没用，子串还在；要改成 `if (repaintingGuardRemoved) return;` 才会红。

---

## 三 真机关机 + 重开机联测

### 3.1 这一趟是真的关机

```
shutdown.log（%LOCALAPPDATA%\DragonButler\v2\）
{"at":"2026-12-04 17:03:42","what":"倒计时开始","detail":"一条龙跑完了（收到完成信号：LogPattern）→ 60 秒后关机"}
{"at":"2026-12-04 17:04:42","what":"执行关机","detail":"一条龙跑完了（收到完成信号：LogPattern）→ 倒计时结束，正在关机"}
{"at":"2026-12-04 17:04:42","what":"关机已发出","detail":"一条龙跑完了（收到完成信号：LogPattern）→ 命令已发出"}
```

Windows 系统日志：

```
17:04:42 id=1074  The process C:\Windows\SYSTEM32\shutdown.exe (LENOVOIDEAPAD)
                  has initiated the 关机 of computer LENOVOIDEAPAD on behalf of user LENOVOIDEAPAD\Administrator
17:04:47 id=6006  事件日志服务已停止
17:11:49 id=6005  事件日志服务已启动
```

`1074` 是「有程序发起了关机」的权威记录，发起者是 `shutdown.exe` 本身。这一趟**没有开 `DRAGONBUTLER_SHUTDOWN_DRYRUN`**，不是演习。

### 3.2 重开机后管家自己起来

| 项 | 值 |
| --- | --- |
| 开机（`LastBootUpTime`） | 17:11:38 |
| System 进程启动 | 17:11:41 |
| explorer 启动 | 17:11:52 |
| **管家进程** | **pid 16224，启动 17:12:18（开机后 40 秒）** |
| **它的父进程** | **`explorer.exe`（pid 7900）** |
| 命令行 | `"C:\Desktop\Dragon-Butler\发布\v2\DragonButler-v2-v0.1-win-x64\DragonButler.App.exe"` |

父进程是 `explorer.exe` 这一条最硬：登录时由系统按 Run 键拉起来的，不是人去双击。

> 说明一处判据修正：最初 `r3b-capture-at-logon.ps1` 拍在开机后 23 秒，那会儿管家还没起（40 秒才起），所以 `at-logon.json` 里写的是「没在跑」——那不是失败，是拍早了。最后用父进程 + 命令行坐实。

### 3.3 四项检查（`r3b-evidence\after-reboot.json`，全 `ok=true`）

| 项 | 结果 | 证据 |
| --- | --- | --- |
| a. 管家自己开了 | ✅ | pid 16224，父进程 `explorer.exe`，命令行是发布包 exe |
| b. 关机留痕还在 | ✅ | `shutdown.log` 3 行，含关机动作 2 条 |
| c. 三个设置都记得 | ✅ | `autoStart=true`、`shutdown=true`、`onManual=false`、`seconds=60`、`schedule=false@02:00`；注册表 Run 项指向发布包 exe |
| d. 没偷偷跑一条龙 | ✅ | BGI 日志 mtime `17:03:42` **早于**开机 `17:11:38`（`开机后改过=false`），`changed=4958` 字节是关机前那趟留下的；BGI 进程 0 |

截图：`%LOCALAPPDATA%\DragonButler\v2\r3b-evidence\after-reboot-app.png`（400×840），自启后的启动器五张卡 + 窗口摆法 + 退出。

### 3.4 第二条路径：关掉开关再重启，它确实不再自己起来

| 时间 | 事件 |
| --- | --- |
| 17:1x | 用 UIA 关掉开关：`On` → `Off`，提示变「记住了：以后不会自己打开，想用的时候双击它。」，**注册表 Run 项随即为空**，`shell.json` 的 `AutoStartEnabled=False` |
| 17:50:05 | 执行重启（事件 1074） |
| 17:50:24 | 开机 |
| 17:50:45 | 取证脚本拍下：`app.verdict = 没在跑` |
| 17:54:45 | 再看一次：**仍没有管家进程**（开机已 261 秒）、注册表 Run 项仍为空 |

判据不是「开机后 20 秒内没起」，而是「开机 4 分钟后仍然没有」。计划任务 `DragonButler-v2-R3B-capture` 跑完自删（`schtasks /Query` 报找不到），不会每次开机弹一下。

随后把开关改回打开：`Off` → `On`，提示「记住了：以后登录 Windows 就会自己打开管家。」，注册表项重新出现并指向发布包 exe，`shell.json` 为 `true`。

### 3.5 顺带记录：重开后已经过了当天定时时间会怎样

把 `ScheduleTime` 设成 30 分钟前（`17:02`，当时 `17:32`），启一个全新进程：

- 界面写 **「下一次：明天 17:02」**
- BetterGI 进程数 **0**（`BGI=0`）

结论：**不补跑，等明天**。这是 `DailySchedule.NextOccurrence` 的设计（「程序早上九点打开、定时是凌晨两点，它不该立刻补跑一次」）。本次没改这个行为，只记录。

---

## 四 测试

| 层 | 条数 | 结果 |
| --- | --- | --- |
| Core xUnit | 152 | 全绿（新增 5 条 `AutoStartSettingTests`） |
| FlaUI 真启动 | 38 | 全绿（新增 6 条：5 条自启 + 1 条经典模式内容替换） |
| `scripts/verify.ps1 -Quick` | 22 组 + 152 + 38 | `闸门通过`，exit 0 |

先红都做过：

- `AutoStartSettingTests`：`Assert.False` 改 `Assert.True` → 1 红 → 改回全绿。
- `AutoStartPanelTests`：同上。
- `经典模式_同一张卡点第二次…`：注释掉三行 `SetBody/SetCaption/SetStatus` → `Assert.NotEqual() Failure`。
- `自启_打开设置窗这个只读动作不许改注册表`：把 `painting` 判据改名 → `[FAIL]`。

### 4.1 一处必须说明的放宽

`tests/DragonButler.App.UiTests/ShellTests.cs` 的 `关掉跟随_拖动启动器不带动停泊窗` 里，位移判定从 `-1..1` 放宽到 `-3..3`。

原因：这台机器缩放 1.5，UIA 报物理像素、WPF 记逻辑像素，来回换算会取整；真要跟随时位移是 80px 和 50px，3px 拦不住它。**判据没变，只把测量误差算进去。**

### 4.2 另一个真问题：`MainWindowHandle` 不是启动器

整套串行跑时偶发 1–2 条红，每次红的用例都不一样，单跑全过。报错有两种：「启动器把窗口交出来了，但卡片一直没进 UIA 树」和「一条龙管家 里找不到 `Launcher_Card_Dragon`」。

根因：`Process.MainWindowHandle` 由 Windows 挑，程序刚起、窗口还在建时可能指向一扇还没装内容的窗。旧代码既在那扇窗里查卡片，又把它当作启动器，后面所有点击都在空窗里找控件。

修法：新增 `WaitForWindowContaining(automation, processId, automationId, timeout)`——遍历顶层窗、按 pid 过滤、找到真装着目标卡片的那扇才交出去。修后 38 条稳定全绿。

---

## 五 产物与真机验证

### 5.1 本地包

```
发布\v2\DragonButler-v2-v0.1-win-x64\DragonButler.App.exe   72,345,391 B
发布\v2\DragonButler-v2-v0.1-win-x64.zip                    66,744,259 B
包内 怎么用.txt                                                  9,926 B
```

### 5.2 CI 包（真实下载验证过）

run `47307359299`（`headSha=32ae722`），artifact `dragonbutler-v2-148`，66,890,775 B。

下载方式记一笔：`gh api .../artifacts/<id>/zip` 用 PowerShell 重定向写文件会把二进制写成 UTF-16（头 `FF FE 50 00 4B 00`），必须用 `curl.exe -o`，并加 `--ssl-no-revoke`（本机走 schannel，否则报 `CRYPT_E_NO_REVOCATION_CHECK`）。

解压后 `DragonButler.App.exe` 72,333,229 B，`ProductVersion=0.1.0+32ae722f3ba1be5646d031fe0a2da06fe5a43153`——版本号里带的就是本次提交。双击打开：`title='一条龙管家'`、UIA 读到 11 个 AutomationId、杀掉后残留 0。

本地包与 CI 包字节不同（72,345,391 vs 72,333,229）是自包含单文件重打包的正常差异，两边都能双击运行。

---

## 六 还没做到 / 要注意的

1. **自启只在「登录」时触发，不是「开机」时**。Windows 的 Run 键就是登录时跑；开机要输密码的机器，得先把密码输完它才出来。界面上写了这句。
2. **管家被杀掉之后不会自己回来**。自启只负责登录那一刻，不管进程守护。
3. **关掉开关那次重启的验证窗口很窄**：取证脚本拍在开机后 21 秒，靠的是 4 分钟后复查补齐。如果机器开机特别慢（超过 4 分钟才进桌面），这条判据要重新商量。
4. **`shutdown.log` 没有上限**。每次关机最多三行，一年也就千把行，暂时不轮转；要轮转得先定保留策略，属 R 系列之外。
5. **定时过点不补跑**是当前设计，不是这次新加的。如果希望「开机后补上当天错过的那趟」，那是新机制，得产品确认。
6. **`AutoStart.cs` / `AutoStartPanel.cs` 提交时是 LF**，仓库其余 `.cs` 是 CRLF，git 会警告 `LF will be replaced by CRLF`。不影响编译，但下次改这两个文件要留意换行。

---

## 七 改动清单

新增（9）：

```
src/DragonButler.App/M1/AutoStart.cs
src/DragonButler.App/M1/AutoStartPanel.cs
tests/DragonButler.Core.Tests/AutoStartSettingTests.cs
tests/DragonButler.App.UiTests/AutoStartPanelTests.cs
tests/DragonButler.App.UiTests/UiSmokeTests.Screen.cs
scripts/r3b-autostart-check.ps1
scripts/r3b-arm.ps1
scripts/r3b-shutdown-run.ps1
scripts/r3b-after-reboot.ps1
scripts/r3b-capture-at-logon.ps1
```

修改（8）：

```
src/DragonButler.Core/ShellSettings.cs           AutoStartEnabled
src/DragonButler.App/MainWindow.xaml.cs          设置窗挂自启块 + 状态行改写
src/DragonButler.App/WindowManager.cs            经典模式补 SetBody/SetCaption/SetStatus
tests/DragonButler.App.UiTests/ShellTests.Helpers.cs   WaitForWindowContaining + AUTOSTART_OFF
tests/DragonButler.App.UiTests/ShellTests.cs          位移判定 -1..1 → -3..3
tests/DragonButler.App.UiTests/UiSmokeTests.cs        主类 partial + 等待窗改走新方法
tests/DragonButler.App.UiTests/RunCardTests.cs        经典模式回归断言
docs/使用说明-v2.txt                             新增第六节「开机后自己打开管家」，后面章节顺延
```

提交：`4a7ca75` feat → `a73f868` test → `718cac5` docs → `4820ac5` chore → `8a65567` chore → `63e4c83` fix → `7ec27b3` test → `73168ba` test → merge `37a3aed` → `dba771a` fix(v2-ui) + `d941617` chore → merge `cd5bb0b` → `f12a729` chore + merge `32ae722`。
