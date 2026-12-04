using DragonButler.Core.M1;
using Xunit;

namespace DragonButler.Core.Tests;

/// <summary>
/// 静音这一档的规矩。
///
/// <para>
/// 这里测的是「怎么恢复」，不是「怎么静音」——真去改系统音量的测试跑一遍
/// 就会把测试机的音量搅乱，而且并行跑的时候会互相打架。真机那部分靠自检脚本。
/// </para>
/// </summary>
public sealed class MuteRulesTests
{
    /// <summary>开关关着就不该静音。</summary>
    [Fact]
    public void 开关关着不静音()
    {
        Assert.False(MuteRules.ShouldMute(false));
    }

    /// <summary>开关开着就该静音。</summary>
    [Fact]
    public void 开关开着就静音()
    {
        Assert.True(MuteRules.ShouldMute(true));
    }

    /// <summary>
    /// 开跑前本来静着音：结束之后仍然静音。
    ///
    /// <para>
    /// 这是这一档最容易做错的一条。顺手「一律取消静音」等于替用户做决定——
    /// 他本来就静着音，凭什么我们替他打开。
    /// </para>
    /// </summary>
    [Fact]
    public void 开跑前是静音_结束时保持静音()
    {
        var before = new MuteSnapshot { Muted = true, Volume = 0.4f };
        Assert.Equal(RestoreAction.KeepMuted, MuteRules.Plan(before));
    }

    /// <summary>开跑前有声音、也拿到了音量：连音量一起摆回去。</summary>
    [Fact]
    public void 开跑前有声音且知道音量_连音量一起恢复()
    {
        var before = new MuteSnapshot { Muted = false, Volume = 0.35f };
        Assert.Equal(RestoreAction.UnmuteAndRestoreVolume, MuteRules.Plan(before));
    }

    /// <summary>开跑前有声音但拿不到音量：只取消静音，音量不去猜。</summary>
    [Fact]
    public void 开跑前有声音但音量未知_只取消静音()
    {
        var before = new MuteSnapshot { Muted = false };
        Assert.False(before.HasVolume);
        Assert.Equal(RestoreAction.UnmuteOnly, MuteRules.Plan(before));
    }

    /// <summary>哨兵值是负数，不能被当成「音量 0%」。</summary>
    [Fact]
    public void 未知音量不是零()
    {
        var before = new MuteSnapshot { Muted = false };
        Assert.Equal(MuteSnapshot.UnknownVolume, before.Volume);
        Assert.Equal(-1, before.Percent);
        Assert.Equal("音量未知", before.Describe());
    }

    /// <summary>百分比是四舍五入到整数，不是截断。</summary>
    [Theory]
    [InlineData(0.354f, 35)]
    [InlineData(0.355f, 36)]
    [InlineData(1.0f, 100)]
    [InlineData(0.0f, 0)]
    public void 百分比按四舍五入(float volume, int expected)
    {
        var before = new MuteSnapshot { Muted = false, Volume = volume };
        Assert.Equal(expected, before.Percent);
    }

    /// <summary>静着音的时候，说话就直说「静音」，不要顺手报一个百分比。</summary>
    [Fact]
    public void 静音时描述只说静音()
    {
        var before = new MuteSnapshot { Muted = true, Volume = 0.5f };
        Assert.Equal("静音", before.Describe());
    }

    /// <summary>静音那一刻写的留痕，得说清「开跑前是什么样」。</summary>
    [Fact]
    public void 静音留痕写明开跑前是什么样()
    {
        var before = new MuteSnapshot { Muted = false, Volume = 0.35f };
        Assert.Contains("35%", before.DescribeMuted(), System.StringComparison.Ordinal);
        Assert.Contains("已静音", before.DescribeMuted(), System.StringComparison.Ordinal);
    }

    /// <summary>恢复时如果是「本来静音」，留痕要说明是我们保持了，而不是我们没管。</summary>
    [Fact]
    public void 保持静音的留痕说得清楚()
    {
        var before = new MuteSnapshot { Muted = true };
        string line = before.DescribeRestored();
        Assert.Contains("本来就是静音", line, System.StringComparison.Ordinal);
        Assert.Contains("保持静音", line, System.StringComparison.Ordinal);
    }

    /// <summary>四种结束方式各有各的说法，不能混成一句「这一趟结束了」。</summary>
    [Theory]
    [InlineData(RunPhase.Succeeded, "跑完")]
    [InlineData(RunPhase.Failed, "失败")]
    [InlineData(RunPhase.Stopped, "手动停")]
    [InlineData(RunPhase.NoProgress, "卡住")]
    public void 结束原因说得出来(RunPhase phase, string must)
    {
        Assert.Contains(must, MuteRules.DescribeEnding(phase), System.StringComparison.Ordinal);
    }

    /// <summary>
    /// 静音现场能被序列化再读回来，字段一个不少。
    ///
    /// <para>
    /// 这条守的是「崩溃后看门狗能照着恢复」：现场读回来时少了音量，
    /// 恢复就变成「取消静音」，用户的 20% 会变成 100%。
    /// </para>
    /// </summary>
    [Fact]
    public void 现场能原样存回来()
    {
        var state = new MuteGuardState
        {
            ParentPid = 4321,
            Muted = false,
            Volume = 0.2f,
            StartedAt = "2026-12-04 03:15:00",
            Reason = "定时触发：每天 02:00",
        };

        MuteGuardState? back = MuteGuardState.TryParse(state.ToJson());

        Assert.NotNull(back);
        Assert.Equal(4321, back!.ParentPid);
        Assert.False(back.Muted);
        Assert.Equal(0.2f, back.Volume);
        Assert.Equal("2026-12-04 03:15:00", back.StartedAt);
        Assert.Contains("02:00", back.Reason, System.StringComparison.Ordinal);
    }

    /// <summary>读不懂的现场当作没有，不要抛。</summary>
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("{不是 JSON")]
    [InlineData("null")]
    public void 读不懂的现场当作没有(string json)
    {
        Assert.Null(MuteGuardState.TryParse(json));
    }

    /// <summary>现场转快照之后，恢复计划要跟当初一样。</summary>
    [Fact]
    public void 现场转快照后恢复计划一致()
    {
        var state = new MuteGuardState { Muted = false, Volume = 0.2f };
        Assert.Equal(RestoreAction.UnmuteAndRestoreVolume, MuteRules.Plan(state.ToSnapshot()));
        Assert.Equal("20%", state.Describe());
    }
}
