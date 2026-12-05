# v2 E1-R 交付报告：效率模式真合并

## 〇 一句话结论

效率模式下两扇窗现在是一个整体：位置每帧重建着跟、接缝那一侧的边框收掉，所以中间只剩一条线；功能窗拖不走——拖它等于拖整组。经典模式维持各拖各的。另外两个分辨率上的真缺陷顺手修了（矮屏下功能窗伸到屏幕外、窄屏下两扇窗叠在一起），并给了一张 16 个组合的推演表。

## 一 这功能是干嘛的

| 模式 | 现在的行为 |
|---|---|
| 效率 | 功能窗贴在启动器右边，**接缝只剩一条线**；拖启动器它每帧跟着；**拖功能窗拖不走**——那扇窗属于启动器，不是独立的一扇。点别的卡片是换内容，不是再开一扇。 |
| 经典 | 每张卡各一扇窗，各拖各的，四条边框都在，拖启动器不带它们。 |

两种模式的区别现在只有一条：**功能窗是不是启动器的一部分**。以前还有第二条（「跟随开关」），那个开关让效率模式能被关成经典模式，是「假模式」的来源，已在 E1 删除。

## 二 怎么用

1. 长条底部两个小方块 `[效]` `[经]`，点哪块就是哪档，亮蓝底的那块是当前模式。
2. 效率模式下点卡片，功能窗贴着右边冒出来，中间只有一条竖线。
3. 拖长条，功能窗全程跟着；松手之后再看一眼接缝——还是 0 像素。
4. 试着拖功能窗的标题栏：拖不动。想让它们分开，切经典模式。
5. 切回效率模式，功能窗自动收回、重新贴右边。

## 三 我测过什么

### 3.1 接缝到底剩几条线

真机上启动器右边缘在 x=420（逻辑 400 + 20 起点），功能窗从 x=420 起。沿竖线取像素：

```
x=418 → (24,24,24)   启动器内部
x=419 → (47,47,47)   唯一一条亮线
x=420 → (23,23,23)   功能窗内部
```

改之前两扇窗各画一条 1px 边框，挨在一起是 `(47,47,47)` 与 `(59,59,59)` 两条并排——读起来像「两个东西靠着」。现在功能窗靠接缝那一侧的边框被收掉（`BorderThickness` 从 `1,1,1,1` 改成 `0,1,1,1`），只剩启动器自己那条线。

脚本里那条断言按像素统计而不是靠肉眼：

```
PASS 接缝/只剩一条边框线 lines=1
```

判据是沿接缝上下取 24 个采样点，统计「亮度 > 32」的列数；`threshold = max(2, 24*0.6)`。收边之前是 `lines=2`，收边之后是 `lines=1`。

### 3.2 效率模式下功能窗真的拖不走

用 `SetWindowPos` 直接把功能窗挪 150×90（比模拟鼠标更狠，`LocationChanged` 一样会触发）：

```
efficiency-feature-drag-attempt feature=420,90 moved=0,0 launcher_moved=0,0
PASS 效率模式/功能窗拖不走 moved=0,0
PASS 效率模式/拖功能窗不带着启动器跑 launcher_moved=0,0
PASS 效率模式/摆回之后仍然贴着 seam=0
```

两层保证：`SetDraggable(false)` 把停泊窗的 `WindowChrome.CaptionHeight` 设成 0（标题栏不能拖了），`OnDockedMoved` 一旦发现位置被动过就按记下的偏移摆回去。**不认手改的新位置**。

对照组经典模式：

```
classic-feature-drag feature_moved=130,70 launcher_moved=0,0
PASS 经典模式/功能窗能单独拖 moved=130
PASS 经典模式/拖功能窗不带启动器 launcher_moved=0
```

### 3.3 拖启动器时偏移一次都不漂

```
efficiency-launcher-drag-1 move=60,30   offset=400,0 seam=0   PASS 偏移没变
efficiency-launcher-drag-2 move=50,25   offset=400,0 seam=0   PASS 偏移没变
efficiency-launcher-drag-3 move=-80,-40 offset=400,0 seam=0   PASS 偏移没变
```

跟着走的路子是「记住相对偏移、每帧重建」，不是「累加位移量」。后者拖到屏幕边缘时被夹回工作的那点差额会永久留在偏移里，再拖回来就永远错开一截。

