using System;
using System.Collections.Generic;
using System.Linq;

namespace DragonButler.Core.M2;

/// <summary>规则什么时候触发。本版只有三种，加新值时要同步 <see cref="RuleValidator"/> 与引擎的监听处。</summary>
public enum RuleTriggerKind
{
    /// <summary>每天到这个点。</summary>
    AtTime = 0,

    /// <summary>一条龙跑完（成功 / 失败 / 卡住 / 手动停都算）。</summary>
    RunFinished = 1,

    /// <summary>只能手动点「现在执行一次」，不会自己触发。</summary>
    Manual = 2,
}

/// <summary>规则要做什么。全部是已经上过真机的动作，本版不新增能力。</summary>
public enum RuleActionKind
{
    /// <summary>开跑一条龙。</summary>
    StartRun = 0,

    /// <summary>把系统声音静音。</summary>
    Mute = 1,

    /// <summary>把显示器关掉。</summary>
    ScreenOff = 2,

    /// <summary>关机（带反悔窗口，走现有的倒计时）。</summary>
    Shutdown = 3,
}

/// <summary>
/// 一条规则。
///
/// <para>
/// 刻意做成可变类而不是 record：这些对象从设置文件读出来、被界面改开关、
/// 再原样写回去，中间不产生副本，避免「我改的那一份和存盘的那一份不是同一个」。
/// </para>
///
/// <para>
/// <see cref="Id"/> 一旦发布就不能改——它是对外约定的锚点，改名等于丢配置。
/// </para>
/// </summary>
public sealed class RuleDefinition
{
    /// <summary>稳定标识。界面不显示它，但存盘与去重都靠它。</summary>
    public string Id { get; set; } = "";

    /// <summary>给人看的一句话。</summary>
    public string Name { get; set; } = "";

    /// <summary>这条规则参不参与。关掉 = 存在但不生效。</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>什么时候触发。</summary>
    public RuleTrigger Trigger { get; set; } = new();

    /// <summary>按下标顺序执行。</summary>
    public List<RuleAction> Actions { get; set; } = new();
}

/// <summary>触发条件。「到点」要带时间，另外两种不带参数。</summary>
public sealed class RuleTrigger
{
    public RuleTriggerKind Kind { get; set; } = RuleTriggerKind.Manual;

    /// <summary>
    /// 到点的时刻，<c>"02:00"</c> 这种写法。只有 <see cref="RuleTriggerKind.AtTime"/> 用它。
    ///
    /// <para>
    /// 存成字符串而不是 <c>TimeOnly</c>：设置文件要能被人手改，
    /// 手改错了应该是「这条规则读不出来」而不是「整份设置反序列化失败」。
    /// </para>
    /// </summary>
    public string Time { get; set; } = "";

    public static RuleTrigger AtTime(string time) => new() { Kind = RuleTriggerKind.AtTime, Time = time };

    public static RuleTrigger RunFinished() => new() { Kind = RuleTriggerKind.RunFinished };

    public static RuleTrigger Manual() => new() { Kind = RuleTriggerKind.Manual };
}

/// <summary>一个动作。本版四个动作都不带参数。</summary>
public sealed class RuleAction
{
    public RuleActionKind Kind { get; set; }

    public static RuleAction Of(RuleActionKind kind) => new() { Kind = kind };
}

/// <summary>
/// 校验结果。<see cref="Ok"/> 为 false 时 <see cref="Message"/> 是给人看的一句话，
/// 必须说清「为什么不行」而不是只说「规则无效」。
/// </summary>
public sealed record RuleCheck(bool Ok, string Message = "")
{
    public static RuleCheck Pass => new(true);

    public static RuleCheck Fail(string message) => new(false, message);
}

/// <summary>
/// 规则校验。保存时拦一次，加载时也拦一次——旧文件可能被人手改过。
///
/// <para>
/// 放在 Core 而不是界面：这些判断全是「这条规则会不会把事情做坏」，
/// 必须能被单元测试一条条摆弄，而不是靠点界面看它弹没弹。
/// </para>
/// </summary>
public static class RuleValidator
{
    /// <summary>动作清单为空时的原话。两处（保存 / 加载）共用，免得说法不一致。</summary>
    public const string EmptyActions = "这条规则没有任何动作，触发了也不知道该做什么。";

    /// <summary>一条龙结束后又开跑：会无限循环。</summary>
    public const string LoopByRunFinished =
        "「一条龙跑完」之后又去「开跑一条龙」，会一直循环跑下去。要定时跑请用「到点」。";

    /// <summary>同一种动作写了两遍。</summary>
    public const string DuplicateAction = "同一件事写了两遍，多半是填错了。";

    /// <summary>关机不在最后。</summary>
    public const string ShutdownNotLast = "关机之后列在后面的动作不会再执行。把关机放到最后，或者删掉后面的。";

    /// <summary>时间读不出来。</summary>
    public const string BadTime = "时间看不懂。写成 02:00 这样，或者 0200。";

    /// <summary>手动 + 关机：允许，但要提醒。</summary>
    public const string ManualShutdown =
        "手动执行一次就会关机。确认这是你要的。";

