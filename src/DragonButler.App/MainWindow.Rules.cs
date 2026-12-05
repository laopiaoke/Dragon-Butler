using System;
using DragonButler.Core;
using DragonButler.App.M1;
using DragonButler.Core.M1;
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
    /// 一趟结束时：把「跑完了」这件事交给规则引擎。
    ///
    /// <para>
    /// 调用点必须是在「亮屏 → 恢复声音」之后——用户点取消关机时，
    /// 屏幕和声音都已经是回来的状态。
    /// </para>
    ///
    /// <para>
    /// v2 / M2-2：这是「跑完之后该干什么」的唯一入口。以前还有一条
    /// <c>ShutdownRunner.NoteRun</c> 自己判该不该关，现在它不再自己判，
    /// 只负责把引擎要的倒计时开起来。
    /// </para>
    /// </summary>
    private void FireRunFinishedRules()
    {
        RunVerdict? verdict = _bgi?.Supervisor.Verdict;
        if (verdict == null) return;

        ShellSettings settings = _store.Load();
        RuleSeed.Normalize(settings);

        RuleEngine engine = EnsureRules();
        engine.Rules = settings.Rules;

        // 同一趟只交一次。verdict 是不可变对象，引用相等就够——
        // 每一拍都调这里，没有这道闸门会反复触发。
        if (ReferenceEquals(_lastFiredVerdict, verdict)) return;
        _lastFiredVerdict = verdict;

        engine.Fire(RuleTriggerKind.RunFinished, DateTimeOffset.Now, verdict);
    }

    /// <summary>已经交给过引擎的那一条判定，避免同一趟反复触发。</summary>
    private RunVerdict? _lastFiredVerdict;

    /// <summary>
    /// 规则动作的执行者。所有副作用都从这里出去，引擎本身不认识窗口和进程。
    /// </summary>
    private sealed class WindowRuleExecutor : IRuleActionExecutor
    {
        private readonly MainWindow _owner;

        public WindowRuleExecutor(MainWindow owner) => _owner = owner;

        public string? Execute(RuleActionKind kind, RuleActionContext context)
        {
            switch (kind)
            {
                case RuleActionKind.StartRun:
                    // 定时那一条走「定时开跑」；别的触发（将来手动 / 一条龙结束）
                    // 走普通开跑，留痕里不会写「定时触发」这种不对的话。
                    return context.Trigger == RuleTriggerKind.AtTime
                        ? _owner.StartDragonBySchedule()
                        : _owner.StartDragonByManualRule();

                case RuleActionKind.Mute:
                    // 静音的「还原」不挂在动作后面，而是跟着这一趟跑的生命周期：
                    // 跑完 / 失败 / 手动停 / 没起来，四条路都会走到 RestoreAfterRun。
                    // 所以这里只管关，不管还。
                    return _owner.MuteBeforeRun($"规则触发「{context.RuleName}」");

                case RuleActionKind.ScreenOff:
                    return _owner.ScreenBeforeRunRule($"规则触发「{context.RuleName}」");

                case RuleActionKind.Shutdown:
                    if (context.Verdict == null)
                    {
                        // 关机要按结局说人话（跑完了 / 失败了 / 你手动停了）。
                        // 没有这一趟的判定，就不知道该说哪一句。
                        return "「关机」只接在「一条龙结束」后面：这次触发没有刚跑完的一趟，不知道该按什么结局说。";
                    }

                    return _owner.StartShutdownCountdown(context.Verdict, context.RuleName);

                default:
                    return "不认识的动作。";
            }
        }
    }
}