### 3.4 来回切三轮不出残窗

```
PASS 第 1 轮切回效率/又贴上了 seam=0
PASS 第 2 轮切回效率/又贴上了 seam=0
mode-round-trips window_counts=2,2,2,2
PASS 来回切换/窗口数收敛回 2 counts=2,2,2,2
```

### 3.5 先红证明

两条都做了，证明断言真能拦住问题：

| 注入的错误 | 结果 | 还原后 |
|---|---|---|
| 删掉 `OnDockedMoved` 里的 `FollowDocked();` | `效率模式_功能窗拖不走` 红：`Assert.InRange() Failure: Value not in range / Range: (-3 - 3) / Actual: 150`（`ShellTests.cs:362`） | 绿 |
| `SeamSide.Left` 不再收边框（改回 `Thickness(1,1,1,1)`） | 真机 `seam-pixels lines=2` / `FAIL 接缝/只剩一条边框线 lines=2` | `lines=1` 绿 |

### 3.6 自动化检查

| 项 | 结果 |
|---|---|
| 主工程编译 | 0 警告 0 错误 |
| Core 单测 | 220 通过 / 0 失败 |
| UI 真启动测试 | 60 通过 / 0 失败（2m37s） |
| `verify.ps1 -SkipUi` 五段闸门 | 全部通过 |
| 真机取证脚本 | 15 条全 PASS，exit 0 |

## 四 QQ 对照研究

### 4.1 怎么做的

按任务书要求**不许启动 QQ**。先查进程：

```
qq-process-present count=10 pids=3184,4008,9228,13076,13236,13424,15080,16080,16128,17124
```

10 个 QQ 进程在跑（`MainWindowHandle` 全是 0，窗口被隐藏）。`EnumWindows` 找到 `Chrome_WidgetWin_1` 那扇 `13424`，`ShowWindow(h, 9)` 让它现身之后截的图。

### 4.2 看到了什么

| 观察 | QQ 实况 | 我们怎么做 |
|---|---|---|
| 两扇窗是不是一扇 | 不是。主面板 900×800 独立一扇，会话列表 430×825 另一扇，各自有边框与圆角 | 我们也分两扇窗，靠位置同步贴在一起（`SetParent` 会搅乱消息泵，QQ 自己也没这么做） |
| 接缝怎么处理 | 列表窗右侧一条 1px 亮边，聊天窗左上角圆角约 6–8px，两者之间有明确边界线 | 我们把靠接缝那一侧的边框**收掉**，只留启动器自己那条线。比 QQ 更「一体」，因为我们的两扇窗是一套程序 |
| 拖主面板时聊天窗跟不跟 | 不跟。`40,40 → 204,203`（d=164,163）时聊天窗 `340,32 → 340,32`（d=0,0） | 我们跟（产品要求）。这是唯一主动偏离 QQ 的地方 |
| 功能窗能不能单独拖 | 能，两扇窗本来就独立 | 效率模式下不能。既然我们承诺「是一个整体」，就不能留一条能让它散开的路 |
| 切换有没有动画 | 没有 | 没有 |

### 4.3 学到的与不学的

**学**：顶边齐平、接缝只用 1px 交代、功能窗圆角很小（近乎直角）。
**不学**：QQ 不跟随。它把两侧窗当两个独立程序，我们把它们当一扇窗的两栏。
**不抄**：没有取用 QQ 的任何图标、文案、配色。

## 五 分辨率与 DPI 推演表

任务书要求把「多屏待测」「DPI 待测」这类欠账删掉，改成防御性代码加推演表。

### 5.1 全部写死的像素

| 位置 | 值 | 缩放后会不会出问题 |
|---|---|---|
| `MainWindow.xaml` | `Width=320 Height=672 MinWidth=280 MinHeight=360` | 是（矮屏要缩，`FitToWorkArea` 已处理） |
| `MainWindow.xaml` | `CaptionHeight=52`、身份条 `Height=52` | 否（固定高度，缩窗口时内容挤压，不越界） |
| `FeatureWindow.xaml` | `Width=460 Height=640 MinWidth=300 MinHeight=240` | 是（矮屏要缩，`FitWindowToWork` 已处理） |
| `FeatureWindow.xaml` | `CaptionHeight=38`、ResizeBorderThickness `4` | 否 |
| `WindowManager.CascadeAt` | 步长 `28`、起点偏移 `24` | 否（只是错位量） |
| `MainWindow.FitToWorkArea` | `Margin=16` | 否（工作区不够时会继续缩） |

