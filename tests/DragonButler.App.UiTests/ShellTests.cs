using System.Diagnostics;
using System.IO;
using System.Threading;
using DragonButler.Core;
using FlaUI.Core.AutomationElements;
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
public sealed partial class ShellTests
{
    private const string LauncherTitle = "J的简单工具";

    private static readonly TimeSpan LaunchTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(700);

    /// <summary>六个必须能点到的入口。少一个就等于那一档功能没有入口。</summary>
    private static readonly string[] RequiredIds =
    {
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

        foreach (string id in RequiredIds) Find(launcher, id);
    }

    /// <summary>
    /// 效率模式的核心形态：<b>永远只有一扇功能窗</b>。
    ///
    /// <para>
    /// 连点三张卡，窗口数必须恒为「启动器 + 1」，内容三次跳转。
    /// 这是 QQ 的真实行为——点另一个会话，右侧那一栏换内容，不会越点越多。
    /// 早期版本按「贴右侧横向并排」做，这条断言会读到 4 个窗口。
    /// </para>
    /// </summary>
    [Fact]
    public void 效率模式_连点三张卡_窗口数恒为二()
    {
        using var shell = Shell.Launch(LauncherMode.Efficiency);

        foreach (string card in new[] { "Launcher_Card_Demo", "Launcher_Card_Settings", "Launcher_Card_About" })
        {
            Click(shell.Launcher, card);
            Thread.Sleep(Settle);

            int total = shell.CountAppWindows();
            Assert.Equal(2, total); // 启动器 + 唯一那扇停泊窗
            Assert.Equal(1, shell.CountFeatureWindows());
        }
    }

    /// <summary>效率模式下换卡是「换内容」，标题栏那一行跟着变。</summary>
    [Fact]
    public void 效率模式_换卡只换内容不换窗()
    {
        using var shell = Shell.Launch(LauncherMode.Efficiency);

        Click(shell.Launcher, "Launcher_Card_Demo");
        Assert.True(shell.WaitForFeatureWindow(total: 1), "点演示卡之后没有出现功能窗");
        Thread.Sleep(Settle);

        Window? demo = shell.SingleFeatureWindow();
        Assert.NotNull(demo);
        Assert.Equal("演示", demo!.Name);
        var boxBefore = demo.BoundingRectangle;

        Click(shell.Launcher, "Launcher_Card_Settings");
        Thread.Sleep(Settle + Settle);

        Window? settings = shell.SingleFeatureWindow();
        Assert.NotNull(settings);
        Assert.Equal("设置", settings!.Name);
        Assert.Equal(1, shell.CountFeatureWindows());

        // 位置尺寸不变：换内容不换窗。
        var boxAfter = settings.BoundingRectangle;
        Assert.InRange(boxAfter.Left, boxBefore.Left - 1, boxBefore.Left + 1);
        Assert.InRange(boxAfter.Top, boxBefore.Top - 1, boxBefore.Top + 1);
        Assert.InRange(boxAfter.Width, boxBefore.Width - 1, boxBefore.Width + 1);
        Assert.InRange(boxAfter.Height, boxBefore.Height - 1, boxBefore.Height + 1);
    }

    [Fact]
    public void 关掉功能窗_主程序还活着()
    {
        using var shell = Shell.Launch(LauncherMode.Efficiency);
        Click(shell.Launcher, "Launcher_Card_Demo");
        Assert.True(shell.WaitForFeatureWindow(total: 1));

        Window? demo = shell.SingleFeatureWindow();
        Assert.NotNull(demo);
        Click(demo!, "Feature_CloseButton");

        Assert.True(
            WaitUntil(() => shell.CountFeatureWindows() == 0, TimeSpan.FromSeconds(5)),
            "点了关闭之后功能窗还在");
        Assert.False(shell.Process.HasExited, "关掉功能窗不该让整个程序退出");
    }

