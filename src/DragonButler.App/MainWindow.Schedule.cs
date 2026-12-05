using System;
using System.Windows;
using System.Windows.Controls;
using DragonButler.App.M1;
using DragonButler.Core;
using DragonButler.Core.M1;

namespace DragonButler.App;

/// <summary>
/// 启动器里与「定时启动」有关的那部分。
///
/// <para>
/// 从 <c>MainWindow.xaml.cs</c> 拆出来，理由同 <c>MainWindow.RealRun.cs</c>：
/// 那个文件已经接近 20 KB 的闸门上限，而定时这一块自成一段，
/// 放在一起看反而更难找。
/// </para>
/// </summary>
public partial class MainWindow
{
    /// <summary>定时的表。整窗生命周期内只建一次，切卡回来还接着算。</summary>
    private ScheduleRunner? _schedule;

    /// <summary>定时那一块的刷新回调。窗口重建时会换成新的。</summary>
    private Action? _scheduleRefresh;

    /// <summary>一条龙真跑的运行对象。整窗生命周期内只建一次，切卡回来还留着上一趟的记录。</summary>
    private BgiRunSession? _bgi;

    /// <summary>当前那条一条龙面板的刷新回调。窗口重建时会换成新的。</summary>
    private Action? _bgiRefresh;

    /// <summary>
    /// 「一条龙」这张卡：真的把 BetterGI 开起来跑一趟，外加「每天几点跑」。
    ///
    /// <para>
    /// 定时那一块放在同一个窗口里，因为它跑的就是这条一条龙——分开放的话，
    /// 用户设完时间还得跳到别处去确认「下次几点」。
    /// </para>
    /// </summary>
    private void CardDragon_Click(object sender, RoutedEventArgs e)
    {
        _bgi ??= new BgiRunSession("一条龙", new NoChannelPushSink(), DragonThreshold(_store.Load()));
        BgiRunSession session = _bgi;

        var host = new StackPanel();
        host.Children.Add(BgiRunPanel.Build(
            session,
            () => BgiRunPlan.For(DragonConfig.Executable, DragonConfig.ConfigName, DateTimeOffset.Now),
            () =>
            {
                DateTimeOffset now = DateTimeOffset.Now;
                BgiRunPlan plan = BgiRunPlan.For(DragonConfig.Executable, DragonConfig.ConfigName, now);

                // v2 / R3：开跑之前先把上一轮没走完的关机倒计时撤掉。
                // 不加这一句，用户点完「开始跑」还可能被上次排的关机打断——
                // 那正是「我刚说继续，它却说你该睡了」。
                EnsureShutdown().AbortIfRunning();

                // v2 / R4：先静音再启动。反过来的话，BGI 启动那两三秒的声音会漏出来，
                // 而那时候正是最吵的一段。
                MuteBeforeRun("手动开跑");

                // v2 / R5：声音关掉之后再关屏。屏幕一黑用户就看不清界面，
                // 所以放在最后——关屏之后这一屏本来也没什么可看的了。
                ScreenBeforeRun("手动开跑");

                session.StartWith(plan, now);
                return session;
            },
            () => session.Stop("用户点了停下"),
            out _bgiRefresh));

        host.Children.Add(BuildScheduleSection());
        host.Children.Add(BuildShutdownSection());

        // v2 / R4：静音那一块排在关机下面。理由：关机是最后一道，静音属于「跑的时候怎么待着」，
        // 由近及远——先看这次跑成什么样，再看要不要静音，最后才是关机。
        host.Children.Add(BuildMuteSection());

        // v2 / R5：关屏紧挨着静音。两块都是「跑的时候怎么待着」，而且恢复时是连着的两步。
        host.Children.Add(BuildScreenSection());

        session.Changed -= OnBgiChanged;
        session.Changed += OnBgiChanged;

        EnsureSchedule();

        // 开窗时先把已有的结局过一遍：如果上一趟已经跑完、开关也开着，
        // 用户重开这张卡就该看到还在走的倒计时，而不是一片空白。
        NoteRunForShutdown();

        _manager!.Open(
            "dragon",
            "一条龙",
            host,
            "真的把 BetterGI 开起来跑这条配置。认日志里那一行「一条龙和配置组任务结束」为跑完。");
    }

    private void OnBgiChanged()
    {
        _bgiRefresh?.Invoke();

        // 每一拍都问一句「这一趟结束了吗」。判定刚落定的那一刻就靠这里
        // 把倒计时挂上去——不能等到下一拍，那样用户会先看到一个静止的「已完成」。
        //
        // v2 / R4：顺序是「先恢复声音，再挂关机倒计时」。反过来的话，用户在
        // 60 秒反悔期里点取消，会遇到「关机取消了，但声音还没回来」。
        //
        // v2 / R5：亮屏再往前一步。完整顺序是「亮屏 → 恢复声音 → 挂关机倒计时」，
        // 任务书点名了这一条：倒计时里点取消时，屏幕和声音都必须是已经回来的。
        if (_bgi?.Supervisor.IsDecided == true)
        {
            RestoreScreenAfterRun();
            RestoreAfterRun();
        }
        else
        {
            // 每一拍顺手问一次「用户是不是自己把屏幕碰亮了」。系统不会为这件事
            // 发任何事件，只能靠轮询；不轮的话横条会一直写着「黑屏中」，
            // 而屏幕其实早就亮了——那是界面在说谎。
            _screen?.Pulse();
        }

        NoteRunForShutdown();
    }

