namespace DragonButler.Core.M1;

/// <summary>
/// 一次运行走到哪一步。
///
/// <para>
/// 这里刻意分得比界面细：界面上用户只需要看四种（运行中 / 已失败 / 无进展 / 重跑），
/// 而内部要能区分「进程还活着但没进展」与「进程已退出、还在等完成信号」——
/// 这两种在界面上都得说人话，但判定逻辑完全不同，混成一个枚举值以后必然要拆。
/// </para>
/// </summary>
public enum RunPhase
{
    /// <summary>还没开始。</summary>
    Idle = 0,

    /// <summary>正在启动进程、挂接信号源。</summary>
    Launching = 1,

    /// <summary>进程在跑，主信号还没到。</summary>
    Running = 2,

    /// <summary>进程已经退出了（退出码 0），但主信号还没到，在等它。</summary>
    WaitingAfterExit = 3,

    /// <summary>判成功。</summary>
    Succeeded = 4,

    /// <summary>判失败（非零退出 / 信号源挂不上 / 主信号被判不可信）。</summary>
    Failed = 5,

    /// <summary>没有进展超过阈值，已喊过一次。</summary>
    NoProgress = 6,

    /// <summary>
    /// 用户自己点了「停下」。
    ///
    /// <para>
    /// 单独一个状态，不复用 <see cref="Failed"/>：失败是「它没跑成」，停下是「我不跑了」。
    /// 两者在界面上必须分开写——把用户的决定显示成「已失败」，他下次会以为是自己把程序搞坏了；
    /// 而且「失败」会触发下一趟的橙色重跑提示，主动停下不该被追着提醒。
    /// </para>
    /// </summary>
    Stopped = 7,
}

/// <summary>一次运行里可能收到的信号种类。</summary>
public enum RunSignalKind
{
    /// <summary>有进展（日志增长、任务切换之类的活证据）。</summary>
    Progress = 0,

    /// <summary>进程退出，带退出码。</summary>
    ProcessExit = 1,

    /// <summary>日志命中完成锚点。</summary>
    LogPattern = 2,

    /// <summary>跑满设定时长。</summary>
    Duration = 3,

    /// <summary>外部推来的 webhook 事件。</summary>
    Webhook = 4,
}

/// <summary>
/// 一个信号。时间戳是信号<b>发生</b>的时刻，不是我们处理它的时刻——
/// 「非零退出 1 秒内留痕」这条判据能不能成立，全靠这个区分。
/// </summary>
public readonly record struct RunSignal(RunSignalKind Kind, DateTimeOffset At, int? ExitCode = null);

/// <summary>
/// 判定结果。一旦产生就不再变，后面再来的信号不会翻案。
///
/// <para>
/// v1 栽过的地方：非零退出被忽略之后什么都没留下，下一个副信号到达就把状态推成成功。
/// 所以这里把「证据」和「结论」绑成一个不可变对象，锁存之后谁都改不了。
/// </para>
/// </summary>
public sealed record RunVerdict(
    RunPhase Phase,
    string Reason,
    DateTimeOffset DecidedAt,
    int? ExitCode,
    RunSignalKind? FromSignal);

/// <summary>
/// 一条留痕。用户能看见的记录单位。
///
/// <para>
/// 三个时刻是有意分开的，取证时靠它们分辨「机器慢」和「代码没接」：
/// <list type="bullet">
/// <item><see cref="SignalAt"/>：事件真的发生在什么时候（进程退出那一刻、日志那一行的时间）。</item>
/// <item><see cref="DecidedAt"/>：判定给出的时刻。</item>
/// <item><see cref="RecordedAt"/>：这条留痕写下来的时刻。</item>
/// </list>
/// 判据里的「N ≤ 1 秒」量的是 <see cref="SignalAt"/> → <see cref="RecordedAt"/>，
/// 因为用户感受到的是「出事了到我能看见」，不是「代码内部转了几圈」。
/// </para>
/// </summary>
public sealed record RunRecord(
    RunPhase Phase,
    string Reason,
    DateTimeOffset SignalAt,
    DateTimeOffset DecidedAt,
    DateTimeOffset RecordedAt,
    int? ExitCode)
{
    /// <summary>从信号发生到留痕落账的真实延迟。</summary>
    public TimeSpan Latency => RecordedAt - SignalAt;

    /// <summary>
    /// 这条是否在 1 秒内落了账。判据 X-06 的直接体现。
    /// </summary>
    /// <remarks>
    /// 负数（记录时刻早于信号时刻，只可能来自时钟回拨或调用方传错）
    /// 也算不达标——宁可让测试红一次，也不要让一条「看起来 0 毫秒」的记录混过去。
    /// </remarks>
    public bool LatchedWithinOneSecond => Latency >= TimeSpan.Zero && Latency <= TimeSpan.FromSeconds(1);
}
