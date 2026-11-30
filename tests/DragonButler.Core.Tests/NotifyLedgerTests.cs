using Xunit;
using DragonButler.Core.M1;

namespace DragonButler.Core.Tests;

/// <summary>
/// 推送通道诚实化与续跑诚实化。判据来源：<c>docs/plans/m1-criteria.md</c> 的
/// X-06 ④（推送通道失败要留痕）与产品裁决 4（重跑必须告知）。
/// </summary>
public sealed class NotifyLedgerTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 27, 23, 30, 0, TimeSpan.FromHours(8));

    [Fact]
    public void 默认通道可用()
    {
        var ledger = new NotifyLedger();

        Assert.True(ledger.ChannelAvailable);
        Assert.Equal("", ledger.ChannelProblem);
        Assert.Null(ledger.BlockedReason());
    }

    [Fact]
    public void 通道不可用_要留下能查的原因()
    {
        var ledger = new NotifyLedger();

        NotifyRecord record = ledger.MarkChannelUnavailable("端口 18235 被别的程序占着", T0);

        Assert.False(ledger.ChannelAvailable);
        Assert.Equal("端口 18235 被别的程序占着", ledger.ChannelProblem);
        Assert.Equal(NotifyOutcome.ChannelUnavailable, record.Outcome);
        Assert.Contains("端口 18235 被别的程序占着", record.Detail, StringComparison.Ordinal);
        Assert.Contains("喊不到你", record.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void 通道不可用时_调用方能拿到拦截原因而不是以为发出去了()
    {
        var ledger = new NotifyLedger();
        ledger.MarkChannelUnavailable("没填推送地址", T0);

        string? blocked = ledger.BlockedReason();

        Assert.NotNull(blocked);
        Assert.Contains("没填推送地址", blocked, StringComparison.Ordinal);
    }

    [Fact]
    public void 通道恢复后_拦截解除()
    {
        var ledger = new NotifyLedger();
        ledger.MarkChannelUnavailable("端口被占", T0);
        ledger.MarkChannelAvailable();

        Assert.True(ledger.ChannelAvailable);
        Assert.Null(ledger.BlockedReason());
    }

    [Fact]
    public void 发送成功与失败都进账_顺序保持()
    {
        var ledger = new NotifyLedger();

        ledger.Record("队列结束", NotifyOutcome.Sent, "", T0);
        ledger.Record("队列失败", NotifyOutcome.Failed, "远端返回 503", T0.AddMinutes(1));

        IReadOnlyList<NotifyRecord> records = ledger.Records;
        Assert.Equal(2, records.Count);
        Assert.Equal(NotifyOutcome.Sent, records[0].Outcome);
        Assert.Equal(NotifyOutcome.Failed, records[1].Outcome);
        Assert.Contains("503", records[1].Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void 喊了但没喊通_必须能看出细节()
    {
        var ledger = new NotifyLedger();

        // 「失败」不能只写一句发送失败——用户要知道"喊了但没喊通"而不是"压根没喊"。
        NotifyRecord record = ledger.Record(
            "BetterGI 崩溃",
            NotifyOutcome.Failed,
            "Telegram 401：token 无效",
            T0);

        Assert.Equal(NotifyOutcome.Failed, record.Outcome);
        Assert.False(string.IsNullOrWhiteSpace(record.Detail));
        Assert.Contains("401", record.Detail, StringComparison.Ordinal);
    }
}

/// <summary>续跑诚实化（产品裁决 4）。</summary>
public sealed class ResumeHonestyTests
{
    [Fact]
    public void 昨天崩了今天一项没跑成_算整队重跑()
    {
        Assert.True(ResumeHonesty.LooksLikeFullRestart(lastRunCrashed: true, completedToday: 0));
    }

    [Fact]
    public void 昨天正常跑完_不算重跑()
    {
        Assert.False(ResumeHonesty.LooksLikeFullRestart(lastRunCrashed: false, completedToday: 0));
    }

    [Fact]
    public void 今天已经有工具跑成_不算整队重跑()
    {
        // 有进度说明续的是真进度，不是从头再来。
        Assert.False(ResumeHonesty.LooksLikeFullRestart(lastRunCrashed: true, completedToday: 1));
    }

    [Fact]
    public void 告知文案说清从第几个开始()
    {
        string text = ResumeHonesty.DescribeRestart(null);

        Assert.Contains("第 1 个工具", text, StringComparison.Ordinal);
        Assert.Contains("不是接着上次的位置继续", text, StringComparison.Ordinal);
        Assert.Contains("断点续跑还没做", text, StringComparison.Ordinal);
    }

    [Fact]
    public void 告知文案带上上次的失败原因()
    {
        string text = ResumeHonesty.DescribeRestart("进程异常退出，退出码 3");

        Assert.Contains("进程异常退出，退出码 3", text, StringComparison.Ordinal);
    }

    [Fact]
    public void 没失败原因时不留半句空话()
    {
        string text = ResumeHonesty.DescribeRestart("");

        Assert.DoesNotContain("上一趟是这么结束的", text, StringComparison.Ordinal);
        Assert.DoesNotContain("。。", text, StringComparison.Ordinal);
    }
}
