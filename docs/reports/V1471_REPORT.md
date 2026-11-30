# v1.47.1 交付报告 · 分支开发与合并前闸门

## 〇 一句话结论

这一版不改功能，只改「改东西的流程」：从今往后在分支上改、`scripts/verify.ps1` 全绿才准合进 `main`，`main` 上直接提交会被钩子拒掉；每一版都有 annotated tag，合并一律 `--no-ff`，要撤就整批 revert。

## 一 背景：用户提的两条要求

原话（2026-11-30）：

> 帮我装git，并且在之后的软件更新，都需要让git存档，保证随时能完整撤回。并且后面都是先分支做开发，能正常运行且无bug的情况下再合并到主线上。

拆成三件可验证的事：

1. **git 可用** —— 实测已装在 `C:\Program Files\Git\cmd\git.exe`，`git version 2.56.0.windows.4`，`git-lfs 3.8.1`，`user.name=laopiaoke` / `user.email=laopiaoke@users.noreply.github.com`。**不需要重装**，这一条只做确认。
2. **随时能完整撤回** —— 靠 tag + `--no-ff` 合并 + 不改写已推历史。
3. **先分支、验过再合** —— 靠 `scripts/verify.ps1` + `.githooks/pre-commit` + `.githooks/pre-push`。

## 二 `scripts/verify.ps1`：一条命令验五件事

| 段 | 验什么 | 失败判据 |
|---|---|---|
| 1 | 主工程 `dotnet build "Dragon Butler\Dragon Butler.csproj" -c Release -v q` | 输出里出现 `warning [A-Z]+\d+` 或 `error [A-Z]+\d+` |
| 2 | `tests/StubTool` 与 `tests/CoordinatorProbe` 编译 | 退出码非 0 |
| 3 | 功能断言 | 任一组退出码非 0 |
| 4 | `scripts/check-file-size.ps1 -All` | 有文件超过 20 KB 且不在白名单 |
| 5 | `CoordinatorProbe ui rows` 的 `fold summary` 行 | 三个 `True` 里有一个不是 |

- 默认跑 **27 组**；`-Quick` 只跑 CI 点名的 **22 组**（钩子走这一档，别让每次 push 都等全套）。
- 进程里没有桌面会话时可以 `-SkipUi` 跳过第 5 段。
- 结尾打印 `闸门通过：可以合进 main。`，退出码 0。

**踩过的坑（已修，写进脚本注释）**：`check-file-size.ps1` 用 `Write-Host` 输出，那是 Information stream，`2>&1` 抓不到 → 第一次跑报 `不能对 Null 值表达式调用方法`。修法是 `6>&1 2>&1` 并加空值兜底。

## 三 两道钩子

### `.githooks/pre-commit`

- `main` 上的提交一律拒掉，打印改走分支的提示。
- **合并提交放行**：`git merge --no-ff` 自己会产生一个提交，那个提交正在兑现「验过才合」，不能自己拦自己。判据是 `git rev-parse --git-dir` 下的 `MERGE_HEAD` 存在。
- 不调 `git lfs pre-commit` —— 3.8.1 没有这个子命令（实测报 `unknown command "pre-commit" for "git-lfs"`）。

### `.githooks/pre-push`

- 只对 `refs/heads/main` 生效；删分支（`local_sha` 全 0）跳过。
- 推 `main` 前跑 `verify.ps1 -Quick`，非 0 就 `exit 1`。
- 先 `cd "$(git rev-parse --show-toplevel)"` 再跑 —— 钩子运行时的 cwd 不保证是仓库根，相对路径会失手。
- `DRAGON_SKIP_VERIFY=1` 可以跳过，只给纯文档改动留的口子。
- 最后仍然调 `git lfs pre-push "$@"`。

### 钩子必须用 LF 落地

`.gitattributes` 追加：

```
.githooks/** text eol=lf
*.sh         text eol=lf
```

CRLF 落地的钩子会报 `$'\r': not found`，而**这种失败只在别人 clone 之后才出现，本机完全看不出来**。

### 钩子不随仓库走

新 clone 要跑一次 `git config core.hooksPath .githooks`。这一条写进了 `AGENTS.md`。

## 四 随时能完整撤回

