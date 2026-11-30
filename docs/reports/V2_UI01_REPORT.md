# v2 / UI01 交付报告：QQ 风格外壳骨架

## 〇 一句话结论

启动器、功能窗、窗口管理器、双模式与跟随开关都做完了，10 条 UIA 测试连跑三遍全绿，
1920×1080 下 100/125/150/175 四档缩放与 1366/1600 两档全部实测通过，
窄屏 800×600 与 1024×768 不越界、定稿文案不换行。业务功能一律没做，`Dragon Butler/` 一个字节没动。

---

## 一 交付物

| 类型 | 文件 | 作用 |
|---|---|---|
| 启动器 | `src/DragonButler.App/MainWindow.xaml` | 320×672 窄长条，三张卡 + 底部模式切换 + 退出 |
| 启动器逻辑 | `src/DragonButler.App/MainWindow.xaml.cs` | 卡片点击、模式单选、跟随开关、`FitToWorkArea()` |
| 功能窗 | `src/DragonButler.App/FeatureWindow.xaml`、`.xaml.cs` | `WindowChrome` 无边框，38 高标题栏 + 正文 + 状态行 |
| 窗口管理器 | `src/DragonButler.App/WindowManager.cs` | 开窗/复用/关闭、效率贴靠、经典级联、跟随、持久化 |
| 摆放算法 | `src/DragonButler.Core/WindowPlacement.cs` | 纯函数：`AttachRight` / `FollowBy` / `Clamp` |
| 设置存储 | `src/DragonButler.Core/ShellSettings.cs` | `Mode` + `FollowLauncher`，JSON 落 `%LocalAppData%` |
| 资源 | `src/DragonButler.App/App.xaml` | `LauncherCard`（Button 模板）、`ModeChip`、`GhostBarButton` |
| 自检 | `src/DragonButler.App/UiDiagnostics.cs` | `DRAGONBUTLER_DIAG=1` 时的自渲染截图与轨迹日志 |
| 测试 | `tests/DragonButler.App.UiTests/ShellTests.cs` | 10 条 UIA 全链路 |
| 截图脚本 | `scripts/capture-ui01.ps1`、`scripts/capture-ui01-narrow.ps1` | 真机截图，可复跑 |

---

## 二 尺寸与配色的依据

数值全部来自 `docs/plans/ui-reference-qq.md`（本机 QQNT 实测，1920×1080 @150%，逻辑坐标）：

| 项 | QQ 实测 | 本项目 | 说明 |
|---|---|---|---|
| 启动器宽 | 320 | **320** | 直接用 |
| 启动器高 | 672 | **672** | 直接用 |
| 圆角 | ≈2 | **2** | 刻意不用 14/16——那会让它看起来像卡片列表，不像 QQ |
| 主区底 | `#171717` | **`#FF171717`** | 直接用 |
| 顶部身份条 | 高 20，`#222222` | 高 **52**，`#FF222222` | 加了 24 图标与副标题，20 放不下；底色沿用 |
| 分隔线 | 1px `#2F2F2F` | **1px `#FF2F2F2F`** | 直接用 |
| 功能窗 | 720×640 | **420×520** | 本任务没有正文，照 720 会是一大片空白 |

---

## 三 接线确认（逐项指到方法名）

| 看到的 | 代码实际做的 | 位置 |
|---|---|---|
| 点「演示」开窗 | `CardDemo_Click` → `_manager.Open("demo", …)` | `MainWindow.xaml.cs` |
| 再点一次不重复开 | `Open` 里 `if (_open.TryGetValue(...))` → 还原最小化 + `Activate()` | `WindowManager.cs:91` |
| 窗口贴在启动器右边 | `DockToLauncher` → `WindowPlacement.AttachRight` | `WindowManager.cs:172` |
| 拖启动器时窗口跟着走 | `_launcher.LocationChanged` → `OnLauncherMoved` → `FollowBy` | `WindowManager.cs:249` |
| 关掉跟随就不动 | 同上，`if (!_settings.FollowLauncher) return;` | `WindowManager.cs:249` |
| 切经典模式窗口散开 | `ModeClassic_Checked` → `Manager.Mode` → `Relayout()` → `CascadeAt` | `WindowManager.cs:147` |
| 关功能窗主程序还在 | `FeatureWindow.Close()` 只关自己；`ShutdownMode` 是 `OnLastWindowClose` | `FeatureWindow.xaml.cs` |
| 点退出整程序退出 | `ExitButton_Click` → `CloseAll()` → `Close()` | `MainWindow.xaml.cs:277` |
| 重开还是上次那档 | 构造里 `_store.Load()` 后设两个 RadioButton | `MainWindow.xaml.cs:17` |

