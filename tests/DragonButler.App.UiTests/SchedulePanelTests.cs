using System;
using System.Threading;
using DragonButler.Core.M2;
using DragonButler.Core;
using DragonButler.Core.M1;
using FlaUI.Core.AutomationElements;
using Xunit;

namespace DragonButler.App.UiTests;

/// <summary>
/// v2 / R2 的界面判据：定时那块东西设得进、看得见、取消得掉、填错会说话。
///
/// <para>
/// 这里不等到点真开跑——那要一分钟，真机自测里走。这一组守的是「控件在不在、
/// 值落不落盘、看不懂的时候说不说明白」，因为这些东西坏了以后界面看着还是好的。
/// </para>
/// </summary>
public sealed partial class ShellTests
{
    /// <summary>定时那一块上必须有这几样，少一样就等于那件事没法做。</summary>
    private static readonly string[] ScheduleIds =
    {
        "Schedule_TimeBox",
        "Schedule_Save",
        "Schedule_Cancel",
        "Schedule_NextText",
        "Schedule_HintText",
        "Schedule_LimitsText",
        "Schedule_LogSummary",
    };

    [Fact]
    public void 定时_那几样东西都在界面上()
    {
        using var shell = Shell.Launch();
        Click(shell.Launcher, "Launcher_Card_Dragon");
        Assert.True(shell.WaitForFeatureWindow(total: 1), "点一条龙卡之后没有出现功能窗");

        Window feature = shell.SingleFeatureWindow()!;
        foreach (string id in ScheduleIds)
        {
            Assert.NotNull(Find(feature, id));
        }
    }

    [Fact]
    public void 定时_两句限制写在界面上不藏起来()
    {
        using var shell = Shell.Launch();
        Click(shell.Launcher, "Launcher_Card_Dragon");
        Assert.True(shell.WaitForFeatureWindow(total: 1));

        string text = Find(shell.SingleFeatureWindow()!, "Schedule_LimitsText").Name;

        // 这两条限制是任务书点名必须让用户看得见的：关机/睡眠不跑、程序得开着。
        // 写进说明书等于没写——出事的时候没人会去翻说明书。
        Assert.Contains("关机", text, StringComparison.Ordinal);
        Assert.Contains("睡眠", text, StringComparison.Ordinal);
        Assert.Contains("管家开着", text, StringComparison.Ordinal);
    }

    [Fact]
    public void 定时_设了之后关掉窗口再打开还在()
    {
        using var shell = Shell.Launch();
        Click(shell.Launcher, "Launcher_Card_Dragon");
        Assert.True(shell.WaitForFeatureWindow(total: 1));

        TextBox box = Find(shell.SingleFeatureWindow()!, "Schedule_TimeBox").AsTextBox();
        box.Text = "03:07";
        box.Focus();
        Thread.Sleep(Settle);
        Click(shell.SingleFeatureWindow()!, "Schedule_Save");
        Thread.Sleep(Settle);

        // 关掉功能窗、从启动器重新点开：时间和「下一次」都得还在。
        Click(shell.Launcher, "Launcher_Card_About");
        Assert.True(shell.WaitForFeatureWindow(total: 1));
        Click(shell.Launcher, "Launcher_Card_Dragon");
        Assert.True(shell.WaitForFeatureWindow(total: 1));

        Window feature = shell.SingleFeatureWindow()!;
        Assert.Equal("03:07", Find(feature, "Schedule_TimeBox").AsTextBox().Text);
        Assert.Contains("03:07", Find(feature, "Schedule_NextText").Name, StringComparison.Ordinal);

        // 磁盘上也得是这一份，不能只活在界面上。
        ShellSettings onDisk = new ShellSettingsStore(shell.SettingsPath).Load();
        Assert.True(onDisk.ScheduleEnabled);
        Assert.Equal("03:07", onDisk.ScheduleTime);

        // v2 / M2：界面上那一份和规则里那一份必须是同一个值。定时这一环现在走规则
        // 引擎，所以「保存成功」得同时体现在 Rules 里，而不只是老字段。
        // v2 / M2-2：规则表里另有一条「一条龙跑完就关机」，所以按 Id 取而不是 Assert.Single。
        RuleDefinition daily = Assert.Single(onDisk.Rules, r => r.Id == RuleSeed.DailyRunId);
        Assert.True(daily.Enabled);
        Assert.Equal(RuleTriggerKind.AtTime, daily.Trigger.Kind);
        Assert.Equal("03:07", daily.Trigger.Time);
    }

    [Fact]
    public void 定时_取消之后说清楚而且时间还在()
    {
        using var shell = Shell.Launch();
        Click(shell.Launcher, "Launcher_Card_Dragon");
        Assert.True(shell.WaitForFeatureWindow(total: 1));

        Window feature = shell.SingleFeatureWindow()!;
        TextBox box = Find(feature, "Schedule_TimeBox").AsTextBox();
        box.Text = "04:15";
        box.Focus();
        Thread.Sleep(Settle);
        Click(feature, "Schedule_Save");
        Thread.Sleep(Settle);

        Click(feature, "Schedule_Cancel");
        Thread.Sleep(Settle);

        // 「取消」不是清空：填的时间留着，用户下次想开回去不用重输。
        Assert.Equal("定时已取消。", Find(feature, "Schedule_NextText").Name);
        Assert.Equal("04:15", Find(feature, "Schedule_TimeBox").AsTextBox().Text);

        ShellSettings onDisk = new ShellSettingsStore(shell.SettingsPath).Load();
        Assert.False(onDisk.ScheduleEnabled);
        Assert.Equal("04:15", onDisk.ScheduleTime);

        // 取消只是把开关关掉，规则这条还在、时间也还留着。
        RuleDefinition daily = Assert.Single(onDisk.Rules, r => r.Id == RuleSeed.DailyRunId);
        Assert.False(daily.Enabled);
        Assert.Equal("04:15", daily.Trigger.Time);
    }

    [Fact]
    public void 定时_填错时间会说明白不吞掉()
    {
        using var shell = Shell.Launch();
        Click(shell.Launcher, "Launcher_Card_Dragon");
        Assert.True(shell.WaitForFeatureWindow(total: 1));

        Window feature = shell.SingleFeatureWindow()!;
        TextBox box = Find(feature, "Schedule_TimeBox").AsTextBox();
        box.Text = "25:99";
        box.Focus();
        Thread.Sleep(Settle);
        Click(feature, "Schedule_Save");
        Thread.Sleep(Settle);

        string hint = Find(feature, "Schedule_HintText").Name;
        Assert.Contains("02:00", hint, StringComparison.Ordinal);
        Assert.Contains("原来那个点", hint, StringComparison.Ordinal);

        // 填错的时候不许把硬盘上的好值改坏。
        ShellSettings onDisk = new ShellSettingsStore(shell.SettingsPath).Load();
        Assert.NotEqual("25:99", onDisk.ScheduleTime);
    }
}
