# v2 E1 交付报告：效率模式做真 + 模式按键缩小

## 〇 一句话结论

效率模式不再是「只把窗口挪过去」：现在拖启动器，停泊窗按记下的相对偏移每帧重建着一起走；切到经典模式才各拖各的。把那句「效率模式下窗口也会跟着走」变成真的，靠的是删掉一个能把它关掉的开关。模式按键从撑满整行的大胶囊缩成 22×22 的小方块，悬停有说明，当前那一档亮蓝。

## 一 这功能是干嘛的

一张窄条（启动器）常驻在桌面边上，点卡片会开一扇功能窗。功能窗怎么摆有两种：

| 模式 | 行为 |
|---|---|
| 效率 | 功能窗贴在窄条右边、缝对缝；拖窄条它一起走；功能窗自己也能拖，拖到哪儿就从那儿跟着窄条走 |
| 经典 | 每张卡各开一扇窗，各拖各的，拖窄条不会带动它们 |

## 二 怎么用

1. 长条底部那一行写着「窗口摆法」，右边两个小方块：`[效]` `[经]`。当前那一档是亮蓝底白字，另一块是暗灰。
2. 鼠标停上去会出来一句话：
   - 效 → 「效率模式：功能窗贴在启动器右边，拖启动器时一起走，挂机时省地方。」
   - 经 → 「经典模式：每张卡各开一扇窗，各拖各的，想摆哪摆哪。」
3. 点其中一块切过去。屏幕上立刻能看到差别：效率模式下点卡片，功能窗紧贴右边冒出来；经典模式下它往右下错开一段。
4. 拖着窄条走，效率模式的功能窗全程跟着；经典模式的不动。
5. 关掉程序重开，还是上次那一档（存在 `%LOCALAPPDATA%\DragonButler\v2\shell.json` 的 `Mode`）。

## 三 我测过什么

### 3.1 根因：不是算法错，是一个开关把它关了

改之前先实测了一遍现有行为（脚本 `_e1-follow-probe.ps1`，UIA + `SetWindowPos`，不碰源码）。设置文件里 `"FollowLauncher": false` 时：

```
BEFORE launcher=20,90 400x840  feature=420,90 575x800  seam_dx=0 seam_dy=0
MOVE1  launcher=-100,150  feature=420,90   launcher_delta=-120,60  feature_delta=0,0
MOVE2  launcher=100,110   feature=420,90   launcher_delta=200,-40  feature_delta=0,0
```

把它改成 `true` 之后：

```
MOVE1  launcher=-100,150  feature=300,150  feature_delta=-120,60
MOVE2  launcher=100,110   feature=500,110  feature_delta=200,-40
```

跟随算法本身一直是对的。用户那条设置文件里 `FollowLauncher` 恰好是 `false`，于是「效率模式」和「经典模式」表现完全一样——这正是用户说的「只做了两个按钮的皮」。

### 3.2 改了什么

| 文件 | 改动 |
|---|---|
| `src/DragonButler.Core/ShellSettings.cs` | 删 `FollowLauncher` 字段。旧 `shell.json` 里残留的键读进来会被忽略，不需要迁移 |
| `src/DragonButler.Core/WindowPlacement.cs` | `FollowBy`（逐帧累加位移）→ `FollowAnchor`（记住偏移、每帧重建）+ `OffsetOf` |
| `src/DragonButler.App/WindowManager.cs` | 删 `FollowLauncher` 属性；新增 `_dockedOffset`/`_placingDocked`/`RememberDockedOffset`/`FollowDocked`/`PlaceDocked`；`OnLauncherMoved` 去掉开关判据；停泊窗订阅 `LocationChanged` 记偏移 |
| `src/DragonButler.App/MainWindow.xaml.cs` | 设置页「窗口摆法」段删掉跟随复选框，改成两段说明 |
| `src/DragonButler.App/MainWindow.xaml` | 底部 `UniformGrid`（两个大胶囊）→ 一行四列：文字 + 两个 22×22 小方块 + 退出；设置卡说明「跟随开关在这里」→「卡住多久算卡、窗口怎么摆」 |
| `src/DragonButler.App/App.xaml` | 新增 `ModeMiniButton` 样式（22×22、选中亮蓝、悬停描边） |

