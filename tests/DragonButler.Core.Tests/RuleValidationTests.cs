using System.Collections.Generic;
using System.Linq;
using DragonButler.Core;
using DragonButler.Core.M2;
using Xunit;

namespace DragonButler.Core.Tests;

/// <summary>
/// 规则校验 + 内置规则迁移。
///
/// <para>
/// 这一组守的是三件用户能看见的事：
/// 写错的规则存不进去、提示得是人话、升级之后老设置还在。
/// </para>
/// </summary>
public sealed class RuleValidationTests
{
    private static RuleDefinition Rule(
        string id,
        RuleTriggerKind trigger,
        bool enabled = true,
        string time = "02:00",
        params RuleActionKind[] actions)
    {
        return new RuleDefinition
        {
            Id = id,
            Name = id,
            Enabled = enabled,
            Trigger = trigger == RuleTriggerKind.AtTime ? RuleTrigger.AtTime(time) : new RuleTrigger { Kind = trigger },
            Actions = actions.Select(RuleAction.Of).ToList(),
        };
    }

    // ===== 危险组合：一条龙结束后又开跑 =====

    [Fact]
    public void 跑完又开跑_被拦住_并且说的是人话()
    {
        RuleCheck check = RuleValidator.Check(
            Rule("loop", RuleTriggerKind.RunFinished, true, "02:00", RuleActionKind.StartRun));

        Assert.False(check.Ok);
        Assert.Contains("循环", check.Message);
        // 不许只说「规则无效」——用户得知道该改成什么。
        Assert.Contains("到点", check.Message);
    }

    [Fact]
    public void 到点开跑_不拦()
    {
        RuleCheck check = RuleValidator.Check(
            Rule("ok", RuleTriggerKind.AtTime, true, "02:00", RuleActionKind.Mute, RuleActionKind.StartRun));

        Assert.True(check.Ok);
        Assert.Equal("", check.Message);
    }

    // ===== 其余四条拦截 =====

    [Fact]
    public void 没有动作的规则_被拦住()
    {
        RuleCheck check = RuleValidator.Check(Rule("empty", RuleTriggerKind.Manual));
        Assert.False(check.Ok);
        Assert.Equal(RuleValidator.EmptyActions, check.Message);
    }

    [Fact]
    public void 同一种动作写两遍_被拦住且指明是哪一种()
    {
        RuleCheck check = RuleValidator.Check(
            Rule("dup", RuleTriggerKind.AtTime, true, "02:00", RuleActionKind.Shutdown, RuleActionKind.Shutdown));

        Assert.False(check.Ok);
        Assert.Contains("关机", check.Message);
    }

    [Fact]
    public void 关机不在最后_被拦住()
    {
        RuleCheck check = RuleValidator.Check(
            Rule("order", RuleTriggerKind.AtTime, true, "02:00", RuleActionKind.Shutdown, RuleActionKind.Mute));

        Assert.False(check.Ok);
        Assert.Equal(RuleValidator.ShutdownNotLast, check.Message);
    }

    [Fact]
    public void 时间读不出来_被拦住且给出写法()
    {
        RuleCheck check = RuleValidator.Check(
            Rule("badtime", RuleTriggerKind.AtTime, true, "中午", RuleActionKind.StartRun));

        Assert.False(check.Ok);
        Assert.Contains("02:00", check.Message);
    }

    [Theory]
    [InlineData("2:00")]
    [InlineData("0200")]
    [InlineData("02:00")]
    public void 三种时间写法都认(string written)
    {
        RuleCheck check = RuleValidator.Check(
            Rule("t", RuleTriggerKind.AtTime, true, written, RuleActionKind.StartRun));

        Assert.True(check.Ok);
    }

    // ===== 手动 + 关机：能用，但要说一句 =====

    [Fact]
    public void 手动关机_放行但要提醒()
    {
        RuleCheck check = RuleValidator.Check(
            Rule("manual-shutdown", RuleTriggerKind.Manual, true, "02:00", RuleActionKind.Shutdown));

        Assert.True(check.Ok);
        Assert.Equal(RuleValidator.ManualShutdown, check.Message);
    }

    // ===== 整张表：重复 Id =====

    [Fact]
    public void 两条规则用了同一个标识_被指出来()
    {
        var rules = new List<RuleDefinition>
        {
            Rule("same", RuleTriggerKind.Manual, true, "02:00", RuleActionKind.Mute),
            Rule("SAME", RuleTriggerKind.Manual, true, "02:00", RuleActionKind.ScreenOff),
        };

        IReadOnlyList<string> problems = RuleValidator.CheckAll(rules);

        Assert.Single(problems);
        Assert.Contains("重了", problems[0]);
    }

    // ===== 说人话的那一句 =====

    [Fact]
    public void 一条规则能念成一句如果就()
    {
        string text = RuleValidator.DescribeRule(
            Rule("d", RuleTriggerKind.AtTime, true, "02:00", RuleActionKind.Mute, RuleActionKind.StartRun));

        Assert.Equal("如果到 02:00，就静音 → 开跑一条龙。", text);
    }

    // ===== 内置规则：老设置文件没有 Rules 键 =====

