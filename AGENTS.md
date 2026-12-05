# AGENTS.md

给改这个仓库的 agent 看的一页纸。**只写「看目录猜不到」的事**，其余细节都在 `docs/`，按下面的路标去查。

## 这是什么

仓库里同时住着两个产品，别混：

- **v2（当前在做的）**：对外名 **J的简单工具**（英文 **J's Simple Tool**），工程 `src/DragonButler.App/`，程序集名 `JSimpleTool`（产物 `JSimpleTool.exe`），打包 `scripts/package-v2.ps1`，产物在 `发布\v2\`。
- **v1（冻结，只维护不发新功能）**：对外名一条龙管家 / Dragon Butler，工程 `Dragon Butler/`，打包 `scripts/package.ps1`。

命名边界（v2/N1 定）：改名只到「对外可见名 + 程序集名 + 打包产物」，**命名空间 `DragonButler.*` 与源码目录 `src/DragonButler.App/` 不动**（和 v1 共用前缀，改了必然波及冻结区）；`AutoStart.ValueName` 也保持 `"DragonButler"`（那是注册表里已登记条目的键，改了会让老朋友变孤儿）。

- 主工程：`Dragon Butler/`（`Dragon Butler.csproj`，隐式编译，新增 `.cs` 自动纳入）
- 测试探针：`tests/CoordinatorProbe/`（84 入口 + `ui` 渲染截图）；替身程序：`tests/StubTool/`
- 打包：`scripts/package.ps1`；发布说明抽取：`scripts/release-notes.ps1`
- 分支 `main`，远端 `https://github.com/laopiaoke/Dragon-Butler.git`

## 产品决议（v2 增补，任何任务不得推翻）

这一节是**决议**，不是现状描述。右边那一列写的是它现在在代码里的实现程度——两者不同的时候，以决议为准往前做，不能拿现状反过来改决议。

### 技术栈与路线

| 决议 | 现状（2026-11-30 实测） |
|---|---|
| 技术栈冻结：.NET 8 + WPF；CommunityToolkit.Mvvm；Microsoft.Extensions.Hosting；xUnit；FlaUI.UIA3。不讨论、不替换 | **五件套已就位**（M0 交付）：`src/DragonButler.App` 引 `CommunityToolkit.Mvvm 8.4.0` + `Microsoft.Extensions.Hosting 8.0.1`；`tests/DragonButler.Core.Tests` 引 xUnit；`tests/DragonButler.App.UiTests` 引 `FlaUI.UIA3 5.0.0`。v1 的 `Dragon Butler/` 仍是零第三方依赖（CI 依赖审计仍在跑，只对 v2 新工程放行白名单） |
| 核心闭环：点 → 确认 → 放手 → 喊我 → 三行字（早上报告三行：昨晚几点开跑 / 跑完没有 / 电脑几点关） | 报告已存在（`MorningReportService.RenderText`），但**不是三行**：现在是「昨天跑了这些 / 异常与处理 / 配置组执行 / 每个工具 / 合计耗时」多段式。收成三行是待做项 |
| M 路线图：M0 骨架 → UI01 Launcher → M1 一条龙 → M2 规则引擎 → M3 失败推送（D44，最高优先级补丁）→ M4 极客模式 → M5+ 自启/最小化/托盘/设置备份/失败续跑/主题 | **M0、UI01、M1、M1R/M1R-2、R1–R4 已完成**（`src/DragonButler.Core` / `src/DragonButler.App` / 两个测试工程 / 解决方案 / CI 双构建；Launcher 窄长条与效率/经典双模式；一条龙真机判定与日志推进判定、卡住判定、失败续跑；手动停止、定时、自动关机与 60 秒反悔、开机自启、运行时静音）。v1 已在跑真实任务的部分：一条龙、自启、启动最小化、托盘、设置备份、失败续跑、主题、失败推送。**未做：M2 规则引擎、M4 极客模式，以及 M5+ 里的黑屏** |
| 功能优先级铁律：一条龙是软件存在的理由，它完善前不做任何其他功能；定时 > 自启 > 最小化 | 一条龙已完成并在跑真实任务 |

### M0 四条拍板（2026-11-30，后续轮次一律照此）

