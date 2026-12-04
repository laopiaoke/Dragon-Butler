using System;
using System.Threading;
using DragonButler.Core;
using FlaUI.Core.AutomationElements;
using Xunit;

namespace DragonButler.App.UiTests;

/// <summary>
/// v2 / R4 的界面判据：静音那块设得进、看得见、默认安全、留痕说人话。
///
/// <para>
/// 这一组<b>绝不</b>点「开始跑」——真去静音会把跑测试这台机器的声音关掉，
/// 一条测试跑一半崩了还会留下静音状态。这里守的是：
/// 出厂默认开着、勾了会落盘、限制写在界面上、没在静音时横条藏着。
/// 真静音那条链在真机自测里做，证据写进交付报告。
/// </para>
/// </summary>
public sealed partial class ShellTests
{
    /// <summary>
    /// 静音那一块上平时就该在的几样。
    ///
    /// <para>
    /// <c>Mute_ActiveText</c> 不在这张表里：它平时是 <c>Visibility.Collapsed</c>，
    /// UIA 树里根本没有它——那正是「没静音就别挂个横条」的表现，单独一条守。
    /// </para>
    /// </summary>
    private static readonly string[] MuteIds =
    {
        "Mute_Enabled",
        "Mute_Hint",
        "Mute_Limits",
        "Mute_LastNote",
    };

    [Fact]
    public void 静音_那几样东西都在界面上()
    {
        using var shell = Shell.Launch();
        Window feature = OpenDragonCard(shell);

        foreach (string id in MuteIds)
        {
            Assert.NotNull(Find(feature, id));
        }
    }

    [Fact]
    public void 静音_没在静音时横条藏着()
    {
        using var shell = Shell.Launch();
        Window feature = OpenDragonCard(shell);

        // 藏着的元素 UIA 查不到 —— 「查不到」就是期望值。
        // 反过来：横条要是常驻，用户一进来就看见「正在静音」，会去调音量然后发现调不动。
        Assert.Null(FindOrNull(feature, "Mute_ActiveText"));
    }

    [Fact]
    public void 静音_默认是开的()
    {
        using var shell = Shell.Launch();
        Window feature = OpenDragonCard(shell);

        // 与关机、自启不同：那两样会改变电脑的去向，出厂必须关着。
        // 静音只动一个随时能拨回来的东西，而且正是用户提的需求，出厂开着才符合预期。
        Assert.True(Find(feature, "Mute_Enabled").AsCheckBox().IsChecked == true);
        Assert.True(new ShellSettingsStore(shell.SettingsPath).Load().MuteEnabled);
    }

    [Fact]
    public void 静音_关掉会落盘而且能再打开()
    {
        using var shell = Shell.Launch();
        Window feature = OpenDragonCard(shell);

        Find(feature, "Mute_Enabled").AsCheckBox().Toggle();
        Thread.Sleep(Settle);
        Assert.False(new ShellSettingsStore(shell.SettingsPath).Load().MuteEnabled);

        // 只进不出等于骗人：再点一下必须真打开。
        Find(feature, "Mute_Enabled").AsCheckBox().Toggle();
        Thread.Sleep(Settle);
        Assert.True(new ShellSettingsStore(shell.SettingsPath).Load().MuteEnabled);
    }

    [Fact]
    public void 静音_恢复的是开跑前那档而不是一律取消静音()
    {
        using var shell = Shell.Launch();
        Window feature = OpenDragonCard(shell);

        // 这条文案是这一档最容易做错的地方，必须当面说清，不能藏在说明书里。
        // 说「一律取消静音」才是错的那一半：用户本来静着音，替他打开就是替用户做决定。
        string hint = Find(feature, "Mute_Hint").Name;
        Assert.Contains("开跑前", hint, StringComparison.Ordinal);
        Assert.Contains("恢复", hint, StringComparison.Ordinal);
    }

    [Fact]
    public void 静音_边界写在界面上不藏起来()
    {
        using var shell = Shell.Launch();
        Window feature = OpenDragonCard(shell);

        string limits = Find(feature, "Mute_Limits").Name;

        // 三件事必须让用户看得见：
        // ① 静的是整台电脑，不只是游戏；
        // ② 程序被强行结束时有人替他恢复；
        // ③ 恢复失败会说出来，不是静默留着静音。
        Assert.Contains("整台电脑", limits, StringComparison.Ordinal);
        Assert.Contains("强行结束", limits, StringComparison.Ordinal);
        Assert.Contains("恢复失败", limits, StringComparison.Ordinal);
    }

    [Fact]
    public void 静音_还没跑过时留痕说还没动过()
    {
        using var shell = Shell.Launch();
        Window feature = OpenDragonCard(shell);

        string note = Find(feature, "Mute_LastNote").Name;
        Assert.Contains("还没", note, StringComparison.Ordinal);
    }
}
