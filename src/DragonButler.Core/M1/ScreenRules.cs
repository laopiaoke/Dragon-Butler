namespace DragonButler.Core.M1;

/// <summary>
/// 「一条龙运行时关屏」的规矩。
///
/// <para>
/// 规矩只有一条：开关开着就关，关着就一下都别碰。看起来单薄，
/// 但把它单独拎出来，是为了让「开关关着时绝不能有任何动作」这句能被单元测试守住——
/// 这类功能最坏的样子就是用户明明关掉了开关，半夜屏幕还是黑了一下。
/// </para>
/// </summary>
public static class ScreenRules
{
    /// <summary>这一趟要不要关屏。</summary>
    public static bool ShouldBlank(bool enabled) => enabled;

    /// <summary>
    /// 「这一趟是怎么结束的」，给留痕用。
    ///
    /// <para>
    /// 直接借静音那边的话术：跑完 / 失败 / 卡住 / 手动停，四个说法已经在那一档
    /// 定过一遍了，这里再抄一份只会在两处慢慢长歪。
    /// </para>
    /// </summary>
    public static string DescribeEnding(RunPhase phase) => MuteRules.DescribeEnding(phase);
}
