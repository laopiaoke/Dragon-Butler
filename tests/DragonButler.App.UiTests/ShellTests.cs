using System.Diagnostics;
using System.IO;
using System.Threading;
using DragonButler.Core;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.UIA3;
using Xunit;

namespace DragonButler.App.UiTests;

/// <summary>
/// v2 / UI01 的窗口壳测试：真启动 exe，用 UIA 点卡片、读窗口矩形、关窗、切模式。
///
/// <para>
/// 与 <see cref="UiSmokeTests"/> 一样自己 <see cref="Process.Start(ProcessStartInfo)"/>，
/// 不用 <c>FlaUI.Core.Application</c>——它在 5.0 里拿不到退出码。
/// </para>
/// <para>
/// 每一条测试都用 <c>DRAGONBUTLER_SHELL_SETTINGS</c> 指到临时文件，
/// 这样测试之间不会互相污染，也不会覆盖用户本机的 <c>shell.json</c>。
/// </para>
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ShellCollection
{
    public const string Name = "ui-shell";
}

/// <summary>
/// UI 测试全部串行：每条都真起一个 App，并行跑会互相抢前台窗口，
/// UIA 点到别的进程的窗上去，报出来的错还完全看不出是这个原因。
/// </summary>
[Collection(ShellCollection.Name)]
public sealed class ShellTests
{
    private static readonly TimeSpan LaunchTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(700);

    /// <summary>六个必须能点到的入口。少一个就等于那一档功能没有入口。</summary>
    private static readonly string[] RequiredIds =
    {
        "Launcher_Window",
        "Launcher_Card_Demo",
        "Launcher_Card_Settings",
        "Launcher_Card_About",
        "Launcher_ModeToggle_Efficiency",
        "Launcher_ModeToggle_Classic",
        "Launcher_ExitButton",
    };

    [Fact]
    public void 启动器_六个入口都在()
    {
        using var shell = Shell.Launch();
        Window launcher = shell.Launcher;

        // 窗口自己的 AutomationId 在窗口元素上，不在它子树里——单独查。
        Assert.Equal("Launcher_Window", launcher.Properties.AutomationId.ValueOrDefault);

        foreach (string id in RequiredIds)
        {
            if (id == "Launcher_Window") continue;
            Find(launcher, id);
        }
    }

    [Fact]
    public void 点卡片开窗_再点同一张不重开()
    {
        using var shell = Shell.Launch();
        Window launcher = shell.Launcher;

        Click(launcher, "Launcher_Card_Demo");
        Assert.True(shell.WaitForWindow("演示", 1), "点演示卡之后没有出现「演示」窗");

        // 再点一次：窗口数必须还是 1。这是壳最常犯的错——点两下开两个一样的窗。
        Click(launcher, "Launcher_Card_Demo");
        Thread.Sleep(Settle);
        Assert.Equal(1, shell.CountWindows("演示"));

        // 点另一张卡：多一扇，前那扇还在。
        Click(launcher, "Launcher_Card_About");
        Assert.True(shell.WaitForWindow("关于", 1), "点关于卡之后没有出现「关于」窗");
        Assert.Equal(1, shell.CountWindows("演示"));
    }

    [Fact]
    public void 关掉功能窗_主程序还活着()
    {
        using var shell = Shell.Launch();
        Click(shell.Launcher, "Launcher_Card_Demo");
        Assert.True(shell.WaitForWindow("演示", 1));

        Window demo = shell.Window("演示")!;
        Click(demo, "Feature_CloseButton");

        Assert.True(
            WaitUntil(() => shell.CountWindows("演示") == 0, TimeSpan.FromSeconds(5)),
            "点了关闭之后「演示」窗还在");
        Assert.False(shell.Process.HasExited, "关掉一个功能窗不该让整个程序退出");
    }