| 做法 | 撤回时怎么用 |
|---|---|
| 每版打 annotated tag 并推 | `git switch --detach v1.47` 看一眼那一版原样；Release 里另有二进制作对照 |
| 合并一律 `--no-ff` | `git revert -m 1 <合并提交>` 整批撤掉，不用逐条挑 |
| 已推的提交不改写历史 | 不 `rebase`、不 `commit --amend` 已推的提交；要撤就往前加一个 revert 提交 |
| 动手前先想「最坏退回哪」 | 改行为 → 退回上一个 tag；只是 UI 微调 → `git switch -c` 之前的那个提交 |

## 五 钩子实测（双向）

### 拦得住

在 `main` 上造一个 `probe-reject.txt` → `git add` → `git commit`：

```
✗ 拒绝直接在 main 上提交。

  这个仓库的规矩是：开分支改 → scripts/verify.ps1 全绿 → 合回 main。
    git switch -c feat/这次改的东西

  已经有改动、还没提交时才要这么救：
    git switch -c feat/这次改的东西   # 改动会跟着走
```

`BLOCK-EXIT=1`，`git log --oneline -1` 仍是 `f77792f`，脏提交没进历史。

### 放得过去 + 推的时候真跑了闸门

`git push origin main` 的输出里有完整的 `== 推 main 前跑闸门（scripts/verify.ps1 -Quick）==` 段、22 组全绿、`文件大小：OK`、`ZERO-SCROLL fold summary=True start=True add=True`、`闸门通过：可以合进 main。`，然后才是 `9b1bac2..f77792f  main -> main`。

## 六 翻车记录（三次，都在合并之前发现）

1. **`git lfs pre-commit` 不存在** —— 提交时多一行 `Error: unknown command "pre-commit" for "git-lfs"`。`git lfs` 3.8.1 只有 `pre-push` / `post-checkout` / `post-commit` / `post-merge` 四个钩子。删掉那三行。
2. **钩子在分支上「生效」、切回 main 后静默失效** —— `.githooks/` 是分支里的未跟踪文件，切到 `main` 就不在工作区，git 找不到钩子，于是一次试探提交 `[main ca161d9] should be rejected` 居然成功了。`git reset --hard origin/main` 回到 `9b1bac2`，改成**先把钩子合进 main**（钩子文件本身得先在 main 上存在）。
3. **合并被自己的规则拦** —— `git merge --no-ff` 自己产生提交。加 `MERGE_HEAD` 判据放行。

## 七 验证总账

- `& .\scripts\verify.ps1`（全套，不跳过）→ 主工程 `警告 0 / 错误 0`、探针与替身 `OK`、27 组全 `·`、`文件大小：OK（上限 20 KB，白名单 14 个存量文件）`、`ZERO-SCROLL fold summary=True start=True add=True`、`闸门通过：可以合进 main。`、exit 0。
- 合并 `f77792f`（5 files, +290）：`.gitattributes`、`.githooks/pre-commit`、`.githooks/pre-push`、`AGENTS.md`、`scripts/verify.ps1`。
- 推送 `9b1bac2..f77792f` 期间 pre-push 自动跑 `-Quick`（22 组全绿）。

## 八 施工中发现但没动手

1. `scripts/check-file-size.ps1` 继续用 `Write-Host` 输出——被别的脚本调用时抓不到。建议统一改 `Write-Output`，但这一版只做流程，没顺手改。
2. `verify.ps1` 第 5 段依赖 `CoordinatorProbe ui rows` 能起窗口。CI 里没有桌面会话，所以 CI 只跑第 1–4 段，第 5 段是本机闸门。
3. 目前白名单还有 14 个存量文件超 20 KB（`MainWindow.xaml.cs` 404 KB 最大）。拆它们属于另一件事，本版没动。
4. 三个 M11 遗留待拍板项仍未定：4 处空 `catch { }` 是否加日志、插件行 `MaxWidth = 320` 是否放宽、主页收起态仍超 34px 是否压成严格零滚动。

## 九 改动文件清单

| 文件 | 动作 |
|---|---|
| `scripts/verify.ps1` | 新增（UTF-8 + BOM + CRLF） |
| `.githooks/pre-commit` | 新增（LF） |
| `.githooks/pre-push` | 新增（LF） |
| `.gitattributes` | 追加 `.githooks/**` / `*.sh` 的 `eol=lf` |
| `AGENTS.md` | 加「分支」「随时能完整撤回」两节 |
| `Dragon Butler/Dragon Butler.csproj` | 三处版本号 → 1.47.1 |
| `README.md` / `README.en.md` | 版本行 |
| `RELEASE_NOTES.md` | 顶部加 v1.47.1 一节 |
| `docs/使用说明.txt` | 版本行与 zip 名 |
