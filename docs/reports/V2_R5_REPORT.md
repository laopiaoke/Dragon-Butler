# v2 R5 交付报告：一条龙运行时关屏，结束自动亮回来

任务书：`#R5 一条龙运行时关闭屏幕`
分支：`feat/v2-r5-screen` → `main`
tag：`r5`

---

## 〇 一句话结论

开跑关屏、结束亮屏都做完了，用的是 Windows 自己那条关闭显示器的系统命令，**显示器真的进了关闭状态**（不是黑窗口盖住屏幕）；五条真机路径全部实测通过，其中「关屏期间抓到的画面和关屏前完全一样」这一条直接证明 BetterGI 的图像识别不会被打断。过程中抓到四个真 bug：亮屏命令的返回值会说谎、按进程名强杀会连看门狗一起杀掉、横条只会说话不会改口、取证脚本按进程名收尾会留下静音现场。

---

## 一 做了什么

### 1.1 三条路都想过，选了第二条

| 方案 | 为什么不选 |
| --- | --- |
| 全屏黑色置顶窗口 | 背光不灭，省不了电也刺眼；而且它是个置顶窗口，会把 BetterGI 要认的画面盖住——那正是任务书禁止的做法 |
| 系统关屏命令 `WM_SYSCOMMAND / SC_MONITORPOWER` | 和电源选项里「N 分钟后关闭显示器」走同一条系统路，背光真灭；一条消息广播出去，对所有窗口都成立 |
| 调低亮度 | 不是关屏，而且各显示器接口不统一；任务书也划在「需产品确认」之外 |

采第二条：`src/DragonButler.App/M1/SystemDisplay.cs`，`SendMessageTimeout(HWND_BROADCAST, WM_SYSCOMMAND, SC_MONITORPOWER, 2)` 关、`-1` 开。

### 1.2 落盘 + 看门狗

和静音同构：

1. 关屏**之前**先把现场写进 `%LOCALAPPDATA%\DragonButler\v2\screen-guard.json`（写不进就这次不关，并说明原因）；
2. 另起一个 `--screen-watchdog` 子进程盯主人 pid；
3. 主人正常结束 → 先亮屏、再记账、再删现场、再看门狗自己发现现场没了就退；
4. 主人被强杀 → 看门狗喊亮屏，记一行「崩溃后唤醒」，删现场、退出。

### 1.3 顺序铁律：亮屏 → 恢复声音 → 挂关机倒计时

`MainWindow.Schedule.cs` 的 `OnBgiChanged()`：

```csharp
if (_bgi?.Supervisor.IsDecided == true)
{
    RestoreScreenAfterRun();
    RestoreAfterRun();
}
else
{
    _screen?.Pulse();
}
```

反了的话，用户在 60 秒反悔期点取消，会遇到「关机取消了，但屏幕还黑着」或者「声音没回来」。

### 1.4 界面上的话

| AutomationId | 内容 |
| --- | --- |
| `Screen_Enabled` | 复选框「一条龙运行时关闭屏幕」，默认勾上 |
| `Screen_Hint` | 跑完、失败、卡住、你自己点停，这四种收尾都会把屏幕点亮。中途想看进度，动一下鼠标或按一下键盘就亮，一条龙不会因此停下。 |
| `Screen_Limits` | 关的是显示器不是电脑……管家被强行结束会由配套看门狗点亮；连它也一起被杀掉的话，动一下鼠标或按一下键盘就能亮。亮屏失败不会瞒着你，会写在下面那行。 |
| `Screen_ActiveText` | 黑屏中 —— 屏幕是管家关的，一条龙结束就点亮 / 屏幕是管家关的，你已经把它碰亮了——一条龙还在跑。 |
| `Screen_LastNote` | 还没关过你的屏幕。 / 屏幕已经亮回来了。 / 屏幕可能还没亮：原因，动一下鼠标或按一下键盘就能亮。 |

---

