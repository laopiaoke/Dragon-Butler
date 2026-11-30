using DragonButler.Core.M1;

namespace DragonButler.App.M1;

/// <summary>
/// 一条演示用的一条龙：不真的启动 BetterGI，只把「一次运行会收到哪些信号」
/// 按真实时序喂给 <see cref="RunSupervisor"/>。
///
/// <para>
/// 为什么要这一层：M1 要证明的是<b>判定链</b>，不是挂机本身。把信号注射进来，
/// 才能在没有 BGI 的机器上、在几秒钟里重放 11/27 那晚三种形态。
/// </para>
///
/// <para>
/// 时钟是<b>虚拟</b>的：<see cref="Now"/> 由外部推进。演示「30 分钟没进展」时
/// 直接把时钟拨过去，而不是真等半小时——界面显示的阈值始终是配置里那个真值，
/// 拨的是钟，不是阈值。
/// </para>
///
/// <para>
/// 每次触发前，如果上一轮已经定案，会先开新一轮并把上一轮的留痕收进
/// <see cref="History"/>。这模拟的是「昨晚跑过好几趟」：判定是逐轮独立的，
/// 留痕是连续累积的。
/// </para>
/// </summary>
public sealed class DemoRun
{
    private readonly RunSupervisor _supervisor;
    private readonly List<RunRecord> _history = new();

    /// <summary>虚拟时钟。真实实现里这里是 <see cref="DateTimeOffset.UtcNow"/>。</summary>
    public DateTimeOffset Now { get; private set; }

    public DemoRun(IPushSink push, TimeSpan threshold, DateTimeOffset start)
    {
        Now = start;
        _supervisor = new RunSupervisor(push, threshold);
    }

    public RunSupervisor Supervisor => _supervisor;

    /// <summary>已经结束的那些轮的留痕，按时间顺序。</summary>
    public IReadOnlyList<RunRecord> History => _history;

    /// <summary>
    /// 这一轮是不是「整队重跑」。判据：上一轮崩了、且今天还没有任何工具跑成。
    ///
    /// <para>
    /// 产品裁决 4：行为不改，但必须提前说清楚「本次从第 1 个工具重跑」。
    /// 这里算的是真值，不是界面自己猜的。
    /// </para>
    /// </summary>
    public bool IsRestart { get; private set; }

    /// <summary>重跑告知的正文；不是重跑时为空串。</summary>
    public string RestartNotice { get; private set; } = "";

    /// <summary>上一轮崩掉时留下的原因，给重跑告知引用。</summary>
    private string? _lastFailureReason;

    /// <summary>往前拨时钟。演示用。</summary>
    public void Advance(TimeSpan delta) => Now = Now.Add(delta);

    /// <summary>开始一轮新的运行：进程起来、信号源挂上。</summary>
    public void Start()
    {
        _supervisor.BeginRun(Now);
        _supervisor.SignalSourceAttached(Now);
    }

    /// <summary>
    /// 上一轮已经定案就先收起来、开新一轮。没定案就沿用当前轮——
    /// 演示里连点同一个按钮不该变成两轮。
    /// </summary>
    private void NextRoundIfDecided()
    {
        if (!_supervisor.IsDecided) return;

        RunVerdict? last = _supervisor.Verdict;
        if (last != null && last.Phase == RunPhase.Failed)
        {
            _lastFailureReason = last.Reason;
        }

        _history.AddRange(_supervisor.Records);
        Now = Now.AddMinutes(1);
        Start();
    }

    /// <summary>
    /// 模拟「第二天点接着跑」：上一趟崩了、当天一个工具都没跑成，
    /// 于是这次是整队重跑。返回给界面用的告知文案。
    /// </summary>
    public string TriggerRestart()
    {
        // 先确保有「上一轮崩了」这个前提：没有就当场造一次崩溃。
        if (_lastFailureReason == null)
        {
            if (!_supervisor.IsDecided) TriggerCrash(3);
            else NextRoundIfDecided();
            _lastFailureReason = _supervisor.Verdict?.Reason ?? "上一趟没跑完";
            _history.AddRange(_supervisor.Records);
            Now = Now.AddMinutes(1);
        }

        IsRestart = RunSupervisor.ShouldTellRestart(lastRunCrashed: true, completedToday: 0);
        RestartNotice = IsRestart
            ? RunSupervisor.DescribeRestart(_lastFailureReason)
            : "";

        Start();

        if (IsRestart)
        {
            _supervisor.OnSignal(new RunSignal(RunSignalKind.Progress, Now), Now);
            // 告知本身也要留痕，否则「说过了」只活在这个字符串里。
            _supervisor.Notifications.Record(
                "本次是整队重跑",
                NotifyOutcome.Sent,
                RestartNotice,
                Now);
        }

        return RestartNotice;
    }

    /// <summary>形态一：非零退出。11/27 的第一种。</summary>
    public void TriggerCrash(int exitCode = 3)
    {
        NextRoundIfDecided();
        Now = Now.AddSeconds(20);
        _supervisor.OnSignal(new RunSignal(RunSignalKind.ProcessExit, Now, exitCode), Now);
    }

    /// <summary>形态二：信号源挂不上。11/27 的第二种。</summary>
    public void TriggerSignalSourceFailure()
    {
        NextRoundIfDecided();
        _supervisor.BeginRun(Now);
        Now = Now.AddSeconds(1);
        _supervisor.SignalSourceFailed("进程退出信号源启动失败：拒绝访问", Now);
    }

    /// <summary>
    /// 形态三：进程还活着、但一直没有进展。11/27 的第三种（七小时盲区）。
    ///
    /// <para>
    /// 注意这里拨的是<b>时钟</b>：阈值仍是配置里的值，超时由「时间过去了」触发，
    /// 不是把阈值调小。演示与正式走的是同一条判定。
    /// </para>
    /// </summary>
    public void TriggerNoProgress()
    {
        NextRoundIfDecided();
        Now = Now.Add(_supervisor.NoProgressThreshold);
        _supervisor.Tick(Now);
    }

    /// <summary>正常跑完，用来证明「没事的时候不喊人」。</summary>
    public void TriggerSuccess()
    {
        NextRoundIfDecided();
        Now = Now.AddMinutes(18);
        _supervisor.OnSignal(new RunSignal(RunSignalKind.LogPattern, Now), Now);
    }
}
