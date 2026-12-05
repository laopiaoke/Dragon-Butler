using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace DragonButler.Core.M2;

/// <summary>
/// 一次触发里，动作执行者需要的全部上下文。
///
/// <para>
/// <see cref="Verdict"/> 只在「一条龙结束」这条触发上有值。它存在的理由很实际：
/// 「关机」这个动作要按结局说人话（跑完了 / 失败了 / 你手动停了），
/// 而引擎本身不认识一条龙，也不该认识。
/// </para>
/// </summary>
public sealed record RuleActionContext(
    RuleTriggerKind Trigger,
    string RuleId,
    string RuleName,
    M1.RunVerdict? Verdict);

/// <summary>
/// 动作真正的执行者。引擎只决定「什么时候、按什么顺序」，
/// 「怎么开跑一条龙」这件事留在 App 那一侧——那里才有进程、COM、窗口。
///
/// <para>
/// 返回值约定：<c>null</c> = 做成了；非空 = 做不成的一句话原因（会原样进留痕）。
/// 不要抛异常，抛了引擎会当成「做不成」并记下异常消息，但那句话通常很丑。
/// </para>
/// </summary>
public interface IRuleActionExecutor
{
    /// <summary>执行一个动作。必须快速返回：<see cref="RuleActionKind.StartRun"/> 只负责「启动」，不等一条龙跑完。</summary>
    string? Execute(RuleActionKind kind, RuleActionContext context);
}

/// <summary>
/// 一条规则一次触发的留痕。界面、流水账都读它，不额外拼字符串。
/// </summary>
public sealed record RuleRunRecord(
    DateTimeOffset At,
    string RuleId,
    string RuleName,
    bool Started,
    string Detail,
    IReadOnlyList<string> Steps)
{
    /// <summary>给流水账用的一行字。</summary>
    public string ToLine()
    {
        string head = Started ? "规则触发" : "规则跳过";
        string steps = Steps.Count == 0 ? "" : "｜" + string.Join("；", Steps);
        return $"{head}「{RuleName}」：{Detail}{steps}";
    }
}

/// <summary>
/// 规则引擎。一次只跑一条规则的动作用，其余排队。
///
/// <para>
/// 为什么串行：两条规则可能都想关机、都想改声音。并发跑的话，用户看到的顺序由线程调度决定，
/// 而「先静音再关机」和「先关机再静音」是两件不同的事。串行保证顺序就是规则表里的顺序。
/// </para>
///
/// <para>
/// 这个类是纯逻辑：不认识 WPF，不认识进程，不认识设置文件。
/// 所有副作用都经 <see cref="IRuleActionExecutor"/> 出去，测试直接塞一个假的进去。
/// </para>
/// </summary>
public sealed class RuleEngine
{
    /// <summary>同一条规则在这么短的时间里只认一次触发。定时器偶发抖两拍不该连跑两趟。</summary>
    public static readonly TimeSpan DefaultDedupeWindow = TimeSpan.FromSeconds(40);

    private readonly object _gate = new();
    private readonly Queue<RuleJob> _queue = new();
    private readonly Dictionary<string, DateTimeOffset> _lastFired = new(StringComparer.OrdinalIgnoreCase);
    private readonly IRuleActionExecutor _executor;

    private bool _draining;
    private volatile bool _stopped;

    public RuleEngine(IRuleActionExecutor executor)
    {
        _executor = executor ?? throw new ArgumentNullException(nameof(executor));
    }

    /// <summary>当前规则表。由外面（设置对象）持有，引擎只读。</summary>
    public IReadOnlyList<RuleDefinition> Rules { get; set; } = Array.Empty<RuleDefinition>();

    /// <summary>
    /// 执行前问一句「这条规则现在能跑吗」。返回非空 = 现在不能跑，那句话原样进留痕。
    ///
    /// <para>
    /// 这个钩子存在的理由是一次真实的风险：定时那条规则的动作是「静音 → 关屏 → 开跑」。
    /// 如果「上一趟还在跑」这件事等到第一个动作执行完才发现，用户会看到声音被关掉、
    /// 屏幕黑掉，然后什么都没跑——比现状（直接跳过、什么都不碰）差得多。
    /// 所以判定必须发生在**任何动作之前**。
    /// </para>
    /// </summary>
    public Func<RuleDefinition, string?>? Precondition { get; set; }

    /// <summary>去重窗口。测试会把它调小。</summary>
    public TimeSpan DedupeWindow { get; set; } = DefaultDedupeWindow;
    /// <summary>
    /// 把一段活交回它该在的线程上执行。设了就用它，不设就在当前线程直接跑。
    ///
    /// <para>
    /// 这一条是真机测出来的：引擎在后台线程上排队执行动作，而界面那侧的动作
    /// （开跑一条龙）最后要改控件——WPF 从别的线程碰控件会抛异常，异常被吞掉之后
    /// 用户看到的是「记录区一直没有新行」，而实际上一趟已经跑起来了。
    /// 所以执行这一层不假设线程，由调用方决定「回到界面线程」怎么做。
    /// </para>
    /// </summary>
    public Action<Action>? Dispatch { get; set; }

    /// <summary>每处理完一次触发（跑了或跳过了）都会来一下。界面据此刷新留痕。</summary>
    public event Action<RuleRunRecord>? Recorded;

    /// <summary>队列里还等着几条。界面可以据此显示「还在排队」。</summary>
    public int PendingCount
    {
        get { lock (_gate) return _queue.Count + (_draining ? 1 : 0); }
    }

