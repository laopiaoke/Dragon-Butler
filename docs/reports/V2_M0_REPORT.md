# v2 M0 交付报告 · 可运行骨架与测试闸门

日期：2026-11-30　分支：`release/v2-m0`（骨架）+ `release/v2-m0-dpi`（任务栏与分辨率矩阵）

## 〇、一句话结论

四个新工程建成、两条真实测试跑绿、CI 从「零依赖」改成「v1 冻结 + v2 白名单」，`scripts/verify.ps1` 现在一条命令就把 v1 与 v2 一起验完。M0 范围内没有业务功能，`Dragon Butler/` 一个字节未动。

## 一、交付物

| 路径 | 内容 |
|---|---|
| `DragonButler.sln` | 解决方案，含 4 个新项目 |
| `src/DragonButler.Core/DragonButler.Core.csproj` | `net8.0`（不是 `-windows`，见下） |
| `src/DragonButler.Core/SoulText.cs` | 定稿文案唯一抄本 `SoulText.PluginEmpty` + `PluginEmptyLength` |
| `src/DragonButler.App/` | WPF 壳：`App.xaml` / `MainWindow.xaml` / `app.manifest` |
| `tests/DragonButler.Core.Tests/` | xUnit 6 条 |
| `tests/DragonButler.App.UiTests/` | FlaUI 真启动 1 条（含截图） |
| `docs/plans/v2-test-inventory.md` | 84 探针入口 + S1–S15 + 7 条已知坑 → M 轮次映射 |
| `docs/plans/ui-reference-qq.md` | QQ 真机实测数值 |
| `.github/workflows/build.yml` | 依赖审计改白名单 + 两个 v2 step |
| `scripts/verify.ps1` | 接入 v2 构建、xUnit、真启动、残留进程检查 |
| `scripts/capture-dpi-matrix.ps1` | 缩放档真机截图：切 DpiValue → 起 App → 量 UIA → 截全屏 |
| `scripts/capture-resolution-matrix.ps1` | 分辨率 × 缩放矩阵：10 分辨率 × 4 档，逐格四条判据 |
| `docs/proto/v2m0_*.png` | 四张真机截图（1920×1080 主图、800×600、1280×1024@150%、1920×1080@150%） |
| `AGENTS.md` | 四条拍板 + 技术栈/M0 现状列 |

### Core 为什么停在 `net8.0`

一旦有人往纯逻辑层加 WPF 引用，编译期就报错，而不是等到测试才发现 UI 依赖漏进来。`DragonButler.App` 才是 `net8.0-windows` + `UseWPF`。

### 依赖落位

| 工程 | 引入 |
|---|---|
| `src/DragonButler.App` | `CommunityToolkit.Mvvm 8.4.0`、`Microsoft.Extensions.Hosting 8.0.1` |
| `tests/DragonButler.Core.Tests` | `Microsoft.NET.Test.Sdk 17.11.1`、`xunit 2.9.2`、`xunit.runner.visualstudio 2.8.2` |
| `tests/DragonButler.App.UiTests` | 上述测试包 + `FlaUI.UIA3 5.0.0` |

前两个包在 M0 里还没有调用点。任务书要求基建一次冻结，所以先按版本引进来，避免后续每轮改 csproj 再触发 NuGet 还原。这一条在下面「隐藏行为申报」里也列了。

## 二、定稿文案冻结

正本（31 个 UTF-16 码位 / 93 字节）：

```
现在一个插件都没有。这不影响任何功能——管家自己就能跑完一套。
```

- `src/DragonButler.Core/SoulText.cs` 是 v2 侧的唯一抄本。
- `tests/DragonButler.Core.Tests/SoulTextTests.cs` 里**另写了一份字面量**做比对——常量被改动时，这一份不会跟着变，一比就红。
- 四条断言分别守：逐字相同、长度固定 31、没被截断成短句、破折号前后不留空格。
- v2 增补文档里那句截短版（不带破折号后半句）作废；`docs/SOUL.md` 与 v1 代码原样保留。

第一次把长度写成 33（按「32 字 + 句号」估），测试当场红。实测 31 后转绿——这条正好证明「长度固定」这条断言是活的。

## 三、先红后绿

