using System;
using DragonButler.Core;
using DragonButler.App.M1;
using DragonButler.Core.M2;

namespace DragonButler.App;

/// <summary>
/// 规则引擎在界面这一侧的接线（v2 / M2 第一阶段）。
///
/// <para>
/// 这一版只迁移「定时一条龙」这一条：定时到点 → 引擎 → 动作「开跑一条龙」→
/// 原来的 <see cref="StartDragonBySchedule"/>。老的那条路一行没删，
/// 引擎只是在它前面加了一层查表。
/// </para>
///
/// <para>
/// 独立成一个文件，理由同 <c>MainWindow.Mute.cs</c>：主文件已经接近 20 KB 的闸门上限。
/// </para>
/// </summary>
public partial class MainWindow
{
    /// <summary>规则引擎。整窗只建一次，切卡回来还接着用。</summary>
    private RuleEngine? _rules;

    /// <summary>取（必要时建出）规则引擎，并把留痕接到定时那张卡的记录区。</summary>
    private RuleEngine EnsureRules()
    {
        if (_rules != null) return _rules;

        _rules = new RuleEngine(new WindowRuleExecutor(this));
        // v2 / M2：动作里有「开跑一条龙」，它最后会碰控件。引擎在后台线程上跑，
        // 直接调就会撞上 WPF 的跨线程检查——异常被吞掉，用户看到的是记录区一直空着，
        // 而其实已经跑起来了。所以把执行这一段交回界面线程。
        _rules.Dispatch = work => Dispatcher.BeginInvoke(work);

        // 执行前先问「这会儿能跑吗」。这一句必须存在：定时那条规则的动作是开跑，
        // 而开跑要先静音、关屏。如果等第一个动作做完才发现「上一趟还在跑」，
        // 用户会看到声音关了、屏黑了，却什么都没跑起来。
        _rules.Precondition = _ =>
            _bgi?.IsRunning == true ? "上一趟还在跑，这一轮跳过。" : null;

        _rules.Recorded += record =>
        {
            // 留痕进定时那张卡原有的记录区（最多 5 条，和以前「到点了…」那些行挨着）。
            SchedulePanel.Note(record.ToLine());
            _scheduleRefresh?.Invoke();
        };

        return _rules;
    }

    /// <summary>
    /// 定时到点：把这一刻交给规则引擎，由它决定该做什么。
    ///
    /// <para>
    /// 规则表里没有可用规则时引擎会留一条「没有匹配的规则」——这正是我们要的：
    /// 用户把定时关掉之后到点了什么都不该发生，但也别静默，记录里得有一行。
    /// </para>
    /// </summary>
    private void FireScheduleRules()
    {
        ShellSettings settings = _store.Load();
        RuleSeed.Normalize(settings);

        RuleEngine engine = EnsureRules();
        engine.Rules = settings.Rules;
        engine.Fire(RuleTriggerKind.AtTime, DateTimeOffset.Now);
    }

    /// <summary>
    /// 规则动作的执行者。所有副作用都从这里出去，引擎本身不认识窗口和进程。
    /// </summary>
    private sealed class WindowRuleExecutor : IRuleActionExecutor
    {
        private readonly MainWindow _owner;

        public WindowRuleExecutor(MainWindow owner) => _owner = owner;

        public string? Execute(RuleActionKind kind)
        {
            switch (kind)
            {
                case RuleActionKind.StartRun:
                    return _owner.StartDragonBySchedule();

                case RuleActionKind.Mute:
                case RuleActionKind.ScreenOff:
                case RuleActionKind.Shutdown:
                    // 第一阶段只接了「开跑一条龙」。
                    //
                    // 另外三个不是做不出来，是不该这么接：现在的静音、关屏都是「跟着一趟跑」
                    // 的状态（开跑前关、跑完还原），单独当成一个规则动作就变成「关了之后谁也不还」
                    // ——那是新能力，任务书明确不许这一轮加。关机则已经有自己那条判定路
                    // （ShutdownRunner 靠 RunVerdict 引用相等保证一趟只处理一次），
                    // 再挂一条会变成两个地方对同一次「跑完了」做决定。
                    //
                    // 这里如实说「还没接上」，而不是假装成功：规则要真被执行过，留痕里就得看得见。
                    return $"「{RuleValidator.Describe(kind)}」这个动作这一版还没接上，只有「开跑一条龙」能用。";

                default:
                    return "不认识的动作。";
            }
        }
    }
}
