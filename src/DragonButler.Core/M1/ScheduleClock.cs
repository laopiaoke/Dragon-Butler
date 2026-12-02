namespace DragonButler.Core.M1;

/// <summary>定时到点时的三种结果。</summary>
public enum ScheduleOutcome
{
    /// <summary>还没到点，什么也没发生。</summary>
    Idle = 0,

    /// <summary>到点了，该开跑了。</summary>
    Fire = 1,

    /// <summary>到点了，但上一趟还在跑——这一轮跳过，下一轮照常。</summary>
    SkippedBusy = 2,
}

/// <summary>
/// 定时的表。它只管一件事：什么时候该响。
///
/// <para>
/// 「上一趟还在跑就跳过」这条判断放在这里而不是界面里，是因为它必须能被测：
/// 到点那一刻正好在跑是极端情况，靠人蹲一晚上验不出来。
/// </para>
///
/// <para>
/// 敲响之后立刻把 <c>下一次</c> 推到明天——否则表会一直处于「已到点」，
/// 每秒都响一次。
/// </para>
/// </summary>
public sealed class ScheduleClock
{
    private readonly object _gate = new();
    private DateTimeOffset? _nextAt;

    /// <summary>下一次响铃的时刻；没设定时是 null。</summary>
    public DateTimeOffset? NextAt
    {
        get { lock (_gate) return _nextAt; }
    }

    /// <summary>
    /// 换了定时设置之后重新排期。<paramref name="now"/> 用来算「今天还是明天」。
    /// </summary>
    public void Reset(DailySchedule schedule, DateTimeOffset now)
    {
        lock (_gate)
        {
            _nextAt = schedule.NextOccurrence(now);
        }
    }

    /// <summary>
    /// 探一拍。<paramref name="busy"/> 表示上一趟还在跑。
    ///
    /// <para>
    /// 返回 <see cref="ScheduleOutcome.Fire"/> 或 <see cref="ScheduleOutcome.SkippedBusy"/>
    /// 之后，下一次已经推到明天了：调用方不需要自己再排一次。
    /// </para>
    /// </summary>
    public ScheduleOutcome Check(DailySchedule schedule, DateTimeOffset now, bool busy)
    {
        lock (_gate)
        {
            if (!schedule.Enabled)
            {
                _nextAt = null;
                return ScheduleOutcome.Idle;
            }

            // 表还没排或者设置刚改过：按当前设置重排一次，这一拍不响。
            if (_nextAt is not { } at)
            {
                _nextAt = schedule.NextOccurrence(now);
                return ScheduleOutcome.Idle;
            }

            if (now < at) return ScheduleOutcome.Idle;

            // 到点了。不管这一拍响不响，先把下一次排到明天——
            // 否则「上一趟还在跑」的那一分钟里会每秒判一次到点。
            _nextAt = at.AddDays(1);

            return busy ? ScheduleOutcome.SkippedBusy : ScheduleOutcome.Fire;
        }
    }

    /// <summary>取消定时：清掉表。</summary>
    public void Clear()
    {
        lock (_gate) _nextAt = null;
    }
}