任务书要求证明断言真的能拦住东西，不是为了绿而绿。

### 3.1 Core：长度断言

改动：`Assert.Equal(31, SoulText.PluginEmptyLength);` → `33`

```
失败 DragonButler.Core.Tests.SoulTextTests.PluginEmpty_长度固定
  Assert.Equal() Failure: Values differ
  Expected: 33
  Actual:   31
失败: 1，通过: 5
RED_EXIT=1
```

还原后：`已通过! - 失败: 0，通过: 6`，`GREEN_EXIT=0`。

### 3.2 UI：逐字比对断言

改动：`Assert.Equal(SoulText.PluginEmpty, actual);` → 比对截短版

```
失败 DragonButler.App.UiTests.UiSmokeTests.真启动_显示定稿文案_点关闭_进程退出 [777 ms]
  Assert.Equal() Failure: Strings differ
  Expected: "现在一个插件都没有。这不影响任何功能。"
  Actual:   "现在一个插件都没有。这不影响任何功能——管家自己就能跑完一套。"
失败: 1，通过: 0
RED_EXIT=1
```

还原后：`已通过! - 失败: 0，通过: 1`，`GREEN_EXIT=0`，残留进程 0。

两次改动都只在断言里，未提交。

## 四、真启动测试

`tests/DragonButler.App.UiTests/UiSmokeTests.cs` 一条用例，走完六步：

1. 启动 exe，等主窗句柄（最多 30 秒，每轮 `process.Refresh()`）；
2. `FromHandle(handle).AsWindow()`，断言不在屏外；
3. 找 `App_SoulText`，`Assert.Equal(SoulText.PluginEmpty, element.Name)`；
4. 截屏到 `%TEMP%\dragon-butler-v2\m0-main.png`；
5. `App_CloseButton.Invoke()`；
6. 等进程退出（15 秒）+ 断言退出码 0 + 等句柄消失（5 秒）。

### 为什么不用 `FlaUI.Core.Application`

FlaUI 5.0 的 `Application` 不再暴露 `Process` 属性（`CS1061`），拿不到退出码；`Dispose` 之后进程句柄也没了，收尾阶段 `HasExited` 会抛：

```
System.InvalidOperationException : No process is associated with this object.
   at System.Diagnostics.Process.EnsureState(State state)
   at System.Diagnostics.Process.get_HasExited()
   at ...UiSmokeTests.cs:line 86
```

改成自己 `Process.Start` + `Automation.FromHandle`。退出码与 `HasExited` 都拿得到，`finally` 里的兜底杀进程也有对象可杀。

## 五、自我修复日志