    /// <summary>
    /// 检查一条规则。返回值里 <see cref="RuleCheck.Ok"/> 为 true 也可能带 <see cref="RuleCheck.Message"/>——
    /// 那种情况是「能用，但你要知道」的提醒，界面上按提示色显示，不拦保存。
    /// </summary>
    public static RuleCheck Check(RuleDefinition rule)
    {
        if (rule == null) return RuleCheck.Fail("规则是空的。");

        if (string.IsNullOrWhiteSpace(rule.Id)) return RuleCheck.Fail("这条规则没有标识，重逢不上。");

        List<RuleAction> actions = rule.Actions ?? new List<RuleAction>();

        if (actions.Count == 0) return RuleCheck.Fail(EmptyActions);

        // 无限循环：一条龙结束后又去开跑一条龙。
        if (rule.Trigger != null
            && rule.Trigger.Kind == RuleTriggerKind.RunFinished
            && actions.Any(a => a.Kind == RuleActionKind.StartRun))
        {
            return RuleCheck.Fail(LoopByRunFinished);
        }

        // 同一种动作两次。四个动作全是「改本机一个状态」，重复一次没有第二种解释。
        RuleActionKind? dup = actions
            .GroupBy(a => a.Kind)
            .Where(g => g.Count() > 1)
            .Select(g => (RuleActionKind?)g.Key)
            .FirstOrDefault();
        if (dup is { } repeated) return RuleCheck.Fail($"{DuplicateAction}（{Describe(repeated)}写了两次）");

        // 关机之后还列着别的动作：那些动作永远不会执行。
        int shutdownAt = actions.FindIndex(a => a.Kind == RuleActionKind.Shutdown);
        if (shutdownAt >= 0 && shutdownAt != actions.Count - 1)
        {
            return RuleCheck.Fail(ShutdownNotLast);
        }

        // 到点：时间必须读得出来。
        if (rule.Trigger != null && rule.Trigger.Kind == RuleTriggerKind.AtTime)
        {
            if (!M1.DailySchedule.TryParse(rule.Trigger.Time, out _)) return RuleCheck.Fail(BadTime);
        }

        // 手动 + 关机：能用，但要说一句。
        if (rule.Trigger != null
            && rule.Trigger.Kind == RuleTriggerKind.Manual
            && actions.Any(a => a.Kind == RuleActionKind.Shutdown))
        {
            return new RuleCheck(true, ManualShutdown);
        }

        return RuleCheck.Pass;
    }

    /// <summary>检查一整张表：重复的 Id 会让去重和查找失效，所以也要拦。</summary>
    public static IReadOnlyList<string> CheckAll(IEnumerable<RuleDefinition> rules)
    {
        var problems = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (RuleDefinition rule in rules ?? Enumerable.Empty<RuleDefinition>())
        {
            RuleCheck check = Check(rule);
            if (!check.Ok)
            {
                string name = string.IsNullOrWhiteSpace(rule?.Name) ? rule?.Id ?? "（无名）" : rule!.Name;
                problems.Add($"{name}：{check.Message}");
                continue;
            }

            if (!seen.Add(rule!.Id))
            {
                problems.Add($"{rule.Name}：标识 {rule.Id} 和另一条规则重了，改一个不重复的。");
            }
        }

        return problems;
    }

    /// <summary>动作的中文名。界面、留痕、校验提示共用一份，避免三处写法不同。</summary>
    public static string Describe(RuleActionKind kind) => kind switch
    {
        RuleActionKind.StartRun => "开跑一条龙",
        RuleActionKind.Mute => "静音",
        RuleActionKind.ScreenOff => "关屏",
        RuleActionKind.Shutdown => "关机",
        _ => kind.ToString(),
    };

    /// <summary>触发条件的中文名。</summary>
    public static string Describe(RuleTriggerKind kind) => kind switch
    {
        RuleTriggerKind.AtTime => "到点",
        RuleTriggerKind.RunFinished => "一条龙结束",
        RuleTriggerKind.Manual => "手动",
        _ => kind.ToString(),
    };

    /// <summary>
    /// 「如果 <b>到点 02:00</b>，就 <b>静音 → 开跑一条龙</b>」。
    ///
    /// <para>
    /// 界面上每条规则都用这一句，用户不用学会「触发器」这种词。
    /// </para>
    /// </summary>
    public static string DescribeRule(RuleDefinition rule)
    {
        if (rule == null) return "（空规则）";

        string when = rule.Trigger?.Kind switch
        {
            RuleTriggerKind.AtTime => $"到 {rule.Trigger.Time}",
            RuleTriggerKind.RunFinished => "一条龙结束时",
            RuleTriggerKind.Manual => "手动执行时",
            _ => "（未知触发）",
        };

        List<RuleAction> actions = rule.Actions ?? new List<RuleAction>();
        string then = actions.Count == 0
            ? "（什么都不做）"
            : string.Join(" → ", actions.Select(a => Describe(a.Kind)));

        return $"如果{when}，就{then}。";
    }
}