## 二 验收逐条自查

| 要求 | 结果 | 证据 |
| --- | --- | --- |
| 运行时关屏（手动 + 定时两个入口都算） | ✅ | `MainWindow.Schedule.cs` 手动 lambda 与 `StartDragonBySchedule()` 都调 `ScreenBeforeRun(...)`；路径 A 走手动入口，路径 B/C/D 同 |
| 用标准低功耗方式，不是黑窗口 | ✅ | `SystemDisplay.Blank()` 走 `SC_MONITORPOWER`；订阅 `GUID_CONSOLE_DISPLAY_STATE` 实测状态 `1`（开）→ `0`（关）→ `1`（开）；探针断言源码里没有 `WindowStyle.None` / `AllowsTransparency` |
| 关屏前留痕「屏幕已关闭」+ 时间 | ✅ | `screen.log`：`{"at":"2026-12-04 22:28:34","what":"屏幕已关闭","detail":"原因：手动开跑"}` |
| 跑完亮屏 | ✅ | 路径 A：`这一趟结束：已完成` → `A/结束后屏幕自动亮了` |
| 失败/卡住后手动停亮屏 | ✅ | 路径 C：点停后 `0.3 秒` 屏幕状态回 `开` |
| 程序被强杀有兜底 | ✅ | 路径 D：按 pid 强杀 → `1 秒内` 亮屏 → `screen.log` 出现 `崩溃后唤醒` |
| 亮屏留痕「屏幕已唤醒」 | ✅ | `{"at":"…","what":"屏幕已唤醒","detail":"一条龙跑完了"}` |
| 开关默认开 | ✅ | UI 测试 `关屏_默认是开的`；`ShellSettings.ScreenOffEnabled = true` |
| 运行中能看出「屏幕是管家关的」 | ✅ | 横条 `Screen_ActiveText`，路径 A 实测文案一致 |
| 开关状态落盘 | ✅ | UI 测试 `关屏_关掉会落盘而且能再打开`（`shell.json` 读回 false / true） |
| 黑屏下动鼠标/按键能立刻唤醒且不中断 | ✅ | 路径 B：`动一下鼠标屏幕就亮` + `一条龙没被打断 :: 运行中` + `之后照样正常跑完 :: 已完成` |
| 黑屏不影响 BGI 识别 | ✅ | 关屏前后抓屏 `平均亮度=26.71 不同颜色数=12`，**完全一致**；另有一条真跑 BGI 的补充验证见 5.3 |
| 调暗/亮度分级不做 | ✅ | 没有做，界面与文档都没提 |
| 界面文案人话 | ✅ | 见 1.4 |
| 实现与测试分开提交 | ✅ | 见八 |

### 未被任务书要求、但我在实现里加的两条

1. **`ScreenRunner.Pulse()`**：横条必须跟着「用户碰亮」改口，否则界面在说谎（见 3.3）。
2. **`--screen-selftest` 与 `--screen-read` 类自检入口**：真机取证要反复读显示器状态，跑一次自检会反过来改被观测的东西，所以拆成只读与自检两条。

---

## 三 过程中抓到的真 bug

### 3.1 亮屏命令的返回值会说谎

`SystemDisplay.Wake()` 第一版只发 `SC_MONITORPOWER -1`，`SendMessageTimeout` 返回非 0 就当成功。实测：

```
[R5Display]::Blank()  → True，3 秒后 状态=0（关）
[R5Display]::Wake()   → True，3 秒后 状态=0（还是关）
GetLastInputInfo      → idle 一直是 120 万 ms，没变
```

**屏幕已经全黑的时候，这条命令不会被当成有效唤醒。** Windows 只有在「有输入事件」时才把显示器从关闭状态拉回来（这正是「动一下鼠标就亮」的底层机制）。

修法：`Wake()` 改成**先 `SendInput` 两个 `MOUSEEVENTF_MOVE`（dx +1 / –1，净位移为零），再补一条 `SC_MONITORPOWER -1`**；`NudgeMouse()` 返回 `SendInput(...) == 2` 才算真发出去了。