| # | 现象 | 定位 | 改动 | 复测 |
|---|---|---|---|---|
| 1 | `CS1061: "Application"未包含"Process"的定义` ×3、`CS0219 soulProbe 未使用` | FlaUI 5.0 API 变更 | 弃用 `FlaUI.Core.Application`，改 `Process.Start` + `FromHandle`（见第四节） | 通过 |
| 2 | `InvalidOperationException : No process is associated with this object.`（第二次跑必现） | `Application.Dispose` 丢了进程句柄 | 同上；并在 `finally` 里显式 `Kill(entireProcessTree: true)` 兜底 | 连续四轮通过 |
| 3 | 720 宽时定稿文案断成「跑完一 / 套。」 | 窗口过窄 | 窗口 720×420 → **880×440**，`MinWidth 720` | 单行完整（截图） |
| 4 | UIA 读到的 `Name` 是「定稿文案」这三个字而不是正文 | `AutomationProperties.Name` 覆盖了文本内容 | 从 `App_SoulText` / `App_CloseButton` 上删掉 `AutomationProperties.Name`，只留 `AutomationId` | 取到 31 字全文 |
| 5 | 截图里没有任务栏，三轮尝试均未解决 | 取图进程 DPI UNAWARE，`CopyFromScreen` 只截到 1536×864，裁掉了底部 60 物理像素——**不是遮挡**（见第六节） | `CaptureScreen` 开头切 PerMonitorV2，尺寸改从 `GetDeviceCaps(DESKTOPHORZRES)` 取；删掉「最小化其它窗口」那套 | 图变成 1920×1080，任务栏完整 |
| 6 | 800×600 / 1024×768@125% / 1280×1024@150% 窗口右边缘出屏 | XAML 写死 880×440 DIP，缩放到物理像素后超出屏宽 | 新增 `FitToWorkArea()`：按 `SystemParameters.WorkArea` 只缩不放，`MinWidth` 同步下调 | 三格都收进屏内（见 7.3） |
| 7 | 缩小后窗口贴左，右边空一大块 | `CenterScreen` 在缩小之前就定了位置 | XAML 改 `Manual`，`FitToWorkArea()` 末尾自己算居中 | 居中 |
| 8 | 800×600 下定稿文案断成两行 | 752 宽减内边距放不下 22 号的 31 字 | 新增 `FitSoulTextToOneLine()`：22 → 14 逐级量 `DesiredSize.Width`，放得下就停 | 一行放下 |
| 9 | 矩阵里写了 125% 却测的 100%（每档都在测上一档） | DPI 写入是异步的，写完立刻读拿到旧值 | `Set-DpiVerified` 改轮询（400 ms × 10 s） | 40 格全部 `实得缩放 == 请求缩放` |
| 10 | 低分辨率下明明是 100% 却判「不可达」 | `DpiValue` 是相对当前分辨率的偏移，不是绝对档位，硬编码映射表必错 | 每切一个分辨率就扫一遍 level ∈ {-5…8}、现建映射表 | 40 格判定全部正确 |
| 6 | `Add-Type -UsingNamespace System.Runtime.InteropServices` 报「using 指令以前在此命名空间中出现过」，整个类型定义失败 | PowerShell 5.1 的 `-MemberDefinition` 限制 | 改 `-TypeDefinition` 传完整源码 | 通过 |
| 7 | `verify.ps1` 打印 `不能对 Null 值表达式调用方法`（`$sizeLine.Trim()`） | `check-file-size.ps1` 用 `Write-Host`（Information stream），`2>&1` 抓不到 | 改 `6>&1 2>&1` + 空值兜底 | 通过 |
| 8 | CI 改完变成 `crlf=210 loneLF=49` | 拼接时混入换行 | 整篇归一成 LF（`git ls-files --eol` 要求 `i/lf`） | 通过 |
| 9 | `AGENTS.md` 两次出现混合换行（`loneLF=5`、`crlf=238`） | 同上 | 整篇归一成 LF | 通过 |

## 六、截图里的任务栏：根因是 DPI 感知，已修

第一版交付时我把「截图里没有任务栏」记成了环境限制（虚拟显示器 + DWM 合成层遮挡），并按「不伪造」的原则如实保留。**这个结论是错的**。用户提出「重新截图」之后查清了真正的原因。

### 6.1 真正的根因

取图那一方（PowerShell 脚本、`dotnet test` 宿主进程）默认是 **DPI UNAWARE**。Windows 会把屏幕尺寸按缩放比虚拟化之后再告诉它：

| API | 125% 下 UNAWARE 进程读到 | 真实物理 |
|---|---|---|
| `Screen.PrimaryScreen.Bounds` | 1536 × 864 | 1920 × 1080 |
| `GetSystemMetrics(SM_CXSCREEN)` | 1536 | 1920 |
| `GetDeviceCaps(dc, DESKTOPHORZRES)` | 1536 | 1920 |

按 1536 宽去 `CopyFromScreen`，正好把底部 60 个物理像素——也就是任务栏所在的那一条——裁在画面之外。**任务栏一直在，是取图取小了。**

前三次尝试（置顶任务栏、`SetForegroundWindow`、枚举并最小化所有顶层窗口）全都没碰对地方，因为问题不在遮挡。

### 6.2 修法

在**任何屏幕 API 之前**把当前进程切成 Per-Monitor V2：

```csharp
SetProcessDpiAwarenessContext(new nint(-4)); // DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2
```

切完之后 `GetAwarenessFromDpiAwarenessContext` 从 `0（UNAWARE）` 变成 `2（PER_MONITOR_AWARE）`，`GetDeviceCaps(dc, 118/117)` 报出真实物理尺寸 1920×1080，`CopyFromScreen(0, 0, 0, 0, 1920, 1080)` 截出的图底部任务栏完整。

