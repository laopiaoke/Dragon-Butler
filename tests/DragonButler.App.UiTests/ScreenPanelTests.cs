using System;
using System.Threading;
using DragonButler.Core;
using FlaUI.Core.AutomationElements;
using Xunit;

namespace DragonButler.App.UiTests;

/// <summary>
/// v2 / R5 的界面判据：关屏那块设得进、看得见、默认安全、留痕说人话。
///
/// <para>
/// 这一组<b>绝不</b>点「开始跑」——真去关屏会把跑测试这台机器的显示器关掉，
/// 一条测试跑一半崩了还会留下黑屏（虽然碰一下鼠标就亮，但测试不该制造这种惊吓）。
/// 这里守的是：出厂默认开着、勾了会落盘、兜底办法写在界面上、没关屏时横条藏着。
/// 真关屏那条链在真机自测里做，证据写进交付报告。
/// </para>
/// </summary>
public sealed partial class ShellTests
{
    /// <summary>
    /// 关屏那一块上平时就该在的几样。
    ///
    /// <para>
    /// <c>Screen_ActiveText</c> 不在这张表里：它平时是 <c>Visibility.Collapsed</c>，
    /// UIA 树里根本没有它——那正是「没关屏就别挂个横条」的表现，单独一条守。
    /// </para>
    /// </summary>
    private static readonly string[] ScreenIds =
    {
        "Screen_Enabled",
        "Screen_Hint",
        "Screen_Limits",
        "Screen_LastNote",
    };

    [Fact]
    public void 关屏_那几样东西都在界面上()
    {
        using var shell = Shell.Launch();
        Window feature = OpenDragonCard(shell);

        foreach (string id in ScreenIds)
        {
            Assert.NotNull(Find(feature, id));
        }
    }

    [Fact]
    public void 关屏_没在黑屏时横条藏着()
    {
        using var shell = Shell.Launch();
        Window feature = OpenDragonCard(shell);

        // 藏着的元素 UIA 查不到 —— 「查不到」就是期望值。
        // 反过来：横条要是常驻，用户一进来就看见「黑屏中」，会去拍键盘然後发现本来就亮着。
        Assert.Null(FindOrNull(feature, "Screen_ActiveText"));
    }

    [Fact]
    public void 关屏_默认是开的()
    {
        using var shell = Shell.Launch();
        Window feature = OpenDragonCard(shell);

        // 与关机、自启不同：那两样会改变电脑的去向，出厂必须关着。
        // 关屏只动一个碰一下鼠标就能拨回来的东西，而且正是用户提的需求。
        Assert.True(Find(feature, "Screen_Enabled").AsCheckBox().IsChecked == true);
        Assert.True(new ShellSettingsStore(shell.SettingsPath).Load().ScreenOffEnabled);
    }

    [Fact]
    public void 关屏_关掉会落盘而且能再打开()
    {
        using var shell = Shell.Launch();
        Window feature = OpenDragonCard(shell);

        Find(feature, "Screen_Enabled").AsCheckBox().Toggle();
        Thread.Sleep(Settle);
        Assert.False(new ShellSettingsStore(shell.SettingsPath).Load().ScreenOffEnabled);

        // 只进不出等于骗人：再点一下必须真打开。
        Find(feature, "Screen_Enabled").AsCheckBox().Toggle();
        Thread.Sleep(Settle);
        Assert.True(new ShellSettingsStore(shell.SettingsPath).Load().ScreenOffEnabled);
    }

    [Fact]
    public void 关屏_四种收尾都会亮屏写在界面上()
    {
        using var shell = Shell.Launch();
        Window feature = OpenDragonCard(shell);

        // 「跑完/失败/卡住/自己点停」四种收尾都要亮屏，这是这一档的核心承诺。
        // 只说「跑完会亮」会把最需要它的三种情况漏掉。
        string hint = Find(feature, "Screen_Hint").Name;
        Assert.Contains("跑完", hint, StringComparison.Ordinal);
        Assert.Contains("失败", hint, StringComparison.Ordinal);
        Assert.Contains("卡住", hint, StringComparison.Ordinal);
        Assert.Contains("停", hint, StringComparison.Ordinal);
    }

    [Fact]
    public void 关屏_唤醒办法写在界面上不藏起来()
    {
        using var shell = Shell.Launch();
        Window feature = OpenDragonCard(shell);

        string limits = Find(feature, "Screen_Limits").Name;

        // 三件事必须让用户看得见：
        // ① 动鼠标/按键就能亮，而且不经过管家；
        // ② 程序被强行结束时有人替他亮屏；
        // ③ 亮屏失败会说出来，不是静默留着黑屏。
        Assert.Contains("鼠标", limits, StringComparison.Ordinal);
        Assert.Contains("强行结束", limits, StringComparison.Ordinal);
        Assert.Contains("亮屏失败", limits, StringComparison.Ordinal);
    }

    [Fact]
    public void 关屏_还没跑过时留痕说还没动过()
    {
        using var shell = Shell.Launch();
        Window feature = OpenDragonCard(shell);

        string note = Find(feature, "Screen_LastNote").Name;
        Assert.Contains("还没", note, StringComparison.Ordinal);
    }

    [Fact]
    public void 关屏_真的关屏走的是系统那条路而不是黑窗口()
    {
        // 这一条守的是任务书的硬要求：不许用「全屏黑窗」冒充关屏。
        // 判据放在源码层：系统信号走 SendMessageTimeout + SC_MONITORPOWER，
        // 而「黑窗口」那种做法会在代码里出现一个全屏、置顶、纯黑的 Window。
        string display = ReadAppSource(@"src/DragonButler.App/M1/SystemDisplay.cs");
        Assert.Contains("SC_MONITORPOWER", display.Replace("ScMonitorPower", "SC_MONITORPOWER"), StringComparison.Ordinal);
        Assert.Contains("SendMessageTimeout", display, StringComparison.Ordinal);

        string runner = ReadAppSource(@"src/DragonButler.App/M1/ScreenRunner.cs");
        Assert.DoesNotContain("WindowStyle = WindowStyle.None", runner, StringComparison.Ordinal);
        Assert.DoesNotContain("AllowsTransparency", runner, StringComparison.Ordinal);
    }
}