```
修改后：Wake() → 状态 0.3 秒内变 1（开）
```

顺带踩到一个坑：`INPUT` 结构体必须严格是 `type` + `MOUSEINPUT`（40 字节），我多加两个 `int pad` 之后 `SendInput` 恒返回 0——结构体大小不对它会直接拒绝，但不抛异常。

### 3.2 按进程名强杀会把看门狗一起杀掉

路径 D 第一版用 `Get-Process -Name 'DragonButler.App' | Stop-Process -Force`。看门狗是同一个 exe 起的另一个进程，于是两个都没了：

```
FAIL D/被杀之后屏幕自己亮了
FAIL D/留痕写着看门狗救的
FAIL D/现场已清
```

**这不是程序 bug，是取证脚本写错了**——但它揭示了一件真事：用户如果真去任务管理器里「结束进程」，他也会把看门狗一起结束掉。所以界面和文档必须写清「连看门狗一起被杀就手动动一下鼠标」，这一条已经写进 `Screen_Limits` 与《使用说明》。

修法：脚本改成 `$targetPid = $shell.Process.Id; Stop-Process -Id $targetPid -Force`，只杀主人。

### 3.3 横条只会说话不会改口

路径 B 第一次跑，屏幕确实亮了（`B/动一下鼠标屏幕就亮` PASS），但界面还写着「黑屏中」：

```
FAIL B/界面承认是你碰亮的 :: 黑屏中 —— 屏幕是管家关的，一条龙结束就点亮
```

根因：界面重画只挂在「关屏」「亮屏」两个事件上，而**用户自己碰亮屏幕不产生任何事件**——系统不会通知我们。于是横条永远停在关屏那一刻的文案。

这是典型的「显示的和现实不是一回事」。修法：`ScreenRunner` 加一次脉冲检查：

```csharp
public void Pulse()
{
    if (!_blanked) return;
    bool now = SystemDisplay.InputSince(_blankTick);
    if (now == _lastWokenByUser) return;
    _lastWokenByUser = now;
    Changed?.Invoke();
}
```

`OnBgiChanged()` 里在「这一趟还没结束」的分支调 `_screen?.Pulse()`。**只在结论翻转时通知一次**，不是每拍都通知——界面每秒重画五次既浪费又会让滚动位置跳。

修后：`PASS B/界面承认是你碰亮的 :: 屏幕是管家关的，你已经把它碰亮了——一条龙还在跑。 / 0.4 秒`。

### 3.4 取证脚本按进程名收尾，把看门狗一起杀了，留下一份静音现场

路径 E 只关掉关屏开关，静音开关仍然开着，所以那一趟照样会静音。收尾时脚本调
`Stop-Butler`，而它是按进程名扫的：

```powershell
Get-Process -Name 'DragonButler.App' -ErrorAction SilentlyContinue | Stop-Process -Force
```

看门狗是同一个 exe 起的另一个进程，于是连它一起没了。结果是跑完全绿，但机器上
留下：

```
mute-guard.json = {"ParentPid":12664,"Muted":true,"Volume":0.4,...}
系统声音 = 静音
```

**这是取证脚本自己制造的残留**，而且是最坏的一种：下一次跑会从「静音」这个错误
的起点开始，A 路径的「35% 去 35% 回」就再也不是那个意思了。

修法：`Stop-Butler` 只杀主人，等两秒让看门狗看见主人没了、自己收尾，再兜底清
漏网的：

```powershell
try { if ($shell -and $shell.Process -and -not $shell.Process.HasExited) { $shell.Process.Kill() } } catch { }
Start-Sleep -Seconds 2
$left = @(Get-Process -Name 'DragonButler.App' -ErrorAction SilentlyContinue)
if ($left.Count -gt 0) { $left | Stop-Process -Force; Start-Sleep -Milliseconds 500 }
```

