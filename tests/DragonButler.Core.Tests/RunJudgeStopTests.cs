using Xunit;
using DragonButler.Core.M1;

namespace DragonButler.Core.Tests;

/// <summary>
/// v2 / R1 的三条新行为：主动停下算「已停止」不是「已失败」、跑多久算得出来、
/// 以及「日志在长就算有进展」。
///
/// <para>
/// 这三条都是「用户会直接看到的判据」：把停下显示成失败，他会以为是自己把程序搞坏了；
/// 算不出跑了多久，界面上就只能写一句「运行中」；日志增长到不了判定机，
/// 「卡住」判据就会在正常跑的时候先喊人。
/// </para>
/// </summary>
public sealed class RunJudgeStopTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 2, 15, 0, 0, TimeSpan.FromHours(8));

    private static RunJudge Started()
    {
        var judge = new RunJudge();
        judge.BeginLaunch(T0);
        judge.Launched(T0);
        return judge;
    }

    [Fact]
    public void 用户停下_落定成已停止而不是失败()
    {
        RunJudge judge = Started();

        judge.Abort("用户点了停下", T0.AddSeconds(40));

        Assert.True(judge.IsDecided);
        Assert.Equal(RunPhase.Stopped, judge.Phase);
        Assert.Equal(RunPhase.Stopped, judge.Verdict!.Phase);
    }

    [Fact]
    public void 用户停下_理由原样留下()
    {
        RunJudge judge = Started();

        judge.Abort("用户点了停下", T0.AddSeconds(40));

        Assert.Contains("用户点了停下", judge.Verdict!.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void 用户停下_不算成功也不算失败()
    {
        RunJudge judge = Started();

        judge.Abort("用户点了停下", T0.AddSeconds(40));

        // 界面靠 Phase 决定写「已停止」「已失败」还是「已完成」；
        // 三者必须互不相同，否则「我按的停止」和「它跑砸了」看起来一样。
        Assert.NotEqual(RunPhase.Succeeded, judge.Phase);
        Assert.NotEqual(RunPhase.Failed, judge.Phase);
    }

    [Fact]
    public void 已经落定的趟_再停下不覆盖结论()
    {
        RunJudge judge = Started();
        judge.Accept(new RunSignal(RunSignalKind.LogPattern, T0.AddSeconds(77)));

        judge.Abort("用户点了停下", T0.AddSeconds(90));

        Assert.Equal(RunPhase.Succeeded, judge.Phase);
    }

    [Fact]
    public void 耗时_跑着的时候量到现在()
    {
        RunJudge judge = Started();

        TimeSpan span = judge.Elapsed(T0.AddSeconds(77));

        Assert.Equal(77, (int)span.TotalSeconds);
    }

    [Fact]
    public void 耗时_落定之后停在落定那一刻()
    {
        RunJudge judge = Started();
        judge.Accept(new RunSignal(RunSignalKind.LogPattern, T0.AddSeconds(77)));

        // 落定之后再问，不该继续往上涨——用户回头看截图时数字必须和结论对得上。
        TimeSpan later = judge.Elapsed(T0.AddSeconds(600));

        Assert.Equal(77, (int)later.TotalSeconds);
    }

    [Fact]
    public void 耗时_没开始过是零()
    {
        var judge = new RunJudge();

        Assert.Equal(TimeSpan.Zero, judge.Elapsed(T0.AddMinutes(5)));
    }

    [Fact]
    public void 起点终点_落在落定那一刻()
    {
        RunJudge judge = Started();

        judge.Abort("用户点了停下", T0.AddSeconds(40));

        Assert.Equal(T0, judge.StartedAt);
        Assert.Equal(T0.AddSeconds(40), judge.EndedAt);
    }

    [Fact]
    public void 进展信号_把无进展计时推后()
    {
        // 阈值 1 分钟：没有进展信号时到点会喊；中途喂一次进展就不该喊。
        var judge = new RunJudge(TimeSpan.FromMinutes(1));
        judge.BeginLaunch(T0);
        judge.Launched(T0);

        Assert.False(judge.CheckNoProgress(T0.AddSeconds(40), out _));

        judge.Accept(new RunSignal(RunSignalKind.Progress, T0.AddSeconds(40)));

        Assert.False(judge.CheckNoProgress(T0.AddSeconds(80), out _));
        Assert.True(judge.CheckNoProgress(T0.AddSeconds(110), out TimeSpan stalled));
        Assert.True(stalled.TotalSeconds >= 60);
    }
}