1. **关于页不写标语**：v2 关于页只写「功能说明 + 当前状态 + 版本号」，不放大字口号、不做仪式性文案（v2 / UI01b 定）。v1 的六句定稿文案原样留在 `docs/SOUL.md` 与 v1 代码里，**v1 冻结期不动**；v2 新工程不再引用它们。
2. **开发顺序冻结**：M0 → UI01 → M1 → M2 → M3 → M4 → M5+，严禁跳序。原因写在任务书里：M3 是最高优先级补丁，但它依赖 M1 的判定链存在，跳过去做等于在沙地上盖楼。
3. **效率模式 = 贴 Launcher 右侧 + 拖动跟随，不可关**（v2 / E1 定）。QQ 实测（`docs/plans/ui-reference-qq.md`）证明 QQ 自己是纯视觉对齐、不锁窗口；本项目按产品要求做跟随，但**不用 `SetParent`**（跨进程设父会把消息泵搅乱），用位置锚定 + 记住相对偏移每帧重建。曾经有过一个 `FollowLauncher` 开关能把跟随关掉，那让效率模式和经典模式变成同一个东西（「假模式」），该字段已从 `ShellSettings` 删除，不要再加回来。
4. **v1 三件遗留进 backlog，v1 冻结期一律不动**：4 处空 `catch` 是否加日志、插件行 `MaxWidth = 320` 是否放宽、主页收起态仍超 34px。这三条要等 v2 对应模块做到那里再一起处理。

### 规则系统（冻结，尚未实现）

- 「规则是什么就是什么」（最小惊讶），默认纯时间触发。
- 触发器{手动按钮 / 定时 / 一条龙结束} × 动作{跑一条龙 / 关机 / 关游戏 / 关托管本体 / 推送}。
- 极客门后才解锁：条件{指定应用运行时不执行 / 鼠标键盘活跃时不执行} × 逻辑{全部满足 / 任一满足}。
- 出厂预设三条：① 手动 → 跑一条龙 ② 一条龙结束 → 关机+通知 ③ 定时 → 关机（带守卫）。

**现状**：`RuleEngine` / `RuleTrigger` / `TriggerKind` / `RuleAction` / `RuleStore` 全库零命中——规则引擎这一层代码还不存在。仓库现有的定时、收尾动作、挂起守卫是各自独立的服务，**不是**这套规则引擎的雏形，改它们不等于实现规则引擎。

### 守卫弹窗（冻结）

关机执行前 60 秒；大倒计时 + 动作说明 + 状态行（一条龙：已失败 / 仍在运行 / 已成功）；只有两个按钮 **[立即关机]**[取消今晚]；取消 = `shutdown /a`，只取消今晚，规则本身不动；每条规则带「执行前提醒 60 秒」开关，默认开。

**现状**：已有 `WrapUpCountdown` + `WrapUpBar` 横条，倒计时 60 秒、`shutdown /a` 撤销、`DecisionLog` 留痕都在。**三处不一致**：① 是横条不是弹窗；② 按钮文案是「取消」/「立即执行」，不是「取消今晚」/「立即关机」；③ 状态行（一条龙已失败/仍在运行/已成功）没有——`TbWrapUpText` 只写「队列完成，60 秒后睡眠」。按决议改文案与加状态行属于待做项；改之前不要动，改的时候必须同步改 `ToolGridProbe` 里 `TbWrapUpText` 的断言。

### 去重与失败

- 去重内建但必须留痕：「规则X已触发 → 跳过：同类动作已在执行」。机器照做不重复，留痕必须让用户看得见。
- 失败不拦关机：规则按字面执行，失败信息走三处补位（失败瞬间推送、守卫弹窗状态行、早上报告如实三行）。

**现状**：`DecisionLog` 是现成的留痕通道，`AfterRunActionService.ShouldRun` 现在**会拦**有失败时的关机（除非勾了「失败也照样执行」）——这与「失败不拦关机」是两种策略。规则引擎落地时以决议为准，**不要现在偷偷改 `ShouldRun` 的语义**。

### 冻结文字（v1 保留，v2 不再引用）

`docs/SOUL.md` 是 v1 那六句定稿文案的权威出处，v1 代码里仍按原文使用，**冻结期一字不改**。

v2 新工程不引用这些句子：关于页在 v2 / UI01b 里已改成「功能说明 + 当前状态 + 版本号」，
`src/DragonButler.Core/SoulText.cs` 与对应的逐字测试已删除。v2 后续轮次新增的界面文案，
按 `docs/VOICE.md` 的语气规则写，不需要在这里登记。

- 规则页横幅口号（M2 落地时加）：「所见即所得，自由配组合。」——目前全库 0 命中，属未实现。

