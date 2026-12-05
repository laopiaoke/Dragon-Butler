using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using DragonButler.Core;
using DragonButler.Core.M1;
using DragonButler.Core.M2;
using Xunit;

namespace DragonButler.Core.Tests;

/// <summary>
/// 规则引擎的地基测试。
///
/// <para>
/// 这些用例存在的理由不是「覆盖代码」，而是守住三条用户能感觉到的约定：
/// 规则写错了不许存、同一条规则不会一秒内跑两趟、两条规则撞在一起时顺序是确定的。
/// </para>
/// </summary>
public sealed class RuleEngineTests
{
    // ===== 假的执行器：记下调用顺序，可以对指定动作挂起 =====

    private sealed class FakeExecutor : IRuleActionExecutor
    {
        private readonly object _gate = new();
        private readonly List<RuleActionKind> _calls = new();

        public ManualResetEventSlim? BlockOn { get; set; }

        public ManualResetEventSlim Blocked { get; } = new(false);

        public Dictionary<RuleActionKind, string> Errors { get; } = new();

        public IReadOnlyList<RuleActionKind> Calls
        {
            get { lock (_gate) return _calls.ToList(); }
        }

        public string? Execute(RuleActionKind kind, RuleActionContext context)
        {
            ManualResetEventSlim? blocker = BlockOn;
            if (blocker != null && blocker.Equals(BlockOn) && kind == RuleActionKind.StartRun)
            {
                Blocked.Set();
                blocker.Wait(TimeSpan.FromSeconds(5));
            }

            lock (_gate) _calls.Add(kind);
            LastContext = context;
            return Errors.TryGetValue(kind, out string? error) ? error : null;
        }

        /// <summary>最后一次执行时拿到的上下文。用来验「结局有没有传下去」。</summary>
        public RuleActionContext? LastContext { get; private set; }
    }

    private static RuleDefinition Rule(
        string id,
        RuleTriggerKind trigger,
        bool enabled = true,
        params RuleActionKind[] actions)
    {
        return new RuleDefinition
        {
            Id = id,
            Name = id + " 的名字",
            Enabled = enabled,
            Trigger = trigger switch
            {
                RuleTriggerKind.AtTime => RuleTrigger.AtTime("02:00"),
                RuleTriggerKind.RunFinished => RuleTrigger.RunFinished(),
                _ => RuleTrigger.Manual(),
            },
            Actions = actions.Select(RuleAction.Of).ToList(),
        };
    }

    private static RuleEngine EngineWith(FakeExecutor executor, params RuleDefinition[] rules)
    {
        return new RuleEngine(executor)
        {
            Rules = rules,
            DedupeWindow = TimeSpan.FromSeconds(40),
        };
    }

    private static DateTimeOffset At(int minute) =>
        new DateTimeOffset(2026, 12, 5, 2, minute, 0, TimeSpan.FromHours(8));

    // ===== 三种触发各自能找到自己的规则 =====

    [Fact]
    public void 三种触发_各自只跑自己那一条()
    {
        var gate = new FakeExecutor();
        RuleEngine engine = EngineWith(
            gate,
            Rule("time-rule", RuleTriggerKind.AtTime, actions: RuleActionKind.StartRun),
            Rule("done-rule", RuleTriggerKind.RunFinished, true, RuleActionKind.Shutdown),
            Rule("manual-rule", RuleTriggerKind.Manual, actions: RuleActionKind.Mute));

        engine.Fire(RuleTriggerKind.AtTime, At(0));
        WaitIdle(engine);
        Assert.Equal(new[] { RuleActionKind.StartRun }, gate.Calls);

        engine.Fire(RuleTriggerKind.RunFinished, At(5));
        WaitIdle(engine);
        Assert.Equal(new[] { RuleActionKind.StartRun, RuleActionKind.Shutdown }, gate.Calls);

        engine.Fire(RuleTriggerKind.Manual, At(9));
        WaitIdle(engine);
        Assert.Equal(new[] { RuleActionKind.StartRun, RuleActionKind.Shutdown, RuleActionKind.Mute }, gate.Calls);
    }