`DESKTOPHORZRES(118)` / `DESKTOPVERTRES(117)` 报的是**真实物理像素**，不受进程自身感知模式影响，是先取尺寸再决定截多大时的可靠来源。

### 6.3 落地位置

`tests/DragonButler.App.UiTests/UiSmokeTests.cs` 的 `CaptureScreen`：

- 开头调 `SetProcessDpiAwarenessContext`；失败只写一行日志，不判红（这是进程级设置，一次不成功后面每张图都会裁错，但测试本身不该因为桌面环境而红）。
- 尺寸改从 `GetDeviceCaps` 取，不再用 `Screen.Bounds`。
- 顺带删掉了上一版为了「干净桌面」加的 `MinimizeOtherWindows` / `RestoreWindows` / `EnumWindows` 那一整套：它解决不了问题，还会把用户的桌面搅乱，而且拍出来的「干净桌面」反而不像真实运行态。

新产物 `m0-main.png` 为 **1920×1080 / 345,386 B**，任务栏从开始按钮到右下角时钟完整可见（截图里也能看到窗口只是众多窗口之一，任务栏上还挂着别的应用——这正是「真实运行态」该有的样子）。

![M0 主窗真机截图（1920×1080，任务栏完整）](../proto/v2m0_main.png)

### 6.4 顺带纠正的一条描述

旧版这里写「窗口 880×440 完全在工作区内」——那是在 1536×864 的逻辑坐标下算的。物理坐标下 125% 时窗口是 **1100×550**，在 1280×1024、1024×768、800×600 这些更小的屏上会越界。这条现在是真缺陷，已修，见第七节。

## 七、分辨率 × DPI 矩阵

用户指出「任务书没考虑更多分辨率的用户」。这一节把这件事补上：不是抽查四档缩放，而是把**这台机器能摆出来的每一个（分辨率 × 缩放）组合**都跑一遍。

### 7.1 怎么做到的

两件事先解决：

1. **缩放能热切换，不用注销。** 改 `HKCU\Control Panel\Desktop\PerMonitorSettings\<显示器键>\DpiValue`（DWORD）再 `SystemParametersInfo(SPI_SETLOGICALDPIOVERRIDE = 0x009F, level, IntPtr.Zero, 0x03)`，约 1.2 秒后窗口按新缩放重排。
2. **`DpiValue` 是「相对当前分辨率推荐缩放的偏移」，不是绝对档位。** 1920×1080 下 `0` = 125%，1366×768 下 `0` = 100%，1280×720 下所有值都只给 100%。所以脚本不能硬编码映射表，必须**每切一个分辨率就扫一遍 level ∈ {-5…8}、量出实际百分比、现建一张「百分比 → level」的映射表**；表里没有的档位判「档位不可达」，不判失败。

另外两个坑记一下：

- **DPI 写入是异步的**，写完立刻读只会读到上一个值。必须写完轮询（400 ms × 最多 10 秒）直到读到期望值，否则每一档都在测上一档。
- **切分辨率后显示器键会被重置**，每次都要重新解析 `PerMonitorSettings` 下的子键，不能用缓存的键名。

反推当前缩放比的可靠办法：新起一个 **UNAWARE** 的子进程读 `Screen.PrimaryScreen.Bounds.Width`，`物理宽 / 逻辑宽` 就是百分比。脚本自己是 PerMonitorV2，读到的是物理值，不能自己量自己。

### 7.2 这台机器能摆出来的组合

`EnumDisplaySettings` 报出 10 个分辨率（全部 `@32/60`）：800×600、1024×768、1128×634、1280×720、1280×1024、1366×768、1600×900、1680×1050、1760×990、1920×1080。显示器只有一块 `GameViewer Virtual Display Adapter`，物理 1920×1080。

每个组合判四条：

| 判据 | 含义 |
|---|---|
| 窗口放得下 | 窗口物理尺寸 ≤ 工作区（扣掉任务栏后的可用区域）。放不下 = 用户看不到右边或下面的边缘 |
| 定稿文案 31 字 | UIA 从 `App_SoulText` 读到的 `Name` 长度必须是 31（完整版定稿文案，见第二节） |
| 定稿文案不超宽 | `0 < 定稿文案宽 ≤ 窗口宽`。超了就是被裁 |
| 窗口 DPI 对得上 | `GetDpiForWindow` ≈ 96 × 请求百分比。对不上说明缩放没真生效，测的是假档位 |