    [Fact]
    public void 效率模式_功能窗贴着启动器右边缘()
    {
        using var shell = Shell.Launch(LauncherMode.Efficiency);
        Click(shell.Launcher, "Launcher_Card_Demo");
        Assert.True(shell.WaitForFeatureWindow(total: 1));
        Thread.Sleep(Settle);

        var launcher = shell.Launcher.BoundingRectangle;
        Window? docked = shell.SingleFeatureWindow();
        Assert.NotNull(docked);
        var box = docked!.BoundingRectangle;

        // 接缝 0：功能窗左边缘就是启动器右边缘。允许 1px 的边框舍入。
        Assert.InRange(box.Left, launcher.Right - 1, launcher.Right + 1);
        // 顶边对齐。
        Assert.InRange(box.Top, launcher.Top - 1, launcher.Top + 1);
    }

    [Fact]
    public void 拖动启动器_效率模式下停泊窗跟着走()
    {
        using var shell = Shell.Launch(LauncherMode.Efficiency);
        Click(shell.Launcher, "Launcher_Card_Demo");
        Assert.True(shell.WaitForFeatureWindow(total: 1));
        Thread.Sleep(Settle);

        Window docked = shell.SingleFeatureWindow()!;
        var before = docked.BoundingRectangle;
        var launcherBefore = shell.Launcher.BoundingRectangle;

        shell.MoveLauncherBy(120, 80);
        Thread.Sleep(Settle + Settle);

        var after = docked.BoundingRectangle;
        Assert.InRange(after.Left - before.Left, 118, 122);
        Assert.InRange(after.Top - before.Top, 78, 82);
        Assert.True(shell.Launcher.BoundingRectangle.Left > launcherBefore.Left);
    }

    /// <summary>
    /// v2 / E1 的核心验收：连拖三百多像素、分三段走，每一段停下来都要还是贴着。
    ///
    /// <para>
    /// 只拖一次是测不出问题的：逐帧累加位移量那种写法，单次拖动看起来完全正常，
    /// 误差是拖到屏幕边缘被夹回工作区之后才留在偏移里的。所以这里走「往右 → 再往右 →
    /// 往左回来」，每次都比一遍相对偏移。
    /// </para>
    /// </summary>
    [Fact]
    public void 效率模式_连续拖动三段_每一段都还贴着()
    {
        using var shell = Shell.Launch(LauncherMode.Efficiency);
        Click(shell.Launcher, "Launcher_Card_Demo");
        Assert.True(shell.WaitForFeatureWindow(total: 1));
        Thread.Sleep(Settle);

        Window docked = shell.SingleFeatureWindow()!;
        (int dx, int dy) Offset()
        {
            var l = shell.Launcher.BoundingRectangle;
            var f = docked.BoundingRectangle;
            return ((int)(f.Left - l.Left), (int)(f.Top - l.Top));
        }

        (int dx, int dy) first = Offset();

        foreach ((int mx, int my) in new[] { (60, 40), (60, 40), (-90, -30) })
        {
            shell.MoveLauncherBy(mx, my);
            Thread.Sleep(Settle + Settle);

            (int dx, int dy) now = Offset();
            // 2px 容差：这台机器缩放 1.5，UIA 报物理像素、WPF 记逻辑像素，来回换算会取整。
            Assert.InRange(now.dx, first.dx - 2, first.dx + 2);
            Assert.InRange(now.dy, first.dy - 2, first.dy + 2);
        }
    }

    /// <summary>
    /// 效率模式没有「不跟随」这一档——那个开关是「假模式」的来源，已经从设置里删掉。
    /// 这条守着它别被偷偷加回来：界面上不该再有那个复选框。
    /// </summary>
    [Fact]
    public void 效率模式_界面上没有跟随开关()
    {
        using var shell = Shell.Launch(LauncherMode.Efficiency);
        Click(shell.Launcher, "Launcher_Card_Settings");
        Assert.True(shell.WaitForFeatureWindow(total: 1));
        Thread.Sleep(Settle);

        Window settings = shell.SingleFeatureWindow()!;
        Assert.Null(FindOrNull(settings, "Settings_FollowToggle"));
    }