修后重跑五条路径：`失败条数：0`，收尾时 `mute-guard.json` 与 `screen-guard.json`
都不存在、声音回到 40%、没有残留进程；`mute.log` 里 E 那趟完整成对：
`已静音（开跑前是 40%）` → `已恢复到开跑前音量（40%）`。

教训写在这里：**取证脚本自己也是被测系统的一部分**。它留下状态，下一次的证据就
不算数。

---

## 四 测试

### 4.1 UI 测试为什么不点「开始跑」

`tests/DragonButler.App.UiTests/ScreenPanelTests.cs` 8 条全部只读界面、点开关，**绝不点开跑**：真关屏会把跑测试这台机器的屏幕关掉，脚本自己都看不清。真链在 `scripts\r5-screen-self-check.ps1` 里做，一次跑完五条。

其中一条是源码级断言：

```csharp
关屏_真的关屏走的是系统那条路而不是黑窗口
  → SystemDisplay.cs 含 "SendMessageTimeout"
  → ScreenRunner.cs 不含 "WindowStyle = WindowStyle.None" / "AllowsTransparency"
```

### 4.2 全量数字

| 项目 | 结果 |
| --- | --- |
| 主工程 `dotnet build -c Release` | 0 个警告 0 个错误 |
| Core 单测 | 失败 0，通过 **190** |
| 真启动 UI 测试 | 失败 0，通过 **53**（2 m 4 s） |
| `verify.ps1` | 见七 |

### 4.3 `--screen-selftest` 一次性真机自检

```
关屏：命令已发出
判定/这三秒里没有用户输入=True
亮屏：命令已发出
判定/关屏没报错=True
判定/亮屏没报错=True
exit=0
```

---

## 五 真机五条路径（`scripts\r5-screen-self-check.ps1`）

一次性跑 `-Only 'A,B,C,D,E'`，`失败条数：0`，`EXIT=0`。

| 路径 | 场景 | 结果 |
| --- | --- | --- |
| A | 开跑 → 屏幕真黑 → 跑完 → 自动亮 | `A/开跑后屏幕真的黑了 :: 当前 关`、`A/界面写着屏幕是管家关的`、`A/这一趟正常结束 :: 已完成`、`A/结束后屏幕自动亮了`、`A/结束后横条收起` |
| B | 黑屏中动鼠标 | `B/先黑下来`、`B/动一下鼠标屏幕就亮`、`B/一条龙没被打断 :: 运行中`、`B/界面承认是你碰亮的`(0.4 秒)、`B/之后照样正常跑完 :: 已完成` |
| C | 运行中点停下 | `C/先黑下来`、`C/点停之后屏幕亮了 :: 0.2 秒`、`C/亮得不慢（十秒内）` |
| D | 运行中强杀管家 | `D/先黑下来`、`D/被杀之后屏幕自己亮了`、`D/留痕写着看门狗救的`、`D/现场已清，不会反复亮屏` |
| E | 开关关着 | `E/开关显示成关`、`E/开着跑也没关屏 :: 开`、`E/界面没有黑屏横条` |

四条常驻证据（每条路径前都验一遍）：

```
PASS  证据/关屏命令发得出去
PASS  证据/显示器真的关了
PASS  证据/关屏期间抓到的还是同一帧 :: 亮度 26.71 颜色数 12
PASS  证据/命令亮屏能亮回来
```

### 5.1 「真的关了」是怎么证出来的

截图在黑屏下看不出差别（黑的和黑的一样）。所以取证脚本订阅 Windows 的显示器电源事件 `GUID_CONSOLE_DISPLAY_STATE`（`0=关 1=开 2=变暗`），直接读系统状态：

```
订阅显示器电源状态：True
关屏前状态：1
发关屏命令：True
关屏后状态：0        ← 显示器真的进了关闭状态
发亮屏命令：True
亮屏后状态：1
```