    [Fact]
    public void 老设置文件_补齐两条内置规则()
    {
        var settings = new ShellSettings { ScheduleEnabled = true, ScheduleTime = "03:30", ShutdownEnabled = false };

        RuleSeed.Normalize(settings);

        // v2 / M2-2：清单一共两条。以前只有定时的，关机那条留在 ShutdownRunner 里自己判，
        // 于是「跑完了该干什么」有两处说了算；现在它也是一条规则。
        Assert.Equal(2, settings.Rules.Count);

        RuleDefinition daily = RuleSeed.Find(settings, RuleSeed.DailyRunId)!;
        Assert.Equal("03:30", daily.Trigger.Time);
        Assert.True(daily.Enabled);
        // 动作只有一个「开跑一条龙」：静音、关屏、以及开不起来时的还原，
        // 都还在原来那个入口里，没被拆到规则上。
        Assert.Equal(new[] { RuleActionKind.StartRun }, daily.Actions.Select(a => a.Kind));

        RuleDefinition shutdown = RuleSeed.Find(settings, RuleSeed.ShutdownId)!;
        Assert.Equal(RuleTriggerKind.RunFinished, shutdown.Trigger.Kind);
        Assert.Equal(new[] { RuleActionKind.Shutdown }, shutdown.Actions.Select(a => a.Kind));
        Assert.False(shutdown.Enabled);
    }

    [Fact]
    public void 关机开关跟着内置规则走_两个方向都通()
    {
        var settings = new ShellSettings { ShutdownEnabled = true };
        RuleSeed.Normalize(settings);
        Assert.True(RuleSeed.Find(settings, RuleSeed.ShutdownId)!.Enabled);

        RuleSeed.Find(settings, RuleSeed.ShutdownId)!.Enabled = false;
        RuleSeed.Project(settings);
        Assert.False(settings.ShutdownEnabled);
    }

    [Fact]
    public void 补齐是幂等的_反复调用不会长出新规则()
    {
        var settings = new ShellSettings();
        RuleSeed.Normalize(settings);
        int first = settings.Rules.Count;

        RuleSeed.Normalize(settings);
        RuleSeed.Normalize(settings);

        Assert.Equal(first, settings.Rules.Count);
        Assert.Equal(2, first);
    }

    [Fact]
    public void 改规则里的开关_保存前会灌回老字段()
    {
        var settings = new ShellSettings();
        RuleSeed.Normalize(settings);

        RuleSeed.Find(settings, RuleSeed.DailyRunId)!.Enabled = false;
        RuleSeed.Find(settings, RuleSeed.DailyRunId)!.Trigger.Time = "04:15";

        RuleSeed.Project(settings);

        Assert.False(settings.ScheduleEnabled);
        Assert.Equal("04:15", settings.ScheduleTime);

    }

    [Fact]
    public void 用户自己加的规则_不会被迁移逻辑删掉()
    {
        var settings = new ShellSettings();
        settings.Rules.Add(Rule("mine", RuleTriggerKind.Manual, true, "02:00", RuleActionKind.Mute));

        RuleSeed.Normalize(settings);

        Assert.NotNull(RuleSeed.Find(settings, "mine"));
        Assert.Equal(3, settings.Rules.Count);
    }

    [Fact]
    public void 加载时丢掉坏规则_但好规则一条不少()
    {
        var settings = new ShellSettings();
        settings.Rules.Add(Rule("bad", RuleTriggerKind.RunFinished, true, "02:00", RuleActionKind.StartRun));
        settings.Rules.Add(Rule("good", RuleTriggerKind.Manual, true, "02:00", RuleActionKind.Mute));

        RuleSeed.Normalize(settings);

        Assert.Null(RuleSeed.Find(settings, "bad"));
        Assert.NotNull(RuleSeed.Find(settings, "good"));
    }

    // ===== 存盘：写进去再读回来，规则还在 =====

    [Fact]
    public void 规则写进设置文件_重启后还在()
    {
        string path = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(),
            "dragon-rules-" + System.Guid.NewGuid().ToString("N")[..8] + ".json");

        var store = new ShellSettingsStore(path);
        var settings = new ShellSettings { ScheduleEnabled = true, ScheduleTime = "05:20" };
        RuleSeed.Normalize(settings);
        RuleSeed.Project(settings);
        store.Save(settings);

        ShellSettings reloaded = store.Load();
        RuleSeed.Normalize(reloaded);

        Assert.Equal("05:20", reloaded.ScheduleTime);
        Assert.True(reloaded.ScheduleEnabled);

        Assert.Equal(RuleSeed.CurrentVersion, reloaded.RulesVersion);

        // 存进去的时候规则表里就有两条内置的，读回来还在。
        Assert.Equal(2, reloaded.Rules.Count);
        Assert.NotNull(RuleSeed.Find(reloaded, RuleSeed.DailyRunId));
        Assert.NotNull(RuleSeed.Find(reloaded, RuleSeed.ShutdownId));

        System.IO.File.Delete(path);
    }

    [Fact]
    public void 规则文件里多出来的字段_不影响读取()
    {
        string path = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(),
            "dragon-rules-future-" + System.Guid.NewGuid().ToString("N")[..8] + ".json");

        // 模拟「新版本写的文件里带了我们这个版本还不认识的字段」。
        string json = """
        {
          "Mode": "Efficiency",
          "ScheduleEnabled": true,
          "ScheduleTime": "06:00",
          "RulesVersion": 1,
          "Rules": [
            {
              "Id": "daily-run",
              "Name": "每天定时跑一条龙",
              "Enabled": true,
              "Trigger": { "Kind": "AtTime", "Time": "06:00", "Timezone": "Asia/Shanghai" },
              "Actions": [ { "Kind": "Mute", "DelaySeconds": 0 }, { "Kind": "StartRun" } ],
              "Priority": 5
            }
          ]
        }
        """;
        System.IO.File.WriteAllText(path, json);

        var store = new ShellSettingsStore(path);
        ShellSettings loaded = store.Load();
        RuleSeed.Normalize(loaded);

        RuleDefinition daily = RuleSeed.Find(loaded, RuleSeed.DailyRunId)!;
        Assert.Equal("06:00", daily.Trigger.Time);
        Assert.Equal(2, daily.Actions.Count);

        System.IO.File.Delete(path);
    }
}