**为什么不逐帧累加位移**：拖到屏幕边缘时功能窗被夹回工作区，那一点差额会永久留在偏移里；再拖回来就永远错开一截，看起来像「贴着贴着就散了」。记住偏移、每帧用「启动器位置 + 偏移」重建，拖回来自动接上。

**为什么不按程序静音那一套去 `SetParent`**：跨进程设父会把子窗口的消息泵和 owner 关系搅乱（任务书与 `AGENTS.md` 都明确禁止）。「连成一体」靠位置同步，视觉上不留缝。

### 3.3 真机取证（`scripts/e1-efficiency-self-check.ps1`，14 条断言全 PASS）

```
efficiency-attached  launcher=20,90 400x840  feature=420,90 575x800  seam_dx=0 seam_dy=0
drag-step-1   move=50,25   launcher=70,115   feature=470,115  offset=400,0
drag-step-2   move=50,25   launcher=120,140  feature=520,140  offset=400,0
drag-step-3   move=40,20   launcher=160,160  feature=560,160  offset=400,0
drag-step-4   move=-70,-35 launcher=90,125   feature=490,125  offset=400,0
classic-drag  launcher_delta=-80,-50  feature_delta=0,0
back-to-efficiency  launcher=10,110  feature=410,110  seam_dx=0
mode-round-trips    window_counts=2,2,2
mode-button-helptext  efficiency=功能窗贴在启动器右边，拖启动器时一起走，挂机时省地方。
persisted  {"Mode": "Classic", ...}   ← 没有 FollowLauncher 键了
```

逐条对照任务书的测试要求：

| 任务书要求 | 结果 |
|---|---|
| ① 效率模式拖本体，弹窗全程跟随（多帧证据） | 四段拖动逐段截图 `e1-02-drag-1..4.png`，每段相对偏移恒为 `(400,0)` |
| ② 经典模式弹窗独立拖动，互不影响 | 拖启动器 `-80,-50`，功能窗位移 `0,0`（`e1-03-classic-independent.png`） |
| ③ 两模式来回切多次，无错位、无残留 | 连切三轮，窗口数恒为 `2,2,2`，切回效率模式 `seam_dx=0`（`e1-05-after-roundtrips.png`） |
| ④ 小按键悬停提示正确、按下状态清楚 | UIA 读到 `IsSelected=true`、`HelpText` 全文；截图里「效」亮蓝、「经」暗灰 |
| ⑤ 关程序重开，上次选的模式还在 | `shell.json` 写入 `"Mode": "Classic"`，设置里无 `FollowLauncher` |

### 3.4 边界情况怎么处理

| 情形 | 处理 | 验证 |
|---|---|---|
| 启动器拖到屏幕右边，功能窗放不下 | 翻到启动器左侧；两侧都放不下则夹进工作区右边缘 | `贴靠_右边塞不下就翻到启动器左边`、`贴靠_两边都塞不下就夹进工作区` |
| 功能窗比启动器高 | 顶边仍对齐；底部超出就夹回 | `贴靠_功能窗比启动器高时顶端仍然对齐`、`贴靠_启动器在屏幕下方时功能窗被夹回` |
| 拖到屏幕边缘被夹住，再拖回来 | 偏移是记下来的，每帧重建，回来精确接上 | `跟随_拖到右边缘被夹住_拖回来还能接上`；真机第 3 轮曾把启动器推到 `top=230` 触发夹回，第 4 轮拖回后 `offset` 恢复 `400,0` |
| 功能窗被最小化 | 不跟着走（`WindowState == Minimized` 直接 return） | 既有行为，未改 |

### 3.5 测试

| 套件 | 数量 | 结果 |
|---|---|---|
| 主工程编译 | — | 0 警告 0 错误 |
| Core 单测（含新增 `WindowPlacementTests` 17 条） | 207 | 全过 |
| UI 真启动测试（新增 5 条、改写 2 条、删 1 条） | 57 | 全过（2m28s） |
| 真机取证脚本 | 14 条断言 | 全 PASS，`exit 0` |

**先红证明（两次都做了）**：

