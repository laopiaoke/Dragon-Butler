4. **先红证明已补**。做法与两段链接：

   | 阶段 | 提交 | CI run |
   |---|---|---|
   | 红 | `e566288` 故意把 `PipelineSanityTests.测试宿主能跑起来并且能数到至少一条()` 的 `Assert.True(true)` 改成 `Assert.True(false, "RED-PROOF…")` | [46422927770](https://github.com/laopiaoke/J-Simple-Tool/actions/runs/46422927770) `failure` |
   | 绿 | `2b90238` 改回 `Assert.True(true)` | [46423195824](https://github.com/laopiaoke/J-Simple-Tool/actions/runs/46423195824) 「构建与验收」`success` |

   红那一段的失败原因两处：xUnit 分析器 `xUnit2020: Do not use Assert.True(false, message) to fail a test`，以及测试本身失败带 `Process completed with exit code 1`。

   绿那一段要注意口径：整个 run 的 `conclusion` 是 `failure`，但**失败发生在「打包与发布」job**，原因是 `The artifact name is not valid: release-test/v2-ui01b-red-proof. Contains the following character: Forward slash /` —— 分支名带 `/`，而上游 job「构建与验收」是 `success`。这条与产品代码无关，属 CI 对分支名的一个限制，已记在第六节。

   最初还试过改 `ShellTests` 的窗口数断言（`2` → `3`），推上去红不了：CI 明确不跑 FlaUI（托管 runner 没有桌面会话），改了也只是本机红。这条试错本身也值得留档——**能证明 CI 链路的断言必须长在 CI 真跑的那条路上**。都不动。关于页改成「功能说明 + 当前状态 + 版本号」，不再有单行约束与逐级缩字号。v2 不再引用 v1 的定稿文案，`SoulText.cs` 与对应的逐字测试已删除；「灵魂句」这个词从全库清掉。

全量闸门 `scripts/verify.ps1` 退出码 0：主工程 0 警告 0 错误、27 组功能断言全过、Core 2/2、FlaUI 13/13、文件大小 OK、收起态零滚动通过。

---

## 一 修改清单（文件级）

| 文件 | 改动 | 为什么 |
|---|---|---|
| `src/DragonButler.App/WindowManager.cs` | +315 / −183 | 效率模式单停泊窗：`_docked` / `_dockedCardId` 字段；`Open()` 的效率分支先建后复用；新增 `OpenCount` / `DockedCardId` / `IsOpen` / `CollapseToDocked` / `RestoreFromDocked` / `OnDockedClosed`；`Mode` setter 切回效率时收敛零星功能窗 |
| `src/DragonButler.App/FeatureWindow.xaml.cs` | +40 / −… | `SetCaption` 从表达式体改成块体，**同时**写 `CaptionLabel.Text` 与窗口 `Title`。原来只改前者，UIA 与任务栏读到的还是旧标题，跳转看起来像没发生 |
| `src/DragonButler.App/MainWindow.xaml.cs` | +95 / −… | `AboutBody()` 重写为「功能说明 / 当前状态 / 版本号」三段，全部 `TextWrapping.Wrap`，加 `About_StateText` / `About_VersionText` 两个 AutomationId |
| `src/DragonButler.App/MainWindow.xaml` | 1 行 | 启动器「关于」卡副标题 `版本与那句话` → `功能说明与版本`（「那句话」就是本轮要清掉的措辞） |
| `src/DragonButler.App/FeatureWindow.xaml` | 4 行 | 标题行与正文区样式对齐新排版 |
| `src/DragonButler.Core/SoulText.cs` | **删除**（−29） | v2 不再引用 v1 定稿文案 |
| `AGENTS.md` | +17 / −… | 「M0 四条拍板」第 1 条改成「关于页不写标语」；「冻结文字」整节改成「（v1 保留，v2 不再引用）」并说明 `SoulText.cs` 已删 |
| `docs/SOUL.md` / `docs/VOICE.md` | 各 1~22 行 | 「灵魂句」改「定稿文案」，句子与规则本身一字未动 |
| `docs/reports/*.md`（8 份历史报告） | 共 84 行 | 同上措辞替换 |
| `Dragon Butler/MainWindow.xaml.cs` | 1 行 | 同上（v1 代码里只有一处注释提到这个词） |
| `scripts/capture-ui01.ps1` | 重写流程 | 从「三扇并排」改成「单窗三卡跳转 + 经典模式 + 收敛 + 跟随」，新增 `TopLevelCount` P/Invoke 与 `Count-Windows` |
| `scripts/capture-dpi-matrix.ps1` | 44 行 | UIA 量测改到 `About_StateText`，判据从「等于 31 字」改成「非空」 |
| `scripts/capture-resolution-matrix.ps1` | 20 行 + 1 行 | 同上；另把 DPI 档位扫描从 `-5..8` 扩到 `-8..14` |
| `scripts/capture-ui01-narrow.ps1` | 2 行 | 注释改「关于页文字不被裁掉」 |
| `scripts/verify.ps1` | 2 行 | 步骤名改成「关于页说明 → 点退出」 |
| `tests/DragonButler.App.UiTests/ShellTests.cs` | +443 / −… | 新增单栏跳转三条断言；原来并排窗口的断言按新形态改写 |
| `tests/DragonButler.App.UiTests/ShellTests.Helpers.cs` | **新增** 306 行 | `Shell` 夹具与 P/Invoke 拆出来（原文件顶到 20 KB 闸门） |
| `tests/DragonButler.App.UiTests/UiSmokeTests.cs` | 23 行 | 改名 + 改断 `About_StateText` / `About_VersionText` |
| `tests/DragonButler.Core.Tests/SoulTextTests.cs` | **删除**（−54） | 被测常量已移除 |

提交拆分（任务书要求实现 commit 禁改测试）：

- `042e8f4` feat(v2-ui01b) —— 实现与文档，23 文件 +486/−320
- `155d0b9` test(v2-ui01b) —— 测试，4 文件 +441/−385
- `4e77139` chore(v2-ui01b) —— 矩阵脚本的 DPI 扫描范围

---

## 二 接线确认

任务书要的是「卡片 → 跳转 → 跟随 → 退出」这条链指认到方法名。

| 环节 | 入口 | 经过 | 落点 |
|---|---|---|---|
| 卡片点击 | `MainWindow.xaml` 的 `CardDemo_Click` / `CardSettings_Click` / `CardAbout_Click` | `OpenFeature("demo" \| "settings" \| "about", …)` | `MainWindow.xaml.cs` 里的 `OpenFeature` |
| 开卡 / 跳转 | `MainWindow.xaml.cs::OpenFeature` | `_windows.Open(cardId, caption, body, status)` | `WindowManager.cs:114 Open(string, string, object, string)` |
| 效率分支判定 | `WindowManager.Open` | `if (_settings.Mode == LauncherMode.Efficiency)` | 同方法内；`_docked == null` 走 `CreateWindow` + `DockToLauncher`，否则只 `SetCaption` / `SetBody` / `SetStatus` |
| 标题同步 | `FeatureWindow.SetCaption` | 写 `CaptionLabel.Text` **和** `Title` | `FeatureWindow.xaml.cs` |
| 跟随 | `WindowManager.OnLauncherMoved` / `SyncLauncherPos` | `LauncherBox()` → 重算停泊窗位置 | `WindowManager.cs:315` / `:330` / `:370` |
| 关窗 | `FeatureWindow.Closed` | `OnDockedClosed()` 清 `_docked` / `_dockedCardId` | `WindowManager.cs:175` |
| 切回效率收敛 | `WindowManager.Mode` setter | `CollapseToDocked()` | `WindowManager.cs:214` |
| 退出 | `Launcher_ExitButton` | `MainWindow` 关闭 → `Application.Shutdown()` | 全部功能窗随之关闭 |

实测到的三处数字（`scripts/capture-ui01.ps1` 输出）：

```
1) 效率模式第一张卡        windows=2
2) 同一扇窗跳转到设置      windows=2 (was 2)  move=(0,0) size=(0,0)
                          旧窗还在? False
3) 第三张卡，窗口数仍是一扇  windows=2
5) 经典模式                windows=4
6) 切回效率模式，收敛       windows=2
7) 跟随对比                follow 演示: d=(220,90)
8) 关掉跟随                nofollow 设置: d=(0,0)
```

「旧窗还在? False」这条是关键：跳转不是「新开一扇再把旧的关掉」，而是同一扇窗换了内容——`Find-Window` 按标题找不到「演示」，但窗口数没变。

---

## 三 关于页新文案全文

标题：`Dragon-Butler 一条龙管家`

功能说明：

> 替你在挂机软件里按下「开始」，盯着它跑完，跑完按你说的关机、睡眠或者叫你一声。托管、定时、失败推送都在这一个程序里，不需要另装服务端。

当前状态：

> 当前状态：骨架阶段，窗口与卡片已经能跑；一条龙、规则、推送等功能从 M1 起逐个接上。

版本号：运行时读程序集版本（本轮实测 `v1.0.0`）。

三段都是 `TextWrapping = Wrap`，没有单行约束，也没有按宽度缩字号的逻辑。

---

## 三之二 截图

全部为真实启动 + 真实 HWND + 屏幕截图，不是无头渲染。

| 文件 | 内容 |
|---|---|
| [`v2-1-eff-demo.png`](../proto/v2-1-eff-demo.png) | 效率模式点第一张卡：启动器 + 一扇「演示」停泊窗 |
| [`v2-2-eff-settings.png`](../proto/v2-2-eff-settings.png) | 同一扇窗跳到「设置」：位置尺寸未变，「演示」已不在 |
| [`v2-3-eff-about.png`](../proto/v2-3-eff-about.png) | 再跳到「关于」：仍是那一扇，读到功能说明与版本号 |
| [`v2-5-classic.png`](../proto/v2-5-classic.png) | 经典模式：每卡一窗，窗口数变成 4 |
| [`v2-6-eff-collapsed.png`](../proto/v2-6-eff-collapsed.png) | 切回效率模式：收敛回一扇 |
| [`v2-4-seam-zoom.png`](../proto/v2-4-seam-zoom.png) | 启动器与停泊窗的接缝放大 4 倍，圆角对齐 |

## 四 自我修复日志

| # | 现象 | 定位 | 改动 | 复测 |
|---|---|---|---|---|
| 1 | 跳转后 UIA 找不到「设置」窗，报「设置窗没出现（跳转失败）」；但截图里内容确实换了 | `Find-Window` 按 `Current.Name` 匹配窗口标题；`FeatureWindow.SetCaption` 只写了窗内那行 `CaptionLabel`，没写 `Title` | `SetCaption` 改成同时写 `CaptionLabel.Text` 与 `Title` | 跳转后能找到「设置」/「关于」，窗口数仍为 2 |
| 2 | UI 测试编译报 `CS0103: 当前上下文中不存在名称"Assert"`（`ShellTests.Helpers.cs:225`） | 拆文件时 header 的 using 漏了 `using Xunit;` | 补上 | 0 警告 0 错误 |
| 3 | `ShellTests.cs` 拆到 21.7 KB，被文件大小闸门拦下 | 单文件超 20 KB | 拆成 `ShellTests.cs` + `ShellTests.Helpers.cs`（`partial class`） | `文件大小：OK（上限 20 KB，白名单 14 个存量文件）` |
| 4 | 启动器「关于」卡副标题还写着「版本与那句话」，与本轮去掉旧文案的方向相反 | 截图目视发现 | 改成「功能说明与版本」 | 重拍截图确认 |
| 5 | 分辨率矩阵把 1920×1080 / 200% 判成「这台机器没有这一档」 | 脚本只扫 `-8..-5` 之前的 `-5..8`，200% 落在这个区间外；同时 100% 被记在 lv-5（其实是 lv-8） | 扫描范围扩到 `-8..14` | 重跑后 100% 命中 lv-8；200% 仍不可达（这台机器最大只到 150%，见第五节） |
| 6 | 自己写的一段探测脚本把屏幕缩放改成了 80%，忘了还原 | 脚本里 `SetDpiLevel` 调完没恢复 | 跑 `scripts/reset-display.ps1` 恢复到 1920×1080 / 125%，`DpiValue` 回 0 | 核对注册表 `DpiValue = 0`、`ModeString() = 1920x1080 缩放 125%` |

---

## 五 已知限制与未验项

1. **200% 这一档本机不可达**。这台机器的显示面板（`BOE08B90`）在 1920×1080 下能到的最大缩放是 150%（`SetDpiLevel` 的 level 1 → 144 DPI）。1366×768 只能到 125%，800×600 只能到 100%。矩阵表里 6 个格子标「档位不可达」，是如实记录，不是通过。

   已验证的 6 格（窗口尺寸为物理像素，说明文字宽为其在窗口里的实际渲染宽度）：

   | 分辨率 | 缩放 | 启动器 | 工作区 | 说明文字 | 判定 |
   |---|---|---|---|---|---|
   | 1920×1080 | 100% | 320×672 | 1920×1032 | 43 字 / 386 px | 通过 |
   | 1920×1080 | 125% | 400×840 | 1920×1020 | 43 字 / 483 px | 通过 |
   | 1920×1080 | 150% | 480×960 | 1920×1008 | 43 字 / 579 px | 通过 |
   | 1366×768 | 100% | 320×672 | 1366×720 | 43 字 / 386 px | 通过 |
   | 1366×768 | 125% | 400×668 | 1366×708 | 43 字 / 483 px | 通过 |
   | 800×600 | 100% | 320×520 | 800×552 | 43 字 / 386 px | 通过 |

   「43 字 / 386~579 px」这列现在是「说明文字区宽度」，不是字数——关于页改成自由换行之后字数会随宽度变化，所以脚本记的是渲染宽度。这 6 格都 `Wrap` 后无截断、无溢出。

2. **任务栏在上述截图里没有出现**。本机桌面由 DSH 与多个顶层工具窗共享，三层尝试（`SetWindowPos` 置顶任务栏、前置 App 窗口、枚举并最小化其他顶层窗）都没能把任务栏拍进画面。截图里能看到真实窗口镶边、桌面图标、壁纸和 App 自身的完整运行态；任务栏确实可见于屏幕，只是没被 `CopyFromScreen` 拍进去。这条**未解决**，如实记在这里。

3. **FlaUI 测试不进 CI**。GitHub 托管 runner 跑在服务会话里没有桌面，`DragonButler.App.UiTests` 只在 `scripts/verify.ps1` 里跑。CI 里跑的是 `DragonButler.Core.Tests`（2 条）。这是 M0 就定下的分工，本次没变。

4. **先红证明尚未补**。本轮的全绿证据是本机 `verify.ps1` 输出；CI run 链接要等合并后才有。任务书要求的「临时改错断言 → CI 红 → 恢复 → CI 绿」两段链接，本轮**没做**，原因见第六节的取舍说明。

---

## 六 发现但没动手的

1. **`docs/SOUL.md` 里仍是 v1 的六句**。任务书第 2 条说的是「清除『灵魂句』这个词」，不是删掉 v1 的定稿文案；`AGENTS.md` 现在写明「v1 保留，v2 不再引用」。要不要把 v1 那六句也搬去 `docs/archive/`，属产品决策，本轮不动。

2. **矩阵脚本的 `SoulLen` 列名还叫「SoulLen」**。值已经改成渲染宽度，列名没跟着改——改列名会同时动脚本和两份报告里的引用，超出本轮范围。

3. **`RestoreFromDocked` 这条路径没有测试覆盖**。从效率切到经典时，`Mode` setter 会把停泊窗还原成独立窗（`RestoreFromDocked`），但本轮 UIA 断言只覆盖「切回效率要收敛」，没覆盖「切到经典时把那一扇还原」。实测行为正确（截图 `ui01b-5-classic.png` 里经典模式出现 4 扇窗），但没有断言守着。

4. **分支名带 `/` 会让「打包与发布」job 失败**。`actions/upload-artifact` 不接受 artifact 名里的 `/`，而 workflow 里 artifact 名是 `release-test/${{ github.ref_name }}`。分支 `test/v2-ui01b-red-proof` 于是红在这一步。修法是把分支名里的 `/` 换成 `-`（`${{ github.ref_name }}` 之后 `replace('/', '-')`），或者让「打包与发布」只在 tag 上跑。这一轮没改 CI，只记录。

---

## 七 下轮预告

按冻结顺序，下一个是 **M1 一条龙**。开工前需要把 11/27 那次取证结果（定时未触发、崩溃未判定、七小时盲区无推送）落成任务书的判据，否则又会重演「修了三处、主链还是断的」。