namespace DragonButler.Core.M1;

/// <summary>一次推送尝试的结果。</summary>
public readonly record struct PushResult(bool Delivered, string Detail)
{
    /// <summary>送出去了。</summary>
    public static PushResult Sent(string detail = "") => new(true, detail);

    /// <summary>通道没配好/绑不上，这条压根没发出去。</summary>
    public static PushResult NotConfigured(string detail) => new(false, detail);
}

/// <summary>
/// 喊人的出口。App 层实现它，Core 只依赖这个接口。
///
/// <para>
/// 之所以要这一层：判定与「怎么喊」必须分开——判定在 Core 里能测，
/// 而「本机有没有推送通道」是环境事实，不该混进判定逻辑。
/// </para>
/// </summary>
public interface IPushSink
{
    PushResult Send(string title, string body);
}

/// <summary>
/// v2 M1 的默认出口：没有通道。
///
/// <para>
/// 它不假装发送成功——返回「没配」并说明原因。M3 接上真推送时换实现即可，
/// 判定侧一行都不用改。
/// </para>
/// </summary>
public sealed class NoChannelPushSink : IPushSink
{
    public PushResult Send(string title, string body)
        => PushResult.NotConfigured("v2 M1 还没有接入推送渠道，这条只记在本地留痕里。");
}
