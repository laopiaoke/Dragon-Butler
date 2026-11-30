namespace DragonButler.Core.M1;

/// <summary>一次「喊人」的结果。</summary>
public enum NotifyOutcome
{
    /// <summary>送出去了。</summary>
    Sent = 0,

    /// <summary>通道自己不可用（没配置、地址错、端口绑不上）。</summary>
    ChannelUnavailable = 1,

    /// <summary>通道在，但这次没送出去（超时、远端报错）。</summary>
    Failed = 2,
}

/// <summary>
/// 一条「喊人」的记录。<see cref="Outcome"/> 不是 <see cref="NotifyOutcome.Sent"/> 时，
/// <see cref="Detail"/> 必须能让人看出「喊了但没喊通」，不许只写一句「发送失败」。
/// </summary>
public sealed record NotifyRecord(
    DateTimeOffset At,
    string Title,
    NotifyOutcome Outcome,
    string Detail);

/// <summary>
/// 喊人的通道抽象。实现方（App 层）负责真的去发；这里只负责
/// <b>把结果如实记下来</b>，以及判断「通道还能不能用」。
///
/// <para>
/// 存在的理由：v1 里推送失败只写一行日志，用户看不到；而推送是「喊我」的唯一实现，
/// 推送没了整条链就哑了。这个类把「喊了」和「喊通了」分开记，让失败本身也可查。
/// </para>
/// </summary>
public sealed class NotifyLedger
{
    private readonly object _gate = new();
    private readonly List<NotifyRecord> _records = new();
    private bool _channelAvailable = true;
    private string _channelProblem = "";

    /// <summary>通道当前是否可用。绑端口失败之类的事件会把它置为 false。</summary>
    public bool ChannelAvailable
    {
        get { lock (_gate) return _channelAvailable; }
    }

    /// <summary>通道不可用的原因（人话）。可用时为空串。</summary>
    public string ChannelProblem
    {
        get { lock (_gate) return _channelProblem; }
    }

    public IReadOnlyList<NotifyRecord> Records
    {
        get { lock (_gate) return _records.ToArray(); }
    }

    /// <summary>
    /// 通道不可用了。记一条，并把状态置为不可用。
    ///
    /// <para>
    /// 这条本身不推送——推不出去才走到这里的。它要出现在界面上，
    /// 让用户知道「今晚喊你可能喊不到」。
    /// </para>
    /// </summary>
    public NotifyRecord MarkChannelUnavailable(string reason, DateTimeOffset now)
    {
        lock (_gate)
        {
            _channelAvailable = false;
            _channelProblem = reason;
            var record = new NotifyRecord(
                now,
                "推送通道不可用",
                NotifyOutcome.ChannelUnavailable,
                reason + "——今晚出问题时喊不到你，判定本身不受影响。");
            _records.Add(record);
            return record;
        }
    }

    /// <summary>通道恢复了（用户改好设置、换了端口）。</summary>
    public void MarkChannelAvailable()
    {
        lock (_gate)
        {
            _channelAvailable = true;
            _channelProblem = "";
        }
    }

    /// <summary>记一次发送结果。</summary>
    public NotifyRecord Record(string title, NotifyOutcome outcome, string detail, DateTimeOffset now)
    {
        lock (_gate)
        {
            var record = new NotifyRecord(now, title, outcome, detail);
            _records.Add(record);
            return record;
        }
    }

    /// <summary>
    /// 通道不可用时，本该发出去的这条改成什么样子。返回 null 表示照常发。
    ///
    /// <para>
    /// 判据里的「推送失败不得静默吞掉」在这里落地：通道坏着的时候，
    /// 调用方拿到的是「这条没发，原因是通道不可用」，而不是以为发出去了。
    /// </para>
    /// </summary>
    public string? BlockedReason()
    {
        lock (_gate) return _channelAvailable ? null : _channelProblem;
    }
}
