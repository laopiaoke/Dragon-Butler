using System;
using System.Collections.Generic;
using System.Linq;
using DragonButler.Core.M1;

namespace DragonButler.Core.M2;

/// <summary>
/// 内置规则。它们是「迁移」的落点：老的三个开关（<c>ScheduleEnabled</c> /
/// <c>ScheduleTime</c> / <c>ShutdownEnabled</c>）仍然是用户界面上的入口，
/// 这里把它们投影成两条规则，引擎读规则、界面读开关，两边说的是同一件事。
///
/// <para>
/// 迁移之后老功能的行为必须一模一样，所以这里做了三件事：
/// 加载时把开关灌进规则（<see cref="Normalize"/>）、
/// 保存时把规则灌回开关（<see cref="Project"/>）、
/// 规则表里缺这两条就补上（老设置文件没有 <c>Rules</c> 键）。
/// </para>
/// </summary>
public static class RuleSeed
{
    /// <summary>「每天定时跑一条龙」的规则标识。发布之后不能改。</summary>
    public const string DailyRunId = "daily-run";

    /// <summary>「一条龙跑完再关机」的规则标识。发布之后不能改。</summary>
    public const string ShutdownId = "builtin-shutdown";

    // v2 / M2 第一阶段只迁移了「定时一条龙」；第二阶段（M2-2）把关机也搬了进来。
    //
    // 第一阶段不敢搬的理由是「两个地方对同一次跑完做决定，可能挂两次倒计时」。
    // 这个理由是对的，解法不是不搬，而是把旧那一路**撤掉**：现在趟结束时
    // 只有一条路——OnBgiChanged 先把屏幕和声音还原，再把「跑完了」交给规则引擎，
    // 引擎匹配到这条规则才去挂倒计时。ShutdownRunner 不再自己判「该不该关」，
    // 它只负责「给你开一个能取消的倒计时」。
    /// <summary>规则表格式版本。本版写 2：第二阶段给内置规则加了关机那条。</summary>
    public const int CurrentVersion = 2;

    /// <summary>
    /// 按内置规则补齐并同步开关。
    ///
    /// <para>
    /// 幂等：可以每次加载都调一遍。缺的补上、多余的（用户自己加的）一条不动。
    /// </para>
    /// </summary>
    public static void Normalize(ShellSettings settings)
    {
        if (settings == null) return;

        settings.Rules ??= new List<RuleDefinition>();
        if (settings.RulesVersion <= 0) settings.RulesVersion = CurrentVersion;

        RuleDefinition daily = FindOrAdd(settings, DailyRunId, BuildDailyRun);
        daily.Trigger = RuleTrigger.AtTime(settings.ScheduleTime);
        daily.Enabled = settings.ScheduleEnabled;

        RuleDefinition shutdown = FindOrAdd(settings, ShutdownId, BuildShutdown);
        shutdown.Enabled = settings.ShutdownEnabled;

        DropBroken(settings);
    }

    /// <summary>
    /// 把规则灌回老开关。保存前调一次，这样「界面上那个勾」和「规则里那个开关」
    /// 不会各说各的——界面上仍然是那个勾，只是它背后现在是规则。
    /// </summary>
    public static void Project(ShellSettings settings)
    {
        if (settings?.Rules == null) return;

        RuleDefinition? daily = settings.Rules.FirstOrDefault(r => r?.Id == DailyRunId);
        if (daily != null)
        {
            settings.ScheduleEnabled = daily.Enabled;
            if (daily.Trigger?.Kind == RuleTriggerKind.AtTime && DailySchedule.TryParse(daily.Trigger.Time, out _))
            {
                settings.ScheduleTime = daily.Trigger.Time;
            }
        }

        RuleDefinition? shutdown = settings.Rules.FirstOrDefault(r => r?.Id == ShutdownId);
        if (shutdown != null) settings.ShutdownEnabled = shutdown.Enabled;
    }

    /// <summary>取某条内置规则。找不到时返回 null（正常路径下 <see cref="Normalize"/> 已经补齐）。</summary>
    public static RuleDefinition? Find(ShellSettings settings, string id) =>
        settings?.Rules?.FirstOrDefault(r => r != null && r.Id == id);

    private static RuleDefinition BuildDailyRun() => new()
    {
        Id = DailyRunId,
        Name = "每天定时跑一条龙",
        Enabled = false,
        Trigger = RuleTrigger.AtTime(DailySchedule.Format(DailySchedule.DefaultTime)),
        // 只写一个「开跑一条龙」，不写成「静音 → 关屏 → 开跑」。
        //
        // 理由不是偷懒：现有的开跑入口（StartDragonBySchedule）把这三步当成一件事做，
        // 而且开不起来时会把声音和屏幕**立刻还原**。拆成三个规则动作之后，
        // 「还原」这一步就没有地方落了——用户会看到静音、黑屏，然后一条龙没开起来，
        // 声音和屏幕却留在关着的状态。第一次拆开时我正是这么写的，读到这里才发现。
        //
        // M2-2 之后这仍然是内置规则的写法，但算法上允许用户自己写「静音 → 开跑」：
        // 还原不再挂在某一个动作后面，而是挂在**这一趟的生命周期**上
        // （WindowRuleExecutor.BeginRun），所以每个动作都能单独出现、单独失败。
        Actions = new List<RuleAction>
        {
            RuleAction.Of(RuleActionKind.StartRun),
        },
    };

    private static RuleDefinition BuildShutdown() => new()
    {
        Id = ShutdownId,
        Name = "一条龙跑完就关机",
        Enabled = false,
        Trigger = RuleTrigger.RunFinished(),
        // 只有一个关机。静音和关屏不写在这里，因为它们跟着「跑」这一件事走：
        // 开跑前关、跑完还原，由界面那一侧的开跑入口统一管。写成规则动作反而会出现
        // 「规则触发时再静一次」这种多余的第二遍。
        Actions = new List<RuleAction>
        {
            RuleAction.Of(RuleActionKind.Shutdown),
        },
    };

    private static RuleDefinition FindOrAdd(
        ShellSettings settings,
        string id,
        Func<RuleDefinition> build)
    {
        RuleDefinition? found = settings.Rules!.FirstOrDefault(r => r != null && r.Id == id);
        if (found != null) return found;

        RuleDefinition created = build();
        // 内置的放前面：用户自己加的规则排在后面，列表里一眼能看到「系统自带的那两条」。
        settings.Rules.Insert(0, created);
        return created;
    }

    /// <summary>
    /// 丢掉校验不过的规则。
    ///
    /// <para>
    /// 只在加载时用。丢了要留痕（调用方负责），不能让规则悄悄消失——
    /// 「昨天还跑得好好的，今天什么都没做」是最难查的一类问题。
    /// </para>
    /// </summary>
    private static void DropBroken(ShellSettings settings)
    {
        if (settings.Rules == null) return;
        settings.Rules.RemoveAll(r => r == null || !RuleValidator.Check(r).Ok);
    }
}
