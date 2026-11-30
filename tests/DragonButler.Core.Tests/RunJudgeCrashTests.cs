using Xunit;
using DragonButler.Core.M1;

namespace DragonButler.Core.Tests;

/// <summary>
/// X-06 崩溃判定的判定标准。判据来源：<c>docs/plans/m1-criteria.md</c> 的 X-06 ③。
///
/// <para>
/// 这一组测的是「非零退出必然失败」，以及「信号源挂不上不许静默开跑」。
/// 两条都是一旦写错就会让用户以为跑成了、然后关机的路径。
/// </para>
/// </summary>
public sealed class RunJudgeCrashTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 27, 23, 0, 0, TimeSpan.FromHours(8));

    private static RunJudge Started()
    {
        var judge = new RunJudge();
        judge.BeginLaunch(T0);
        judge.Launched(T0);
        return judge;
    }

    [Fact]
    public void 非零退出_判失败并带退出码()
    {
        RunJudge judge = Started();

        judge.Accept(new RunSignal(RunSignalKind.ProcessExit, T0.AddSeconds(90), ExitCode: 3));

        Assert.True(judge.IsDecided);
        Assert.Equal(RunPhase.Failed, judge.Phase);
        Assert.Equal(3, judge.Verdict!.ExitCode);
        Assert.Contains("3", judge.Verdict.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void 非零退出_一秒内落账()
    {
        RunJudge judge = Started();

        // 信号发生时刻与落账时刻在真实链路里会差几十毫秒；
        // 判据要求的是「判定本身不超过 1 秒」，所以这里测 Verdict 的决定时刻
        // 与信号时刻的差。
        DateTimeOffset exited = T0.AddMinutes(10);
        judge.Accept(new RunSignal(RunSignalKind.ProcessExit, exited, ExitCode: 1));

        Assert.Equal(exited, judge.Verdict!.DecidedAt);

        RunRecord record = judge.Records[^1];
        Assert.Equal(RunPhase.Failed, record.Phase);
        Assert.Equal(exited, record.SignalAt);
        Assert.True(record.LatchedWithinOneSecond,
            $"信号时刻 {record.SignalAt:O} 到落账 {record.RecordedAt:O} 用了 {record.Latency.TotalMilliseconds} ms");
    }

    [Fact]
    public void 非零退出之后_再来的信号不翻案()
    {
        RunJudge judge = Started();

        judge.Accept(new RunSignal(RunSignalKind.ProcessExit, T0.AddMinutes(1), ExitCode: 9));
        RunVerdict before = judge.Verdict!;

        // 这里的顺序正是 11/27 那晚的形态：先崩溃，后到一个「看起来像成功」的信号。
        judge.Accept(new RunSignal(RunSignalKind.Webhook, T0.AddMinutes(2)));
        judge.Accept(new RunSignal(RunSignalKind.LogPattern, T0.AddMinutes(3)));

        Assert.Equal(RunPhase.Failed, judge.Phase);
        Assert.Same(before, judge.Verdict);
    }

    [Fact]
    public void 信号源挂不上_启动即判失败()
    {
        var judge = new RunJudge();
        judge.BeginLaunch(T0);

        // 产品裁决 2：不许静默降级成「只能等超时」继续跑。
        RunVerdict verdict = judge.LaunchFailed("进程退出信号源启动失败：拒绝访问", T0.AddSeconds(1));

        Assert.Equal(RunPhase.Failed, verdict.Phase);
        Assert.True(judge.IsDecided);

        // 关键：一次都没进过 Running。
        Assert.DoesNotContain(judge.Records, r => r.Phase == RunPhase.Running);
    }

    [Fact]
    public void 信号源挂不上_之后的进展信号不能把它救回来()
    {
        var judge = new RunJudge();
        judge.BeginLaunch(T0);
        judge.LaunchFailed("信号源挂载失败", T0.AddSeconds(1));

        judge.Accept(new RunSignal(RunSignalKind.Progress, T0.AddMinutes(1)));
        judge.Accept(new RunSignal(RunSignalKind.LogPattern, T0.AddMinutes(2)));

        Assert.Equal(RunPhase.Failed, judge.Phase);
    }

    [Fact]
    public void 进程零退出_先进等待态而不是成功()
    {
        RunJudge judge = Started();

        // 退出码 0 只说明进程正常结束了，不证明活干完了。
        judge.Accept(new RunSignal(RunSignalKind.ProcessExit, T0.AddMinutes(5), ExitCode: 0));

        Assert.False(judge.IsDecided);
        Assert.Equal(RunPhase.WaitingAfterExit, judge.Phase);
    }

    [Fact]
    public void 进程零退出后_完成信号才判成功()
    {
        RunJudge judge = Started();
        judge.Accept(new RunSignal(RunSignalKind.ProcessExit, T0.AddMinutes(5), ExitCode: 0));

        judge.Accept(new RunSignal(RunSignalKind.LogPattern, T0.AddMinutes(6)));

        Assert.True(judge.IsDecided);
        Assert.Equal(RunPhase.Succeeded, judge.Phase);
    }

    [Fact]
    public void 进程死了没有退出码_按失败处理()
    {
        RunJudge judge = Started();

        // ExitCode 缺省：拿不到退出码本身就不该算成功。
        judge.Accept(new RunSignal(RunSignalKind.ProcessExit, T0.AddMinutes(5)));

        Assert.Equal(RunPhase.Failed, judge.Phase);
        Assert.Equal(-1, judge.Verdict!.ExitCode);
    }
}