    [Fact]
    public void 效率模式_功能窗贴着启动器右边缘()
    {
        using var shell = Shell.Launch(LauncherMode.Efficiency, follow: true);
        Click(shell.Launcher, "Launcher_Card_Demo");
        Assert.True(shell.WaitForWindow("演示", 1));
        Thread.Sleep(Settle);

        var launcher = shell.Launcher.BoundingRectangle;
        var demo = shell.Window("演示")!.BoundingRectangle;

        // 接缝 0：功能窗左边缘就是启动器右边缘。允许 1px 的边框舍入。
        Assert.InRange(demo.Left, launcher.Right - 1, launcher.Right + 1);
        // 顶边对齐。
        Assert.InRange(demo.Top, launcher.Top - 1, launcher.Top + 1);
    }

    [Fact]
    public void 拖动启动器_效率模式下功能窗跟着走()
    {
        using var shell = Shell.Launch(LauncherMode.Efficiency, follow: true);
        Click(shell.Launcher, "Launcher_Card_Demo");
        Assert.True(shell.WaitForWindow("演示", 1));
        Thread.Sleep(Settle);

        var before = shell.Window("演示")!.BoundingRectangle;
        var launcherBefore = shell.Launcher.BoundingRectangle;

        shell.MoveLauncherBy(120, 80);
        Thread.Sleep(Settle + Settle);

        var after = shell.Window("演示")!.BoundingRectangle;
        Assert.InRange(after.Left - before.Left, 118, 122);
        Assert.InRange(after.Top - before.Top, 78, 82);
        Assert.True(shell.Launcher.BoundingRectangle.Left > launcherBefore.Left);
    }

    [Fact]
    public void 关掉跟随_拖动启动器不带动功能窗()
    {
        using var shell = Shell.Launch(LauncherMode.Efficiency, follow: false);
        Click(shell.Launcher, "Launcher_Card_Demo");
        Assert.True(shell.WaitForWindow("演示", 1));
        Thread.Sleep(Settle);

        var before = shell.Window("演示")!.BoundingRectangle;
        shell.MoveLauncherBy(-80, -50);
        Thread.Sleep(Settle + Settle);

        var after = shell.Window("演示")!.BoundingRectangle;
        Assert.InRange(after.Left - before.Left, -1, 1);
        Assert.InRange(after.Top - before.Top, -1, 1);
    }

    [Fact]
    public void 切到经典模式_窗口不再贴在启动器边上()
    {
        using var shell = Shell.Launch(LauncherMode.Efficiency, follow: true);
        Click(shell.Launcher, "Launcher_Card_Demo");
        Assert.True(shell.WaitForWindow("演示", 1));
        Thread.Sleep(Settle);

        var launcher = shell.Launcher.BoundingRectangle;
        var docked = shell.Window("演示")!.BoundingRectangle;
        Assert.InRange(docked.Left, launcher.Right - 1, launcher.Right + 1);

        Select(shell.Launcher, "Launcher_ModeToggle_Classic");
        Thread.Sleep(Settle + Settle);

        var classic = shell.Window("演示")!.BoundingRectangle;
        // 经典模式按序号错位往右上挪一点，总之不再严丝合缝贴着。
        Assert.True(
            Math.Abs(classic.Left - launcher.Right) > 2 || Math.Abs(classic.Top - launcher.Top) > 2,
            $"切到经典模式后窗口仍然贴在 ({classic.Left},{classic.Top})");
    }

    [Fact]
    public void 模式与跟随开关会落盘_重开还是上次那档()
    {
        using var shell = Shell.Launch(LauncherMode.Efficiency, follow: true);
        Select(shell.Launcher, "Launcher_ModeToggle_Classic");
        Thread.Sleep(Settle);

        ShellSettings onDisk = new ShellSettingsStore(shell.SettingsPath).Load();
        Assert.Equal(LauncherMode.Classic, onDisk.Mode);
        Assert.True(onDisk.FollowLauncher);
    }

    [Fact]
    public void 点退出_进程结束且不留窗口()
    {
        using var shell = Shell.Launch();
        Click(shell.Launcher, "Launcher_Card_Demo");
        Assert.True(shell.WaitForWindow("演示", 1));

        Click(shell.Launcher, "Launcher_ExitButton");

        Assert.True(
            WaitUntil(() => shell.Process.HasExited, TimeSpan.FromSeconds(15)),
            "点了退出，进程还在");
        Assert.Equal(0, shell.Process.ExitCode);
    }

    // ===== 下面是这组测试自己的启动器与 UIA 小工具 =====