    /// <summary>
    /// 拿到（必要时建出）定时器，并把「到点开跑」这条链接上。
    ///
    /// <para>
    /// 到点做的事和手动点「开始跑」走的是同一个入口 <see cref="StartDragonBySchedule"/>，
    /// 区别只有一条：留痕里多一行「定时触发」。两套流程会长出两种行为，
    /// 而这正是定时功能最容易被做坏的地方。
    /// </para>
    /// </summary>
    private ScheduleRunner EnsureSchedule()
    {
        if (_schedule != null) return _schedule;

        _schedule = new ScheduleRunner(_store);

        // 到点那一刻「忙不忙」问的是真事：上一趟还在跑就不许再开一趟，
        // 两趟同时开会在同一台判定机上互相覆盖留痕。
        _schedule.BusyCheck = () => _bgi?.IsRunning == true;

        // v2 / M2：到点不再直接开跑，先问规则表「这个点该做什么」。
        //
        // 迁移的落点就在这一行：原来是 _schedule.Fire += StartDragonBySchedule，
        // 现在改成经引擎转一层。引擎认出的规则 daily-run，动作是「开跑一条龙」，
        // 执行起来仍然调 StartDragonBySchedule——所以行为和老版本一致，
        // 只是「什么时候跑」这件事从写死的 wiring 变成了可读的规则。
        _schedule.Fire += FireScheduleRules;

        _schedule.Skipped += message =>
        {
            SchedulePanel.Note(message);
            _scheduleRefresh?.Invoke();
        };

        _schedule.Changed += () => _scheduleRefresh?.Invoke();
        _schedule.Start();

        return _schedule;
    }

    /// <summary>
    /// 定时到点，开一趟。
    ///
    /// <para>
    /// 这里不新建运行对象：如果用户之前手动跑过，那一份留痕应该被新的一趟覆盖而不是
    /// 换成另一个对象——否则界面上会同时存在两条时间线。
    /// </para>
    /// </summary>
    private string? StartDragonBySchedule()
    {
        DateTimeOffset now = DateTimeOffset.Now;
        _bgi ??= new BgiRunSession("一条龙", new NoChannelPushSink(), DragonThreshold(_store.Load()));

        if (_bgi.IsRunning)
        {
            // 记完必须重画。这里以前直接 return，于是那句话留在了内存里，
            // 界面上还是「还没有记录」——用户看到的和程序知道的不是一回事。
            SchedulePanel.Note("到点了，但上一趟还在跑，这一轮跳过。");
            _scheduleRefresh?.Invoke();
            return "上一趟还在跑，这一轮跳过。";
        }

        BgiRunPlan plan = BgiRunPlan.For(DragonConfig.Executable, DragonConfig.ConfigName, now);
        string note = $"定时触发：每天 {DailySchedule.Format(_schedule!.Schedule.Time)}";

        // v2 / R4：和手动开跑同一个时序——先静音再启动。
        MuteBeforeRun(note);

        // v2 / R5：同样和手动开跑一致，声音关掉之后再关屏。
        ScreenBeforeRun(note);

        bool ok = _bgi.StartWith(plan, now, note);
        if (!ok)
        {
            // 静音成功了但没能跑起来：立刻把声音还回去，否则用户点了开始、
            // 看到「没能启动」，声音却没了——他会以为程序把电脑搞坏了。
            // 屏幕同理，而且它的顺序在前。
            RestoreScreenAfterRun();
            RestoreAfterRun();
        }

        SchedulePanel.Note(ok
            ? $"到点了，已经开始跑（{note}）。"
            : $"到点了，但没能开起来：{_bgi.StartError ?? "原因见窗口里那一行"}。");

        _bgiRefresh?.Invoke();
        _scheduleRefresh?.Invoke();

        // v2 / M2：返回给规则引擎看。null = 开跑了；非空 = 没能开跑的那句原因。
        // 不写成 bool，是因为留痕要的是「为什么没跑」而不是「没跑」。
        return ok ? null : _bgi.StartError ?? "没能开起来，原因见窗口里那一行";
    }

    /// <summary>造出「定时启动」那一块，并把它接进当前的刷新链。</summary>
    private UIElement BuildScheduleSection()
    {
        ScheduleRunner runner = EnsureSchedule();
        UIElement section = SchedulePanel.Build(runner, out Action refresh);
        _scheduleRefresh = () =>
        {
            refresh();
            _bgiRefresh?.Invoke();
        };
        return section;
    }
}
