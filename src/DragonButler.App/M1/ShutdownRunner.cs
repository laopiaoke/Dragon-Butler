using System;
using System.IO;
using System.Windows.Threading;
using DragonButler.Core;
using DragonButler.Core.M1;

namespace DragonButler.App.M1;

/// <summary>
/// 「一条龙结束后自动关机」这一档的执行者。
///
/// <para>
/// 三件事：盯着运行对象的结局、开一个能被看见的倒计时、到点了先落盘再关机。
/// 判定规则全在 <see cref="ShutdownCountdown"/> 里（Core，可被单元测试反复摆弄），
/// 这里只负责把它接到真实的时钟和真实的关机命令上。
/// </para>
/// </summary>
internal sealed class ShutdownRunner : IDisposable
{
    private readonly ShellSettingsStore _store;
    private readonly DispatcherTimer _timer;

    /// <summary>已经处理过的那一趟，避免同一趟被反复武装。</summary>
    private RunVerdict? _handled;

    /// <summary>上一轮是怎么收的，给界面显示用。</summary>
    private string _lastNote = "";

    public ShutdownRunner(ShellSettingsStore store)
    {
        _store = store;

        _timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(500),
        };
        _timer.Tick += (_, _) => Pulse();
    }

    /// <summary>倒计时本体。</summary>
    public ShutdownCountdown Countdown { get; } = new();

    /// <summary>界面要重画的信号。</summary>
    public event Action? Changed;

    /// <summary>最近一次的结果（「已取消本次关机」这类），界面直接拿它显示。</summary>
    public string LastNote => _lastNote;

    /// <summary>设置里现在的关机开关。</summary>
    public ShellSettings Settings => _store.Load();

    /// <summary>
    /// 每拍问一次：这一趟结束了没有、该不该开倒计时、倒计时到点了没有。
    ///
    /// <para>
    /// 由 <c>BgiRunSession.Changed</c> 和定时器双重驱动。两处都调是刻意的：
    /// 运行对象刚判定完的那一刻界面要立刻出现倒计时（不能等到下一拍），
    /// 而倒计时走秒又必须有自己的时钟。
    /// </para>
    /// </summary>
    public void NoteRun(BgiRunSession? session)
    {
        if (session == null) return;

        RunVerdict? verdict = session.Supervisor.Verdict;
        if (verdict == null) return;

        // 同一趟只处理一次。留痕里那一条 RunVerdict 是不可变对象，引用相等就够。
        if (ReferenceEquals(_handled, verdict)) return;
        _handled = verdict;

        ShellSettings settings = _store.Load();
        bool should = ShutdownCountdown.ShouldArm(
            verdict.Phase,
            settings.ShutdownEnabled,
            settings.ShutdownOnManualStop);

        if (!should)
        {
            // 开关关着的时候不要留一条「本来要关但没关」的噪音，
            // 但手动停下又没勾这条，值得说一句：用户可能以为它会关。
            if (ShutdownCountdown.KindOf(verdict.Phase) == RunEndKind.Stopped
                && settings.ShutdownEnabled
                && !settings.ShutdownOnManualStop)
            {
                _lastNote = "这一趟是你手动停的，按设置不会自动关机。";
                Changed?.Invoke();
            }

            return;
        }

        RunEndKind kind = ShutdownCountdown.KindOf(verdict.Phase);
        int seconds = ShutdownCountdown.ClampSeconds(settings.ShutdownSeconds);

        if (!Countdown.Arm(kind, verdict.Reason, DateTimeOffset.Now, seconds))
        {
            // 已经有一个在走了（比如上一趟还没走完又触发了一次），不重开。
            return;
        }

        _lastNote = "";
        Journal("倒计时开始",
            $"{ShutdownCountdown.DescribeKind(kind)}（{verdict.Reason}）→ {seconds} 秒后关机");

        _timer.Start();
        Changed?.Invoke();
    }

    /// <summary>每秒推进一格；到点就关。</summary>
    public void Pulse()
    {
        if (!Countdown.IsActive)
        {
            _timer.Stop();
            return;
        }

        DateTimeOffset now = DateTimeOffset.Now;

        if (!Countdown.IsDue(now))
        {
            // 走秒阶段也要重画，否则界面上的数字不动。
            Changed?.Invoke();
            return;
        }

        _timer.Stop();
        Fire(now);
    }

    /// <summary>用户点了「取消关机」。</summary>
    public bool Cancel()
    {
        if (!Countdown.Cancel()) return false;

        _timer.Stop();
        _lastNote = "已取消本次关机。电脑照常开着，什么都不受影响。";
        // 与「倒计时开始」那行同一种写法：先说怎么结束的、再说为什么，最后是结果。
        // 只写「→ 用户取消」的话，第二天回头看不知道被取消的是跑完还是失败那一趟。
        Journal("用户取消", $"{ShutdownCountdown.DescribeKind(Countdown.Kind)}（{Countdown.Reason}）→ 用户取消，电脑照常开着");
        Changed?.Invoke();
        return true;
    }

    /// <summary>
    /// 到点了：先落盘，再关机。
    ///
    /// <para>
    /// 顺序不能反。命令一发出进程就没了，那时候再写日志，用户第二天只会看到
    /// 一条空记录。写不进去就放弃关机——宁可没关，也不要关掉了却查不到为什么。
    /// </para>
    /// </summary>
    public bool Fire(DateTimeOffset now)
    {
        if (!Countdown.TryFire(now)) return false;

        RunEndKind kind = Countdown.Kind;
        string reason = Countdown.Reason;

        try
        {
            Journal("执行关机",
                $"{ShutdownCountdown.DescribeKind(kind)}（{reason}）→ 倒计时结束，正在关机");
        }
        catch (IOException ex)
        {
            _lastNote = "想关机，但记录写不进磁盘，所以这次没关。" + ex.Message;
            Changed?.Invoke();
            return false;
        }

        bool ok = SystemShutdown.Runner();

        _lastNote = ok
            ? "已经发出关机命令。"
            : "关机命令没能执行（可能权限不够）。电脑还开着。";
        Journal(ok ? "关机已发出" : "关机失败",
            $"{ShutdownCountdown.DescribeKind(kind)}（{reason}）→ {(ok ? "命令已发出" : "命令被拒绝")}");

        Changed?.Invoke();
        return ok;
    }

    /// <summary>队列又跑起来了：把还在走的倒计时撤掉，别在用户刚点开始之后关机。</summary>
    public void AbortIfRunning()
    {
        if (!Countdown.IsActive) return;

        Countdown.Cancel();
        _timer.Stop();
        _lastNote = "新一轮开始了，上一次排的关机关掉了。";
        Journal("自动取消", "队列又跑起来了，倒计时撤销");
        Changed?.Invoke();
    }

    /// <summary>记一条到磁盘，失败也不抛（除了 Fire 那条路要抛给调用方）。</summary>
    private static void Journal(string what, string detail)
    {
        try
        {
            ShutdownJournal.Write(what, detail);
        }
        catch (IOException)
        {
            // 这里的记录是「锦上添花」，真正必须写成的那条在 Fire 里。
        }
    }

    public void Dispose() => _timer.Stop();
}
