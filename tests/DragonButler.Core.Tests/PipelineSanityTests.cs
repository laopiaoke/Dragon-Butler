using Xunit;

namespace DragonButler.Core.Tests;

/// <summary>
/// 管线的健全性测试：只证明「测试真的在跑、报告真的会红」。
///
/// 这条断言故意写成一个不可能失败、但会真的执行的检查。
/// 它存在的意义不是验证什么业务，而是让 CI 上「测试步骤跑了 0 条」
/// 这种静默失效变成可见——0 条的执行结果和这条通过长得很不一样，
/// 都 0 条的时候 <c>dotnet test</c> 也会报错。
/// </summary>
public class PipelineSanityTests
{
    [Fact]
    public void 测试宿主能跑起来并且能数到至少一条()
    {
        Assert.True(false, "RED-PROOF：这条是故意写坏的，用来证明 CI 真的会红。");
    }

    [Fact]
    public void 运行时版本符合预期()
    {
        // M0 冻结在 .NET 8。升级主版本时这条会红，
        // 提醒「技术栈冻结」那条决议需要重新拍板，而不是悄悄升上去。
        Assert.StartsWith("8.", Environment.Version.ToString(), StringComparison.Ordinal);
    }
}