    /// <summary>
    /// 两个模式来回切：效率 → 经典 → 效率 → 经典，最后窗口数和贴靠关系都要对，
    /// 不许留下没人管的散窗。
    /// </summary>
    [Fact]
    public void 两种模式来回切三次_不留残窗且仍然贴着()
    {
        using var shell = Shell.Launch(LauncherMode.Efficiency);
        Click(shell.Launcher, "Launcher_Card_Demo");
        Assert.True(shell.WaitForFeatureWindow(total: 1));
        Thread.Sleep(Settle);

        for (int i = 0; i < 3; i++)
        {
            Select(shell.Launcher, "Launcher_ModeToggle_Classic");
            Thread.Sleep(Settle + Settle);
            Assert.Equal(1, shell.CountFeatureWindows());

            Select(shell.Launcher, "Launcher_ModeToggle_Efficiency");
            Thread.Sleep(Settle + Settle);
            Assert.Equal(1, shell.CountFeatureWindows());
            Assert.Equal(2, shell.CountAppWindows());
        }

        var launcher = shell.Launcher.BoundingRectangle;
        Window docked = shell.SingleFeatureWindow()!;
        var box = docked.BoundingRectangle;
        Assert.InRange(box.Left, launcher.Right - 1, launcher.Right + 1);
        Assert.InRange(box.Top, launcher.Top - 1, launcher.Top + 1);
    }

    /// <summary>小按键：当前那一档必须是选中态，另一档不是。一眼能看出来是这个意思。</summary>
    [Fact]
    public void 模式小按键_当前那一档是选中的()
    {
        using var shell = Shell.Launch(LauncherMode.Efficiency);
        Thread.Sleep(Settle);

        var efficiency = Find(shell.Launcher, "Launcher_ModeToggle_Efficiency");
        var classic = Find(shell.Launcher, "Launcher_ModeToggle_Classic");

        Assert.True(efficiency.Patterns.SelectionItem.PatternOrDefault?.IsSelected.ValueOrDefault ?? false,
            "效率模式下「效」那个小按键没有选中");
        Assert.False(classic.Patterns.SelectionItem.PatternOrDefault?.IsSelected.ValueOrDefault ?? false,
            "效率模式下「经」不该是选中的");

        Select(shell.Launcher, "Launcher_ModeToggle_Classic");
        Thread.Sleep(Settle);

        var efficiency2 = Find(shell.Launcher, "Launcher_ModeToggle_Efficiency");
        var classic2 = Find(shell.Launcher, "Launcher_ModeToggle_Classic");
        Assert.False(efficiency2.Patterns.SelectionItem.PatternOrDefault?.IsSelected.ValueOrDefault ?? false);
        Assert.True(classic2.Patterns.SelectionItem.PatternOrDefault?.IsSelected.ValueOrDefault ?? false);
    }

    /// <summary>小按键必须有悬停提示——只有「效」「经」一个字，不解释没人知道是什么。</summary>
    [Fact]
    public void 模式小按键_有悬停说明()
    {
        using var shell = Shell.Launch(LauncherMode.Efficiency);
        Thread.Sleep(Settle);

        string efficiencyHelp = Find(shell.Launcher, "Launcher_ModeToggle_Efficiency")
            .Properties.HelpText.ValueOrDefault ?? "";
        string classicHelp = Find(shell.Launcher, "Launcher_ModeToggle_Classic")
            .Properties.HelpText.ValueOrDefault ?? "";

        Assert.Contains("贴在启动器右边", efficiencyHelp, StringComparison.Ordinal);
        Assert.Contains("各拖各的", classicHelp, StringComparison.Ordinal);
    }

    /// <summary>
    /// 经典模式的对照：同一个「拖启动器」动作，功能窗不许跟着动。
    /// 和上面那条成对——两档对同一动作给出不同结果，「双模式」才是真的。
    /// </summary>
    [Fact]
    public void 经典模式_拖启动器不带功能窗()
    {
        using var shell = Shell.Launch(LauncherMode.Classic);
        Click(shell.Launcher, "Launcher_Card_Demo");
        Assert.True(shell.WaitForFeatureWindow(total: 1));
        Thread.Sleep(Settle);

        Window classic = shell.SingleFeatureWindow()!;
        var before = classic.BoundingRectangle;
        shell.MoveLauncherBy(-80, -50);
        Thread.Sleep(Settle + Settle);

        var after = classic.BoundingRectangle;

        // 容差 3px 而不是 1px：这台机器缩放 1.5，UIA 报的 BoundingRectangle 是物理像素、
        // WPF 记的是逻辑像素，来回换算会取整；再加上混跑时窗口重绘偶尔慢一拍，
        // 相差 1~2px 是测量误差。真要跟随时位移是 80px 和 50px，3px 拦不住它。
        Assert.InRange(after.Left - before.Left, -3, 3);
        Assert.InRange(after.Top - before.Top, -3, 3);
    }

