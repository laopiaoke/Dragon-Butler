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

    /// <summary>
    /// v2 / R3-B+：经典模式下把同一张卡点第二次，内容必须真的换进那扇窗。
    ///
    /// <para>
    /// 这条守住的是一个真机上撞到的 bug：第二次点卡会重新拼一份面板，并把刷新委托
    /// 挂在新控件上；如果窗口管理器只把旧窗提到前面，新面板就被丢掉，屏幕那份绑的是
    /// 上一批委托。表现是后台真的在跑、界面一直写「还没开始」，而且怎么点都刷不回来。
    /// </para>
    ///
    /// <para>
    /// 判据用 UIA 的 RuntimeId：同一份控件重建之后 id 必然会变。查文案不够——
    /// 重开时那些文案本来就一样，改了反而看不出来。
    /// </para>
    /// </summary>

    /// <summary>UIA 的 RuntimeId 拼成字符串：控件重建之后它一定会变，比文案可靠。</summary>
    private static string RuntimeKey(AutomationElement element)
        => string.Join(".", element.Properties.RuntimeId.Value);

    [Fact]
    public void 经典模式_同一张卡点第二次_内容真的换进去()
    {
        using var shell = Shell.Launch(LauncherMode.Classic);
        Click(shell.Launcher, "Launcher_Card_Dragon");
        Assert.True(shell.WaitForFeatureWindow(total: 1), "点一条龙卡之后没有出现功能窗");

        string first = RuntimeKey(Find(shell.SingleFeatureWindow()!, "Bgi_StateText"));

        // 再点一次同一张卡：窗口数量不该变，但里面的控件必须换新。
        //
        // 这里必须「等到变化为止」，不能点完立刻读：UIA 的 Invoke 只是把点击投给 UI 线程，
        // 读的时候那一拍可能还没处理完——单跑常常正好来得及，和别的用例混着跑就不一定了。
        // 实测混跑时这条会偶发红，而产品其实是对的。
        Click(shell.Launcher, "Launcher_Card_Dragon");
        Assert.True(shell.WaitForFeatureWindow(total: 1), "第二次点卡不该再开一扇窗");

        string second = first;
        bool swapped = WaitUntil(
            () =>
            {
                AutomationElement? now = FindOrNull(shell.SingleFeatureWindow()!, "Bgi_StateText");
                if (now is null) return false;
                second = RuntimeKey(now);
                return second != first;
            },
            TimeSpan.FromSeconds(8));

        Assert.True(swapped, $"第二次点卡之后窗里的内容没有换新（一直是 {first}）");
    }
}