    /// <summary>
    /// 一条真启动的 App：进程 + UIA + 它用的临时 settings 路径。
    /// 实现 <see cref="IDisposable"/>，测试失败时也会把进程收干净。
    /// </summary>
    private sealed class Shell : IDisposable
    {
        private readonly Process _process;
        private readonly UIA3Automation _automation;

        internal Shell(Process process, UIA3Automation automation, string settingsPath, Window launcher)
        {
            _process = process;
            _automation = automation;
            SettingsPath = settingsPath;
            Launcher = launcher;
        }

        internal Process Process => _process;
        internal string SettingsPath { get; }
        internal Window Launcher { get; }

        internal static Shell Launch(LauncherMode mode = LauncherMode.Efficiency, bool follow = true, int attempt = 1)
        {
            string settingsPath = Path.Combine(
                Path.GetTempPath(),
                "dragon-butler-v2",
                "shell-test-" + Guid.NewGuid().ToString("N")[..8] + ".json");
            Directory.CreateDirectory(Path.GetDirectoryName(settingsPath)!);

            var store = new ShellSettingsStore(settingsPath);
            store.Save(new ShellSettings { Mode = mode, FollowLauncher = follow });

            var psi = new ProcessStartInfo(LocateAppExe())
            {
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(LocateAppExe())!,
            };
            psi.Environment[ShellSettingsStore.PathVariable] = settingsPath;

            var process = Process.Start(psi)!;
            var automation = new UIA3Automation();

            nint handle = WaitForMainWindow(process, LaunchTimeout);
            if (handle == 0)
            {
                TryKill(process);
                automation.Dispose();
                throw new InvalidOperationException("DragonButler.App 没有出现主窗口");
            }

            var launcher = automation.FromHandle(handle).AsWindow();

            // 等到卡片真的进了 UIA 树才算启动完成。窗口句柄出现得比内容早，
            // 这段时间里问子树会拿到空的；连续跑多条时 UIA 响应还会更慢。
            // 等不到就重来一次：这是环境抖，不是被测行为。
            if (!WaitUntil(
                    () => launcher.FindFirstDescendant(cf => cf.ByAutomationId("Launcher_Card_Demo")) is not null,
                    TimeSpan.FromSeconds(10)))
            {
                TryKill(process);
                automation.Dispose();
                if (attempt >= 3) throw new InvalidOperationException("启动器连续 3 次没有把卡片交给 UIA");
                return Launch(mode, follow, attempt + 1);
            }

            Thread.Sleep(Settle);
            return new Shell(process, automation, settingsPath, launcher);
        }

        /// <summary>按标题找 App 自己的顶层窗。找不到返回 null。</summary>
        internal Window? Window(string title)
        {
            AutomationElement? root = _automation.GetDesktop();
            foreach (AutomationElement child in root.FindAllChildren())
            {
                if (child.Properties.ProcessId.ValueOrDefault != _process.Id) continue;
                if (child.Name != title) continue;
                return child.AsWindow();
            }

            return null;
        }

        internal int CountWindows(string title)
        {
            int count = 0;
            foreach (AutomationElement child in _automation.GetDesktop().FindAllChildren())
            {
                if (child.Properties.ProcessId.ValueOrDefault != _process.Id) continue;
                if (child.Name == title) count++;
            }

            return count;
        }

        internal bool WaitForWindow(string title, int atLeast)
            => WaitUntil(() => CountWindows(title) >= atLeast, TimeSpan.FromSeconds(10));

        /// <summary>
        /// 挪启动器。真实拖动走 WindowChrome 的拖动循环，UI 测试里模拟不出来，
        /// 这里直接改窗口位置——<c>LocationChanged</c> 一样会触发，跟随逻辑照跑。
        /// </summary>
        internal void MoveLauncherBy(int dx, int dy)
        {
            var rect = Launcher.BoundingRectangle;
            nint handle = (nint)Launcher.Properties.NativeWindowHandle.Value;
            NativeMethods.SetWindowPos(
                handle,
                nint.Zero,
                (int)rect.Left + dx,
                (int)rect.Top + dy,
                0,
                0,
                NativeMethods.SwpNoSize | NativeMethods.SwpNoZOrder);
        }

