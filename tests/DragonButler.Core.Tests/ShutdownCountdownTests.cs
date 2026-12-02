using System;
using DragonButler.Core.M1;
using Xunit;

namespace DragonButler.Core.Tests;

/// <summary>
/// 关机倒计时的算术。这一层不碰系统，只回答「该不该关、还剩几秒、能不能取消」。
///
/// <para>
/// 真去关机的动作在 App 层，所以这里的每一条都能在 CI 里反复跑，
/// 不会把跑测试的机器关掉。
/// </para>
/// </summary>
public sealed class ShutdownCountdownTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 2, 22, 0, 0, TimeSpan.FromHours(8));

    [Fact]
    public void 没开开关就不该关()
    {
        Assert.False(ShutdownCountdown.ShouldArm(RunPhase.Succeeded, enabled: false, onManualStop: true));
        Assert.False(ShutdownCountdown.ShouldArm(RunPhase.Failed, enabled: false, onManualStop: true));
        Assert.False(ShutdownCountdown.ShouldArm(RunPhase.Stopped, enabled: false, onManualStop: true));
    }

    [Fact]
    public void 跑完了要关()
        => Assert.True(ShutdownCountdown.ShouldArm(RunPhase.Succeeded, enabled: true, onManualStop: false));

    [Fact]
    public void 失败了也要关()
        => Assert.True(ShutdownCountdown.ShouldArm(RunPhase.Failed, enabled: true, onManualStop: false));

    [Fact]
    public void 手动停下默认不关()
        => Assert.False(ShutdownCountdown.ShouldArm(RunPhase.Stopped, enabled: true, onManualStop: false));

    [Fact]
    public void 手动停下勾了才关()
        => Assert.True(ShutdownCountdown.ShouldArm(RunPhase.Stopped, enabled: true, onManualStop: true));

    [Theory]
    [InlineData(RunPhase.Idle)]
    [InlineData(RunPhase.Launching)]
    [InlineData(RunPhase.Running)]
    [InlineData(RunPhase.WaitingAfterExit)]
    [InlineData(RunPhase.NoProgress)]
    public void 还没结束的不该关(RunPhase phase)
        => Assert.False(ShutdownCountdown.ShouldArm(phase, enabled: true, onManualStop: true));

    [Fact]
    public void 结束方式翻译得对()
    {
        Assert.Equal(RunEndKind.Succeeded, ShutdownCountdown.KindOf(RunPhase.Succeeded));
        Assert.Equal(RunEndKind.Failed, ShutdownCountdown.KindOf(RunPhase.Failed));
        Assert.Equal(RunEndKind.Stopped, ShutdownCountdown.KindOf(RunPhase.Stopped));
        Assert.Equal(RunEndKind.Unknown, ShutdownCountdown.KindOf(RunPhase.Running));
    }

    [Fact]
    public void 三种结束都有人话()
    {
        Assert.Equal("一条龙跑完了", ShutdownCountdown.DescribeKind(RunEndKind.Succeeded));
        Assert.Equal("一条龙失败了", ShutdownCountdown.DescribeKind(RunEndKind.Failed));
        Assert.Equal("你手动停下了这一趟", ShutdownCountdown.DescribeKind(RunEndKind.Stopped));
    }

    [Fact]
    public void 默认反悔时间是六十秒()
        => Assert.Equal(60, ShutdownCountdown.DefaultSeconds);

    [Theory]
    [InlineData(0, 1)]
    [InlineData(-5, 1)]
    [InlineData(1, 1)]
    [InlineData(60, 60)]
    [InlineData(600, 600)]
    [InlineData(601, 600)]
    [InlineData(99999, 600)]
    public void 秒数会被夹进合法范围(int input, int expected)
        => Assert.Equal(expected, ShutdownCountdown.ClampSeconds(input));

    [Fact]
    public void 武装之后开始倒数()
    {
        var cd = new ShutdownCountdown();
        Assert.True(cd.Arm(RunEndKind.Succeeded, "一条龙和配置组任务结束", T0));
        Assert.True(cd.IsActive);
        Assert.Equal(60, cd.RemainingSeconds(T0));
        Assert.Equal(59, cd.RemainingSeconds(T0.AddSeconds(1)));
        Assert.Equal(1, cd.RemainingSeconds(T0.AddSeconds(59.5)));
    }

    [Fact]
    public void 倒数到零之前不算到点()
    {
        var cd = new ShutdownCountdown();
        cd.Arm(RunEndKind.Failed, "退出码 9", T0, 10);

        Assert.False(cd.IsDue(T0.AddSeconds(9)));
        Assert.True(cd.IsDue(T0.AddSeconds(10)));
        Assert.Equal(0, cd.RemainingSeconds(T0.AddSeconds(11)));
    }

    [Fact]
    public void 到点只成功一次()
    {
        var cd = new ShutdownCountdown();
        cd.Arm(RunEndKind.Succeeded, "跑完了", T0, 5);

        Assert.True(cd.TryFire(T0.AddSeconds(5)));
        Assert.True(cd.HasFired);
        Assert.False(cd.IsActive);

        // 第二拍不能再来一次：轮询是半秒一次，不做幂等会发一串关机命令。
        Assert.False(cd.TryFire(T0.AddSeconds(6)));
    }

    [Fact]
    public void 没到点不触发()
    {
        var cd = new ShutdownCountdown();
        cd.Arm(RunEndKind.Succeeded, "跑完了", T0, 60);

        Assert.False(cd.TryFire(T0.AddSeconds(59)));
        Assert.False(cd.HasFired);
        Assert.True(cd.IsActive);
    }

    [Fact]
    public void 取消之后不再倒也不触发()
    {
        var cd = new ShutdownCountdown();
        cd.Arm(RunEndKind.Succeeded, "跑完了", T0, 60);

        Assert.True(cd.Cancel());
        Assert.False(cd.IsActive);
        Assert.False(cd.TryFire(T0.AddSeconds(120)));
        Assert.False(cd.HasFired);
    }

    [Fact]
    public void 没在倒数时取消返回false()
    {
        var cd = new ShutdownCountdown();
        Assert.False(cd.Cancel());
        Assert.False(cd.TryFire(T0));
    }

    [Fact]
    public void 已经在倒数时再武装不覆盖()
    {
        var cd = new ShutdownCountdown();
        Assert.True(cd.Arm(RunEndKind.Succeeded, "第一趟", T0, 60));

        // 覆盖会让秒数突然从 30 跳回 60，看起来像在耍赖。
        Assert.False(cd.Arm(RunEndKind.Failed, "第二趟", T0.AddSeconds(30), 60));
        Assert.Equal(RunEndKind.Succeeded, cd.Kind);
        Assert.Equal("第一趟", cd.Reason);
        Assert.Equal(T0.AddSeconds(60), cd.Deadline);
    }

    [Fact]
    public void 取消之后可以重新武装()
    {
        var cd = new ShutdownCountdown();
        cd.Arm(RunEndKind.Succeeded, "第一趟", T0, 60);
        cd.Cancel();

        Assert.True(cd.Arm(RunEndKind.Failed, "第二趟", T0.AddSeconds(10), 30));
        Assert.Equal(RunEndKind.Failed, cd.Kind);
        Assert.Equal(30, cd.RemainingSeconds(T0.AddSeconds(10)));
    }

    [Fact]
    public void 原因和类型都留得住()
    {
        var cd = new ShutdownCountdown();
        cd.Arm(RunEndKind.Failed, "进程异常退出，退出码 9", T0, 60);

        Assert.Equal(RunEndKind.Failed, cd.Kind);
        Assert.Equal("进程异常退出，退出码 9", cd.Reason);
        Assert.Equal(T0.AddSeconds(60), cd.Deadline);
    }
}