### 7.3 结果：40 个组合，24 通过 / 16 档位不可达 / 0 未通过

| 分辨率 | 100% | 125% | 150% | 175% |
|---|---|---|---|---|
| 800×600 | ✅ 752×440 | 不可达 | 不可达 | 不可达 |
| 1024×768 | ✅ 880×440 | ✅ 964×550 | 不可达 | 不可达 |
| 1128×634 | ✅ 880×440 | 不可达 | 不可达 | 不可达 |
| 1280×720 | ✅ 880×440 | 不可达 | 不可达 | 不可达 |
| 1280×1024 | ✅ 880×440 | ✅ 1100×550 | ✅ 1208×660 | 不可达 |
| 1366×768 | ✅ 880×440 | ✅ 1100×550 | 不可达 | 不可达 |
| 1600×900 | ✅ 880×440 | ✅ 1100×550 | ✅ 1320×660 | 不可达 |
| 1680×1050 | ✅ 880×440 | ✅ 1100×550 | ✅ 1320×660 | ✅ 1540×770 |
| 1760×990 | ✅ 880×440 | ✅ 1100×550 | ✅ 1320×660 | 不可达 |
| 1920×1080 | ✅ 880×440 | ✅ 1100×550 | ✅ 1320×660 | ✅ 1540×770 |

每一格的四条判据都过：定稿文案都是 31 字、都 `soulW ≤ winW`、`winDpi` 都等于对应缩放的 96 倍。

「不可达」一格的处理：脚本扫完 `DpiValue` 全部取值后，这个分辨率下确实没有那个百分比可选。**这是虚拟显示器的限制，不是代码缺陷**，所以判「档位不可达」而不是「未通过」——判失败会让闸门永远红。

### 7.4 四个真缺陷（矩阵逼出来的）

跑这 40 格之前先跑了两格（800×600、1280×1024@150%），截图一看就是坏的。这四个缺陷都只在「窗口接近屏宽」时才显形，单看 1920×1080 一档永远发现不了。

| # | 现象 | 根因 | 修法 |
|---|---|---|---|
| 1 | 800×600 下窗口右边缘跑出屏幕 | XAML 写死 880×440 **DIP**，125% 时变 1100 物理像素，大于 1024 的屏宽 | `MainWindow.xaml.cs` 新增 `FitToWorkArea()`：取 `SystemParameters.WorkArea`（WPF 里单位就是 DIP，可直接和 `Width` 比），只缩不放，留 24 DIP 边距；当 `MinWidth > Width` 时把 `MinWidth` 一起降下来，否则会被下限顶回去 |
| 2 | 缩小后窗口贴左，右边空一大块 | `WindowStartupLocation="CenterScreen"` 按 XAML 里的 880 居中，缩小发生在居中之后 | XAML 改 `WindowStartupLocation="Manual"`，`FitToWorkArea()` 末尾自己算 `Left` / `Top` 居中到工作区 |
| 3 | 800×600 下定稿文案断成两行（「——管家自己就能跑完一套。」掉到第二行） | 752 宽的窗减去内边距后放不下 22 号的 31 个字 | 新增 `FitSoulTextToOneLine()`：在 `SoulTextBlock.Loaded` 里从 22 号逐级 −1，用一个 `TextWrapping=NoWrap` 的探针 `TextBlock` 量 `DesiredSize.Width`，直到 `≤ 实际宽` 为止；下限 14 号，再小就不像给人看的字了。只在这个窗上缩，不动 XAML 默认值 |
| 4 | 截图裁掉了任务栏 | 取图进程 DPI UNAWARE | 见第六节 |

修前后对照：

| 场景 | 修前 | 修后 |
|---|---|---|
| 800×600 @100% | 880×440，右边缘出屏，定稿文案两行 | 752×440 居中，定稿文案一行 |
| 1024×768 @125% | 1100×550，右边缘出屏 | 964×550 居中，一行 |
| 1280×1024 @150% | 1320×660，右边缘出屏 | 1208×660 居中，一行 |

