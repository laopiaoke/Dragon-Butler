namespace DragonButler.Core.M1;

/// <summary>
/// 把判定、留痕、喊人串成一条链。App 层只负责把真实事件喂进来，不自己做判断。
///
/// <para>
/// 四个入口就是任务书要求的「接线确认」四件事，各对应一个方法：
/// <list type="bullet">
/// <item>非零退出 → <see cref="OnSignal"/> 收到 <see cref="RunSignalKind.ProcessExit"/>，退出码非 0。</item>
/// <item>信号源挂载失败 → <see cref="SignalSourceFailed"/>。</item>
/// <item>无进展超过阈值 → <see cref="Tick"/> 返回 true，调用方据此推送。</item>
/// <item>续跑诚实化 → <see cref="DescribeRestart"/>。</item>
/// </list>
/// </para>
///
/// <para>
/// 为什么推送只在这里发：v1 的教训是「推送点散落在各处」，于是有的路径根本没推。
/// 收成一个出口以后，「哪些情况会喊人」是可数的三处，测起来才有意义。
/// </para>
/// </summary>
public sealed class RunSupervisor
{
    private readonly RunJudge _judge;
    private readonly NotifyLedger _ledger;
    private readonly IPushSink _push;

    public RunSupervisor(IPushSink push, TimeSpan? noProgressThreshold = null)
    {
        _push = push;
        _judge = new RunJudge(noProgressThreshold);
        _ledger = new NotifyLedger();
    }

    /// <summary>这套判定自带的无进展阈值。写进所见即所得表里给用户看。</summary>
    public TimeSpan NoProgressThreshold => _judge.NoProgressThreshold;

    public RunPhase Phase => _judge.Phase;

    public RunVerdict? Verdict => _judge.Verdict;

    public bool IsDecided => _judge.IsDecided;

    /// <summary>这一趟什么时候开始的。界面用它写「从几点跑到几点」。</summary>
    public DateTimeOffset StartedAt => _judge.StartedAt;

    /// <summary>这一趟什么时候落定的；没落定是 default。</summary>
    public DateTimeOffset EndedAt => _judge.EndedAt;

    /// <summary>已经跑了多久。落定之后停在落定那一刻。</summary>
    public TimeSpan Elapsed(DateTimeOffset now) => _judge.Elapsed(now);

    public IReadOnlyList<RunRecord> Records => _judge.Records;

    public NotifyLedger Notifications => _ledger;

    /// <summary>
    /// 开始跑一个新工具。
    ///
    /// <para>
    /// <paramref name="note"/> 会作为第一条留痕写下来——定时到点跑的那一趟靠它
    /// 和手动点的区分开。留痕是这一趟「怎么开始的」唯一的证据。
    /// </para>
    /// </summary>
    public void BeginRun(DateTimeOffset now, string? note = null)
    {
        _judge.BeginLaunch(now, note);

        // 新一轮开始，通道能不能用要重新问一次——端口冲突常在重启后才修好。
        if (!_ledger.ChannelAvailable && _ledger.Records.Count == 0)
        {
            _ledger.MarkChannelAvailable();
        }
    }

    /// <summary>进程起来了，信号源也挂上了。</summary>
    public void SignalSourceAttached(DateTimeOffset now) => _judge.Launched(now);

    /// <summary>
    /// 信号源挂不上。产品裁决 2：这次运行立刻判失败并喊人，
    /// 不许带着「只能等超时」的状态继续跑。
    /// </summary>
    public RunVerdict SignalSourceFailed(string reason, DateTimeOffset now)
    {
        RunVerdict verdict = _judge.LaunchFailed(reason, now);
        Push(
            "工具这次没能盯住",
            $"「{reason}」——进程退出信号没挂上，这次运行判定为失败，已停下。"
            + "带着一个盯不住的进程继续跑，等于赌它不会崩。请重新跑一次。",
            now);
        return verdict;
    }

    /// <summary>
    /// 收一个信号。非零退出会在这里立刻定案并喊人。
    /// </summary>
    /// <returns>这次调用是否产生了新的判定（true 表示刚定案）。</returns>
    public bool OnSignal(RunSignal signal, DateTimeOffset now)
    {
        RunVerdict? verdict = _judge.Accept(signal);
        if (verdict == null) return false;

        if (verdict.Phase == RunPhase.Failed)
        {
            Push(
                "工具跑失败了",
                verdict.Reason + "。队列已经停下，不会再往下跑。",
                now);
        }

        return true;
    }

    /// <summary>
    /// 周期性调用。没进展超过阈值时喊一次人并返回 true；其余情况返回 false。
    ///
    /// <para>
    /// 只喊一次是刻意的：整夜每 30 分钟喊你一次，第二天你会把通知全关掉，
    /// 那时候真正要命的那条也看不到了。
    /// </para>
    /// </summary>
    public bool Tick(DateTimeOffset now)
    {
        if (!_judge.CheckNoProgress(now, out TimeSpan stalledFor)) return false;

        Push(
            "这条龙卡住了",
            $"已经 {RunJudge.FormatSpan(stalledFor)} 没有任何进展。判定能力还在，"
            + "你可以现在看一眼；不看也行，早上会有小结。",
            now);
        return true;
    }

    /// <summary>用户点了停止。</summary>
    public void Abort(string reason, DateTimeOffset now)
    {
        // 这里<b>不</b>往通知账本里记。那本账是「有没有该喊人却喊不到」的账，
        // 用户自己按的停止不是喊人：记进去之后，界面「喊人记录」里会冒出
        // 一条「用户停止 · 用户点了停下」，看起来像出了事，实际是他自己的操作。
        // 停止本身照样进留痕（RunJudge.Abort → Record），那一栏才是记录发生了什么的地方。
        _judge.Abort(reason, now);
    }

    /// <summary>
    /// 推送通道自身不可用（端口绑不上、地址填错）。记下来并让界面能显示。
    /// </summary>
    public NotifyRecord MarkChannelUnavailable(string reason, DateTimeOffset now)
        => _ledger.MarkChannelUnavailable(reason, now);

    /// <summary>通道恢复了。</summary>
    public void MarkChannelAvailable() => _ledger.MarkChannelAvailable();

    /// <summary>要不要告诉用户「这次是整队重跑」。产品裁决 4。</summary>
    public static bool ShouldTellRestart(bool lastRunCrashed, int completedToday)
        => ResumeHonesty.LooksLikeFullRestart(lastRunCrashed, completedToday);

    /// <summary>重跑告知的正文。</summary>
    public static string DescribeRestart(string? lastFailureReason)
        => ResumeHonesty.DescribeRestart(lastFailureReason);

    /// <summary>
    /// 唯一推送出口。通道坏着的时候不假装发出去——记成「喊了但没喊通」。
    /// </summary>
    private void Push(string title, string body, DateTimeOffset now)
    {
        string? blocked = _ledger.BlockedReason();
        if (blocked != null)
        {
            _ledger.Record(title, NotifyOutcome.ChannelUnavailable, blocked, now);
            return;
        }

        PushResult result = _push.Send(title, body);
        _ledger.Record(
            title,
            result.Delivered ? NotifyOutcome.Sent : NotifyOutcome.Failed,
            result.Detail,
            now);
    }
}
