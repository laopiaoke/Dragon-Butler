namespace DragonButler.Core.M1;

/// <summary>
/// 「每天几点跑」这一条定时。纯算术：给它一个「现在」，它还你「下一次是几点」。
///
/// <para>
/// 为什么要单独一个类：这段逻辑全是边界（跨天、刚过点、正好整点），
/// 混在界面里就只能靠"看它弹没弹"来验，而那要等一整天。
/// 放在这里，测试可以直接喂 23:59 和 00:00。
/// </para>
/// </summary>
public sealed record DailySchedule
{
    /// <summary>出厂默认：凌晨两点。半夜挂机是这东西的主要用途。</summary>
    public static readonly TimeOnly DefaultTime = new(2, 0);

    public DailySchedule(bool enabled, TimeOnly time)
    {
        Enabled = enabled;
        Time = time;
    }

    public bool Enabled { get; }

    public TimeOnly Time { get; }

    /// <summary>关掉时的空定时。界面拿它表示「没设」。</summary>
    public static DailySchedule Off => new(false, DefaultTime);

    /// <summary>
    /// 从 <paramref name="now"/> 往后数，下一次该跑的时刻。
    ///
    /// <para>
    /// 已经过了今天的点就算明天——这条很重要：程序早上九点打开、定时是凌晨两点，
    /// 它不该立刻补跑一次。用户设的是「每天两点」，不是「一开程序就跑」。
    /// </para>
    /// </summary>
    public DateTimeOffset? NextOccurrence(DateTimeOffset now)
    {
        if (!Enabled) return null;

        var today = new DateTimeOffset(
            now.Year, now.Month, now.Day, Time.Hour, Time.Minute, 0, now.Offset);

        return today > now ? today : today.AddDays(1);
    }

    /// <summary>到点了没有。到点了就该跑，没到就继续等。</summary>
    public bool IsDue(DateTimeOffset now, DateTimeOffset? nextAt)
        => Enabled && nextAt is { } at && now >= at;

    /// <summary>
    /// 「下一次：明天 02:00」。界面上必须让人一眼确认自己设对了——
    /// 只说「已设定时」等于没说，用户没法判断自己填的是 02:00 还是 20:00。
    /// </summary>
    public string DescribeNext(DateTimeOffset now)
    {
        if (!Enabled) return "定时已取消。";

        DateTimeOffset? next = NextOccurrence(now);
        if (next is not { } at) return "定时已取消。";

        int days = (at.Date - now.Date).Days;
        string day = days switch
        {
            0 => "今天",
            1 => "明天",
            2 => "后天",
            _ => $"{at.Month} 月 {at.Day} 日",
        };

        return $"下一次：{day} {at:HH:mm}";
    }

    /// <summary>把用户填的字符串读成时刻。允许 <c>2:00</c>、<c>02:00</c>、<c>0200</c>。</summary>
    public static bool TryParse(string? text, out TimeOnly time)
    {
        time = DefaultTime;
        string raw = (text ?? "").Trim();
        if (raw.Length == 0) return false;

        if (raw.Contains(':') || raw.Contains('：'))
        {
            string normalized = raw.Replace('：', ':');
            string[] parts = normalized.Split(':');
            if (parts.Length != 2) return false;
            if (!int.TryParse(parts[0], out int h1) || !int.TryParse(parts[1], out int m1)) return false;
            if (h1 < 0 || h1 > 23 || m1 < 0 || m1 > 59) return false;
            time = new TimeOnly(h1, m1);
            return true;
        }

        // 「2000」这种四位写法也认：数字小键盘上敲出来就是它。
        if (raw.Length == 4 && int.TryParse(raw, out int four))
        {
            int h4 = four / 100;
            int m4 = four % 100;
            if (h4 > 23 || m4 > 59) return false;
            time = new TimeOnly(h4, m4);
            return true;
        }

        return false;
    }

    /// <summary>读不出来的就退回默认值。定时这种"读错了会半夜不跑"的东西，不能抛。</summary>
    public static TimeOnly ParseOrDefault(string? text)
        => TryParse(text, out TimeOnly time) ? time : DefaultTime;

    /// <summary>写回设置文件时用的格式，固定两位，读的人和机器都不会误会。</summary>
    public static string Format(TimeOnly time) => $"{time.Hour:00}:{time.Minute:00}";
}