三类修法都只作用于「窗口放不下」这一种情况，1920×1080 下仍是 880×440，没有任何变化。

![800×600 @100%：752×440 居中，定稿文案一行，任务栏完整](../proto/v2m0_800x600.png)

![1280×1024 @150%：1208×660 居中，定稿文案一行](../proto/v2m0_1280x1024_150.png)

### 7.5 为什么最高只到 175%

这台虚拟显示器在 1920×1080 下的可选缩放上限是 175%，`DpiValue` 从 3 到 8 全都给 175%。**200% 这一档在本机取不到**，矩阵里如实标「不可达」，不编数。

这也是为什么这一节不再有第一版那三行「未验，推算」：能实测的全实测了，测不到的写明为什么测不到。

### 7.6 复跑命令

```powershell
# 分辨率 × 缩放全矩阵（约 12 分钟）
.\scripts\capture-resolution-matrix.ps1 -ShotOnFailureOnly

# 只看缩放档（在 1920×1080 上跑 100/125/150/175）
.\scripts\capture-dpi-matrix.ps1

# 只要最紧的几格，出图方便肉眼看
.\scripts\capture-resolution-matrix.ps1 -Resolutions 800x600,1024x768,1280x1024 -Levels 100,125,150
```

两个脚本都在结束时还原原始分辨率与缩放，并清掉残留的 `DragonButler.App` 进程；中途 Ctrl+C 也走 `finally`。

**跑之前先看这一条**：脚本会真的改这台机器的分辨率与缩放。还原写在 `finally` 里，但如果你直接关掉窗口、或者在还原之前断电，状态会留下来。本次实测就留下过一次 175% 的残留（`DpiValue=3`），手动把 `HKCU\Control Panel\Desktop\PerMonitorSettings\<显示器键>\DpiValue` 设回 `0` 才恢复。下一轮开工前先看一眼屏幕对不对。

## 八、CI 改造

### 8.1 「零依赖」改成「v1 冻结 + v2 白名单」

原 step 扫描全仓 `*.csproj`，只要有一处 `PackageReference` 就报错 `本项目约定零第三方依赖`。M0 要引四个包，这条必然红。

改后：

- 白名单：`CommunityToolkit.Mvvm` / `Microsoft.Extensions.Hosting` / `Microsoft.NET.Test.Sdk` / `xunit` / `xunit.runner.visualstudio` / `FlaUI.UIA3` / `coverlet.collector`；
- `src/` 与 `tests/DragonButler.*` 归 **v2**，只准用白名单内的包；
- 其余（`Dragon Butler/`、`tests/CoordinatorProbe|StubTool|StubClipboardHolder`）归 **v1 冻结区**，仍然必须零第三方依赖；
- 前端产物禁令不变。

### 8.2 新增两个 step

```yaml
- name: 构建 v2 解决方案（0 警告是硬门槛）
  run: dotnet build DragonButler.sln -c Release -p:EnableNETAnalyzers=true -warnaserror

- name: v2 xUnit 测试（不含 FlaUI 桌面测试）
  run: dotnet test "tests\DragonButler.Core.Tests\DragonButler.Core.Tests.csproj" -c Release --no-build
```

**FlaUI 真启动没有进 CI**。GitHub 托管 runner 跑在服务会话里，没有可交互桌面，`Process.Start` 出来的 WPF 窗口拿不到句柄，跑它只会得到一条误导性的红。这一半的覆盖面靠本机 `scripts/verify.ps1` 兜着，脚本不绿就推不上去（`pre-push` 钩子）。

## 九、`scripts/verify.ps1` 新增

| 步骤 | 内容 |
|---|---|
| 2（扩充） | `dotnet build DragonButler.sln -c Release -v q` |
| 3b（新） | `dotnet test tests\DragonButler.Core.Tests -c Release --no-build` |
| 3c（新） | `dotnet test tests\DragonButler.App.UiTests -c Release --no-build`，跑完查残留进程，有就判失败并清掉 |

`-SkipUi` 跳过 3c（没有桌面会话时用）。

### 实测输出

