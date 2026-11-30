namespace DragonButler.Core.M1;

/// <summary>
/// 「接着跑」这件事该不该提醒用户重跑。
///
/// <para>
/// 背景：一趟跑了一半崩掉，当晚没有任何工具写过「完成」。第二天点「接着跑」，
/// 现有判据（今天跑过哪些）会把整队从头再跑一遍。用户以为自己是在续，实际是重跑。
/// 产品裁决 4 要求 M1 只做诚实化：行为不改，但必须留痕 + 推送
/// 「本次将从第 1 个工具重跑」。
/// </para>
///
/// <para>
/// 这个类只回答「要不要告知」，不回答「要不要重跑」——后者 M5+ 才有断点续跑。
/// </para>
/// </summary>
public static class ResumeHonesty
{
    /// <summary>
    /// 上一次运行崩在半路、今天一个工具都没写过完成 → 本次是重跑。
    /// </summary>
    /// <param name="lastRunCrashed">上一趟是崩溃/失败结束的（不是正常跑完，也不是用户主动停）。</param>
    /// <param name="completedToday">今天已经写过「完成」的工具数。</param>
    public static bool LooksLikeFullRestart(bool lastRunCrashed, int completedToday)
        => lastRunCrashed && completedToday == 0;

    /// <summary>
    /// 给用户看的告知文案。数字是「从第几个工具重跑」，M1 固定为第 1 个
    /// （断点续跑还没做），但文案里写出来，用户才知道自己面对的是什么。
    /// </summary>
    public static string DescribeRestart(string? lastFailureReason)
    {
        string tail = string.IsNullOrWhiteSpace(lastFailureReason)
            ? ""
            : $"上一趟是这么结束的：{lastFailureReason}。";

        return "本次将从第 1 个工具重跑，不是接着上次的位置继续。" + tail
             + "断点续跑还没做，这里先把话说清楚，免得你以为续上了。";
    }
}
