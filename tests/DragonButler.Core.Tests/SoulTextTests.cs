using DragonButler.Core;
using Xunit;

namespace DragonButler.Core.Tests;

/// <summary>
/// 灵魂句的护栏。
///
/// 这几条不是「测常量等于常量」——它们守的是 <c>docs/SOUL.md</c> 里那条规矩：
/// 这句话可以搬位置，不能改字。改字在这里红，比等 UI 测试发现
/// 「界面上那句和文档里那句不一样」要早一步。
/// </summary>
public class SoulTextTests
{
    /// <summary>
    /// 完整版，含破折号，破折号前后不留空格，句末有句号。
    ///
    /// 这里再写一遍字面量是故意的：常量被改掉时，测试里这份不会跟着变，
    /// 两者一比就红。如果测试也去引用常量，这条断言就永远成立，等于没写。
    /// </summary>
    private const string Expected =
        "现在一个插件都没有。这不影响任何功能——管家自己就能跑完一套。";

    [Fact]
    public void PluginEmpty_与冻结全文逐字相同()
    {
        Assert.Equal(Expected, SoulText.PluginEmpty);
    }

    [Fact]
    public void PluginEmpty_长度固定()
    {
        // 实测：29 个汉字 + 两个句号 + 破折号占两个码位（U+2014 U+2014）= 31。
        // UTF-8 下是 93 字节，与 v1 代码里那句逐字节相同。
        // 有人把破折号换成两个短横、或在破折号前后加了空格，长度会先变。
        Assert.Equal(31, SoulText.PluginEmptyLength);
    }

    [Fact]
    public void PluginEmpty_没有被截断成短句()
    {
        // v2 增补里曾把这句话写成「现在一个插件都没有。这不影响任何功能。」，
        // 少了后半句。这条断言就是防那种「修正」——
        // 它确认句子里确实有破折号之后的承诺，而不只是前半句。
        Assert.Contains("——管家自己就能跑完一套。", SoulText.PluginEmpty, StringComparison.Ordinal);
    }

    [Fact]
    public void PluginEmpty_破折号前后不留空格()
    {
        Assert.DoesNotContain(" ——", SoulText.PluginEmpty, StringComparison.Ordinal);
        Assert.DoesNotContain("—— ", SoulText.PluginEmpty, StringComparison.Ordinal);
    }
}
