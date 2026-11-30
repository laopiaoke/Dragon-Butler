# v2 M0 交付报告 · 可运行骨架与测试闸门

日期：2026-11-30　分支：`release/v2-m0`

## 〇、一句话结论

四个新工程建成、两条真实测试跑绿、CI 从「零依赖」改成「v1 冻结 + v2 白名单」，`scripts/verify.ps1` 现在一条命令就把 v1 与 v2 一起验完。M0 范围内没有业务功能，`Dragon Butler/` 一个字节未动。

## 一、交付物

| 路径 | 内容 |
|---|---|
| `DragonButler.sln` | 解决方案，含 4 个新项目 |
| `src/DragonButler.Core/DragonButler.Core.csproj` | `net8.0`（不是 `-windows`，见下） |
| `src/DragonButler.Core/SoulText.cs` | 灵魂句唯一抄本 `SoulText.PluginEmpty` + `PluginEmptyLength` |
| `src/DragonButler.App/` | WPF 壳：`App.xaml` / `MainWindow.xaml` / `app.manifest` |
| `tests/DragonButler.Core.Tests/` | xUnit 6 条 |
| `tests/DragonButler.App.UiTests/` | FlaUI 真启动 1 条（含截图） |
| `docs/plans/v2-test-inventory.md` | 84 探针入口 + S1–S15 + 7 条已知坑 → M 轮次映射 |
| `docs/plans/ui-reference-qq.md` | QQ 真机实测数值 |
| `.github/workflows/build.yml` | 依赖审计改白名单 + 两个 v2 step |
| `scripts/verify.ps1` | 接入 v2 构建、xUnit、真启动、残留进程检查 |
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

## 二、灵魂句冻结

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
失败 DragonButler.App.UiTests.UiSmokeTests.真启动_显示灵魂句_点关闭_进程退出 [777 ms]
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
| 3 | 720 宽时灵魂句断成「跑完一 / 套。」 | 窗口过窄 | 窗口 720×420 → **880×440**，`MinWidth 720` | 单行完整（截图） |
| 4 | UIA 读到的 `Name` 是「灵魂句」这三个字而不是正文 | `AutomationProperties.Name` 覆盖了文本内容 | 从 `App_SoulText` / `App_CloseButton` 上删掉 `AutomationProperties.Name`，只留 `AutomationId` | 取到 31 字全文 |
| 5 | 截图里没有任务栏，三轮尝试均未解决 | 见第六节 | 不做假图，如实记为已知限制 | 未解决（环境限制） |
| 6 | `Add-Type -UsingNamespace System.Runtime.InteropServices` 报「using 指令以前在此命名空间中出现过」，整个类型定义失败 | PowerShell 5.1 的 `-MemberDefinition` 限制 | 改 `-TypeDefinition` 传完整源码 | 通过 |
| 7 | `verify.ps1` 打印 `不能对 Null 值表达式调用方法`（`$sizeLine.Trim()`） | `check-file-size.ps1` 用 `Write-Host`（Information stream），`2>&1` 抓不到 | 改 `6>&1 2>&1` + 空值兜底 | 通过 |
| 8 | CI 改完变成 `crlf=210 loneLF=49` | 拼接时混入换行 | 整篇归一成 LF（`git ls-files --eol` 要求 `i/lf`） | 通过 |
| 9 | `AGENTS.md` 两次出现混合换行（`loneLF=5`、`crlf=238`） | 同上 | 整篇归一成 LF | 通过 |

## 六、已知限制：交付截图里没有任务栏

任务书要求「真实窗口镶边 + 任务栏」。镶边、桌面、壁纸都在，**任务栏不在**。

本机实测：

- `Shell_TrayWnd` 句柄 132240，`IsWindowVisible=True`，`rect=0,816,1536,864`（高 48）
- `SM_CXSCREEN=1536 SM_CYSCREEN=864`，工作区 `0,0,1536,816`
- `StuckRects3` 的 `Settings[8]=2` —— 常显，不是自动隐藏

三次尝试：

1. `SetWindowPos(tray, HWND_TOPMOST)` + 150ms → 底部仍是纯色；
2. 加 `SetForegroundWindow(appWindow)` + 500ms → 底部出现别的内容，不是任务栏；
3. 枚举并最小化所有可见顶层窗口（跳过自身、托盘、有 owner 的、无标题的、无最小化按钮的），拍完逆序还原 → 桌面出来了，**任务栏区域仍被置顶合成层挡住**。

这台机器只有一块 `GameViewer Virtual Display Adapter` 虚拟显示器，桌面是 DSH 窗口 + 多个工具窗口的 DWM 合成。任务栏被压在合成层下面，`CopyFromScreen` 取不到。

**不伪造**：截图如实保留现状，交付时说明这一点。App 本身没有遮挡任务栏（窗口 880×440，居中，`GetWindowRect` 完全在工作区内）。

## 七、DPI

### 7.1 当前实测

| 项 | 值 |
|---|---|
| 显示器 | 1 块（`GameViewer Virtual Display Adapter`），primary，`monitor 0,0,1536,864` |
| 工作区 | `0,0,1536,816`（差 48 = 任务栏） |
| 逻辑分辨率 | 1536 × 864 |
| `AppliedDPI`（注册表 `WindowMetrics`） | **120 = 125%** |
| `GetDeviceCaps` 物理/逻辑比 | 1.25 |