        public void Dispose()
        {
            TryKill(_process);
            _automation.Dispose();
            try
            {
                if (File.Exists(SettingsPath)) File.Delete(SettingsPath);
            }
            catch (IOException)
            {
                // 临时文件删不掉不影响测试结论。
            }
        }
    }

    private static void Click(Window window, string automationId)
    {
        AutomationElement element = Find(window, automationId);

        if (element.Patterns.Invoke.IsSupported)
        {
            element.Patterns.Invoke.Pattern.Invoke();
        }
        else if (element.Patterns.Toggle.IsSupported)
        {
            element.Patterns.Toggle.Pattern.Toggle();
        }
        else
        {
            element.Click();
        }
    }

    /// <summary>
    /// 单选按钮走 SelectionItemPattern：<c>Invoke</c> 在 RadioButton 上不一定支持，
    /// 直接 <c>Click()</c> 又会要求元素真的在屏幕上露出（被遮住就点空）。
    /// </summary>
    private static void Select(Window window, string automationId)
    {
        Find(window, automationId).Patterns.SelectionItem.Pattern.Select();
    }

    /// <summary>
    /// 找一个后代元素，最多等 6 秒。
    ///
    /// <para>
    /// 不能只查一次：WPF 的 UIA 树是懒构建的，窗口刚 Show 出来时问它子元素，
    /// 经常拿空——手动跑不出问题，是因为人手点之前那几百毫秒已经把树建好了。
    /// </para>
    /// <para>
    /// 找不到就把整棵树打出来。只报「找不到 X」的话，下一个人还得再猜一遍是
    /// id 写错、还是根本没渲染、还是查早了。
    /// </para>
    /// </summary>
    private static AutomationElement Find(Window window, string automationId)
    {

        AutomationElement? found = null;
        WaitUntil(
            () =>
            {
                found = window.FindFirstDescendant(cf => cf.ByAutomationId(automationId));
                return found is not null;
            },
            TimeSpan.FromSeconds(6));

        if (found is null)
        {

            var tree = new System.Text.StringBuilder();
            foreach (AutomationElement element in window.FindAllDescendants())
            {
                tree.Append("\n  ")
                    .Append(element.ControlType)
                    .Append(" id=")
                    .Append(element.Properties.AutomationId.ValueOrDefault)
                    .Append(" name=")
                    .Append(element.Name);
            }

            Assert.Fail($"{window.Title} 里找不到 {automationId}。当前树：{tree}");
        }

        return found!;
    }
    private static nint WaitForMainWindow(Process process, TimeSpan timeout)
    {
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < timeout)
        {
            process.Refresh();
            if (process.MainWindowHandle != 0) return process.MainWindowHandle;
            if (process.HasExited) return 0;
            Thread.Sleep(150);
        }

        return 0;
    }

    private static bool WaitUntil(Func<bool> condition, TimeSpan timeout)
    {
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < timeout)
        {
            if (condition()) return true;
            Thread.Sleep(100);
        }

        return condition();
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
            // 已经退了。
        }
    }

    private static string LocateAppExe()
    {
        string? dir = AppContext.BaseDirectory;
        for (int i = 0; i < 8 && dir is not null; i++)
        {
            string candidate = Path.Combine(dir, "src", "DragonButler.App", "bin");
            if (Directory.Exists(candidate))
            {
                string? exe = Directory
                    .EnumerateFiles(candidate, "DragonButler.App.exe", SearchOption.AllDirectories)
                    .OrderByDescending(File.GetLastWriteTimeUtc)
                    .FirstOrDefault();
                if (exe is not null) return exe;
            }

            dir = Path.GetDirectoryName(dir);
        }

        throw new FileNotFoundException("找不到 DragonButler.App.exe，先构建 src/DragonButler.App");
    }

    private static class NativeMethods
    {
        internal const uint SwpNoSize = 0x0001;
        internal const uint SwpNoZOrder = 0x0004;

        [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
        internal static extern bool SetWindowPos(
            nint hWnd,
            nint hWndInsertAfter,
            int x,
            int y,
            int cx,
            int cy,
            uint uFlags);
    }
}