    /// <summary>
    /// 一次触发。<paramref name="now"/> 由调用方给，测试可以随意挪时间。
    ///
    /// <para>
    /// 这个方法不阻塞：匹配、去重、入队，然后交给后台把队列跑空。
    /// </para>
    ///
    /// <para>
    /// <paramref name="verdict"/> 只在「一条龙结束」这条触发上有值，
    /// 由调用方从运行对象上取下来传进来——引擎不持有运行对象。
    /// </para>
    /// </summary>
    public void Fire(RuleTriggerKind kind, DateTimeOffset now, M1.RunVerdict? verdict = null)
    {
        if (_stopped) return;

        List<RuleDefinition> matched = Match(kind);
        if (matched.Count == 0)
        {
            Emit(new RuleRunRecord(now, "", DescribeKind(kind), false, "没有匹配的规则", Array.Empty<string>()));
            return;
        }

        foreach (RuleDefinition rule in matched)
        {
            RuleCheck check = RuleValidator.Check(rule);
            if (!check.Ok)
            {
                // 加载时校验过，这里再拦一次：规则可能是运行期被手改的。
                Emit(new RuleRunRecord(now, rule.Id, rule.Name, false, check.Message, Array.Empty<string>()));
                continue;
            }

            if (IsDuplicate(rule.Id, now))
            {
                // 去重必须说出来，否则用户会以为程序没反应。
                Emit(new RuleRunRecord(now, rule.Id, rule.Name, false, "刚刚触发过，这次跳过", Array.Empty<string>()));
                continue;
            }

            lock (_gate)
            {
                _lastFired[rule.Id] = now;
                _queue.Enqueue(new RuleJob(rule, now, verdict));
                if (_draining) continue;
                _draining = true;
            }

            _ = Task.Run(Drain);
        }
    }

    /// <summary>停下来，不再接新的触发。已在排队的会被丢弃。</summary>
    public void Stop()
    {
        _stopped = true;
        lock (_gate) _queue.Clear();
    }

    /// <summary>把去重记录清掉。测试在两次触发之间挪时间用，也让「手动再跑一次」不被自己挡住。</summary>
    public void ForgetDedupe(string ruleId)
    {
        lock (_gate) _lastFired.Remove(ruleId);
    }

    /// <summary>手动触发某一条：绕过去重，但保留校验。</summary>
    public void FireOnce(RuleDefinition rule, DateTimeOffset now)
    {
        if (rule == null || _stopped) return;

        RuleCheck check = RuleValidator.Check(rule);
        if (!check.Ok)
        {
            Emit(new RuleRunRecord(now, rule.Id, rule.Name, false, check.Message, Array.Empty<string>()));
            return;
        }

        lock (_gate)
        {
            _queue.Enqueue(new RuleJob(rule, now, null));
            if (_draining) return;
            _draining = true;
        }

        _ = Task.Run(Drain);
    }

    private List<RuleDefinition> Match(RuleTriggerKind kind)
    {
        return (Rules ?? Array.Empty<RuleDefinition>())
            .Where(r => r != null && r.Enabled && r.Trigger != null && r.Trigger.Kind == kind)
            .OrderBy(r => r.Id, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private bool IsDuplicate(string ruleId, DateTimeOffset now)
    {
        lock (_gate)
        {
            if (!_lastFired.TryGetValue(ruleId, out DateTimeOffset last)) return false;
            return now - last < DedupeWindow;
        }
    }

    private void Drain()
    {
        while (true)
        {
            RuleJob job;
            lock (_gate)
            {
                if (_queue.Count == 0)
                {
                    _draining = false;
                    return;
                }
                job = _queue.Dequeue();
            }

            if (_stopped) continue;

            // 一次只跑一条：排队、执行、留痕都在同一拍里完成，
            // 所以「另一条规则的动作用不会插进来」是结构保证，不是靠加锁运气好。
            if (Dispatch is { } dispatch)
            {
                dispatch(() => Emit(Run(job)));
            }
            else
            {
                Emit(Run(job));
            }
        }
    }

    private RuleRunRecord Run(RuleJob job)
    {
        string? blocked = Precondition?.Invoke(job.Rule);
        if (blocked != null)
        {
            // 一个动作都还没做。留痕要说清是「这会儿不能跑」，而不是「跑了但没跑成」。
            return new RuleRunRecord(job.At, job.Rule.Id, job.Rule.Name, false, blocked, Array.Empty<string>());
        }

        var steps = new List<string>();
        bool anyFailed = false;

        var context = new RuleActionContext(job.Rule.Trigger?.Kind ?? RuleTriggerKind.Manual, job.Rule.Id, job.Rule.Name, job.Verdict);

        foreach (RuleAction action in job.Rule.Actions)
        {
            string? error;
            try
            {
                error = _executor.Execute(action.Kind, context);
            }
            catch (Exception ex)
            {
                error = "出错了：" + ex.Message;
            }

            if (error == null)
            {
                steps.Add(RuleValidator.Describe(action.Kind) + " ✓");
            }
            else
            {
                // 一个动作失败不拦后面的：用户要的是把这一趟跑起来，
                // 静音没成功不该让一条龙也开不了。
                anyFailed = true;
                steps.Add(RuleValidator.Describe(action.Kind) + " ✗ " + error);
            }
        }

        string detail = anyFailed ? "执行完成，有动作没做成" : "执行完成";
        return new RuleRunRecord(job.At, job.Rule.Id, job.Rule.Name, true, detail, steps);
    }

    private void Emit(RuleRunRecord record)
    {
        try
        {
            Recorded?.Invoke(record);
        }
        catch
        {
            // 留痕的订阅者（界面）出问题不能把引擎带下水。
        }
    }

    private static string DescribeKind(RuleTriggerKind kind) => RuleValidator.Describe(kind) + "触发";

    private sealed record RuleJob(RuleDefinition Rule, DateTimeOffset At, M1.RunVerdict? Verdict);
}