## UI 范式（唯一方向，不得漂移）

整体走 **PC QQ 风格**：窄长条 Launcher（常驻）+ 独立功能窗口（点卡片弹出）。

| 模式 | 形态 |
|---|---|
| 效率模式 | 功能窗 / 被托管本体停泊于长条右侧，连成一体（类 QQ NT 双栏） |
| 经典模式 | 长条与功能窗各自独立悬浮，用户自由摆放 |
| 切换 | 启动器底部那两个小方块按键（`[效]` `[经]`）；选择持久化；重启后按上次模式打开 |

参考谱系：米家（设备卡片 + 一键操作）/ iOS 快捷指令（自动化 + 留痕）/ Win11 设置页（分组 + 渐进式披露）/ PC QQ NT（长条 + 双栏，**本范式母本**）。

**参考真机**：本机 QQ。UI 细节一律以真机实测参数为准，禁止凭想象填数值。本机已装 QQNT（`HKCU\Software\Tencent\QQNT` 存在），但 `QQ.exe` 不在两个标准路径下，**第一次要用时先按实际安装位置定位并记下来**，别假设路径。

**禁做**：手势交互、全屏沉浸、内容消费型 App 的任何范式、启动动画。

**现状**（v2，2026-12-04 实测）：窄长条 Launcher 已落地，`src/DragonButler.App/MainWindow.xaml` `Width="320" Height="672" MinWidth="280" MinHeight="360"`、`WindowChrome CaptionHeight="52"`；效率/经典双模式在 `ShellSettings.Mode`（`LauncherMode.Efficiency` 为默认），界面单选在 `MainWindow.xaml` 的「效率」/「经典」两个单选钮，`WindowManager.Mode` 负责停泊与跟随，选择落设置文件。v1 的 `Dragon Butler/` 仍是单窗 1080×720 四页签布局，冻结期不动。

## 所见即所得合规（UI/行为任务一票否决级）

1. **对应表随交付**：「用户看到的（文案/状态/按钮/留痕）」↔「代码实际做的」↔「一致？」。出现 ❌ 打回；拿不准标「需产品确认」，禁止悄悄实现。
2. **隐藏行为申报**：默认值 / 静默修正 / 内部去重 / 自动重试逐条列出，并说明留痕是否可见。**留痕不可见的隐藏行为默认违规**，除非任务书明批。
3. **显示 = 现实断言**：UI 每个状态分支必须有「显示文本 = 内部状态」的测试。
4. **禁止善意偏离**：界面写了什么，代码就做什么，不得悄悄多做/少做；自动跳过、自动重试必须出现在留痕里。

## 真实自测协议（UI/行为任务必带，是交付前提不是可选项）

1. **自己运行**：改完必须真启动 App。编译通过 ≠ 完成。
2. **真实交互**：自己操控电脑点击、输入、切窗、拖动（UIA 脚本或直接模拟），验证每个改动的真实行为。
3. **发现问题 → 自我修复 → 复测**，循环到无可见缺陷。每次修复记录：现象 → 定位 → 改动 → 复测结果（自我修复日志随交付）。
4. **同一缺陷修 5 轮仍不过 → 停手上报「未能解决：XX」**。禁止硬绕、禁止降级断言骗绿、禁止注释掉失败场景。
5. **交付截图必须是真实运行态**（真实窗口镶边、任务栏、可辨识运行痕迹），禁设计器假图。截图 + 修复日志 + 解释，三样缺一不可。
6. **DPI 100% / 125% / 150% / 200% 四档必测**。

**现状**：`CoordinatorProbe ui …` 出的是无头渲染图（`RenderTargetBitmap`），不是真机截图，**不能拿来充当交付截图**；它只证明布局数值。真机自测要另起一次。

## 证据与真值（v2 宪法重申）

- **CI run 链接是「通过」的唯一合法证明**，无链接的通过声明一律无效。
- **测试用例只增不减**，删测试 = 产品拍板。
- 每场景证据三件套：测试日志 + 运行截图 + 进程退出码。
- **CI 覆盖范围 = 构建 / Core 单测 / 闸门。** UIA 测试仅在本地桌面会话执行，不在 CI 中运行；UI 行为的证据 = 本地 UIA 报告 + 真实运行态截图，二者缺一不可，**CI 绿不构成 UI 行为已验证的证明**。

## 关怀三层（报错文案标准，每个报错必过三关）