### 7.2 四档表

| DPI | 状态 | 依据 |
|---|---|---|
| 125% | **已实测** | `GetDpiForWindow=120`；窗口 UIA rect **1100×550**，等于 880×440 DIP × 1.25；灵魂句 rect 1002×48，31 字未截断 |
| 100% | 未验，推算 | 880×440 物理，灵魂句 22 DIP × 1.0 = 22px 行高 38，窗口有余量 |
| 150% | 未验，推算 | 1320×660 物理，仍小于 1536×864 工作区；行高 38×1.5 = 57 |
| 200% | 未验，推算 | 1760×880 物理，**超出 1536×864**，会出现窗口大于屏幕的情况 |

### 7.3 为什么只测了 125%

打算把缩放调到 150% 实测，试了 `HKCU\Control Panel\Desktop\PerMonitorSettings\...\DpiValue` 改成 2 再 `SystemParametersInfo(SPI_SETLOGICALDPIOVERRIDE)`：调用返回 `True`，但 `Screen.Bounds` 与 `GetDeviceCaps` 比都没变，仍是 1536×864 / 1.25。注册表值已还原成 0。

结论：这台机器上改缩放需要注销重登，且只有一块虚拟显示器。**不拿别的机器的截图冒充**，其余三档按几何推算标注「未验」。

### 7.4 125% 下真正验到的事

比起「窗口在 150% 下长什么样」，M0 更该确认的是 **DPI 感知有没有真的启用**：

- `app.manifest` 里 `dpiAware=true/pm` + `dpiAwareness=PerMonitorV2`；
- `GetDpiForWindow(hwnd)` 返回 **120**（不是 96）—— 证明进程是按显示器 DPI 感知的，不是 UNAWARE；
- UIA 拿到的 `BoundingRectangle` 是 **1100×550**，等于 XAML 里写的 880×440 乘以 1.25 —— 说明 WPF 的 DIP 与 UIA 的物理像素换算正确，UIA 断言不会因为缩放而错位；
- 灵魂句在 1100 宽里一行放得下（1002 < 1100 减去内边距）。

这三条在 150% 下是同一套机制，只是系数从 1.25 变 1.5。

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
==> v2 真启动（FlaUI：灵魂句 → 点关闭 → 进程退出）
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
| 窗口在高分屏上不糊 | `app.manifest` PerMonitorV2；`GetDpiForWindow` 实测 120 | ✅ |

## 十一、隐藏行为申报

| 行为 | 说明 | 留痕 |
|---|---|---|
| `CommunityToolkit.Mvvm` / `Microsoft.Extensions.Hosting` 已引用但零调用 | 任务书要求基建一次冻结，避免每轮改 csproj | 不涉及运行时行为，无需留痕 |
| FlaUI 真启动不进 CI | 托管 runner 无桌面，跑了只会误导 | 写进本报告第八节与 `AGENTS.md` |
| `verify.ps1 -SkipUi` 跳过真启动 | 无桌面环境用 | 选项名自带说明，输出里也能看出 3c 段没出现 |
| UI 测试截图的存放目录 | `%TEMP%\dragon-butler-v2\`，与 v1 的 `dragon-ui` 分开 | 测试失败时 vs 正常时都只写这一个目录 |
| 测试用例失败时进程未退出 | `finally` 里 `Close()` → `WaitForExit(3000)` → `Kill(tree)` | 杀进程的动作不写日志（测试进程本身会退出，日志留不下）；`verify.ps1` 另有独立的残留检查 |

## 十二、施工中发现但没动手的

1. **`RELEASE_NOTES.md` 的 v1 版本节还剩 14 个**（v1.41 起），v2 版本该怎么记没定。M0 不出安装包，这轮不发版，所以先空着。
2. **`docs/reports/README.md` 索引里没有 `V147_REPORT.md` 与 `V1471_REPORT.md`**（前几轮发版时漏登记）。本轮不碰，记一笔。
3. **`docs/plans/README.md` 只有 12 行**，两份新文档加进去之后索引仍然偏薄，缺「哪份是当前有效」的标注。
4. **`DragonButler.sln` 里有 v1 的四个项目吗**——没有。v1 现在靠 `verify.ps1` 逐个 `dotnet build`，v2 靠 sln。两套并存是有意的（v1 冻结，改它的构建拓扑没收益），但如果以后要一次构建全部，得把 v1 也加进 sln。

## 十三、改动文件清单

新增（9）：`DragonButler.sln`、`src/DragonButler.Core/{csproj,SoulText.cs}`、`src/DragonButler.App/{csproj,app.manifest,App.xaml,App.xaml.cs,MainWindow.xaml,MainWindow.xaml.cs}`、`tests/DragonButler.Core.Tests/{csproj,SoulTextTests.cs,PipelineSanityTests.cs}`、`tests/DragonButler.App.UiTests/{csproj,UiSmokeTests.cs}`、`docs/plans/v2-test-inventory.md`、`docs/plans/ui-reference-qq.md`、`docs/reports/V2_M0_REPORT.md`。

修改（4）：`.github/workflows/build.yml`、`AGENTS.md`、`docs/plans/README.md`、`scripts/verify.ps1`。

未动：`Dragon Butler/` 全目录、`tests/CoordinatorProbe/`、`tests/StubTool/`、`tests/StubClipboardHolder/`。
