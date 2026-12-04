using System.IO;
using System.Threading;
using DragonButler.Core;
using FlaUI.Core.AutomationElements;
using Xunit;

namespace DragonButler.App.UiTests;

/// <summary>
/// 「开机后自动打开管家」这套断言。
///
/// <para>
/// 这里只验界面上看得见的那一半：开关在不在、默认是不是关的、勾上之后
/// 磁盘上是不是真记下来了、限制那句话有没有写出来。真正的注册表读写在
/// <c>AutoStart</c> 里，测试进程带着 <c>DRAGONBUTLER_AUTOSTART_OFF</c> 跑，
/// 那条路在自动化里是空操作——**注册表有没有真被改，只能靠真机重启验**。
/// </para>
/// </summary>
public sealed partial class ShellTests
{
    private static readonly string[] AutoStartIds =
    {
        "AutoStart_Enabled",
        "AutoStart_Hint",
        "AutoStart_Limits",
    };

    [Fact]
    public void 自启_设置窗里有这一块()
    {
        using Shell shell = Shell.Launch();
        Click(shell.Launcher, "Launcher_Card_Settings");
        Assert.True(shell.WaitForFeatureWindow(1));
        Window feature = shell.SingleFeatureWindow()!;

        foreach (string id in AutoStartIds)
        {
            Assert.NotNull(Find(feature, id));
        }
    }

    [Fact]
    public void 自启_默认是关的()
    {
        using Shell shell = Shell.Launch();
        Click(shell.Launcher, "Launcher_Card_Settings");
        Assert.True(shell.WaitForFeatureWindow(1));
        Window feature = shell.SingleFeatureWindow()!;

        AutomationElement toggle = Find(feature, "AutoStart_Enabled");
        Assert.False(toggle.Patterns.Toggle.Pattern.ToggleState.Value == FlaUI.Core.Definitions.ToggleState.On);

        Assert.False(new ShellSettingsStore(shell.SettingsPath).Load().AutoStartEnabled);
    }

    [Fact]
    public void 自启_打开开关会落盘_再关回去也落盘()
    {
        using Shell shell = Shell.Launch();
        Click(shell.Launcher, "Launcher_Card_Settings");
        Assert.True(shell.WaitForFeatureWindow(1));
        Window feature = shell.SingleFeatureWindow()!;

        var store = new ShellSettingsStore(shell.SettingsPath);

        Click(feature, "AutoStart_Enabled");
        Thread.Sleep(Settle);
        Assert.True(store.Load().AutoStartEnabled);

        Click(feature, "AutoStart_Enabled");
        Thread.Sleep(Settle);
        Assert.False(store.Load().AutoStartEnabled);
    }

    [Fact]
    public void 自启_两条限制写在界面上不藏起来()
    {
        using Shell shell = Shell.Launch();
        Click(shell.Launcher, "Launcher_Card_Settings");
        Assert.True(shell.WaitForFeatureWindow(1));
        Window feature = shell.SingleFeatureWindow()!;

        string limits = Find(feature, "AutoStart_Limits").Name ?? "";

        // 「开机要输密码得先输完」这句是任务书点名要求的，不许只写在说明书里。
        Assert.Contains("密码", limits);
        Assert.Contains("登录", limits);

        // 红线也要写在用户看得见的地方：它只开窗，不跑一条龙、不关机。
        Assert.Contains("不会自己开始跑", limits);
        Assert.Contains("不会自己关机", limits);
    }

    [Fact]
    public void 自启_改完之后的说法是立刻生效而不是下次启动()
    {
        using Shell shell = Shell.Launch();
        Click(shell.Launcher, "Launcher_Card_Settings");
        Assert.True(shell.WaitForFeatureWindow(1));
        Window feature = shell.SingleFeatureWindow()!;

        Click(feature, "AutoStart_Enabled");
        Thread.Sleep(Settle);

        string hint = Find(feature, "AutoStart_Hint").Name ?? "";
        Assert.Contains("登录 Windows 就会自己打开", hint);
    }

    [Fact]
    public void 自启_打开设置窗这个只读动作不许改注册表()
    {
        // 真机撞到过：repaint 里给 IsChecked 赋值会触发 Checked → Apply → 重写注册表，
        // 于是「打开设置窗看看」变成了「悄悄把我自己的路径登记进去」，
        // 那条「设置里开着但系统里没登记上」的红字反而永远显示不出来。
        //
        // 测试环境里自启被 DRAGONBUTLER_AUTOSTART_OFF 关掉、注册表根本不碰，
        // 所以这里只能查源码里那道闸门在不在——它是这条行为的唯一保证。
        string source = ReadAppSource(@"src/DragonButler.App/M1/AutoStartPanel.cs");

        Assert.Contains("if (painting) return;", source);
        Assert.Contains("painting = true;", source);
        Assert.Contains("finally { painting = false; }", source);

        // 顺序也要对：闸门必须在方法第一句，晚一步就已经改了设置。
        int guard = source.IndexOf("if (painting) return;", StringComparison.Ordinal);
        int wanted = source.IndexOf("bool wanted = toggle.IsChecked == true;", StringComparison.Ordinal);
        Assert.True(guard > 0 && wanted > guard, "闸门必须挡在读取开关状态之前");
    }

    private static string ReadAppSource(string relative)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            string candidate = Path.Combine(dir.FullName, relative);
            if (File.Exists(candidate)) return File.ReadAllText(candidate);
            dir = dir.Parent;
        }
        throw new FileNotFoundException("从 " + AppContext.BaseDirectory + " 往上找不到 " + relative);
    }
}