    [Fact]
    public void 关掉的规则_触发时什么都不做()
    {
        var gate = new FakeExecutor();
        RuleEngine engine = EngineWith(
            gate,
            Rule("time-rule", RuleTriggerKind.AtTime, enabled: false, actions: RuleActionKind.StartRun));

        engine.Fire(RuleTriggerKind.AtTime, At(0));
        WaitIdle(engine);

        Assert.Empty(gate.Calls);
    }

    [Fact]
    public void 没有匹配规则_也会留一条痕()
    {
        var gate = new FakeExecutor();
        RuleEngine engine = EngineWith(gate);
        var records = new List<RuleRunRecord>();
        engine.Recorded += r => records.Add(r);

        engine.Fire(RuleTriggerKind.RunFinished, At(0));
        WaitIdle(engine);

        Assert.Empty(gate.Calls);
        RuleRunRecord only = Assert.Single(records);
        Assert.False(only.Started);
        Assert.Contains("没有匹配的规则", only.Detail);
    }

    // ===== 排队：一条在跑，另一条触发要等它 =====

    [Fact]
    public void 一条在跑_另一条触发要排在后面_顺序不乱()
    {
        var gate = new FakeExecutor { BlockOn = new ManualResetEventSlim(false) };
        RuleEngine engine = EngineWith(
            gate,
            Rule("first", RuleTriggerKind.AtTime, actions: RuleActionKind.StartRun),
            Rule("second", RuleTriggerKind.RunFinished, true, RuleActionKind.Mute, RuleActionKind.ScreenOff));

        engine.Fire(RuleTriggerKind.AtTime, At(0));
        Assert.True(gate.Blocked.Wait(TimeSpan.FromSeconds(5)), "第一条没跑起来");

        // 第一条卡在 StartRun 里，第二条这时候触发。
        engine.Fire(RuleTriggerKind.RunFinished, At(1));
        // 2 = 正在跑的那一条 + 排队里的那一条。PendingCount 把「在跑」也算进去，
        // 否则「空队列」和「最后一条正在跑」看起来一样。
        Assert.Equal(2, engine.PendingCount);

        gate.BlockOn!.Set();
        WaitIdle(engine);

        // 顺序必须是：第一条整体跑完，再轮到第二条。
        Assert.Equal(
            new[]
            {
                RuleActionKind.StartRun,
                RuleActionKind.Mute,
                RuleActionKind.ScreenOff,
            },
            gate.Calls);
    }

    // ===== 去重：同一分钟里抖两拍只跑一次 =====

    [Fact]
    public void 同一条规则_四十秒内只跑一次()
    {
        var gate = new FakeExecutor();
        RuleEngine engine = EngineWith(
            gate,
            Rule("time-rule", RuleTriggerKind.AtTime, actions: RuleActionKind.StartRun));

        engine.Fire(RuleTriggerKind.AtTime, At(0));
        WaitIdle(engine);
        engine.Fire(RuleTriggerKind.AtTime, At(0).AddSeconds(10));
        WaitIdle(engine);

        Assert.Single(gate.Calls);
    }

    [Fact]
    public void 去重跳过要留痕_不能悄悄吞掉()
    {
        var gate = new FakeExecutor();
        RuleEngine engine = EngineWith(
            gate,
            Rule("time-rule", RuleTriggerKind.AtTime, actions: RuleActionKind.StartRun));
        var records = new List<RuleRunRecord>();
        engine.Recorded += r => records.Add(r);

        engine.Fire(RuleTriggerKind.AtTime, At(0));
        WaitIdle(engine);
        engine.Fire(RuleTriggerKind.AtTime, At(0).AddSeconds(5));
        WaitIdle(engine);

        RuleRunRecord skipped = records.Last(r => !r.Started);
        Assert.Contains("刚刚触发过", skipped.Detail);
    }

    [Fact]
    public void 过了去重窗口_下一次照常跑()
    {
        var gate = new FakeExecutor();
        RuleEngine engine = EngineWith(
            gate,
            Rule("time-rule", RuleTriggerKind.AtTime, actions: RuleActionKind.StartRun));

        engine.Fire(RuleTriggerKind.AtTime, At(0));
        WaitIdle(engine);
        engine.Fire(RuleTriggerKind.AtTime, At(0).AddSeconds(41));
        WaitIdle(engine);

        Assert.Equal(2, gate.Calls.Count);
    }

