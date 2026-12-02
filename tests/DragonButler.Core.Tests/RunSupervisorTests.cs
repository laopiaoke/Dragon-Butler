using DragonButler.Core.M1;
using Xunit;

namespace DragonButler.Core.Tests;

/// <summary>
/// 判定 + 留痕 + 喊人串起来之后的整体行为。判据来源：<c>docs/plans/m1-criteria.md</c>。
///
/// <para>
/// 单测 <c>RunJudge*</c> 证明「判得对」；这一组证明「判完之后真的喊了、且只喊一次」。
/// 两件事分开测的理由：判定对了但没人调用，v1 已经栽过一次。
/// </para>
/// </summary>
public sealed class RunSupervisorTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 27, 22, 30, 0, TimeSpan.FromHours(8));

    /// <summary>记下每一次发送，方便数次数。</summary>
    private sealed class RecordingSink : IPushSink
    {
        public List<(string Title, string Body)> Sent { get; } = new();

        public PushResult Send(string title, string body)
        {
            Sent.Add((title, body));
            return PushResult.Sent("probe");
        }
    }

    private static RunSupervisor Running(RecordingSink sink, TimeSpan? threshold = null)
    {
        var sup = new RunSupervisor(sink, threshold);
        sup.BeginRun(T0);
        sup.SignalSourceAttached(T0);
        return sup;
    }

    [Fact]
    public void 非零退出_立刻喊一次()
    {
        var sink = new RecordingSink();
        RunSupervisor sup = Running(sink);

        bool decided = sup.OnSignal(new RunSignal(RunSignalKind.ProcessExit, T0.AddMinutes(3), ExitCode: 5), T0.AddMinutes(3));

        Assert.True(decided);
        Assert.Equal(RunPhase.Failed, sup.Phase);
        Assert.Single(sink.Sent);
        Assert.Contains("5", sink.Sent[0].Body, StringComparison.Ordinal);
        Assert.Equal(NotifyOutcome.Sent, sup.Notifications.Records[^1].Outcome);
    }

    [Fact]
    public void 一次运行只喊一次失败()
    {
        var sink = new RecordingSink();
        RunSupervisor sup = Running(sink);

        sup.OnSignal(new RunSignal(RunSignalKind.ProcessExit, T0.AddMinutes(1), ExitCode: 1), T0.AddMinutes(1));
        sup.OnSignal(new RunSignal(RunSignalKind.ProcessExit, T0.AddMinutes(2), ExitCode: 1), T0.AddMinutes(2));
        sup.OnSignal(new RunSignal(RunSignalKind.Webhook, T0.AddMinutes(3)), T0.AddMinutes(3));

        Assert.Single(sink.Sent);
    }

    [Fact]
    public void 信号源挂不上_喊人并说清为什么()
    {
        var sink = new RecordingSink();
        var sup = new RunSupervisor(sink);
        sup.BeginRun(T0);

        sup.SignalSourceFailed("进程退出信号源启动失败：拒绝访问", T0.AddSeconds(1));

        Assert.Equal(RunPhase.Failed, sup.Phase);
        Assert.Single(sink.Sent);
        Assert.Contains("拒绝访问", sink.Sent[0].Body, StringComparison.Ordinal);
        Assert.Contains("重新跑一次", sink.Sent[0].Body, StringComparison.Ordinal);
    }

    [Fact]
    public void 无进展超过阈值_喊一次且不重复()
    {
        var sink = new RecordingSink();
        RunSupervisor sup = Running(sink, TimeSpan.FromMinutes(30));

        Assert.False(sup.Tick(T0.AddMinutes(10)));
        Assert.True(sup.Tick(T0.AddMinutes(30)));
        Assert.False(sup.Tick(T0.AddMinutes(60)));
        Assert.False(sup.Tick(T0.AddMinutes(120)));

        Assert.Single(sink.Sent);
        Assert.Contains("30 分钟", sink.Sent[0].Body, StringComparison.Ordinal);
    }

    [Fact]
    public void 进程死了不等无进展阈值()
    {
        var sink = new RecordingSink();
        RunSupervisor sup = Running(sink, TimeSpan.FromMinutes(30));

        // 2 分钟就崩了，此时远没到 30 分钟——判定必须立刻给出。
        sup.OnSignal(new RunSignal(RunSignalKind.ProcessExit, T0.AddMinutes(2), ExitCode: 2), T0.AddMinutes(2));

        Assert.True(sup.IsDecided);
        Assert.Single(sink.Sent);

        // 定案之后无进展不该再喊第二条。
        Assert.False(sup.Tick(T0.AddMinutes(200)));
        Assert.Single(sink.Sent);
    }

    [Fact]
    public void 正常跑完不喊人()
    {
        var sink = new RecordingSink();
        RunSupervisor sup = Running(sink);

        sup.OnSignal(new RunSignal(RunSignalKind.LogPattern, T0.AddMinutes(20)), T0.AddMinutes(20));

        Assert.Equal(RunPhase.Succeeded, sup.Phase);
        Assert.Empty(sink.Sent);
    }

    [Fact]
    public void 通道不可用_喊不出去也要留痕()
    {
        var sink = new RecordingSink();
        RunSupervisor sup = Running(sink);
        sup.MarkChannelUnavailable("端口 18765 被占用", T0.AddSeconds(2));

        sup.OnSignal(new RunSignal(RunSignalKind.ProcessExit, T0.AddMinutes(4), ExitCode: 7), T0.AddMinutes(4));

        // 一条都没真发出去。
        Assert.Empty(sink.Sent);

        NotifyRecord record = sup.Notifications.Records[^1];
        Assert.Equal(NotifyOutcome.ChannelUnavailable, record.Outcome);
        Assert.Contains("端口 18765 被占用", record.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void 通道失败也留痕说明没喊通()
    {
        var sink = new FailingSink();
        var sup = new RunSupervisor(sink);
        sup.BeginRun(T0);

        sup.SignalSourceFailed("信号源启动失败", T0.AddSeconds(1));

        NotifyRecord record = sup.Notifications.Records[^1];
        Assert.Equal(NotifyOutcome.Failed, record.Outcome);
        Assert.Contains("超时", record.Detail, StringComparison.Ordinal);
    }

    private sealed class FailingSink : IPushSink
    {
        public PushResult Send(string title, string body) => new(false, "请求超时（3 秒）");
    }

    [Fact]
    public void 无通道是最诚实的默认值()
    {
        var sup = new RunSupervisor(new NoChannelPushSink());
        sup.BeginRun(T0);
        sup.SignalSourceFailed("信号源挂不上", T0.AddSeconds(1));

        NotifyRecord record = sup.Notifications.Records[^1];
        Assert.Equal(NotifyOutcome.Failed, record.Outcome);
        Assert.Contains("还没有接入推送渠道", record.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void 阈值写进配置项供界面显示()
    {
        var sup = new RunSupervisor(new RecordingSink());
        Assert.Equal(TimeSpan.FromMinutes(30), sup.NoProgressThreshold);

        var custom = new RunSupervisor(new RecordingSink(), TimeSpan.FromMinutes(15));
        Assert.Equal(TimeSpan.FromMinutes(15), custom.NoProgressThreshold);
    }

    [Fact]
    public void 重跑告知走同一份文案()
    {
        Assert.True(RunSupervisor.ShouldTellRestart(lastRunCrashed: true, completedToday: 0));
        Assert.Contains("第 1 个工具", RunSupervisor.DescribeRestart(null), StringComparison.Ordinal);
    }

    [Fact]
    public void 用户停下不写进喊人记录()
    {
        var sink = new RecordingSink();
        RunSupervisor sup = Running(sink);

        sup.Abort("用户点了停下", T0.AddSeconds(30));

        // 停下的记录只在留痕里；「喊人记录」是「该喊你却没喊到」那一栏，
        // 把自己的操作写进去，界面看上去就像出了事。
        Assert.Equal(RunPhase.Stopped, sup.Phase);
        Assert.Empty(sup.Notifications.Records);
        Assert.Empty(sink.Sent);
        Assert.Contains(sup.Records, r => r.Phase == RunPhase.Stopped);
    }
}