---

## 四 自我修复日志（15 条，按发现顺序）

| # | 现象 | 定位 | 改动 | 复测 |
|---|---|---|---|---|
| 1 | 截图里启动器整片白 | 进程内 `RenderTargetBitmap` 出图正常 | 不是渲染问题：`CopyFromScreen` 被 DSH 窗口遮挡 | 最小化别的顶层窗后完整可见 |
| 2 | 三张卡 UIA 里根本不存在 | `Border` 不是 UIA 控件 | `LauncherCard` 样式 `TargetType` 改 `Button` + 自定义 `ControlTemplate` | `descendants 17 → 20`，`Launcher_Card_Demo` 可 Invoke |
| 3 | 启动器与功能窗之间露一条壁纸 | 启动器用系统标题栏，右侧有约 10px 非客户区 | 启动器改 `WindowStyle="None"` + `WindowChrome(CaptionHeight=52)` | 像素扫描：边 402-403，功能窗 404 起 |
| 4 | 跟随完全不起作用 | `Trace` 打出 `d=(NaN,NaN)` | 构造时 `Left/Top` 是 `NaN`；改 `SyncLauncherPos()` + `IsPlaced()` 守卫 | `d=(120,80)`，窗口同步位移 |
| 5 | 定稿文案断言读到「定稿文案」三个字 | 写了 `AutomationProperties.Name` | 删掉 `SetName`，只留 `SetAutomationId` | 读到 31 字全文 |
| 6 | 两条 `About` / `Interface` 断言找不到元素 | M0 测试还在找主窗上的 `App_SoulText` | 重写 `UiSmokeTests` 为「点关于卡 → 找 `About_SoulText` → 点退出」 | 通过 |
| 7 | 8/10 测试报「子树为空」 | 控制台探针连跑 5 次都拿到 20 个元素 | 测试里加「等卡片进树（10 秒）+ 最多 3 次重试」 | 10/10 |
| 8 | 经典模式切了窗口不动 | `Mode` setter 只在 `Efficiency` 分支重排 | 抽 `Relayout()`，两分支共用 | 切经典窗口散开 |
| 9 | 两扇功能窗贴同一坐标 | `Cascade` 只按 `_open.Count` 错位 | 效率模式改横向并排换行 | `demo=420,90` / `set=945,90` |
| 10 | `启动器_六个入口都在` 找不到 `Launcher_Window` | 窗口自身的 AutomationId 不在子树里 | 改用 `launcher.Properties.AutomationId` | 通过 |
| 11 | 矩阵脚本量出 `window=400x840 workarea=1280x900` 对不上 1024×768 | 脚本自身 DPI UNAWARE | 加 `SetProcessDpiAwarenessContext(-4)` | 1024×768 下 `320×672 / 1024×720` |
| 12 | 矩阵脚本还原时报 Int32 溢出 | `DpiValue` 是 DWORD，负数读回来是 `4294967291` | 折回有符号再传 | 还原正常 |
| 13 | 矩阵脚本定稿文案全 0 字 | UI01 把定稿文案搬进「关于」窗 | 脚本改成点卡 → 按 `ProcessId` 找 `About_SoulText` | 31 字 / 386px |
| 14 | `capture-ui01.ps1` 报「找不到类型 System.Drawing.Bitmap」 | 没 `Add-Type -AssemblyName System.Drawing` | 补上 | 正常出图 |
| 15 | `capture-ui01-narrow.ps1` 里同名的 `ShowWindow` 冲突 | `DisplayNative` 没有这个成员 | 单独定义 `HideNative` | 正常 |

---

## 五 测试证据

### 5.1 UIA 全链路（`tests/DragonButler.App.UiTests`）

10 条 `[Fact]`，`[Collection(ShellCollection.Name)]` 串行（每条真起一个 App，并行会抢前台窗）：

