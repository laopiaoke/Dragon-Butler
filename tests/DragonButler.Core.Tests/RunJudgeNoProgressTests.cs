using Xunit;
using DragonButler.Core.M1;

namespace DragonButler.Core.Tests;

/// <summary>
/// X-07 无进展兜底的判定标准。判据来源：<c>docs/plans/m1-criteria.md</c> 的 X-07 ③。
///
/// <para>
/// 这一组守的是 11/27 那晚的七小时盲区：整晚没有一次推送，早上才发现。
/// 要证明的是「进展信号的消失」本身就是一个事件，而且它不依赖「一趟跑完」。
/// </para>
/// </summary>
public sealed class RunJudgeNoProgressTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 27, 22, 0, 0, TimeSpan.FromHours(8));
    private static readonly TimeSpan Threshold = TimeSpan.FromMinutes(30);

    private static RunJudge Running()
    {
        var judge = new RunJudge(Threshold);
        judge.BeginLaunch(T0);
        judge.Launched(T0);
        return judge;
    }

    [Fact]
    public void 阈值默认三十分钟()
    {
        var judge = new RunJudge();
        Assert.Equal(TimeSpan.FromMinutes(30), judge.NoProgressThreshold);
    }

    [Fact]
    public void 不到阈值_不喊()
    {
        RunJudge judge = Running();

        bool alerted = judge.CheckNoProgress(T0.AddMinutes(29), out TimeSpan stalledFor);

        Assert.False(alerted);
        Assert.Equal(TimeSpan.FromMinutes(29), stalledFor);
        Assert.Equal(0, judge.NoProgressAlertCount);
        Assert.False(judge.IsDecided);
        Assert.Equal(RunPhase.Running, judge.Phase);
    }

    [Fact]
    public void 超过阈值_喊一次并落账()
    {
        RunJudge judge = Running();

        bool alerted = judge.CheckNoProgress(T0.AddMinutes(30), out TimeSpan stalledFor);

        Assert.True(alerted);
        Assert.Equal(TimeSpan.FromMinutes(30), stalledFor);
        Assert.Equal(RunPhase.NoProgress, judge.Phase);
        Assert.Equal(1, judge.NoProgressAlertCount);

        RunRecord record = judge.Records[^1];
        Assert.Equal(RunPhase.NoProgress, record.Phase);
        Assert.Contains("30 分钟", record.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void 同一段停滞只喊一次()
    {
        RunJudge judge = Running();

        Assert.True(judge.CheckNoProgress(T0.AddMinutes(30), out _));
        Assert.False(judge.CheckNoProgress(T0.AddMinutes(45), out _));
        Assert.False(judge.CheckNoProgress(T0.AddMinutes(90), out _));
        Assert.False(judge.CheckNoProgress(T0.AddMinutes(180), out _));

        Assert.Equal(1, judge.NoProgressAlertCount);
    }

    [Fact]
    public void 喊过之后再出现进展_下一段停滞还能再喊()
    {
        RunJudge judge = Running();

        Assert.True(judge.CheckNoProgress(T0.AddMinutes(30), out _));

        // 又有活了。
        judge.Accept(new RunSignal(RunSignalKind.Progress, T0.AddMinutes(31)));

        Assert.False(judge.CheckNoProgress(T0.AddMinutes(50), out _));

        // 第二段停滞：从 31 分算起，到 61 分刚好 30 分钟。
        Assert.True(judge.CheckNoProgress(T0.AddMinutes(61), out _));
        Assert.Equal(2, judge.NoProgressAlertCount);
    }

    [Fact]
    public void 进程死了不等阈值_立刻走崩溃判定()
    {
        RunJudge judge = Running();

        // 关键：崩溃之后不需要「先等 30 分钟看看有没有进展」。
        judge.Accept(new RunSignal(RunSignalKind.ProcessExit, T0.AddMinutes(2), ExitCode: 1));

        Assert.True(judge.IsDecided);
        Assert.Equal(RunPhase.Failed, judge.Phase);
        Assert.Equal(0, judge.NoProgressAlertCount);

        // 已经定案了，无进展检查也不该再喊。
        Assert.False(judge.CheckNoProgress(T0.AddMinutes(400), out _));
    }

    [Fact]
    public void 进程正常退出后卡在等信号_无进展照样能喊()
    {
        RunJudge judge = Running();

        // 退出码 0，但完成信号一直不来——这就是「进程没了、判定还悬着」。
        judge.Accept(new RunSignal(RunSignalKind.ProcessExit, T0.AddMinutes(1), ExitCode: 0));
        Assert.Equal(RunPhase.WaitingAfterExit, judge.Phase);

        bool alerted = judge.CheckNoProgress(T0.AddMinutes(31), out TimeSpan stalledFor);

        Assert.True(alerted);
        Assert.Equal(TimeSpan.FromMinutes(30), stalledFor);
        Assert.Equal(RunPhase.NoProgress, judge.Phase);
    }

    [Fact]
    public void 启动阶段不喊无进展()
    {
        var judge = new RunJudge(Threshold);
        judge.BeginLaunch(T0);

        // 还没起来就还没开始计「没进展」——这段时间属于启动，不属于运行。
        Assert.False(judge.CheckNoProgress(T0.AddMinutes(120), out _));
        Assert.Equal(0, judge.NoProgressAlertCount);
    }

    [Fact]
    public void 阈值可以配成别的值()
    {
        var judge = new RunJudge(TimeSpan.FromMinutes(5));
        judge.BeginLaunch(T0);
        judge.Launched(T0);

        Assert.Equal(TimeSpan.FromMinutes(5), judge.NoProgressThreshold);
        Assert.False(judge.CheckNoProgress(T0.AddMinutes(4), out _));
        Assert.True(judge.CheckNoProgress(T0.AddMinutes(5), out _));
    }

    [Fact]
    public void 阈值零或负_等于每次都喊()
    {
        // 不是推荐配置，但不能因此抛异常或者永远不喊——
        // 配置错了要能看出来，而不是静默失效。
        var judge = new RunJudge(TimeSpan.Zero);
        judge.BeginLaunch(T0);
        judge.Launched(T0);

        Assert.True(judge.CheckNoProgress(T0, out _));
    }
}