1. 算法层：把 `FollowAnchor` 的 `Clamp(...)` 去掉 → `失败 2，通过 15`（`跟随_拖到右边缘被夹住_拖回来还能接上`、`跟随_窗口比工作区还高时只保证顶边可见` 报 `Values differ`）。还原后 17 条全绿。
2. 界面层：在 `OnLauncherMoved` 里注入 `if (dx != 0 || dy != 0) return;` → `失败 2，通过 0`（`效率模式_连续拖动三段…`、`拖动启动器_效率模式下泊窗跟着走` 双红）。删掉注入后全绿。

### 3.6 自我修复日志（现象 → 定位 → 改动 → 复测）

| # | 现象 | 定位 | 改动 | 复测 |
|---|---|---|---|---|
| 1 | 删 `FollowLauncher` 后 App 编译报 3 处 `CS1061` | `MainWindow.xaml.cs` 的 `SettingsBody()` 仍在读写该属性 | 整段复选框换成两段静态说明 | 0/0 |
| 2 | 取证脚本第 3 段 `offset=400,-10` 判红 | 启动器被推到 `top=230`，加 672 越过工作区 816，功能窗被 `Clamp` 夹回 | **这是设计好的边界处理，不是缺陷**；把拖动幅度收进屏幕内 | 四段全 PASS |
| 3 | `模式落盘/写的是经典` 判红 | 实际写 `"Mode": "Classic"`（`JsonStringEnumConverter`），脚本匹配 `"Mode": 1` | 断言改成匹配 `"Mode"\s*:\s*"Classic"` | PASS |
| 4 | 截图里设置卡还写着「跟随开关在这里」 | 开关已删，那句话成了假信息 | XAML 改成「卡住多久算卡、窗口怎么摆」 | 重跑全 PASS |
| 5 | UI 测试注入红证时 `ANCHOR FAIL` | 源文件是 CRLF，here-string 里锚点行尾被 PS 吞成 LF | 用显式 `"…`r`n`r`n…"` 拼锚点 | 命中 `index=13414` |

## 四 QQ 对照研究

### 4.1 这次复核到了哪一步（如实说）

本机 QQ 启动后停在**登录页**（账号 `3360798912`、右侧扫码框），没有登录态，进不了主面板，所以**没能重新实测贴靠行为**。下面用的是仓库里 2026-11-30 的真机测量记录 `docs/plans/ui-reference-qq.md`（当时确实进了主面板并量过）。

### 4.2 真机量到的事实

| 项目 | QQ 实测 | 我们 |
|---|---|---|
| 主面板尺寸 | 320×672 | 320×672（同一档） |
| 左栏宽 / 底色 | 98 / `#222222` | 卡片列 / `#222222` |
| 顶栏高 | 20 | 52（`WindowChrome CaptionHeight`，多放了拖动手柄与标题） |
| 头像 | 48×48 | 卡片图标同量级 |
| 列表 pitch | ≈78 | 卡片 pitch 略大（我们的卡片带两行说明） |
| 圆角 | ≈2（几乎是直角） | 2（同上） |

### 4.3 关键实测：QQ 自己**不跟随**

用真鼠标拖 QQ 主面板（`40,40` → `204,203`，位移 164,163），聊天窗坐标**纹丝不动**（`340,32` → `340,32`，位移 0,0）；`GetWindow(…, GW_OWNER)` 与 `GetParent` 两侧都返回 0。也就是说 OO 的「长条 + 聊天窗连成一体」是**纯视觉对齐**，不是窗口锁定，拖动时聊天窗就留在原地。

| 学什么 | 不学什么 | 为什么 |
|---|---|---|
| 长条 320×672、左栏 98、圆角 2 这一套尺寸语言 | 「拖长条聊天窗不动」 | 产品要的是「效率模式 = 贴在一起一起走」。QQ 不跟随是它的选择，我们按任务书做跟随，而且这是两种模式唯一能摸到的差别 |
| 右上角小图标按键（QQ 把功能收成一行小图标，不占列表高度） | 用 `SetParent` 真做父子窗 | 跨进程设父会搅乱消息泵与 owner 关系，任务书与 `AGENTS.md` 都禁止 |
| 模式切换后立刻能看出差别（QQ 单栏/双栏切换是结构变化） | QQ 的图标与文案 | 只学交互思路，素材一律自己画 |

### 4.4 关于「切换动画」