```
==> 主工程编译（0 警告是硬门槛）
  警告 0 / 错误 0
==> 探针与替身编译
  OK
==> 功能断言（22 组）
  22 条全 ·
==> v2 xUnit（Core）
  已通过! - 失败: 0，通过: 6
==> v2 真启动（FlaUI：定稿文案 → 点关闭 → 进程退出）
  已通过! - 失败: 0，通过: 1
==> 文件大小闸门（单文件 ≤ 20 KB）
  文件大小：OK（上限 20 KB，白名单 14 个存量文件）
==> 收起态零滚动（三块必须都在首屏）
  ZERO-SCROLL fold summary=True start=True add=True
闸门通过：可以合进 main。
VERIFY-EXIT=0
```

## 十、所见即所得对应表

| 用户看到的 | 代码实际做的 | 一致？ |
|---|---|---|
| 窗口标题「一条龙管家」 | `MainWindow.xaml` `Title="一条龙管家"` | ✅ |
| 窗口正中一行字 | `SoulTextBlock.Text = SoulText.PluginEmpty`（构造函数里赋值） | ✅ |
| 那行字就是冻结的完整句 | 常量在 `SoulText.PluginEmpty`，测试逐字比对 + 长度 31 | ✅ |
| 右下角「关闭」按钮 | `Button Content="关闭"` + `IsDefault=True` | ✅ |
| 点「关闭」窗口消失 | `CloseButton_Click` → `Close()` → `ShutdownMode=OnLastWindowClose` → 进程退出 | ✅ |
| 关窗后进程不在后台 | UI 测试断言 `HasExited == true` 且 `ExitCode == 0`；`verify.ps1` 另查残留 | ✅ |
| 窗口在高分屏上不糊 | `app.manifest` PerMonitorV2；`GetDpiForWindow` 实测 96/120/144/168 四档 | ✅ |
| 小屏上窗口不会跑出屏幕 | `FitToWorkArea()` 按 `SystemParameters.WorkArea` 只缩不放；矩阵里 800×600 收到 752×440 | ✅（见 7.3） |
| 缩过之后仍然是居中的 | `WindowStartupLocation="Manual"` + `FitToWorkArea()` 末尾自己算 `Left`/`Top` | ✅（见 7.4 #2） |
| 定稿文案永远一行 | `FitSoulTextToOneLine()` 在 `Loaded` 里 22 → 14 逐级量宽；14 号还放不下才换行 | ✅（见 7.4 #3） |

## 十一、隐藏行为申报

