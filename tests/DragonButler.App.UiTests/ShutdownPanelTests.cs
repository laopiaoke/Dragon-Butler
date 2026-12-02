using System;
using System.Threading;
using DragonButler.Core;
using DragonButler.Core.M1;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;
using Xunit;

namespace DragonButler.App.UiTests;

/// <summary>
/// v2 / R3 的界面判据：关机那一块设得进、看得见、默认安全、填错会说话。
///
/// <para>
/// 这一组<b>绝不</b>点到点真关机——真关机只做一次，在真机自测里做。
/// 这里守的是「开关默认关着」「勾了会落盘」「倒计时横条平时藏着」「填错不静默改值」，
/// 因为这些东西坏了以后界面看着还是好的，只有半夜电脑突然黑屏才知道。
/// </para>
/// </summary>
public sealed partial class ShellTests
{
    /// <summary>
    /// 关机那一块上<b>平时</b>就该在的几样。
    ///
    /// <para>
    /// 倒计时横条里的三样（<c>Shutdown_CountdownText</c> / <c>Shutdown_CountdownWhy</c> /
    /// <c>Shutdown_Cancel</c>）平时是 <c>Visibility.Collapsed</c>，UIA 树里根本没有它们——
    /// 那正是「没在倒数就别吓人」的表现，单独一条断言守。
    /// </para>
    /// </summary>
    private static readonly string[] ShutdownIds =
    {
        "Shutdown_Enabled",
        "Shutdown_OnManualStop",
        "Shutdown_Seconds",
        "Shutdown_Hint",
        "Shutdown_Limits",
    };

    /// <summary>倒计时横条里的三样，只在真的在倒数时才该出现。</summary>
    private static readonly string[] CountdownIds =
    {
        "Shutdown_CountdownText",
        "Shutdown_CountdownWhy",
        "Shutdown_Cancel",
    };

    private static Window OpenDragonCard(Shell shell)
    {
        Click(shell.Launcher, "Launcher_Card_Dragon");
        Assert.True(shell.WaitForFeatureWindow(total: 1), "点一条龙卡之后没有出现功能窗");
        return shell.SingleFeatureWindow()!;
    }

    /// <summary>
    /// 改完秒数之后要让输入框真的失焦，<c>Commit()</c> 才会跑。
    ///
    /// <para>
    /// 点别的控件也能失焦，但那会顺手改掉别的设置；按一次 TAB 是唯一没副作用的办法。
    /// </para>
    /// </summary>
    private static void CommitSeconds(Window feature, string value)
    {
        TextBox box = Find(feature, "Shutdown_Seconds").AsTextBox();
        box.Text = value;
        box.Focus();
        Thread.Sleep(Settle);
        Keyboard.Press(VirtualKeyShort.TAB);
        Thread.Sleep(Settle);
    }

    [Fact]
    public void 关机_那几样东西都在界面上()
    {
        using var shell = Shell.Launch();
        Window feature = OpenDragonCard(shell);

        foreach (string id in ShutdownIds)
        {
            Assert.NotNull(Find(feature, id));
        }
    }

    [Fact]
    public void 关机_没在倒数时横条藏着()
    {
        using var shell = Shell.Launch();
        Window feature = OpenDragonCard(shell);

        // 藏着的元素 UIA 查不到 —— 这里「查不到」就是期望值。
        // 反过来说：横条要是常驻，用户一进来就看见「电脑将在 0 秒后关机」，比不显示糟得多。
        foreach (string id in CountdownIds)
        {
            Assert.Null(FindOrNull(feature, id));
        }
    }

    [Fact]
    public void 关机_边界写在界面上不藏起来()
    {
        using var shell = Shell.Launch();
        Window feature = OpenDragonCard(shell);

        string limits = Find(feature, "Shutdown_Limits").Name;

        // 两件事必须让用户看得见：走的是 Windows 正常关机、发出命令后程序自己也退了。
        // 写进说明书等于没写——半夜出事的时候没人翻说明书。
        Assert.Contains("Windows", limits, StringComparison.Ordinal);
        Assert.Contains("关机", limits, StringComparison.Ordinal);
    }

    [Fact]
    public void 关机_开关默认是关的()
    {
        using var shell = Shell.Launch();
        Window feature = OpenDragonCard(shell);

        // 出厂默认关：会让电脑消失的动作，不该用户什么都没按就已经打开。
        Assert.False(Find(feature, "Shutdown_Enabled").AsCheckBox().IsChecked == true);
        Assert.False(Find(feature, "Shutdown_OnManualStop").AsCheckBox().IsChecked == true);

        ShellSettings onDisk = new ShellSettingsStore(shell.SettingsPath).Load();
        Assert.False(onDisk.ShutdownEnabled);
        Assert.False(onDisk.ShutdownOnManualStop);
    }

    [Fact]
    public void 关机_打开开关会落盘而且能关回去()
    {
        using var shell = Shell.Launch();
        Window feature = OpenDragonCard(shell);

        Find(feature, "Shutdown_Enabled").AsCheckBox().Toggle();
        Thread.Sleep(Settle);
        Assert.True(new ShellSettingsStore(shell.SettingsPath).Load().ShutdownEnabled);

        // 只进不出等于骗人：再点一下必须真关掉。
        Find(feature, "Shutdown_Enabled").AsCheckBox().Toggle();
        Thread.Sleep(Settle);
        Assert.False(new ShellSettingsStore(shell.SettingsPath).Load().ShutdownEnabled);
    }

    [Fact]
    public void 关机_手动停止也关机能单独勾上()
    {
        using var shell = Shell.Launch();
        Window feature = OpenDragonCard(shell);

        Find(feature, "Shutdown_OnManualStop").AsCheckBox().Toggle();
        Thread.Sleep(Settle);

        Assert.True(new ShellSettingsStore(shell.SettingsPath).Load().ShutdownOnManualStop);
    }

    [Fact]
    public void 关机_秒数填错会说明白不吞掉()
    {
        using var shell = Shell.Launch();
        Window feature = OpenDragonCard(shell);

        CommitSeconds(feature, "abc");

        // 填错不许静默改值：得说清「还是原来那个」。
        string hint = Find(feature, "Shutdown_Hint").Name;
        Assert.Contains("整数", hint, StringComparison.Ordinal);
        Assert.Equal(
            ShutdownCountdown.DefaultSeconds,
            new ShellSettingsStore(shell.SettingsPath).Load().ShutdownSeconds);
    }

    [Fact]
    public void 关机_秒数越界会夹回并说明()
    {
        using var shell = Shell.Launch();
        Window feature = OpenDragonCard(shell);

        CommitSeconds(feature, "9999");

        Assert.Equal(
            ShutdownCountdown.MaxSeconds,
            new ShellSettingsStore(shell.SettingsPath).Load().ShutdownSeconds);
        Assert.Contains("9999", Find(feature, "Shutdown_Hint").Name, StringComparison.Ordinal);
    }
}