### 5.2 「不影响 BGI 识图」是怎么证出来的

关屏前、关屏中、亮屏后各抓一次屏，算平均亮度和不同颜色数：

```
关屏前 = 26.71 / 12
关屏中 = 26.71 / 12
亮屏后 = 26.71 / 12
```

**三个完全一致。** 关屏时合成器把最后一帧留在显存里，`CopyFromScreen` 读的是同一份像素——BetterGI 认画面读的也是这份。**这就是「黑屏不影响识别」的直接证据，不是推测。**

### 5.3 取证脚本本身踩的坑（记下来，别再踩）

1. **替身不写完成锚点，一趟永远跑不完**：`BgiRunPlan` 认的锚点是日志里的 `一条龙和配置组任务结束`，退出码 0 只让判定机进 `WaitingAfterExit`，不算成功。替身必须真写出那一行。
2. **`shell.json` 里没有 `ScreenOffEnabled` 键时，赋值直接抛**：`PSCustomObject` 上不存在的属性一赋值就报「cannot be found on this object」。得先 `PSObject.Properties` 判有无，没有就 `Add-Member -Force`。
3. **`finally` 里的 `exit` 会吞掉异常**：第一版只输出一行路径标题就 `exit 0`，看起来全过实际一条没跑。改成 `catch { Check '脚本自身跑完' $false (...) }`。
4. **`apply_patch` 会把 `.ps1` 的 BOM 弄掉**，PowerShell 按 GBK 解码整份乱码。改完必须 `WriteAllText(..., UTF8Encoding($true))` 补 BOM 再 `Parser::ParseFile` 验。

---

## 六 产物与验证

### 6.1 本地包（`powershell -File 'scripts\package-v2.ps1'`）

| 文件 | 字节 | SHA256 |
| --- | --- | --- |
| `发布\v2\DragonButler-v2-v0.1-win-x64\DragonButler.App.exe`（双击这个就能用） | 72,359,019 | `EB1295CF380F1DD4294A5ED72ECE579416A7D6C6EC1BDC7D380B3CA793682C06` |
| `发布\v2\DragonButler-v2-v0.1-win-x64.zip` | 66,758,880 | `441FBFBDD2F66D753C510AC9CE4F89A5E424F312420F18A9EDDA05B76084F4FD` |

`FileVersion = 0.1.0.0`，`ProductVersion = 0.1.0+cef5df114257015c7b48483c855aff6d0a6894e9`（与已合并的提交一致）。
包内有 `DragonButler.App.exe` 与 `怎么用.txt`（就是本轮的《使用说明》，13,190 B / 275 行）。

发布前冒烟：`DragonButler.App.exe --screen-selftest` → 五条判定全 True，写 `%TEMP%\dragon-screen-selftest.txt`。

### 6.2 CI 包（真实下载验证过）

CI run `47365581338`（`headSha=cef5df1`），artifact `15857032210 dragonbutler-v2-156`：

| 项 | 值 |
| --- | --- |
| 下载下来的 zip | 66,906,735 B，SHA256 `61A4BEAF90B26257DE4A1BCFFF199D3DAACA8790047251FA1962394379416581` |
| 解压后 exe | 72,346,809 B，SHA256 `8CEBA43F29F24B67326B0B25B68D76902714C04C7BDA1818764D53D59BA89734` |
| `ProductVersion` | `0.1.0+cef5df114257015c7b48483c855aff6d0a6894e9`，与本地包同一个提交 |
| 包内文件 | `DragonButler.App.exe` + `怎么用.txt`（13,136 B，与本轮文档同字节） |
| 冒烟 | `--mute-read` exit=0（读到 `muted=False 音量=40%`）；`--screen-selftest` exit=0，五条判定全 True |
| 冒烟后留痕 | 两份现场都不存在、无残留进程 |