1. **术语翻译**：BGI 黑话 → 人话（「托管本体」→「让 BetterGI 保持运行」）。
2. **报错可查询**：编号 + 一句话人话 + 复制详情按钮。
3. **引导修复**：结尾必须是按钮（重新选文件夹 / 自动换端口试试），不是句号。

## v2 红线（Netscape 防线）

**只买当前需求 + 它的测试，不买「将来可能」**。禁止顺手设计插件系统 / 抽象层 / 事件总线「以防万一」。

补充：这一条与「技术栈冻结」里的 xUnit / FlaUI 不冲突——测试框架按需引入，但**不要为了让将来好测就先搭一套测试基建**。当前探针是自带的 `CoordinatorProbe`（84 个入口 + 金丝雀），它已经在承担这件事。

## 仓库目录与文档放置规矩

- **根目录白名单**：仓库根目录只允许放 `README.md`、`README.en.md`、`RELEASE_NOTES.md`、`LICENSE`、`AGENTS.md`（及 `.gitignore` / `.gitattributes` 等点文件）和 `Dragon Butler/`、`docs/`、`scripts/`、`tests/` 四个目录。**严禁往仓库根目录放交付报告、方案草稿、调研笔记、截图或临时文档。**
- **不要散放在 `docs/` 根目录**：所有报告、方案、截图均按类别进对应子目录，并更新各自索引，不留孤立文件。

| 类型 | 唯一存放位置 | 说明 |
| --- | --- | --- |
| 对外介绍 | `README.md`、`README.en.md` | 面向用户的当前功能与上手说明，**禁止堆砌版本开发日记** |
| 版本变更日志 | `RELEASE_NOTES.md` | 逐版变更唯一来源，发版脚本从中抽取 |
| 随包用户手册 | `docs/使用说明.txt` | 固定路径（打包脚本读取），UTF-16LE + BOM + CRLF |
| 规范文件 | `docs/SOUL.md`、`VOICE.md`、`PATTERNS.md`、`SIGNATURES.md` | 定稿文案保护、文案语气、交互清单、失败模式签名 |
| 长期路线图 | `docs/路线图.md` | 历史决策与演进取舍 |
| 版本交付报告 | `docs/reports/` | 命名 `V<版本号>_REPORT.md`（如 `V146_REPORT.md`），附 `README.md` 索引 |
| 专题方案 / 调研 | `docs/plans/` | 设计方案、需求候选与性能调研，附 `README.md` 索引 |
| 现行文档截图 | `docs/proto/` | `README*` / 现行报告引用的界面截图（受限尺寸豁免目录） |
| 插件样例 | `docs/plugin-samples/` | 外部扩展参考样例 |
| 归档旧物 | `docs/archive/` 与 `docs/archive/screenshots/` | 早期一次性报告与已退役旧截图，**只归档不新增现行文档** |

## 先读这三份，别自己发明语气

| 文件 | 管什么 |
|---|---|
| `docs/SOUL.md` | 六句定稿文案**禁改**。迁移（一字不动地搬位置）可以，改写（含改标点、改语气、加「优化一下」）不行 |
| `docs/VOICE.md` | 文案语气与反例。新写一句面向用户的话，先在这里找同类的写法 |
| `docs/PATTERNS.md` | 交互模式 checklist。新加按钮/入口前对一遍 |

动代码前还要过一遍失败模式签名：`docs/SIGNATURES.md`（S1–S15，逐条自查；交付报告里引用「命中 S#」以那份为准）。

## 对外文档写作要求

- 写 `README.md`、`README.en.md`、`docs/使用说明.txt` 时直接说明当前功能、真实操作与配置路径，语言平实克制。
- **不写版本回顾流水账**（「这一版没加功能……」「以前是……现在改成……」），**不堆破折号 `——`**、排比反差句（「不是 A，而是 B」）、鸡汤说教或营销词（「一站式」「极致体验」等）。
- 构建命令、探针参数、目录路径与支持工具列表必须与源码（`Program.cs`、`ToolCatalog.cs`、`HarvestLedger.cs` 等）实测一致。

## 编码与换行：改错就是整片乱码或整份 diff