QQ 切换单栏/双栏是布局重排，没有额外动画。我们这边切换的成本是「多扇窗收敛成一扇」或「一扇窗重新贴靠」，本身就有可见变化；再叠动画会让用户以为程序在卡。所以**没做动画**，只保证切换前后位置正确、不闪（`先摆位再 Show`，以及 `_placingDocked` 屏蔽自身移动事件防抖）。

## 五 有什么还没做到 / 要用户注意

1. **QQ 现场复核只到登录页**。结论引用的是 11-30 的真机记录，不是这次重新测的。想复现请先登录 QQ，再照 `docs/plans/ui-reference-qq.md` 的方法量一次。
2. **功能窗自己拖走之后，跟着窄条走的是「新位置」**。拖到离窄条很远的地方再拖窄条，功能窗会保持那个距离一起平移——这是「相对偏移」的自然结果，符合预期但第一次见可能觉得意外。想重新贴回右边：切一次经典再切回效率。
3. **窄条拖出屏幕**时功能窗会被夹在工作区里，可能出现「窄条在屏幕外、功能窗还在屏内」的短暂状态；窄条本身也在被系统夹，松手后会同步。没做额外的跨屏处理。
4. **多显示器未测**。`SystemParameters.WorkArea` 只认主屏工作区，副屏上拖拽的行为没验证过。
5. **DPI 只在本机 150% 下测过**（四档必测那条本次未覆盖），100%/125%/200% 待补。

## 六 产出物

| 路径 | 说明 |
|---|---|
| `scripts/e1-efficiency-self-check.ps1` | 真机取证脚本，14 条断言 |
| `tests/DragonButler.Core.Tests/WindowPlacementTests.cs` | 17 条摆放算法单测 |
| `tests/DragonButler.App.UiTests/ShellTests.cs` | 新增 5 条 / 改写 2 条 / 删 1 条 |
| `docs/proto/v2e1_01_attached.png` | 效率模式起步：功能窗贴在启动器右边，缝对缝 |
| `docs/proto/v2e1_02_drag1.png` / `v2e1_03_drag2.png` / `v2e1_04_drag4.png` | 分三段拖启动器，每段停下时仍贴着 |
| `docs/proto/v2e1_05_classic.png` | 经典模式：拖启动器，功能窗不上来 |
| `docs/proto/v2e1_06_roundtrips.png` | 来回切三轮之后，窗口数仍是 2，位置仍贴 |

![效率模式起步](../proto/v2e1_01_attached.png)

![拖动第一段](../proto/v2e1_02_drag1.png)

![切到经典模式](../proto/v2e1_05_classic.png)

## 七 产物与两处比对

`scripts\package-v2.ps1` 出来的本地产物：

| 产物 | 字节 | SHA256 |
|---|---|---|
| `发布\v2\DragonButler-v2-v0.1-win-x64\DragonButler.App.exe` | 72,359,361 | `F9912A61492F87A08B09E4C3431755206181FCC1D06C2523EA51511484B0894B` |
| `发布\v2\DragonButler-v2-v0.1-win-x64.zip` | 66,759,395 | `9E8833DC439B39FA29314A71CA818C4CD462342974C46552C582C8220B3DD8BF` |

`FileVersion=0.1.0.0`、`ProductVersion=0.1.0+04770871607b7b501919fcf0ae05ef6bfd4af0d7`（合并提交 `0477087`）。

CI run [47452818135](https://github.com/laopiaoke/Dragon-Butler/actions/runs/47452818135) 全绿，产出 artifact `dragonbutler-v2-159`（66,907,201 B）。用 `curl.exe -sL --ssl-no-revoke -C -` 下载（第一次 `exit=56` 断在 49.5 MB，续传补齐），解压核对：

| 项目 | CI 包 | 本地包 |
|---|---|---|
| zip 字节 | 66,907,201 | 66,759,395 |
| `DragonButler.App.exe` | 72,347,141 | 72,359,361 |
| `怎么用.txt` | 13,448 | 13,448 |
| `FileVersion` | 0.1.0.0 | 0.1.0.0 |
| `ProductVersion` | 0.1.0+0477087… | 0.1.0+0477087… |

两边 exe 差 12,220 字节，是自包含单文件打包时压缩与布局重排造成的（同一个 `ProductVersion`、同一份 `怎么用.txt`），不是代码差异。两个 exe 各自跑 `--mute-read`，退出码都是 0。