    // ===== 动作失败不拦后面的 =====

    [Fact]
    public void 一个动作没做成_后面的照跑_但留痕说清楚()
    {
        var gate = new FakeExecutor();
        gate.Errors[RuleActionKind.Mute] = "没有可用的播放设备";
        RuleEngine engine = EngineWith(
            gate,
            Rule("time-rule", RuleTriggerKind.AtTime, true, RuleActionKind.Mute, RuleActionKind.StartRun));
        var records = new List<RuleRunRecord>();
        engine.Recorded += r => records.Add(r);

        engine.Fire(RuleTriggerKind.AtTime, At(0));
        WaitIdle(engine);

        Assert.Equal(new[] { RuleActionKind.Mute, RuleActionKind.StartRun }, gate.Calls);
        RuleRunRecord done = records.Last(r => r.Started);
        Assert.Contains("有动作没做成", done.Detail);
        Assert.Contains(done.Steps, s => s.Contains("没有可用的播放设备"));
    }

    // ===== 手动执行绕过去重 =====

    [Fact]
    public void 手动执行一次_不会被刚才那次触发挡住()
    {
        var gate = new FakeExecutor();
        RuleDefinition rule = Rule("time-rule", RuleTriggerKind.AtTime, actions: RuleActionKind.StartRun);
        RuleEngine engine = EngineWith(gate, rule);

        engine.Fire(RuleTriggerKind.AtTime, At(0));
        WaitIdle(engine);
        engine.FireOnce(rule, At(0).AddSeconds(3));
        WaitIdle(engine);

        Assert.Equal(2, gate.Calls.Count);
    }

    // ===== 引擎认得出坏规则（双保险：加载时校验过，运行期再拦一次） =====

    [Fact]
    public void 运行期遇到坏规则_不执行并留痕()
    {
        var gate = new FakeExecutor();
        // 绕过校验直接塞进来：模拟「运行期被人手改坏了」。
        RuleDefinition broken = Rule("loop", RuleTriggerKind.RunFinished, true, RuleActionKind.StartRun);
        RuleEngine engine = EngineWith(gate, broken);
        var records = new List<RuleRunRecord>();
        engine.Recorded += r => records.Add(r);

        engine.Fire(RuleTriggerKind.RunFinished, At(0));
        WaitIdle(engine);

        Assert.Empty(gate.Calls);
        Assert.Contains(records, r => !r.Started && r.Detail.Contains("循环"));
    }

    // ===== 执行前问一句：不能跑就一个动作都别做 =====

    [Fact]
    public void 前置判定说不能跑_一个动作都不碰()
    {
        var gate = new FakeExecutor();
        RuleEngine engine = EngineWith(
            gate,
            Rule("daily-run", RuleTriggerKind.AtTime, true, RuleActionKind.Mute, RuleActionKind.StartRun));
        engine.Precondition = _ => "上一趟还在跑，这一轮跳过。";
        var records = new List<RuleRunRecord>();
        engine.Recorded += r => records.Add(r);

        engine.Fire(RuleTriggerKind.AtTime, At(0));
        WaitIdle(engine);

        // 关键的一条：静音也是动作，不许先静音再发现跑不了。
        Assert.Empty(gate.Calls);
        RuleRunRecord record = Assert.Single(records);
        Assert.False(record.Started);
        Assert.Contains("上一趟还在跑", record.Detail);
    }

    [Fact]
    public void 前置判定放行_动作照常按顺序跑()
    {
        var gate = new FakeExecutor();
        RuleEngine engine = EngineWith(
            gate,
            Rule("daily-run", RuleTriggerKind.AtTime, true, RuleActionKind.Mute, RuleActionKind.StartRun));
        engine.Precondition = _ => null;

        engine.Fire(RuleTriggerKind.AtTime, At(0));
        WaitIdle(engine);

        Assert.Equal(new[] { RuleActionKind.Mute, RuleActionKind.StartRun }, gate.Calls);
    }

    private static void WaitIdle(RuleEngine engine)
    {
        for (int i = 0; i < 200; i++)
        {
            if (engine.PendingCount == 0) return;
            Thread.Sleep(25);
        }
    }

