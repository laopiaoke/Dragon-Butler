using System;
using DragonButler.Core.M1;
using Xunit;

namespace DragonButler.Core.Tests;

/// <summary>
/// 定时的表：什么时候该响、响完怎么排下一次、忙的时候跳过。
///
/// <para>
/// 这一组守的是「到点那一刻正好在跑」这种极端情况——靠人蹲一晚上验不出来，
/// 靠这里的 <c>busy=true</c> 一秒钟就能验。
/// </para>
/// </summary>
public sealed class ScheduleClockTests
{
    private static DateTimeOffset At(int hour, int minute, int second = 0)
        => new(2026, 12, 2, hour, minute, second, TimeSpan.FromHours(8));

    private static readonly DailySchedule TwoAm = new(true, new TimeOnly(2, 0));

    [Fact]
    public void 没排过_第一拍只排期不响()
    {
        var clock = new ScheduleClock();
        Assert.Equal(ScheduleOutcome.Idle, clock.Check(TwoAm, At(1, 0), busy: false));
        Assert.Equal(At(2, 0), clock.NextAt);
    }

    [Fact]
    public void 没到点不响()
    {
        var clock = new ScheduleClock();
        clock.Reset(TwoAm, At(1, 0));
        Assert.Equal(ScheduleOutcome.Idle, clock.Check(TwoAm, At(1, 59, 59), busy: false));
    }

    [Fact]
    public void 到点响一次_下一次推到明天()
    {
        var clock = new ScheduleClock();
        clock.Reset(TwoAm, At(1, 0));

        Assert.Equal(ScheduleOutcome.Fire, clock.Check(TwoAm, At(2, 0), busy: false));
        Assert.Equal(At(2, 0).AddDays(1), clock.NextAt);
    }

    [Fact]
    public void 响过之后同一分钟内不再响()
    {
        // 这一条很重要：表每周期的探一次，如果不把下一次推走，会在同一分钟里连开好几趟。
        var clock = new ScheduleClock();
        clock.Reset(TwoAm, At(1, 0));
        Assert.Equal(ScheduleOutcome.Fire, clock.Check(TwoAm, At(2, 0), busy: false));

        Assert.Equal(ScheduleOutcome.Idle, clock.Check(TwoAm, At(2, 0, 1), busy: false));
        Assert.Equal(ScheduleOutcome.Idle, clock.Check(TwoAm, At(2, 0, 30), busy: false));
    }

    [Fact]
    public void 上一趟还在跑_这一轮跳过_下一次照常()
    {
        var clock = new ScheduleClock();
        clock.Reset(TwoAm, At(1, 0));

        Assert.Equal(ScheduleOutcome.SkippedBusy, clock.Check(TwoAm, At(2, 0), busy: true));
        Assert.Equal(At(2, 0).AddDays(1), clock.NextAt);

        // 跳过这一轮，明天到点仍然要响。
        Assert.Equal(ScheduleOutcome.Fire, clock.Check(TwoAm, At(2, 0).AddDays(1), busy: false));
    }

    [Fact]
    public void 取消之后不再响()
    {
        var clock = new ScheduleClock();
        clock.Reset(TwoAm, At(1, 0));
        clock.Clear();

        Assert.Null(clock.NextAt);
        Assert.Equal(ScheduleOutcome.Idle, clock.Check(TwoAm, At(2, 0), busy: false));
    }

    [Fact]
    public void 定时关掉_表跟着清空()
    {
        var clock = new ScheduleClock();
        clock.Reset(TwoAm, At(1, 0));
        Assert.NotNull(clock.NextAt);

        var off = new DailySchedule(false, new TimeOnly(2, 0));
        Assert.Equal(ScheduleOutcome.Idle, clock.Check(off, At(2, 0), busy: false));
        Assert.Null(clock.NextAt);
    }

    [Fact]
    public void 改时间之后按新的时间算()
    {
        var clock = new ScheduleClock();
        clock.Reset(TwoAm, At(1, 0));

        var threeAm = new DailySchedule(true, new TimeOnly(3, 0));
        clock.Reset(threeAm, At(1, 0));
        Assert.Equal(At(3, 0), clock.NextAt);

        Assert.Equal(ScheduleOutcome.Idle, clock.Check(threeAm, At(2, 0), busy: false));
        Assert.Equal(ScheduleOutcome.Fire, clock.Check(threeAm, At(3, 0), busy: false));
    }
}