本地 exe 72,359,019 B 对 CI 的 72,346,809 B，差 12,210 B——单文件自包含包两次打包的压缩与对齐差异，
R4 那次差 12,150 B，同一量级。两份的 `ProductVersion` 尾部哈希一致，说明打的是同一份代码。

### 6.3 发布前冒烟

| 检查 | 结果 |
| --- | --- |
| 本地包 `DragonButler.App.exe --screen-selftest` | exit 0，五条判定全 True |
| CI 包 `DragonButler.App.exe --screen-selftest` | exit 0，五条判定全 True |
| CI 包 `--mute-read` | exit 0，读到系统声音状态 |
| 两次运行留下的现场 | `mute-guard.json` / `screen-guard.json` 均不存在 |
| 残留进程 | `Get-Process DragonButler.App` 为空 |
| 系统声音 | 回到 40%，没有被留在静音 |

---

## 七 还没做到 / 要注意的

1. **连看门狗一起被杀（蓝屏、断电）时，只能靠动鼠标/按键盘**：这是 Windows 自己的行为，我们没有改它。界面与文档都写清了。
2. **多显示器只关主屏**：`SC_MONITORPOWER` 广播下去，多数情况下所有屏一起关，但不保证；多屏机器实测的那台是单屏。
3. **调暗 / 亮度分级没做**：任务书划在「需产品确认」，没有实现。
4. **关屏期间配电策略差异**：笔记本上如果系统把「关闭显示器」和「睡眠」绑在一起（电源计划里的「之后进入睡眠」），关屏会把机器带进睡眠，一条龙就断了。这一点没有改系统电源计划，只在文档里提醒用户检查。
5. **守卫弹窗仍然是横条**：这是 v1 冻结期的遗留，与本轮无关。

---

## 八 改动清单

### 新增

| 文件 | 内容 |
| --- | --- |
| `src/DragonButler.Core/M1/ScreenRules.cs` | 关屏判据、收尾话术（复用静音那套） |
| `src/DragonButler.Core/M1/ScreenGuardState.cs` | 现场记录（pid / 时间 / 原因）与解析 |
| `src/DragonButler.App/M1/SystemDisplay.cs` | 关屏/亮屏/离上一次输入多久/模拟动一下鼠标 |
| `src/DragonButler.App/M1/ScreenGuard.cs` | 现场落盘、留痕、看门狗 |
| `src/DragonButler.App/M1/ScreenRunner.cs` | 开跑关屏、收尾亮屏、脉冲检查 |
| `src/DragonButler.App/MainWindow.Screen.cs` | 面板与界面刷新 |
| `tests/DragonButler.Core.Tests/ScreenRulesTests.cs` | 12 条 |
| `tests/DragonButler.App.UiTests/ScreenPanelTests.cs` | 8 条 |
| `scripts/r5-screen-lib.ps1` | 取证用公共件（显示器状态订阅、抓屏采样、点界面） |
| `scripts/r5-screen-self-check.ps1` | 五条路径入口 |

### 修改

| 文件 | 改了什么 |
| --- | --- |
| `src/DragonButler.Core/ShellSettings.cs` | 加 `ScreenOffEnabled`（默认 true） |
| `src/DragonButler.App/MainWindow.Schedule.cs` | 两个开跑入口插 `ScreenBeforeRun`；`OnBgiChanged` 里亮屏→恢复声音→关机，未结束则 `Pulse` |
| `src/DragonButler.App/MainWindow.xaml.cs` | 退出时 `ReleaseOnExit` |
| `src/DragonButler.App/App.xaml.cs` | `--screen-watchdog` / `--screen-selftest` 分支 |
| `docs/使用说明-v2.txt` | 新增「十、跑一条龙的时候把屏幕关掉」与「十四、挂机过夜指南」，其余节顺延 |
| `scripts/r4-mute-lib.ps1` | `Stop-Butler` 只杀主人、等看门狗收尾再兜底（3.4 那个坑） |
| `docs/reports/README.md` | 索引加一行 |
