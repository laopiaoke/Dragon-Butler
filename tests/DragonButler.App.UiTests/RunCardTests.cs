using System;
using System.IO;
using System.Threading;
using DragonButler.Core;
using FlaUI.Core.AutomationElements;
using Xunit;

namespace DragonButler.App.UiTests;

/// <summary>
/// v2 / R1 的界面判据：一条龙那张卡上「看得懂 / 能停 / 卡住判据可改」三样东西都在。
///
/// <para>
/// 这里刻意<b>不</b>真的开 BetterGI——那是手工真机自测干的事。
/// 这一组守的是「控件在不在、写不写得进、落不落盘」，
/// 因为这些东西丢了以后，界面看上去还是好的，用户却再也停不下来。
/// </para>
/// </summary>
public sealed partial class ShellTests
{
    /// <summary>一条龙卡上必须有这几样，少一样就等于那件事没法做。</summary>
    private static readonly string[] DragonCardIds =
    {
        "Bgi_StateText",
        "Bgi_ElapsedText",
        "Bgi_PlanText",
        "Bgi_ThresholdText",
        "Bgi_Start",
        "Bgi_Stop",
    };

    [Fact]
    public void 一条龙卡_状态与停止都在()
    {
        using var shell = Shell.Launch();
        Click(shell.Launcher, "Launcher_Card_Dragon");
        Assert.True(shell.WaitForFeatureWindow(total: 1), "点一条龙卡之后没有出现功能窗");

        Window feature = shell.SingleFeatureWindow()!;
        Assert.Equal("一条龙", feature.Name);

        foreach (string id in DragonCardIds)
        {
            AutomationElement found = Find(feature, id);
            Assert.NotNull(found);
        }
    }

    [Fact]
    public void 一条龙卡_开跑之前说清还没开始()
    {
        using var shell = Shell.Launch();
        Click(shell.Launcher, "Launcher_Card_Dragon");
        Assert.True(shell.WaitForFeatureWindow(total: 1));

        Window feature = shell.SingleFeatureWindow()!;

        // 这两句是「用户没按之前就能核对」的话：状态是还没开始、耗时也还没开始算。
        // 少了它们，按下去之前屏幕上只有一排空行。
        Assert.Contains("还没开始", Find(feature, "Bgi_StateText").Name, StringComparison.Ordinal);
        Assert.Contains("还没开始", Find(feature, "Bgi_ElapsedText").Name, StringComparison.Ordinal);
    }

    [Fact]
    public void 一条龙卡_卡住判据写着看什么()
    {
        using var shell = Shell.Launch();
        Click(shell.Launcher, "Launcher_Card_Dragon");
        Assert.True(shell.WaitForFeatureWindow(total: 1));

        string text = Find(shell.SingleFeatureWindow()!, "Bgi_ThresholdText").Name;

        // 判据本身是「多久没动静」，不是「CPU 多低」——v1 用 CPU 做判据在这条链上永远不触发，
        // 界面上必须写清楚现在看的是什么，否则用户会以为程序压根没在盯。
        Assert.Contains("没有进展超过", text, StringComparison.Ordinal);
        Assert.Contains("不看 CPU", text, StringComparison.Ordinal);
    }

    [Fact]
    public void 设置页_卡住判据能改并且落盘()
    {
        using var shell = Shell.Launch();
        Click(shell.Launcher, "Launcher_Card_Settings");
        Assert.True(shell.WaitForFeatureWindow(total: 1), "点设置卡之后没有出现功能窗");

        Window feature = shell.SingleFeatureWindow()!;
        Assert.Equal("设置", feature.Name);

        TextBox box = Find(feature, "Settings_NoProgressMinutes").AsTextBox();
        Assert.Equal("10", box.Text);

        box.Text = "3";
        box.Focus();
        Thread.Sleep(Settle);

        // 换一张卡再回来，确认这一项真的写进了文件而不是只活在输入框里。
        Click(shell.Launcher, "Launcher_Card_About");
        Assert.True(shell.WaitForFeatureWindow(total: 1));
        Click(shell.Launcher, "Launcher_Card_Settings");
        Assert.True(shell.WaitForFeatureWindow(total: 1));

        ShellSettings onDisk = new ShellSettingsStore(shell.SettingsPath).Load();
        Assert.Equal(3, onDisk.NoProgressMinutes);
    }

    [Fact]
    public void 设置页_越界的手滑会被夹回范围()
    {
        using var shell = Shell.Launch();
        Click(shell.Launcher, "Launcher_Card_Settings");
        Assert.True(shell.WaitForFeatureWindow(total: 1));

        Window feature = shell.SingleFeatureWindow()!;
        TextBox box = Find(feature, "Settings_NoProgressMinutes").AsTextBox();

        box.Text = "0";
        box.Focus();
        Thread.Sleep(Settle);

        // 换一张卡再回来：合并提交挂在「失去焦点」上，光在框里改字不算数（这是输入框的本分）。
        // 换回来时框是按磁盘上的值重建的，所以这一步也顺带验了「界面上显示的是真实值」。
        Click(shell.Launcher, "Launcher_Card_About");
        Assert.True(shell.WaitForFeatureWindow(total: 1));
        Click(shell.Launcher, "Launcher_Card_Settings");
        Assert.True(shell.WaitForFeatureWindow(total: 1));

        // 0 会让判定每一拍都喊一次。夹回 1 之后界面上也必须是 1，不能只在后台改。
        ShellSettings onDisk = new ShellSettingsStore(shell.SettingsPath).Load();
        Assert.Equal(1, onDisk.NoProgressMinutes);
        Assert.Equal("1", Find(shell.SingleFeatureWindow()!, "Settings_NoProgressMinutes").AsTextBox().Text);
    }
}
