using System.Text.Json;

namespace DragonButler.Core.M1;

/// <summary>
/// 「管家把屏幕关了」这件事的现场记录，写进磁盘留给看门狗读。
///
/// <para>
/// 和静音那份不一样的只有一点：屏幕没有「开跑前是什么样」需要记。
/// 显示器要么亮着要么黑着，用户自己关掉显示器（按物理电源键）我们看不出、
/// 也不该管，所以这里只记「我们动过手」这一件事。
/// </para>
///
/// <para>
/// 记了就必须还：文件在 = 屏幕是我们关的，收尾要亮回来；文件不在 = 与我们无关。
/// </para>
/// </summary>
public sealed record ScreenGuardState
{
    /// <summary>主人进程号。看门狗盯着它，它没了就替你亮屏。</summary>
    public int ParentPid { get; init; }

    /// <summary>什么时候关的，给人看。</summary>
    public string StartedAt { get; init; } = "";

    /// <summary>为什么关（「手动开跑」/「定时触发：每天 02:00」），留痕里有用。</summary>
    public string Reason { get; init; } = "";

    public static ScreenGuardState Create(int parentPid, DateTimeOffset now, string reason) => new()
    {
        ParentPid = parentPid,
        StartedAt = now.ToString("yyyy-MM-dd HH:mm:ss"),
        Reason = reason ?? "",
    };

    public string ToJson() => JsonSerializer.Serialize(this);

    public static ScreenGuardState? TryParse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;

        try
        {
            ScreenGuardState? state = JsonSerializer.Deserialize<ScreenGuardState>(json);
            if (state == null) return null;
            if (state.ParentPid <= 0) return null;
            return state;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>给人看的一句话。</summary>
    public string Describe()
        => Reason.Length == 0 ? "屏幕是管家关的" : "屏幕是管家关的（" + Reason + "）";
}
