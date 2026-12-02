namespace DragonButler.Core.M1;

/// <summary>这一趟是怎么结束的。关机前要按它决定关不关、以及留痕里怎么写。</summary>
public enum RunEndKind
{
    /// <summary>没结束，或者结束得莫名其妙（不该触发关机）。</summary>
    Unknown = 0,

    /// <summary>跑完了。</summary>
    Succeeded = 1,

    /// <summary>跑失败了（崩溃、超时、主信号判不可信都算）。</summary>
    Failed = 2,

    /// <summary>用户自己点了「停下」。</summary>
    Stopped = 3,
}

/// <summary>
/// 关机前的反悔窗口。
///
/// <para>
/// 这里只管「还剩几秒、该不该关、能不能取消」，不发任何命令——
/// 真去关机的动作在 App 层（<c>SystemShutdown</c>），Core 层要保持能被单元测试
/// 反复摆弄而不动到这台机器。
/// </para>
///
/// <para>
/// 为什么手动停下默认不关：用户点「停下」的那一刻，人一定在电脑前。
/// 这时候替他关机，等于他刚说「先别跑」就被告知「已经给你关了」。
/// 所以默认只对「跑完」和「失败」动手，手动停下要另外勾一次。
/// </para>
/// </summary>
public sealed class ShutdownCountdown
{
    /// <summary>默认的反悔时间。一分钟够把手从鼠标上抬起来。</summary>
    public const int DefaultSeconds = 60;

    /// <summary>允许的上限，防止有人填一天然后忘了。</summary>
    public const int MaxSeconds = 600;

    private readonly object _gate = new();

    private bool _active;
    private bool _fired;
    private DateTimeOffset _deadline;
    private RunEndKind _kind;
    private string _reason = "";

    /// <summary>倒计时是不是正走着。</summary>
    public bool IsActive
    {
        get { lock (_gate) return _active; }
    }

    /// <summary>这一轮已经到点触发过了。</summary>
    public bool HasFired
    {
        get { lock (_gate) return _fired; }
    }

    /// <summary>这一轮是因为哪种结束才武装的。</summary>
    public RunEndKind Kind
    {
        get { lock (_gate) return _kind; }
    }

    /// <summary>武装时的原因原文（判定机给的那句）。</summary>
    public string Reason
    {
        get { lock (_gate) return _reason; }
    }

    /// <summary>到点那一刻。</summary>
    public DateTimeOffset Deadline
    {
        get { lock (_gate) return _deadline; }
    }

    /// <summary>把判定结果翻译成「怎么结束的」。</summary>
    public static RunEndKind KindOf(RunPhase phase) => phase switch
    {
        RunPhase.Succeeded => RunEndKind.Succeeded,
        RunPhase.Failed => RunEndKind.Failed,
        RunPhase.Stopped => RunEndKind.Stopped,
        _ => RunEndKind.Unknown,
    };

    /// <summary>
    /// 这一趟结束该不该关电脑。
    ///
    /// <para>
    /// 判据只有三条：开关开着、结束方式认得出来、手动停下时用户勾了「手动停止也关机」。
    /// 不判断「用户是不是还在用电脑」——那是另一套机制，本版本没有。
    /// </para>
    /// </summary>
    public static bool ShouldArm(RunPhase phase, bool enabled, bool onManualStop)
    {
        if (!enabled) return false;

        return KindOf(phase) switch
        {
            RunEndKind.Succeeded => true,
            RunEndKind.Failed => true,
            RunEndKind.Stopped => onManualStop,
            _ => false,
        };
    }

    /// <summary>说人话：这一趟是怎么结束的。</summary>
    public static string DescribeKind(RunEndKind kind) => kind switch
    {
        RunEndKind.Succeeded => "一条龙跑完了",
        RunEndKind.Failed => "一条龙失败了",
        RunEndKind.Stopped => "你手动停下了这一趟",
        _ => "这一趟结束了",
    };

    /// <summary>把秒数收进合法范围。</summary>
    public static int ClampSeconds(int seconds)
        => seconds < 1 ? 1 : seconds > MaxSeconds ? MaxSeconds : seconds;

    /// <summary>
    /// 开一个反悔窗口。已经有一个在走的时候返回 false，不覆盖——
    /// 覆盖会让用户看着跳动的秒数突然变长，像在耍赖。
    /// </summary>
    public bool Arm(RunEndKind kind, string reason, DateTimeOffset now, int seconds = DefaultSeconds)
    {
        lock (_gate)
        {
            if (_active) return false;

            int span = ClampSeconds(seconds);
            _active = true;
            _fired = false;
            _kind = kind;
            _reason = reason ?? "";
            _deadline = now.AddSeconds(span);
            return true;
        }
    }

    /// <summary>还剩几秒（向上取整，所以「1 秒」不会显示成 0）。</summary>
    public int RemainingSeconds(DateTimeOffset now)
    {
        lock (_gate)
        {
            if (!_active) return 0;

            TimeSpan left = _deadline - now;
            if (left <= TimeSpan.Zero) return 0;

            return (int)Math.Ceiling(left.TotalSeconds);
        }
    }

    /// <summary>到点了没有。</summary>
    public bool IsDue(DateTimeOffset now)
    {
        lock (_gate) return _active && now >= _deadline;
    }

    /// <summary>
    /// 到点就消耗掉这一轮（只成功一次）。返回 true 表示「这一次该真去关机了」。
    ///
    /// <para>
    /// 之所以要「只成功一次」：轮询是每半秒一次，不做这个幂等，
    /// 一次倒计时会发好几次关机命令，日志里会出现一串重复。
    /// </para>
    /// </summary>
    public bool TryFire(DateTimeOffset now)
    {
        lock (_gate)
        {
            if (!_active || _fired || now < _deadline) return false;

            _fired = true;
            _active = false;
            return true;
        }
    }

    /// <summary>取消这一轮。有在走才返回 true。</summary>
    public bool Cancel()
    {
        lock (_gate)
        {
            if (!_active) return false;

            _active = false;
            return true;
        }
    }
}