| 文件 | 编码 | 换行 |
|---|---|---|
| `Dragon Butler/Dragon Butler.csproj` | **UTF-8 无 BOM**（不是 GBK！按 GBK 读会毁掉中文注释并让编译报 `Invalid character in the given encoding`） | CRLF |
| `docs/使用说明.txt` | **UTF-16LE + BOM** | CRLF |
| `README.md` / `README.en.md` / `RELEASE_NOTES.md` / `docs/reports/*_REPORT.md` / `docs/plans/*.md` / `docs/archive/*.md` / `.github/workflows/build.yml` | UTF-8 无 BOM | LF |
| 其余 `.cs` / `.xaml` | UTF-8 无 BOM | 多为 CRLF；`NoticeCenter.cs` / `NoticeWindow.xaml(.cs)` / `TodayWindow.xaml(.cs)` / `IncidentBundle.cs` / `MorningReport.cs` / `SchedulePlanner.cs` 等是 **LF**，改前用 `git ls-files --eol` 确认 |

写 `使用说明.txt` 用 `[System.IO.File]::WriteAllText($p, $t, (New-Object System.Text.UnicodeEncoding($false,$true)))` —— 第二个参数 `$true` 才是写 BOM，写成 `$false` 会丢 BOM。
`edit` / `apply_patch` 会把带 BOM 的文件写成无 BOM（`CustomThemeWindow.xaml.cs` 就是），改完用 `[System.IO.File]::WriteAllText($c, (New-Object System.Text.UTF8Encoding($true)))` 补回。

## 大文件：别整份读，按分区跳

`Dragon Butler/MainWindow.xaml.cs` 有 9000+ 行 / 52 个 `// ===== 分区名 =====` 注释，`grep` 分区名就能定位，不用从头读到尾。主要分区（行号随改动漂移，按名字搜）：初始化 / 队列卡 / 消息中心 / 配置组合 / 横向工具行 / 桌面网格 / 设置页二级化路由 / 日志视图 / 汇报页 / 开跑前体检 / 备份与恢复 / 控制 API 与局域网面板 / 全局热键 / 首屏主卡 / 通知设置卡 / 插件卡 / 外观卡 / 命令面板 / 检查更新。

`MainWindow.xaml` 3000+ 行，同理靠 `x:Name` 定位。

## 探针：改完必须跑，跑法有讲究

```powershell
dotnet build "Dragon Butler\Dragon Butler.csproj" -c Release -v q   # 要 0 警告 0 错误
dotnet build "tests\CoordinatorProbe\CoordinatorProbe.csproj" -c Release
$exe = "tests\CoordinatorProbe\bin\Release\net8.0-windows\CoordinatorProbe.exe"
& $exe <组名> "tests\StubTool\bin\Release\net8.0\StubTool.exe"
```

- 组名：`schedule resume bundle explain retry api weekly hotkey progress command dag groups bgiupdate harvest mcp uirules pager morning recap toolgrid logpattern migrate afterrun signals wrapup m12fix`
- **StubTool 传绝对路径**（相对路径会让 `ExecutablePath` 落到程序目录，`resume` / `dag` 必挂）
- `ui` 组出截图到 `%TEMP%\dragon-ui`：`ui rows` 带硬闸门（首屏摘要/一键开跑/添加行三块必须在视口内，超了退出码非零）；`ui all` 出全部图
- 探针不可达的私有逻辑，抽成 `public static` 纯函数再断言（`WebhookHub.ValidatePortText` 是范式），别为过探针放宽封装

## 分支：main 只放验过的，改动一律先开分支

主线 `main` = 「现在这一版能跑」。**不在 `main` 上直接改、直接提交**。

```powershell
git switch -c feat/这次改的东西        # 或 fix/ chore/ docs/
# … 改 …
.\scripts\verify.ps1                  # 全套；赶时间 -Quick；没桌面 -SkipUi
git add -A; git commit -m "…"
git switch main; git merge --no-ff feat/这次改的东西
git push origin main
```

- `scripts/verify.ps1` 一条命令验五件事：主工程 0 警告 0 错误 / 探针与替身编译 / 功能断言（`-Quick` 只跑 CI 点名的 22 组）/ 文件大小闸门 / 收起态零滚动。**退出码是 0 才允许合进 main。**
- 闸门由 `.githooks/pre-commit`（拦 `main` 上的提交）和 `.githooks/pre-push`（推 `main` 前跑 `verify.ps1 -Quick`）兜着。**换了新 clone 要跑一次 `git config core.hooksPath .githooks`**，这一步不随仓库走。
- `pre-commit` 放行 `git merge` 产生的合并提交（判据是 `.git/MERGE_HEAD` 存在）——那一步本来就在兑现「验过才合」。除此之外 `main` 上任何提交都会被拒。
- 确实只是文档改动时：`DRAGON_SKIP_VERIFY=1 git push`，事后补跑一次。别用它推代码。
- `.githooks/**` 在 `.gitattributes` 里固定成 `eol=lf`。CRLF 落地的钩子只会在别人 clone 之后才炸（`$'\r': not found`），本机完全看不出来。

