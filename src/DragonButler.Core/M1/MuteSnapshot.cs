using System;
using System.Globalization;

namespace DragonButler.Core.M1;

/// <summary>
/// 开跑那一刻系统声音的样子。恢复就是照这个样子往回摆。
///
/// <para>
/// 为什么必须记下这个，而不是结束时「一律取消静音」：用户本来就把电脑静着，
/// 我们替他打开了声音，等于替用户做了决定。这类「帮倒忙」比不帮忙更让人恼。
/// </para>
/// </summary>
public sealed record MuteSnapshot
{
    /// <summary>开跑前系统是不是静音的。</summary>
    public bool Muted { get; init; }

    /// <summary>
    /// 开跑前的主音量，0～1。拿不到时是 <see cref="UnknownVolume"/>。
    /// </summary>
    public float Volume { get; init; } = UnknownVolume;

    /// <summary>拿不到音量时用的哨兵值。负数不可能是真实音量。</summary>
    public const float UnknownVolume = -1f;

    /// <summary>音量是不是拿到了。</summary>
    public bool HasVolume => Volume >= 0f;

    /// <summary>音量百分比；拿不到就是 -1。</summary>
    public int Percent => HasVolume ? (int)Math.Round(Volume * 100, MidpointRounding.AwayFromZero) : -1;

    /// <summary>给人看的一句话：「静音」或「35%」。</summary>
    public string Describe()
    {
        if (Muted) return "静音";
        return HasVolume ? Percent.ToString(CultureInfo.InvariantCulture) + "%" : "音量未知";
    }

    /// <summary>留痕用：开跑时写了什么。</summary>
    public string DescribeMuted() => "已静音（开跑前是 " + Describe() + "）";

    /// <summary>留痕用：恢复时写了什么。</summary>
    public string DescribeRestored()
    {
        return Muted
            ? "已恢复：开跑前本来就是静音，保持静音"
            : "已恢复到开跑前音量（" + Describe() + "）";
    }
}

/// <summary>
/// 静音这件事的规矩。放在 Core 里，是为了能被单元测试反复摆弄——
/// 真去改系统音量那种测试跑一遍就会把测试机的音量搅乱。
/// </summary>
public static class MuteRules
{
    /// <summary>开关开着就该静音。</summary>
    public static bool ShouldMute(bool enabled) => enabled;

    /// <summary>
    /// 恢复动作的三选一：什么都不做 / 取消静音 / 连音量一起摆回去。
    ///
    /// <para>
    /// 开跑前是静音 → 只把静音标志摆回去（音量值本来就没被我们改过，不动它）。
    /// 开跑前不是静音 → 取消静音；如果当时拿到了音量，也把音量摆回去。
    /// </para>
    /// </summary>
    public static RestoreAction Plan(MuteSnapshot before)
    {
        if (before.Muted) return RestoreAction.KeepMuted;
        return before.HasVolume ? RestoreAction.UnmuteAndRestoreVolume : RestoreAction.UnmuteOnly;
    }

    /// <summary>留痕里「为什么结束」的三种说法，与 <see cref="RunPhase"/> 对齐。</summary>
    public static string DescribeEnding(RunPhase phase)
    {
        return phase switch
        {
            RunPhase.Succeeded => "一条龙跑完了",
            RunPhase.Failed => "一条龙失败了",
            RunPhase.Stopped => "你手动停下了这一趟",
            RunPhase.NoProgress => "一条龙卡住之后停下了",
            _ => "这一趟结束了",
        };
    }
}

/// <summary>恢复时到底要动哪几样。</summary>
public enum RestoreAction
{
    /// <summary>开跑前就是静音：把静音摆回去，不动音量。</summary>
    KeepMuted = 0,

    /// <summary>开跑前有声音但拿不到音量：只取消静音。</summary>
    UnmuteOnly = 1,

    /// <summary>开跑前有声音且有音量：取消静音并把音量摆回去。</summary>
    UnmuteAndRestoreVolume = 2,
}
