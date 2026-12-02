namespace DragonButler.Core.M1;

/// <summary>
/// 一条龙跑一趟的判定机。纯逻辑、不碰界面、不碰进程、不看时钟——
/// 时钟由调用方传进来，这样「30 分钟没有进展」这类判定才测得了。
///
/// <para>
/// 它要回答的问题只有一个：<b>这一趟到底成没成</b>。答错的代价是关机或者不关机，
/// 所以这里任何说不清的情况都往失败那边倒（宁可让用户重跑，不可瞎跑）。
/// </para>
///
/// <para>
/// 用法：<see cref="BeginLaunch"/> → 挂信号源成功就 <see cref="Launched"/>，
/// 失败就 <see cref="LaunchFailed"/>；之后逐个 <see cref="Accept"/> 信号，
/// 再周期性 <see cref="CheckNoProgress"/>。
/// </para>
/// </summary>
public sealed class RunJudge
{
    private readonly object _gate = new();
    private readonly List<RunRecord> _records = new();

    private RunPhase _phase = RunPhase.Idle;
    private DateTimeOffset _startedAt;
    private DateTimeOffset _endedAt;
    private DateTimeOffset _lastProgressAt;
    private bool _noProgressAlerted;
    private RunVerdict? _verdict;
    private int _noProgressAlertCount;

    /// <summary>
    /// 没有进展多久算「出事了」。默认 30 分钟（产品裁决：后续盲区交给早报，
    /// 不在这里反复轰炸）。
    /// </summary>
    public TimeSpan NoProgressThreshold { get; }

    public RunJudge(TimeSpan? noProgressThreshold = null)
    {
        NoProgressThreshold = noProgressThreshold ?? TimeSpan.FromMinutes(30);
    }

    /// <summary>当前阶段。</summary>
    public RunPhase Phase
    {
        get { lock (_gate) return _phase; }
    }

    /// <summary>判定落定之后才有值；没落定是 null。</summary>
    public RunVerdict? Verdict
    {
        get { lock (_gate) return _verdict; }
    }

    /// <summary>是否已经给出最终结论（成功或失败）。</summary>
    public bool IsDecided
    {
        get { lock (_gate) return _verdict != null; }
    }

    /// <summary>「无进展」喊过几次。判据要求最多一次，这个值是证据。</summary>
    public int NoProgressAlertCount
    {
        get { lock (_gate) return _noProgressAlertCount; }
    }

    /// <summary>这一趟什么时候开始的（BeginLaunch 的时刻）。没跑过是 default。</summary>
    public DateTimeOffset StartedAt
    {
        get { lock (_gate) return _startedAt; }
    }

    /// <summary>这一趟什么时候落定的。没落定是 default。</summary>
    public DateTimeOffset EndedAt
    {
        get { lock (_gate) return _endedAt; }
    }

    /// <summary>
    /// 已经跑了多久：落定了就量到落定那一刻，没落定就量到 <paramref name="now"/>。
    ///
    /// <para>
    /// 时间由调用方传进来，和这个类里其它地方一致——判定机不看系统时钟，
    /// 否则「跑了 3 分 20 秒」这类断言只能靠睡真实时间。
    /// </para>
    /// </summary>
    public TimeSpan Elapsed(DateTimeOffset now)
    {
        lock (_gate)
        {
            if (_startedAt == default) return TimeSpan.Zero;
            DateTimeOffset end = _endedAt != default ? _endedAt : now;
            TimeSpan span = end - _startedAt;
            return span < TimeSpan.Zero ? TimeSpan.Zero : span;
        }
    }

    /// <summary>只读快照，按时间顺序。</summary>
    public IReadOnlyList<RunRecord> Records
    {
        get { lock (_gate) return _records.ToArray(); }
    }

    /// <summary>
    /// 开始启动。清空上一趟的一切。
    ///
    /// <para>
    /// <paramref name="note"/> 是「谁按下的开始」：手动点和定时到点必须能被区分，
    /// 否则第二天回头看留痕，只会看到一条和手动完全一样的记录，
    /// 而「昨晚到底是我点的还是它自己跑的」正是定时功能唯一要证明的事。
    /// </para>
    /// </summary>
    public void BeginLaunch(DateTimeOffset now, string? note = null)
    {
        lock (_gate)
        {
            _phase = RunPhase.Launching;
            _startedAt = now;
            _endedAt = default;
            _lastProgressAt = now;
            _noProgressAlerted = false;
            _noProgressAlertCount = 0;
            _verdict = null;
            _records.Clear();

            if (!string.IsNullOrWhiteSpace(note))
            {
                Record(RunPhase.Launching, note!, now, now, now, null);
            }
        }
    }

    /// <summary>进程起来了，信号源也挂上了。可以开始收信号。</summary>
    public void Launched(DateTimeOffset now)
    {
        lock (_gate)
        {
            if (_phase != RunPhase.Launching) return;
            _phase = RunPhase.Running;
            _lastProgressAt = now;
            Record(RunPhase.Running, "进程已启动，信号源已挂上", now, now, now, null);
        }
    }

    /// <summary>
    /// 启动失败——包含「进程根本没起来」与「起来了但信号源挂不上」两种。
    ///
    /// <para>
    /// 第二种是产品裁决 2 的直接落地：信号源挂不上时不许静默降级成「只能等超时」
    /// 继续跑，因为那种状态下进程死了也没人知道，正是 11/27 那晚的形态。
    /// </para>
    /// </summary>
    public RunVerdict LaunchFailed(string reason, DateTimeOffset now)
    {
        lock (_gate)
        {
            return Decide(RunPhase.Failed, reason, now, now, null, null);
        }
    }