    private static bool SpinUntil(Func<bool> condition)
    {
        for (int i = 0; i < 200; i++)
        {
            if (condition()) return true;
            Thread.Sleep(25);
        }
        return condition();
    }

    [Fact]
    public void 交回界面线程_动作在指定线程上执行()
    {
        // v2 / M2 真机测出来的：引擎在后台线程上跑动作，而「开跑一条龙」最后要碰控件。
        // 这一条把「必须在 Dispatch 里执行」钉死，免得以后有人图省事绕过去。
        var gate = new FakeExecutor();
        var engine = EngineWith(gate, Rule("r", RuleTriggerKind.Manual, true, RuleActionKind.StartRun));
        var ran = new List<RuleActionKind>();
        engine.Dispatch = work => { lock (ran) ran.Add(RuleActionKind.StartRun); work(); };

        engine.Fire(RuleTriggerKind.Manual, At(0));
        Assert.True(SpinUntil(() => gate.Calls.Count == 1));

        lock (ran) Assert.Single(ran);
        Assert.Single(gate.Calls);
    }

    [Fact]
    public void 不设交回线程_照旧在当前线程跑()
    {
        // 不设 Dispatch 时行为不变：Core 单测和探针都不带界面线程。
        var gate = new FakeExecutor();
        var engine = EngineWith(gate, Rule("r", RuleTriggerKind.Manual, true, RuleActionKind.StartRun));

        engine.Fire(RuleTriggerKind.Manual, At(0));
        Assert.True(SpinUntil(() => gate.Calls.Count == 1));
    }

    // ===== v2 / M2-2：一条龙结束 → 关机，只由规则表说了算 =====

    [Fact]
    public void 一条龙结束_结局会传给执行者()
    {
        // 「关机」要按结局说人话（跑完了 / 失败了 / 你手动停了）。
        // 那句人话在 App 那侧拼，所以结局必须跟着上下文一起送到执行者手上。
        var gate = new FakeExecutor();
        var engine = EngineWith(gate, Rule("s", RuleTriggerKind.RunFinished, true, RuleActionKind.Shutdown));

        var verdict = new RunVerdict(RunPhase.Succeeded, "一条龙跑完了", At(0), null, null);
        engine.Fire(RuleTriggerKind.RunFinished, At(0), verdict);
        Assert.True(SpinUntil(() => gate.Calls.Count == 1));

        Assert.NotNull(gate.LastContext);
        Assert.Same(verdict, gate.LastContext!.Verdict);
        Assert.Equal(RuleTriggerKind.RunFinished, gate.LastContext.Trigger);
        Assert.Equal("s 的名字", gate.LastContext.RuleName);
    }

    [Fact]
    public void 到点触发_没有结局可以传()
    {
        // 定时触发时没有「刚跑完的一趟」，上下文里的结局必须是空的——
        // 空的不是缺陷，是事实。关机动作靠它判断「现在说不清结局」。
        var gate = new FakeExecutor();
        var engine = EngineWith(gate, Rule("d", RuleTriggerKind.AtTime, true, RuleActionKind.StartRun));

        engine.Fire(RuleTriggerKind.AtTime, At(0));
        Assert.True(SpinUntil(() => gate.Calls.Count == 1));

        Assert.NotNull(gate.LastContext);
        Assert.Null(gate.LastContext!.Verdict);
    }

    [Fact]
    public void 关机开关关着_跑完不关机()
    {
        // 这条守的是「开关关掉之后就真的不再自己关」。规则表里有这条规则，
        // 但 Enabled=false，引擎就不该匹配到它。
        var gate = new FakeExecutor();
        RuleDefinition shutdown = Rule("s", RuleTriggerKind.RunFinished, enabled: false, RuleActionKind.Shutdown);
        var engine = EngineWith(gate, shutdown);

        var verdict = new RunVerdict(RunPhase.Succeeded, "跑完了", At(0), null, null);
        engine.Fire(RuleTriggerKind.RunFinished, At(0), verdict);

        Assert.True(SpinUntil(() => gate.Calls.Count == 0 && engine.PendingCount == 0));
        Assert.Empty(gate.Calls);
    }
}
