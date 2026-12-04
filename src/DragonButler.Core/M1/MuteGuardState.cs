using System;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DragonButler.Core.M1;

/// <summary>
/// 静音状态的落盘记录。写它的唯一理由，是「程序被杀了，声音也得回来」。
///
/// <para>
/// 内存里记着开跑前的音量是不够的：进程一没，那份内存跟着没。
/// 把「谁静的音、静之前是什么样」写在磁盘上，看门狗进程或者下一次启动才捡得回来。
/// </para>
/// </summary>
public sealed record MuteGuardState
{
    /// <summary>静音那一刻的管家进程号。看门狗靠它判断主子还在不在。</summary>
    public int ParentPid { get; init; }

    /// <summary>静音之前是不是本来就静着。</summary>
    public bool Muted { get; init; }

    /// <summary>静音之前的主音量，0～1；拿不到是负的。</summary>
    public float Volume { get; init; } = MuteSnapshot.UnknownVolume;

    /// <summary>什么时候静的，写下来方便第二天对时间。</summary>
    public string StartedAt { get; init; } = "";

    /// <summary>为什么静音（「手动开跑」「定时触发」）。</summary>
    public string Reason { get; init; } = "";

    /// <summary>还原成快照。</summary>
    public MuteSnapshot ToSnapshot() => new() { Muted = Muted, Volume = Volume };

    /// <summary>照当前这一刻造一条记录。</summary>
    public static MuteGuardState Create(int parentPid, MuteSnapshot before, DateTimeOffset now, string reason)
    {
        return new MuteGuardState
        {
            ParentPid = parentPid,
            Muted = before.Muted,
            Volume = before.Volume,
            StartedAt = now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            Reason = reason ?? "",
        };
    }

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    /// <summary>写成一行 JSON。</summary>
    public string ToJson() => JsonSerializer.Serialize(this, Json);

    /// <summary>读回来。读不懂就是 null——宁可当作没有记录，也不要抛。</summary>
    public static MuteGuardState? TryParse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;

        try
        {
            return JsonSerializer.Deserialize<MuteGuardState>(json, Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>留痕里那句人话。</summary>
    public string Describe() => ToSnapshot().Describe();
}