    /// <summary>
    /// 收一个信号。已判定的一律忽略——事实一旦锁存就不许翻案。
    /// </summary>
    public RunVerdict? Accept(RunSignal signal)
    {
        lock (_gate)
        {
            if (_verdict != null) return null;
            if (_phase == RunPhase.Idle) return null;

            switch (signal.Kind)
            {
                case RunSignalKind.Progress:
                    _lastProgressAt = signal.At;
                    // 有进展就把「已喊过」的标记复位，但计数器不清——
                    // 一轮运行里喊过几次是要能查的。
                    _noProgressAlerted = false;
                    return null;

                case RunSignalKind.ProcessExit:
                    return OnProcessExit(signal);

                case RunSignalKind.LogPattern:
                case RunSignalKind.Duration:
                case RunSignalKind.Webhook:
                    _lastProgressAt = signal.At;
                    return Decide(
                        RunPhase.Succeeded,
                        "收到完成信号：" + signal.Kind,
                        signal.At,
                        signal.At,
                        signal.ExitCode,
                        signal.Kind);

                default:
                    return null;
            }
        }
    }

    private RunVerdict? OnProcessExit(RunSignal signal)
    {
        int code = signal.ExitCode ?? -1;

        if (code != 0)
        {
            // -1 有两种来源：进程真的返回了 -1，和「我们读不到退出码」。
            // 后者在强制结束时必然发生（实测 Stop-Process -Force 之后 .NET 回的就是 -1），
            // 而程序自己返回 -1 极罕见。所以这一档不写「退出码 -1」——
            // 用户看到那串数字会以为是程序自己报的，而真相是它被人在外面掐掉了。
            string reason = signal.ExitCode == null || signal.ExitCode == -1
                ? "进程异常退出，没能拿到退出码（多半是被强制结束的）"
                : $"进程异常退出，退出码 {code}";

            // 非零退出 = 失败，立刻定案。不等的理由：这东西已经不可能跑成了。
            return Decide(
                RunPhase.Failed,
                reason,
                signal.At,
                signal.At,
                code,
                RunSignalKind.ProcessExit);
        }

        // 退出码 0 只说明进程正常结束了，不证明活干完了。
        // 进入「等主信号」阶段，由后续信号或超时兜底。
        _phase = RunPhase.WaitingAfterExit;
        _lastProgressAt = signal.At;
        Record(
            RunPhase.WaitingAfterExit,
            "进程已正常退出（退出码 0），等完成信号",
            signal.At,
            signal.At,
            signal.At,
            0);
        return null;
    }

    /// <summary>
    /// 周期性检查「有没有进展」。调用方每隔一会儿调一次，传当前时间。
    ///
    /// <para>
    /// 判据：超过阈值没有进展 → 落一条记录并返回 true（调用方据此推送一次）；
    /// 同一段停滞只报一次，后续不再重复，避免整夜轰炸。
    /// </para>
    /// </summary>
    public bool CheckNoProgress(DateTimeOffset now, out TimeSpan stalledFor)
    {
        lock (_gate)
        {
            stalledFor = now - _lastProgressAt;

            if (_verdict != null) return false;
            if (_phase is RunPhase.Idle or RunPhase.Launching) return false;
            if (_noProgressAlerted) return false;
            if (stalledFor < NoProgressThreshold) return false;

            _noProgressAlerted = true;
            _noProgressAlertCount++;
            _phase = RunPhase.NoProgress;
            Record(
                RunPhase.NoProgress,
                $"已经 {FormatSpan(stalledFor)} 没有任何进展",
                _lastProgressAt,
                now,
                now,
                null);
            return true;
        }
    }

    /// <summary>
    /// 人工终止（用户点了停止）。
    ///
    /// <para>
    /// 落定成 <see cref="RunPhase.Stopped"/>，不是 <see cref="RunPhase.Failed"/>。
    /// 以前这里判失败，界面就会写「已失败」——用户明明是自己按的停止，却被告知跑砸了；
    /// 而且失败会触发下一趟的橙色重跑提示，等于替他记了一笔他没犯的错。
    /// </para>
    /// </summary>
    public RunVerdict? Abort(string reason, DateTimeOffset now)
    {
        lock (_gate)
        {
            if (_verdict != null) return null;
            return Decide(RunPhase.Stopped, reason, now, now, null, null);
        }
    }

    private RunVerdict Decide(
        RunPhase phase,
        string reason,
        DateTimeOffset signalAt,
        DateTimeOffset decidedAt,
        int? exitCode,
        RunSignalKind? fromSignal)
    {
        var verdict = new RunVerdict(phase, reason, decidedAt, exitCode, fromSignal);
        _verdict = verdict;
        _phase = phase;
        _endedAt = decidedAt;
        Record(phase, reason, signalAt, decidedAt, decidedAt, exitCode);
        return verdict;
    }

    private void Record(
        RunPhase phase,
        string reason,
        DateTimeOffset signalAt,
        DateTimeOffset decidedAt,
        DateTimeOffset recordedAt,
        int? exitCode)
    {
        _records.Add(new RunRecord(phase, reason, signalAt, decidedAt, recordedAt, exitCode));
    }

    /// <summary>把时长说成人话。超过一小时就说小时，避免「97 分钟」这种要心算的写法。</summary>
    internal static string FormatSpan(TimeSpan span)
    {
        if (span.TotalMinutes < 1) return $"{Math.Max(1, (int)span.TotalSeconds)} 秒";
        if (span.TotalMinutes < 60) return $"{(int)span.TotalMinutes} 分钟";
        int hours = (int)span.TotalHours;
        int minutes = span.Minutes;
        return minutes == 0 ? $"{hours} 小时" : $"{hours} 小时 {minutes} 分钟";
    }
}