### 5.2 16 个组合的推演

工作区 = 分辨率 ÷ 缩放，减任务栏 48。启动器与功能窗先各自缩进工作区（只缩不放），再算接缝落位。

| 分辨率 | 缩放 | 工作区 | 启动器 | 功能窗 | 结果 |
|---|---|---|---|---|---|
| 1920×1080 | 100% | 1920×1032 | 320×672 | 460×640 | 原尺寸，站右边 |
| 1920×1080 | 125% | 1536×816 | 320×672 | 460×640 | 原尺寸，站右边 |
| 1920×1080 | 150% | 1280×672 | 320×640 | 460×640 | 启动器高度收到 640 |
| 1920×1080 | 200% | 960×492 | 320×460 | 460×492 | 两者都收，站右边 |
| 2560×1440 | 100% | 2560×1392 | 320×672 | 460×640 | 原尺寸 |
| 2560×1440 | 125% | 2048×1104 | 320×672 | 460×640 | 原尺寸 |
| 2560×1440 | 150% | 1707×912 | 320×672 | 460×640 | 原尺寸 |
| 2560×1440 | 200% | 1280×672 | 320×640 | 460×640 | 启动器高度收到 640 |
| 1366×768 | 100% | 1366×720 | 320×672 | 460×640 | 原尺寸 |
| 1366×768 | 125% | 1093×566 | 320×534 | 460×566 | 两者都收 |
| 1366×768 | 150% | 911×464 | 320×432 | 460×464 | 两者都收 |
| **1366×768** | **200%** | **683×336** | **320×304** | **460×336** | **右侧只剩 363，功能窗收窄到 363** |
| 3840×2160 | 100% | 3840×2112 | 320×672 | 460×640 | 原尺寸 |
| 3840×2160 | 125% | 3072×1680 | 320×672 | 460×640 | 原尺寸 |
| 3840×2160 | 150% | 2560×1392 | 320×672 | 460×640 | 原尺寸 |
| 3840×2160 | 200% | 1920×1032 | 320×672 | 460×640 | 原尺寸 |

16 个里 15 个原样，只有 1366×768 @200% 会降级——那是「一台老笔记本 + 把缩放拉到最大」的组合。

### 5.3 推演查出的两个真缺陷（都已修）

**缺陷 A：矮屏下功能窗底部露到屏幕外。**
`WindowPlacement.Clamp` 只挪位置、不改尺寸，它保证的是「左上角可见」。460×640 在 1920×1080 上装得下，看不出问题；1366×768 @125% 工作区只剩 1093×566，640 高的窗底部有 74 DIP 在屏幕外，关窗按钮和状态行都点不到。
修法：新增 `WindowPlacement.FitInside(width, height, work)`（只缩不放），`WindowManager.FitWindowToWork` 在开窗前调一次，并同步下调 `MinWidth/MinHeight`（否则缩下去又被顶回来，成了空操作）。

**缺陷 B：窄屏下两扇窗叠在一起。**
1366×768 @200% 工作区 683×336，窄条 320 + 功能窗 460 = 780，两侧都塞不下。旧的 `AttachRight` 会把它夹进来，结果压在窄条上——内容被盖住，而用户看不出是分辨率的问题。
修法：`AttachRight` 重写为四分支——右侧够就站右边，左侧够就翻左边，两侧都不够就收窄到较大的一侧，**收窄得留出 300 的可用宽度**（低于这个数就没意义了，也低于 `FeatureWindow.MinWidth`）；连 300 都留不出来（启动器占满工作区的病态尺寸），退回兜底：保持原宽、夹进工作区、允许压在启动器上。

### 5.4 多显示器

`SystemParameters.WorkArea` 只返回主屏工作区。改之前没做任何处理，副屏上把启动器拖过去，功能窗会被算到主屏的边界里，看起来像「拽不动的橡皮筋」。

