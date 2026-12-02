using Xunit;
using DragonButler.Core;

namespace DragonButler.Core.Tests;

/// <summary>
/// 「多久没动静算卡住」这一项的取值范围。
///
/// <para>
/// 这条看着小，但 0 会让判定变成「每一拍都喊一次」，负数会让阈值变成负数、
/// 同样一直在喊。所以越界一律夹回 1–60，而不是相信输入。
/// </para>
/// </summary>
public sealed class NoProgressSettingTests
{
    [Fact]
    public void 默认值是十分钟()
    {
        Assert.Equal(10, new ShellSettings().NoProgressMinutes);
        Assert.Equal(10, ShellSettings.DefaultNoProgressMinutes);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(10, 10)]
    [InlineData(60, 60)]
    public void 范围内原样保留(int input, int expected)
    {
        Assert.Equal(expected, ShellSettings.ClampNoProgressMinutes(input));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(-5, 1)]
    [InlineData(61, 60)]
    [InlineData(9999, 60)]
    public void 越界夹回范围(int input, int expected)
    {
        Assert.Equal(expected, ShellSettings.ClampNoProgressMinutes(input));
    }
}
