using System.Diagnostics;
using System.Threading;
using DragonButler.Core;
using FlaUI.Core.AutomationElements;
using Xunit;

namespace DragonButler.App.UiTests;

/// <summary>
/// 拖动行为的两条对照断言：效率模式下功能窗拖不走，经典模式下拖得走。
///
/// <para>
/// 单独成文件是因为 <c>ShellTests.cs</c> 已经顶到 20 KB 上限。它们问的是同一件事的两面，
/// 放在一起读才看得出「双模式」不是同一套行为的两个名字。
/// </para>
/// </summary>
public sealed partial class ShellTests
{
    /// <summary>
    /// v2 / E1-R 的核心验收：效率模式下那扇功能窗<b>拖不走</b>。
    ///
    /// <para>
    /// 早先的做法是「你挪了就以新位置为基准，之后从这儿跟」——拖过一次之后
    /// 缝变宽、顶端不再对齐，贴靠名存实亡，而用户看不出是自己弄的。
    /// 现在它属于启动器：被外力挪开就立刻按记下的偏移摆回去，并且它自己
    /// 还会再被叫回原位。
    /// </para>
    /// <para>
    /// 这里用 <c>SetWindowPos</c> 直接改位置，比模拟鼠标更狠——真拖动是系统
    /// 同步循环，测试驱动不了；而这条断言要的是「挪了之后程序的反应」，
    /// <c>LocationChanged</c> 一样会触发。
    /// </para>
    /// </summary>
    [Fact]
    public void 效率模式_功能窗拖不走()
    {
        using var shell = Shell.Launch(LauncherMode.Efficiency);
        Click(shell.Launcher, "Launcher_Card_Demo");
        Assert.True(shell.WaitForFeatureWindow(total: 1));
        Thread.Sleep(Settle);

        Window docked = shell.SingleFeatureWindow()!;
        var launcherBefore = shell.Launcher.BoundingRectangle;
        var before = docked.BoundingRectangle;

        shell.MoveFeatureBy(150, 90);
        Thread.Sleep(Settle + Settle);

        var after = docked.BoundingRectangle;

        // 3px 容差同经典那条：物理/逻辑像素换算取整。
        Assert.InRange(after.Left - before.Left, -3, 3);
        Assert.InRange(after.Top - before.Top, -3, 3);

        // 启动器也不能被反着带跑——「整体」的方向只有一处：拖启动器带动功能窗。
        var launcherAfter = shell.Launcher.BoundingRectangle;
        Assert.InRange(launcherAfter.Left - launcherBefore.Left, -3, 3);
        Assert.InRange(launcherAfter.Top - launcherBefore.Top, -3, 3);

        // 还得仍然贴着：不只是「没动」，而是「还在接缝上」。
        Assert.InRange(after.Left, launcherAfter.Right - 1, launcherAfter.Right + 1);
    }

    /// <summary>
    /// 对照组：同一次「把功能窗挪走」，经典模式下它就该老老实实待在挪到的地方。
    /// 两档对同一动作给出不同结果，「双模式」才是真的。
    /// </summary>
    [Fact]
    public void 经典模式_功能窗能单独拖()
    {
        using var shell = Shell.Launch(LauncherMode.Classic);
        Click(shell.Launcher, "Launcher_Card_Demo");
        Assert.True(shell.WaitForFeatureWindow(total: 1));
        Thread.Sleep(Settle);

        Window classic = shell.SingleFeatureWindow()!;
        var launcherBefore = shell.Launcher.BoundingRectangle;
        var before = classic.BoundingRectangle;

        shell.MoveFeatureBy(150, 90);
        Thread.Sleep(Settle + Settle);

        var after = classic.BoundingRectangle;

        Assert.InRange(after.Left - before.Left, 147, 153);
        Assert.InRange(after.Top - before.Top, 87, 93);

        var launcherAfter = shell.Launcher.BoundingRectangle;
        Assert.InRange(launcherAfter.Left - launcherBefore.Left, -3, 3);
        Assert.InRange(launcherAfter.Top - launcherBefore.Top, -3, 3);
    }
}