1. `启动器_六个入口都在`
2. `点卡片开窗_再点同一张不重开`
3. `关掉功能窗_主程序还活着`
4. `效率模式_功能窗贴着启动器右边缘`
5. `拖动启动器_效率模式下功能窗跟着走`
6. `关掉跟随_拖动启动器不带动功能窗`
7. `切到经典模式_窗口不再贴在启动器边上`
8. `模式与跟随开关会落盘_重开还是上次那档`
9. `点退出_进程结束且不留窗口`
10. `真启动_显示定稿文案_点退出_进程退出`（M0 那条，改成走「关于」窗）

```text
已通过! - 失败: 0，通过: 10，已跳过: 0，总计: 10，持续时间: 21 s
```

连跑三遍（22 s / 21 s / 21 s）都 10/10。**先红后绿**：第 7、8 条在修 `Relayout()` 与 `SyncLauncherPos()`
之前是红的，日志在上表 §4 第 4、8 条。

### 5.2 分辨率 × DPI 矩阵

判据四条：`fits`（窗口物理尺寸 ≤ 工作区）、`soul`（31 字且宽度为正）、`dpi`（`GetDpiForWindow` 与缩放一致）、
`reachable`（请求的档位这台机器真能到）。

| 分辨率 | 100% | 125% | 150% | 175% |
|---|---|---|---|---|
| 800×600 | ✅ 320×520 | 不可达 | 不可达 | 不可达 |
| 1024×768 | ✅ 320×672 | 不可达 | 不可达 | 不可达 |
| 1280×720 | ✅ 320×640 | 不可达 | 不可达 | 不可达 |
| 1366×768 | ✅ 320×672 | ✅ 400×668 | 不可达 | 不可达 |
| 1600×900 | ✅ 320×672 | ✅ 400×800 | ✅ 480×780 | 不可达 |
| 1920×1080 | ✅ 320×672 | ✅ 400×840 | ✅ 480×960 | ✅ 560×940 |

**10/16 通过，6 格档位不可达，0 未通过。** 定稿文案在所有可用格子里都是 31 字，
宽度随缩放线性增长（386 / 483 / 579 / 675），说明字号换算没走偏。

「档位不可达」是这台机器的虚拟显示器（`GameViewer Virtual Display Adapter`）在低分辨率下
只提供 100%，不是代码问题；如实记录，不填假数。

### 5.3 接缝的像素级验证

`ui01-4a` / `ui01-4b` 同一行（y=400）扫描：

| | 启动器右边界 | 功能窗左边界 | 差值 |
|---|---|---|---|
| 拖动前 | 402 | 419 | 17（1px 边框 + 圆角空隙） |
| 拖动后 | 622 | 639 | 17 |
| 位移 | **+220** | **+220** | 0 |

关掉跟随那张（`ui01-5`）：启动器被拖到 503，功能窗留在 519 —— 位移 0，符合「不跟随」。

---

## 六 五张交付截图

| 文件 | 内容 |
|---|---|
| `docs/proto/v2ui01_1_efficiency.png` | 效率模式：启动器 + 演示 + 设置三扇并排，接缝对齐 |
| `docs/proto/v2ui01_2_seam_zoom.png` | 接缝放大 4 倍（120×220 原文裁切） |
| `docs/proto/v2ui01_3_classic.png` | 经典模式：三扇各自浮动、错位级联 |
| `docs/proto/v2ui01_4a_follow_before.png` / `v2ui01_4b_follow_after.png` | 跟随开：拖动前后对比 |
| `docs/proto/v2ui01_5_follow_off.png` | 跟随关：启动器移了、窗口没动 |
| `docs/proto/v2ui01_6_narrow_800x600.png` / `v2ui01_6_narrow_1024x768.png` | 窄屏：不越界、定稿文案不断行 |

全部是真机截图（真实窗口镶边、任务栏、桌面），走 `scripts/capture-ui01.ps1` 可复跑。

---

## 七 所见即所得对应表