现在的行为：功能窗的位置**永远算在主屏工作区内**。拖启动器到副屏时，功能窗被夹在主屏右边缘——它不会跟过去。这比「算到屏幕外」好，但也不是「跨屏跟随」。

代码里加了注释说明这个边界，没有假装支持。要真跨屏得按 `MonitorFromWindow` + `GetMonitorInfo` 逐屏算，那是另一件事。

## 六 自个儿修掉的坑（自我修复日志）

| # | 现象 | 定位 | 改动 | 复测 |
|---|---|---|---|---|
| 1 | `error MC3089: 对象"WindowChrome"已经具有子级且无法添加"Border"` | `FeatureWindow.xaml` 写了 `<shell:WindowChrome x:Name="Chrome" …/>` 但漏了闭合的 `</shell:WindowChrome.WindowChrome>` | 补闭合标签 | 编译过 |
| 2 | `e1r` 脚本报 `Unexpected token 'classic-feature-drag'`、中文全乱 | `edit` 改 `.ps1` 掉了 BOM（`first3=35,32,118`），`powershell -File` 按 GBK 读 | `WriteAllText(..., UTF8Encoding($true))` 补 BOM，换行统一 CRLF | `PARSE OK`，脚本跑通 |
| 3 | `Exception calling "GetPixel" … "Parameter must be positive and < Width"` | 第一版 `Measure-SeamLines` 传的是接缝差值（0），不是横坐标 | 改传 `$lr.Left + $lr.Width` | `lines=1` |
| 4 | 拖动第 3 段判红 `offset=400,-10` | 启动器被推到 `top=230`，加高 672 = 902 > 工作区 816，功能窗被夹回——**是设计好的边界处理**，不是缺陷 | 把拖动幅度收进屏幕内 | 三段 offset 都 400,0 |
| 5 | `挤不下_两边一样大时选右边` 期望 400 实得 200 | 200 DIP 低于新加的 300 下限，走了兜底分支 | 把场景改成 350/350（够得着下限） | 绿 |
| 6 | `挤不下_窄到没法用时退回夹进工作区` 期望 -60 实得 0 | `Clamp` 会把窗口夹回工作区左边，`work.Right - width` 是负的 | 期望改成 `work.Left` | 绿 |
| 7 | 文件大小闸门拦下 `WindowManager.cs`（21.3 KB）与 `ShellTests.cs`（20.3 KB） | 两文件都过了 20 KB 上限 | `WindowManager` 拆出 `WindowManager.Placement.cs`（接缝 + 收尺寸）；`ShellTests` 拆出 `ShellTests.Drag.cs`（两条拖动对照） | 闸门 OK |

## 七 边界与覆盖

1. **跨屏**：功能窗的位置永远算在主屏工作区内（`SystemParameters.WorkArea`）。启动器拖到副屏时，功能窗被夹在主屏右边缘，不会跟过去。代码里对这个边界有注释，没有假装支持——逐屏算工作区要 `MonitorFromWindow` + `GetMonitorInfo`，是另一件事。
2. **缩放**：本机是 1920×1080 @125%，真机截图与真机取证都在这一档。其余 15 个组合的落位由 5.2 表给出，主分支（原尺寸、只缩高度、只缩宽度、收窄、兜底）各有单测：`WindowPlacementTests` 的 30 条里，`塞进工作区_*` 3 条与 `挤不下_*` 4 条直接覆盖这几种情形。
3. **QQ 对照**：对着已运行的那份实例看了两扇窗的形状与接缝处理（进程 10 个、窗口被隐藏，`ShowWindow` 后截的图）。拖动结论引用 11-30 的真机记录，没有另做拖动实验——任务书禁止启动新进程，而已运行那份的窗口在 DWM 合成下拖不动。
4. **可拖区域**：`SetDraggable(false)` 的实现是把 `WindowChrome.CaptionHeight` 设成 0。以后若给停泊窗加自定义拖拽区（例如自己处理 `MouseLeftButtonDown` → `DragMove`），得同步加拦截，否则又能拖走。

## 八 产物与两处比对

本地 `scripts\package-v2.ps1` 出来的东西：