| 行为 | 说明 | 留痕 |
|---|---|---|
| `CommunityToolkit.Mvvm` / `Microsoft.Extensions.Hosting` 已引用但零调用 | 任务书要求基建一次冻结，避免每轮改 csproj | 不涉及运行时行为，无需留痕 |
| FlaUI 真启动不进 CI | 托管 runner 无桌面，跑了只会误导 | 写进本报告第八节与 `AGENTS.md` |
| `verify.ps1 -SkipUi` 跳过真启动 | 无桌面环境用 | 选项名自带说明，输出里也能看出 3c 段没出现 |
| UI 测试截图的存放目录 | `%TEMP%\dragon-butler-v2\`，与 v1 的 `dragon-ui` 分开 | 测试失败时 vs 正常时都只写这一个目录 |
| 窗口在放不下时被自动缩小 | 任务书没要求，但不缩就会出屏。判据：`工作区 - 24 DIP`，只缩不放；1920×1080 下不触发 | 用户在缩小后的窗口里能看到全部内容，没有额外提示。**若将来 M1 有了横向布局，这个自动缩小可能把控件挤变形**，届时改为「提示用户放大窗口」更诚实 |
| 定稿文案字号在窄窗上自动降到 14 | 同上，为了一行放得下 | 无提示。14 号仍放不下时退回换行，不再缩 |
| `\scripts\capture-*.ps1` 会真的改系统分辨率与缩放 | 矩阵测试需要，脚本在 `finally` 里还原 | 输出里逐档打印「原始：1280x720，DpiValue=3」与「还原」两行；中途 Ctrl+C 也走 `finally` |
| 测试用例失败时进程未退出 | `finally` 里 `Close()` → `WaitForExit(3000)` → `Kill(tree)` | 杀进程的动作不写日志（测试进程本身会退出，日志留不下）；`verify.ps1` 另有独立的残留检查 |

## 十二、施工中发现但没动手的

1. **`RELEASE_NOTES.md` 的 v1 版本节还剩 14 个**（v1.41 起），v2 版本该怎么记没定。M0 不出安装包，这轮不发版，所以先空着。
2. **`docs/reports/README.md` 索引里没有 `V147_REPORT.md` 与 `V1471_REPORT.md`**（前几轮发版时漏登记）。本轮不碰，记一笔。
3. **`docs/plans/README.md` 只有 12 行**，两份新文档加进去之后索引仍然偏薄，缺「哪份是当前有效」的标注。
4. **`DragonButler.sln` 里有 v1 的四个项目吗**——没有。v1 现在靠 `verify.ps1` 逐个 `dotnet build`，v2 靠 sln。两套并存是有意的（v1 冻结，改它的构建拓扑没收益），但如果以后要一次构建全部，得把 v1 也加进 sln。

## 十三、改动文件清单

新增（9）：`DragonButler.sln`、`src/DragonButler.Core/{csproj,SoulText.cs}`、`src/DragonButler.App/{csproj,app.manifest,App.xaml,App.xaml.cs,MainWindow.xaml,MainWindow.xaml.cs}`、`tests/DragonButler.Core.Tests/{csproj,SoulTextTests.cs,PipelineSanityTests.cs}`、`tests/DragonButler.App.UiTests/{csproj,UiSmokeTests.cs}`、`docs/plans/v2-test-inventory.md`、`docs/plans/ui-reference-qq.md`、`docs/reports/V2_M0_REPORT.md`。

修改（4）：`.github/workflows/build.yml`、`AGENTS.md`、`docs/plans/README.md`、`scripts/verify.ps1`。

第二轮补做（2026-11-30）：改 `tests/DragonButler.App.UiTests/UiSmokeTests.cs`、`src/DragonButler.App/MainWindow.xaml`、`src/DragonButler.App/MainWindow.xaml.cs`、`docs/reports/V2_M0_REPORT.md`；新增 `scripts/capture-dpi-matrix.ps1`、`scripts/capture-resolution-matrix.ps1`、`docs/proto/v2m0_*.png` 四张。

未动：`Dragon Butler/` 全目录、`tests/CoordinatorProbe/`、`tests/StubTool/`、`tests/StubClipboardHolder/`。

## 十四、2026-11-30 补做：任务栏与分辨率矩阵

第一版交付把两件事写成了「已知限制」交上去：截图里没有任务栏、DPI 只实测了 125%。用户要求重新截图并测遍所有规格，查下来这两条都不是环境限制——**第一版的结论是错的**，正确的处理已并入第六、七节，这里只记改了哪些文件。

| 文件 | 改动 |
|---|---|
| `tests/DragonButler.App.UiTests/UiSmokeTests.cs` | `CaptureScreen` 开头切 PerMonitorV2、尺寸改走 `GetDeviceCaps`；删掉 `MinimizeOtherWindows` / `RestoreWindows` / `EnumWindows` 那一整套 |
| `src/DragonButler.App/MainWindow.xaml` | `WindowStartupLocation` 由 `CenterScreen` 改 `Manual` |
| `src/DragonButler.App/MainWindow.xaml.cs` | 新增 `FitToWorkArea()`（按工作区只缩不放 + 自算居中）与 `FitSoulTextToOneLine()`（22 → 14 逐级量宽） |
| `scripts/capture-dpi-matrix.ps1` | 新增：切缩放档 → 起 App → 量 UIA → 截全屏，出 `dpi-matrix.md` |
| `scripts/capture-resolution-matrix.ps1` | 新增：10 分辨率 × 4 档，每格四条判据，出 `resolution-matrix.md` |
| `docs/proto/v2m0_{main,800x600,1280x1024_150,1920_150}.png` | 四张真机截图，任务栏均在画面底部 |

四条真缺陷（窗口越界、缩小后不居中、定稿文案换行、截图裁掉任务栏）的定位与修法见 7.4；矩阵结果见 7.3。
