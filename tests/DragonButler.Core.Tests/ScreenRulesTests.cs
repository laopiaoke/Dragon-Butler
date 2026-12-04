using DragonButler.Core.M1;
using Xunit;

namespace DragonButler.Core.Tests;

/// <summary>
/// 关屏这一档的规则。
///
/// <para>
/// 这里守的是三件在真机上不好复现的事：开关关着就绝不碰屏幕、四种收尾都算「该亮屏了」、
/// 以及那份现场文件写坏之后要当作「没有」而不是崩掉。
/// </para>
///
/// <para>
/// 真关屏这件事本身不进单元测试——跑测试会把测试机屏幕关掉。那条路走
/// <c>--screen-selftest</c> 和五条真机路径。
/// </para>
/// </summary>
public sealed class ScreenRulesTests
{
    [Fact]
    public void 开关关着就不关屏()
    {
        Assert.False(ScreenRules.ShouldBlank(false));
    }

    [Fact]
    public void 开关开着就关屏()
    {
        Assert.True(ScreenRules.ShouldBlank(true));
    }

    [Theory]
    [InlineData(RunPhase.Succeeded)]
    [InlineData(RunPhase.Failed)]
    [InlineData(RunPhase.Stopped)]
    [InlineData(RunPhase.NoProgress)]
    public void 四种收尾都要说得出来(RunPhase phase)
    {
        string text = ScreenRules.DescribeEnding(phase);
        Assert.False(string.IsNullOrWhiteSpace(text));
    }

    [Fact]
    public void 收尾话术和静音那档是同一套()
    {
        // 两档各写一套，迟早会一处写成「跑完」、另一处写成「已完成」。
        Assert.Equal(MuteRules.DescribeEnding(RunPhase.Succeeded), ScreenRules.DescribeEnding(RunPhase.Succeeded));
        Assert.Equal(MuteRules.DescribeEnding(RunPhase.Stopped), ScreenRules.DescribeEnding(RunPhase.Stopped));
    }

    [Fact]
    public void 现场能原样存回来()
    {
        var at = new System.DateTimeOffset(2026, 12, 4, 22, 15, 0, System.TimeSpan.FromHours(8));
        ScreenGuardState state = ScreenGuardState.Create(4321, at, "定时触发：每天 02:00");

        ScreenGuardState? back = ScreenGuardState.TryParse(state.ToJson());

        Assert.NotNull(back);
        Assert.Equal(4321, back!.ParentPid);
        Assert.Equal("定时触发：每天 02:00", back.Reason);
        Assert.Equal("2026-12-04 22:15:00", back.StartedAt);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("{不是 JSON")]
    [InlineData("null")]
    public void 读不懂的现场当作没有(string json)
    {
        Assert.Null(ScreenGuardState.TryParse(json));
    }

    [Fact]
    public void 没有进程号的现场不算数()
    {
        Assert.Null(ScreenGuardState.TryParse("{\"ParentPid\":0,\"Reason\":\"x\"}"));
        Assert.Null(ScreenGuardState.TryParse("{\"ParentPid\":-5}"));
    }

    [Fact]
    public void 现场描述说得出是管家关的()
    {
        var at = new System.DateTimeOffset(2026, 12, 4, 22, 15, 0, System.TimeSpan.FromHours(8));
        Assert.Contains("管家关的", ScreenGuardState.Create(9, at, "手动开跑").Describe());
        Assert.Contains("手动开跑", ScreenGuardState.Create(9, at, "手动开跑").Describe());
    }

    [Fact]
    public void 没有原因时描述也不留空括号()
    {
        var at = new System.DateTimeOffset(2026, 12, 4, 22, 15, 0, System.TimeSpan.FromHours(8));
        string text = ScreenGuardState.Create(9, at, "").Describe();
        Assert.Contains("管家关的", text);
        Assert.DoesNotContain("（）", text);
    }
}