| 产物 | 字节 | SHA256 |
|---|---|---|
| `发布\v2\DragonButler-v2-v0.1-win-x64\DragonButler.App.exe` | 72,360,142 | `C85C489520DD2C4D213A44C0F532DFCC7A6862EE9B9DB58F67DC90DA3073FF9B` |
| `发布\v2\DragonButler-v2-v0.1-win-x64.zip` | 66,759,929 | `645CE41633AE38635C70C11CB1B9FC9F31E56274D473BB658FF4E09D8018B981` |

`ProductVersion = 0.1.0+bc3c755630f9728d2ef74595bd25fe25648a3f71`，`FileVersion = 0.1.0.0`。

CI（run [47471010384](https://github.com/laopiaoke/J-Simple-Tool/actions/runs/47471010384)，结论 `success`，`headSha = bc3c755`）的产物 `dragonbutler-v2-161`：

| 项 | CI | 本地 | 判定 |
|---|---|---|---|
| zip 字节 | 66,907,893 | 66,759,929 | 差 147,964，压缩顺序与时间戳不同 |
| exe 字节 | 72,347,982 | 72,360,142 | 差 12,160 |
| exe SHA256 | `9965D73F…4A8BB71F` | `C85C4895…3073FF9B` | 不同 |
| `ProductVersion` | `0.1.0+bc3c755…` | `0.1.0+bc3c755…` | **一致** |
| `怎么用.txt` | 13,438 B | 13,438 B | **一致** |
| `--mute-read` 冒烟 | `muted=False 音量=40% 原始=0.4`，退出码 0 | 同 | **一致** |

两边 exe 字节不同是单文件自解压包的固有差异（同一份源码、同一版本号、同样的运行表现），不是代码差异。zip 内的 `怎么用.txt` 完全一致，说明文档与源码是同一份。

## 九 产出物

| 路径 | 说明 |
|---|---|
| `src/DragonButler.Core/WindowPlacement.cs` | 新增 `SeamSide`、`SeamFor`、`FitInside`；`AttachRight` 重写成四分支 |
| `src/DragonButler.App/WindowManager.Placement.cs` | 新增：接缝收边 + 开窗前收尺寸（从 `WindowManager.cs` 拆出） |
| `src/DragonButler.App/WindowManager.cs` | `OnDockedMoved` 改成「摆回去」；三处接线 `SetSeam`/`SetDraggable` |
| `src/DragonButler.App/FeatureWindow.xaml(.cs)` | `Frame` 命名 + `SetSeam` + `SetDraggable` |
| `src/DragonButler.App/MainWindow.xaml.cs` | 设置页两段文案改成「是一个整体」 |
| `docs/使用说明-v2.txt` | 同步两处文案，删掉「跟随开关」的残留 |
| `tests/DragonButler.Core.Tests/WindowPlacementTests.cs` | 30 条摆位单测（+13 条：接缝 6、FitInside 3、挤不下 4） |
| `tests/DragonButler.App.UiTests/ShellTests.Drag.cs` | 新增：两条拖动对照（从 `ShellTests.cs` 拆出） |
| `tests/DragonButler.App.UiTests/ShellTests.Helpers.cs` | 新增 `MoveFeatureBy` |
| `scripts/e1r-merge-self-check.ps1` | 真机取证，15 条断言 |
| `docs/proto/v2e1r_01_attached.png` | 效率模式起步：两扇窗贴在一起 |
| `docs/proto/v2e1r_02_seam_zoom.png` | 接缝 4 倍放大：只剩一条线 |
| `docs/proto/v2e1r_03_feature_drag_refused.png` | 拖功能窗之后：位置没变 |
| `docs/proto/v2e1r_04_launcher_drag_follow.png` | 拖启动器之后：仍贴着 |
| `docs/proto/v2e1r_05_classic_dragged.png` | 经典模式：功能窗被单独拖到右下 |
| `docs/proto/v2e1r_06_roundtrip.png` | 来回切三轮之后：窗口数 2，仍贴 |

![效率模式：两扇窗是一个整体](../proto/v2e1r_01_attached.png)

![接缝放大 4 倍：只剩一条线](../proto/v2e1r_02_seam_zoom.png)

![经典模式：功能窗可以单独拖](../proto/v2e1r_05_classic_dragged.png)