    /// <summary>
    /// 经典模式：每张卡各自一扇独立窗，窗口数随卡数增长。
    /// 这是效率模式的对照组——同一个操作在两档下必须产生不同结果，否则「双模式」是假的。
    /// </summary>
    [Fact]
    public void 经典模式_每张卡各自一扇窗()
    {
        using var shell = Shell.Launch(LauncherMode.Classic);

        Click(shell.Launcher, "Launcher_Card_Demo");
        Assert.True(shell.WaitForFeatureWindow(total: 1));
        Click(shell.Launcher, "Launcher_Card_Settings");
        Assert.True(shell.WaitForFeatureWindow(total: 2));

        Assert.Equal(2, shell.CountFeatureWindows());
        Assert.True(shell.CountAppWindows() >= 3); // 启动器 + 两扇
    }

    /// <summary>经典模式切回效率模式：多扇窗要收敛回一扇，不能留一堆散窗。</summary>
    [Fact]
    public void 经典切回效率_多扇窗收敛回一扇()
    {
        using var shell = Shell.Launch(LauncherMode.Classic);

        Click(shell.Launcher, "Launcher_Card_Demo");
        Assert.True(shell.WaitForFeatureWindow(total: 1));
        Click(shell.Launcher, "Launcher_Card_Settings");
        Assert.True(shell.WaitForFeatureWindow(total: 2));
        Assert.Equal(2, shell.CountFeatureWindows());

        Select(shell.Launcher, "Launcher_ModeToggle_Efficiency");
        Thread.Sleep(Settle + Settle);

        Assert.Equal(1, shell.CountFeatureWindows());
        Assert.Equal(2, shell.CountAppWindows()); // 启动器 + 唯一那扇
    }

    [Fact]
    public void 切到经典模式_窗口不再贴在启动器边上()
    {
        using var shell = Shell.Launch(LauncherMode.Efficiency);
        Click(shell.Launcher, "Launcher_Card_Demo");
        Assert.True(shell.WaitForFeatureWindow(total: 1));
        Thread.Sleep(Settle);

        var launcher = shell.Launcher.BoundingRectangle;
        Window docked = shell.SingleFeatureWindow()!;
        Assert.InRange(docked.BoundingRectangle.Left, launcher.Right - 1, launcher.Right + 1);

        Select(shell.Launcher, "Launcher_ModeToggle_Classic");
        Thread.Sleep(Settle + Settle);

        Window classic = shell.SingleFeatureWindow()!;
        var box = classic.BoundingRectangle;
        // 经典模式按序号错位往右上挪一点，总之不再严丝合缝贴着。
        Assert.True(
            Math.Abs(box.Left - launcher.Right) > 2 || Math.Abs(box.Top - launcher.Top) > 2,
            $"切到经典模式后窗口仍然贴在 ({box.Left},{box.Top})");
    }

    /// <summary>
    /// 模式落盘，重开还是上次那档。
    /// v2 / E1：这里原来还断言 <c>onDisk.FollowLauncher</c>——那个开关已从设置里删掉，
    /// 「效率模式 = 贴着走」不再是可选项，没有第二个状态要验。
    /// </summary>
    [Fact]
    public void 模式会落盘_重开还是上次那档()
    {
        using var shell = Shell.Launch(LauncherMode.Efficiency);
        Select(shell.Launcher, "Launcher_ModeToggle_Classic");
        Thread.Sleep(Settle);

        ShellSettings onDisk = new ShellSettingsStore(shell.SettingsPath).Load();
        Assert.Equal(LauncherMode.Classic, onDisk.Mode);
    }

    [Fact]
    public void 点退出_进程结束且不留窗口()
    {
        using var shell = Shell.Launch();
        Click(shell.Launcher, "Launcher_Card_Demo");
        Assert.True(shell.WaitForFeatureWindow(total: 1));

        Click(shell.Launcher, "Launcher_ExitButton");

        Assert.True(
            WaitUntil(() => shell.Process.HasExited, TimeSpan.FromSeconds(15)),
            "点了退出，进程还在");
        Assert.Equal(0, shell.Process.ExitCode);
    }
}
