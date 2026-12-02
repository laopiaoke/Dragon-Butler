using System;
using DragonButler.Core.M1;
using Xunit;

namespace DragonButler.Core.Tests;

/// <summary>
/// 「每天几点跑」这条算术。全是边界：跨天、刚过点、正好整点。
/// 这些要是靠人蹲一晚上验，一整天只能测一次；放在这里一秒钟全测完。
/// </summary>
public sealed class DailyScheduleTests
{
    private static DateTimeOffset At(int day, int hour, int minute, int second = 0)
        => new(2026, 12, day, hour, minute, second, TimeSpan.FromHours(8));

    [Fact]
    public void 没开定时_下一次是空()
    {
        var schedule = new DailySchedule(false, new TimeOnly(2, 0));
        Assert.Null(schedule.NextOccurrence(At(2, 10, 0)));
    }

    [Fact]
    public void 今天还没到点_下一次是今天()
    {
        var schedule = new DailySchedule(true, new TimeOnly(2, 0));
        DateTimeOffset? next = schedule.NextOccurrence(At(2, 1, 30));
        Assert.Equal(At(2, 2, 0), next);
    }

    [Fact]
    public void 今天已经过了点_下一次推到明天()
    {
        var schedule = new DailySchedule(true, new TimeOnly(2, 0));
        DateTimeOffset? next = schedule.NextOccurrence(At(2, 9, 0));
        Assert.Equal(At(3, 2, 0), next);
    }

    [Fact]
    public void 正好整点_算过了_推到明天()
    {
        // 这一条守的是「到点那一拍不许连开两趟」：整点那一瞬间不能既是今天又是明天。
        var schedule = new DailySchedule(true, new TimeOnly(2, 0));
        DateTimeOffset? next = schedule.NextOccurrence(At(2, 2, 0, 0));
        Assert.Equal(At(3, 2, 0), next);
    }

    [Fact]
    public void 跨年也要对()
    {
        var schedule = new DailySchedule(true, new TimeOnly(0, 5));
        var now = new DateTimeOffset(2026, 12, 31, 23, 50, 0, TimeSpan.FromHours(8));
        DateTimeOffset? next = schedule.NextOccurrence(now);
        Assert.Equal(new DateTimeOffset(2027, 1, 1, 0, 5, 0, TimeSpan.FromHours(8)), next);
    }

    [Theory]
    [InlineData("02:00", 2, 0)]
    [InlineData("2:00", 2, 0)]
    [InlineData("0200", 2, 0)]
    [InlineData("23:59", 23, 59)]
    [InlineData("00:00", 0, 0)]
    [InlineData(" 3:07 ", 3, 7)]
    [InlineData("3：07", 3, 7)]
    public void 认几种常见写法(string text, int hour, int minute)
    {
        Assert.True(DailySchedule.TryParse(text, out TimeOnly time), text);
        Assert.Equal(hour, time.Hour);
        Assert.Equal(minute, time.Minute);
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("25:00")]
    [InlineData("12:75")]
    [InlineData("abc")]
    [InlineData("12")]
    [InlineData("2400")]
    [InlineData("12:00:00")]
    public void 读不出来的不算数(string? text)
    {
        Assert.False(DailySchedule.TryParse(text, out _));
    }

    [Fact]
    public void 读不出来就退回默认值_不抛()
    {
        // 定时读错了会导致半夜不跑，这比"抛个异常让程序起不来"更糟。所以退回默认。
        TimeOnly time = DailySchedule.ParseOrDefault("乱七八糟");
        Assert.Equal(DailySchedule.DefaultTime, time);
    }

    [Fact]
    public void 写回设置用两位格式()
    {
        Assert.Equal("02:00", DailySchedule.Format(new TimeOnly(2, 0)));
        Assert.Equal("23:05", DailySchedule.Format(new TimeOnly(23, 5)));
    }

    [Fact]
    public void 下一次的说法要说得明白()
    {
        var schedule = new DailySchedule(true, new TimeOnly(2, 0));
        Assert.Equal("下一次：今天 02:00", schedule.DescribeNext(At(2, 1, 0)));
        Assert.Equal("下一次：明天 02:00", schedule.DescribeNext(At(2, 9, 0)));

        // 2 日 02:00:01 时今天那趟已经过了，下一次是 3 日 02:00 —— 还是「明天」。
        Assert.Equal("下一次：明天 02:00", schedule.DescribeNext(At(2, 2, 1)));

        // 隔两天以上才换写法，免得把「明天」写成「12 月 5 日」这种要心算的句子。
        Assert.Equal("定时已取消。", new DailySchedule(false, new TimeOnly(2, 0)).DescribeNext(At(2, 1, 0)));
    }

    [Fact]
    public void 到点了没有()
    {
        var schedule = new DailySchedule(true, new TimeOnly(2, 0));
        DateTimeOffset? next = schedule.NextOccurrence(At(2, 1, 0));   // 12/2 02:00

        Assert.False(schedule.IsDue(At(2, 1, 59), next));  // 差一分钟
        Assert.True(schedule.IsDue(At(2, 2, 0), next));    // 正好到点
        Assert.True(schedule.IsDue(At(2, 5, 0), next));    // 已经过点

        // 定时关掉之后即便时间对上了也不该跑。
        Assert.False(new DailySchedule(false, new TimeOnly(2, 0)).IsDue(At(2, 5, 0), next));
    }
}