### 随时能完整撤回

- 每版都打 annotated tag（`git tag -a vX.Y -m "…"`）并推上去，tag 就是「那一版原样」的存档点；发版产物另有 Release 二进制作对照。
- 合并一律 `--no-ff`：分支在历史里留一个合并点，`git revert -m 1 <合并提交>` 能整批撤掉，不用逐条挑。
- 已经推上去的东西不改写历史（不 `rebase`、不 `commit --amend` 已推的提交）。要撤就往前加一个 revert 提交。
- 动手之前想清「这一版最坏要退回哪」：改的是行为 → 退回上一个 tag；只是 UI 微调 → `git switch -c` 之前的那个提交。

## 发版：五步，一步都别省

1. `Dragon Butler/Dragon Butler.csproj` 三处版本号（`<Version>` / `<FileVersion>` / `<AssemblyVersion>`）
2. `RELEASE_NOTES.md` 顶部加 `## vX.Y[.Z] 标题` 一节；`README.md` / `README.en.md` / `docs/使用说明.txt` 同步版本行与 zip 名
3. `git add -A` → commit → `git push origin main` → `git tag -a vX.Y -m "…"` → `git push origin vX.Y`
4. `./scripts/package.ps1 -Variant all` 在本地出两个 zip 到 `发布\`，**重算 `发布\SHA256SUMS.txt`**，删掉上一版的两个 zip
5. CI 跑绿后 `gh release upload vX.Y <两个zip> --clobber` 用本地产物覆盖 CI 产物（两边字节不一致，以本地为准）

`发布\` 被 `.gitignore` 忽略，本地打包不会产生提交。**每次都做**：不发版的时代已经过去了。

## 这台机器上反复踩的坑

- **不要用 PowerShell 字符串拼接改大 XAML**。已经截断过两次文件。要改就用 `IndexOf` 找锚点 + `Substring` 三段拼接，且**先把中间段赋给变量**再拼（`$a.Substring(0,$i) + @(...) -join $nl + ...` 里 `-join` 优先级高于 `+`，会把前半段丢掉）。改完立刻 `XmlDocument.Load()` 验证并核对字符数。
- `$t.Replace($old,$new,[StringComparison]::Ordinal)` 在 PS 5.1 报「参数计数为 3」，用 `IndexOf` + `Substring`。
- `[int]$x` 在 PowerShell 里是**四舍五入**，C# 是截断。核对 `(int)` 语义要写 `[int][Math]::Truncate($x)`。
- `git push` 的输出走 stderr，pwsh 会把它染成 `NativeCommandError` 并让 `[exit code: 1]` 看起来像失败——看输出里有没有 `-> main` 再判断。
- 写 commit message 用 `[System.IO.File]::WriteAllText($p, $msg, (New-Object System.Text.UTF8Encoding($false)))`，`Out-File -Encoding UTF8` 会带 BOM 把多行压成一行。
- `gh release view --json ...isLatest` 这个字段不被当前 gh 版本接受，会报「无效的 JSON 基元: Unknown」。
- 读 `.gitignore` 这类带中文的文件，`Get-Content` 在 pwsh 控制台显示乱码是**控制台按 GBK 显示**，文件本身通常是 UTF-8，别急着转码。
- 控制台中文乱码不等于文件坏了：先用 `[System.IO.File]::ReadAllText` 确认一次。
- **判断「没人引用」必须全库扫 `.md` / `.txt` / `.cs`，包括 `docs/reports/` 下各版本交付报告里的「产出物表」**。v1.45.2 清图时只扫了现行文档，漏掉 8 张有登记的产出物（差点删掉）。删东西之前先打包备份到仓库外——这次能补回全靠它。

## 两条硬规矩

- **提交被钩子拒了**：照报错把那个文件按功能拆开再提交，别加 `--no-verify`。写新函数、新规则之前，先搜一遍项目里有没有现成的。
- **改到一半异常就停**：立刻 `git checkout -- <文件>` 恢复，重来。不要在可疑状态上继续叠加改动。