| 用户看到的 | 代码实际做的 | 一致 |
|---|---|---|
| 「点一张卡，开一扇窗」 | 三张卡 `Click` → `Manager.Open(...)` | ✅ |
| 「空的窗，证明卡能开窗」 | 演示窗正文只有一行说明 + 一个会弹提示的按钮 | ✅ |
| 「跟随开关在这里」 | 设置卡正文就是一个 `Settings_FollowToggle` | ✅ |
| 「版本与那句话」 | 关于卡正文是定稿文案全文 + 一句骨架说明 | ✅ |
| 「窗口摆法」+「效率 / 经典」 | 两个 RadioButton 写 `Manager.Mode`，持久化 | ✅ |
| 「关掉之后，拖动启动器不会再带动已经打开的窗口——和 QQ 一样，长条与窗口只是视觉上挨着。」 | `FollowLauncher=false` 时 `OnLauncherMoved` 直接 return | ✅ |
| 「效率模式下，功能窗贴在启动器右侧；经典模式下各窗独立摆放。在启动器底部切换，这里只放跟随开关。」 | 与实现一致；切换入口确实只在底部 | ✅ |

---

## 八 隐藏行为申报

| 行为 | 留痕 | 说明 |
|---|---|---|
| 启动器启动时按工作区自动缩小 | 无 | 800×600 下 672 → 520。不缩就露不全「退出」 |
| 关于窗的定稿文案按窗宽自动降字号（22 → 12，步长 1） | 无 | 窄屏保证不换行。代价是字号不固定 |
| 效率模式下多扇窗自动横向并排 | 无 | 用户没要求过排布规则，但不排就会完全重叠 |
| 切到效率模式时已开的窗重新贴靠 | 无 | 从经典切回来必然发生 |
| 设置文件写在 `%LocalAppData%\DragonButler\v2\shell.json` | 无 | 可用 `DRAGONBUTLER_SHELL_SETTINGS` 覆盖，测试与截图脚本就用它 |
| 截图脚本会真改系统分辨率与缩放 | 脚本自己打印每一步 | 跑完还原；中途被杀需要 `.\scripts\reset-display.ps1` |

---

## 九 施工中发现但没动手的

1. **`FeatureWindow` 的最小化用的是 `WindowState = Minimized`**，任务书没要求，但标题栏有按钮就得能用；
   如果 M1 之后要「最小化到托盘」，这里会再改一次。
2. **`WindowPlacement.SeamGap = 0`** 是常量。真做 QQ 那种双栏时有可能会想要 1px 缝隙，
   现在靠边框自己交代，先不参数化。
3. **`ShellSettings` 里没有窗口尺寸/位置的记忆**。经典模式下用户摆好的位置，重启就丢。
   任务书只要求「模式与跟随开关持久化」，没提位置。
4. **`docs/plans/v2-test-inventory.md` 里的 84 个探针入口没有和 UI01 的 AutomationId 交叉引用**。
   现在两套体系各说各的，等 M1 有真业务了再对齐。

---

## 十 需产品确认

1. **效率模式的横向并排**是这次自己定的（任务书只说「贴右侧」）。三扇窗之后要不要改成
   「只贴最近的一扇、其余往右排」还是「上下堆叠」，截图里那种横排是否符合预期，需要拍板。
2. **定稿文案自动降字号到 12pt** 在 800×600 下生效了。如果产品认为「宁可换行也不能缩」，
   那这一条要改成换行 + 窗高自适应。
3. **QQ 实测圆角是 2**，本项目照抄。如果觉得太方，需要明确「最圆到多少」。

---

## 十一 改动文件清单

**新增 9 个**：`src/DragonButler.App/FeatureWindow.xaml`、`FeatureWindow.xaml.cs`、`WindowManager.cs`、
`UiDiagnostics.cs`、`src/DragonButler.Core/ShellSettings.cs`、`WindowPlacement.cs`、
`tests/DragonButler.App.UiTests/ShellTests.cs`、`scripts/capture-ui01.ps1`、`scripts/capture-ui01-narrow.ps1`、
`scripts/capture-window.ps1`

**修改 5 个**：`src/DragonButler.App/MainWindow.xaml`、`MainWindow.xaml.cs`、`App.xaml`、
`tests/DragonButler.App.UiTests/UiSmokeTests.cs`、`scripts/capture-resolution-matrix.ps1`

`Dragon Butler/`（v1 冻结区）**零改动**。
