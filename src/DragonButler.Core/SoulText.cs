namespace DragonButler.Core;

/// <summary>
/// 灵魂句的唯一出处。
///
/// v2 / M0：这句话在 v1 里散落在 <c>MainWindow.xaml.cs</c> 的字符串字面量中，
/// 只在 UIA 断言里被「全文比对」间接保护。搬到 Core 之后有三个好处：
/// 一是有名字可以引用，二是能写单元测试锁住全文，三是 WPF 壳与将来的
/// 其他前端都从同一个常量取，不会再出现两个抄本对不上。
///
/// <para>
/// <b>不许改这一行。</b>要挪位置可以（迁移），改字不行（含改标点、改空格、
/// 改语气）。破折号前后不留空格，句末有句号。改动这条会被
/// <c>SoulTextTests</c> 与 <c>UiSmokeTests</c> 同时拦下。
/// </para>
/// </summary>
public static class SoulText
{
    /// <summary>插件页空态那句话的完整版。</summary>
    public const string PluginEmpty =
        "现在一个插件都没有。这不影响任何功能——管家自己就能跑完一套。";

    /// <summary>
    /// 这句话的长度（按字符计）。测试拿它做一道显式的护栏：
    /// 常量被改成别的等长句子时，正文比对仍会失败；
    /// 但有人误删半个字符时，这条会给出更直白的报错。
    /// </summary>
    public static int PluginEmptyLength => PluginEmpty.Length;
}
