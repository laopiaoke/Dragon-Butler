using System;
using System.Diagnostics;
using System.IO;
using DragonButler.Core;
using DragonButler.Core.M1;

namespace DragonButler.App.M1;

/// <summary>
/// 「一条龙运行时关屏」这一档的执行者。
///
/// <para>
/// 结构照抄 <see cref="MuteRunner"/>——那一套在真机上验过五条路径，包括强杀之后
/// 看门狗把人救回来。这里只换掉「动手」的那一句，时序与兜底一模一样：
/// 关屏之前先把现场写到磁盘、另起一个看门狗盯着自己；正常结束自己亮屏并删现场；
/// 自己被杀了，看门狗照现场亮屏。
/// </para>
///
/// <para>
/// 和静音那档有一处本质区别，决定了它的风险比静音还低：<b>屏幕黑着的时候动一下鼠标，
/// Windows 自己就点亮了</b>，不依赖我们任何一个进程还活着。所以哪怕看门狗也被杀掉，
/// 用户最多抬手一次，不会整夜黑着。
/// </para>
/// </summary>
internal sealed class ScreenRunner
{
    private readonly ShellSettingsStore _store;

    /// <summary>现在是不是我们把屏幕关了。</summary>
    private bool _blanked;

    /// <summary>看门狗进程。正常收尾时它看到现场没了会自己退。</summary>
    private Process? _watchdog;

    /// <summary>上一轮怎么收的，界面直接显示。</summary>
    private string _lastNote = "";

    /// <summary>关屏时用的那句话（「手动开跑」/「定时触发：每天 02:00」），留痕里有。</summary>
    private string _reason = "";

    /// <summary>关屏那一刻的计时点，用来判断「用户是不是自己把屏幕弄亮了」。</summary>
    private int _blankTick;

    /// <summary>
    /// 上一次算出来的「是用户碰亮的吗」。只用来判断这个结论有没有翻转，
    /// 没翻转就不必惊动界面。关屏时清成 false——新一趟当然还没人碰。
    /// </summary>
    private bool _lastWokenByUser;

    public ScreenRunner(ShellSettingsStore store)
    {
        _store = store;
    }

    /// <summary>界面要重画的信号。</summary>
    public event Action? Changed;

    /// <summary>现在屏幕是不是我们关的。</summary>
    public bool IsBlanked => _blanked;

    /// <summary>最近一条说明。</summary>
    public string LastNote => _lastNote;

    /// <summary>这一趟为什么关屏。</summary>
    public string Reason => _reason;

    /// <summary>
    /// 屏幕是我们关的，但用户已经自己碰亮了——界面不该继续说「黑屏中」。
    /// </summary>
    public bool WokenByUser => _blanked && SystemDisplay.InputSince(_blankTick);

    /// <summary>
    /// 推进一拍：用户自己把屏幕碰亮的那一刻，界面要跟着改口。
    ///
    /// <para>
    /// 只在「碰没碰亮」这件事翻转时通知一次，不是每拍都通知。理由和倒计时那边
    /// 一样：界面每秒重画五次既浪费又会让滚动位置跳。
    /// </para>
    ///
    /// <para>
    /// 没有这一拍的话，横条会一直停在「黑屏中」——因为重画只挂在关屏和亮屏
    /// 这两个事件上，而「用户碰了一下」不产生任何事件（系统不会告诉我们）。
    /// 那正是「显示的和现实不是一回事」。
    /// </para>
    /// </summary>
    public void Pulse()
    {
        if (!_blanked) return;

        bool now = SystemDisplay.InputSince(_blankTick);
        if (now == _lastWokenByUser) return;

        _lastWokenByUser = now;
        Changed?.Invoke();
    }

    /// <summary>
    /// 开跑时调。开关关着就什么都不做，返回 null。
    /// 返回非 null 表示「这一次关屏没成功」，内容是给人看的原因。
    /// </summary>
    public string? OnRunStarted(string reason)
    {
        if (_blanked) return null; // 已经黑着了，别叠第二次

        ShellSettings settings = _store.Load();
        if (!ScreenRules.ShouldBlank(settings.ScreenOffEnabled)) return null;

        DateTimeOffset now = DateTimeOffset.Now;

        // 先落盘再动手。反过来的话，关屏成功、落盘失败，
        // 程序一崩就没人知道屏幕是我们关的（系统兜底还在，但账就断了）。
        ScreenGuardState state = ScreenGuardState.Create(Environment.ProcessId, now, reason);
        try
        {
            ScreenGuard.Save(state);
        }
        catch (IOException ex)
        {
            _lastNote = "想关屏，但现场写不进磁盘，这次没关。" + ex.Message;
            Changed?.Invoke();
            return _lastNote;
        }

        string? problem = SystemDisplay.Blank();
        if (problem != null)
        {
            ScreenGuard.Clear();
            _lastNote = problem;
            Changed?.Invoke();
            return problem;
        }

        _blanked = true;
        _reason = reason ?? "";
        _blankTick = Environment.TickCount;
        _lastWokenByUser = false;
        _lastNote = "";
        StartWatchdog();
        ScreenGuard.Journal("屏幕已关闭", "原因：" + _reason);
        Changed?.Invoke();
        return null;
    }

    /// <summary>
    /// 一趟结束时调（跑完 / 失败 / 卡住后手动停 / 手动停，四种都算）。
    ///
    /// <para>
    /// 必须早于关机倒计时，也要早于静音恢复——顺序见
    /// <c>MainWindow.Screen.cs</c>：先亮屏、再恢复声音、最后才挂关机倒计时。
    /// 万一用户在 60 秒里点了取消，屏幕和声音都必须是已经回来的状态。
    /// </para>
    /// </summary>
    public void OnRunEnded(RunPhase phase)
    {
        if (!_blanked) return;

        _blanked = false;

        string? problem = SystemDisplay.Wake();
        string ending = ScreenRules.DescribeEnding(phase);

        _lastNote = problem == null
            ? "屏幕已经亮回来了。"
            : "屏幕可能还没亮：" + problem + "，动一下鼠标或按一下键盘就能亮。";

        // 先记账，再做会等的事。
        //
        // 静音那边踩过一次：原来是「恢复 → 删现场 → 等看门狗退出（最多三秒）→ 记账」，
        // 结果用户点完停下就关程序，等看门狗的三秒把记账挤掉了。改了状态不记账是本项目的红线，
        // 所以这里一开始就按正确顺序写。
        ScreenGuard.Journal(
            problem == null ? "屏幕已唤醒" : "唤醒失败",
            ending + (problem == null ? "" : "；" + problem));

        ScreenGuard.Clear();
        StopWatchdog();

        Changed?.Invoke();
    }

    /// <summary>
    /// 程序正常退出时兜底：还在黑着就点亮。窗口关掉不等于一条龙结束，
    /// 但进程都没了，屏幕还黑着更没道理。
    /// </summary>
    public void ReleaseOnExit()
    {
        if (!_blanked) return;
        OnRunEnded(RunPhase.Stopped);
    }

    /// <summary>
    /// 另起一个看门狗进程。用同一个 exe，命令行带 <c>--screen-watchdog</c>。
    /// 起不来不算失败——只是「崩溃后自动亮屏」这条兜底没人做，系统兜底照旧。
    /// </summary>
    private void StartWatchdog()
    {
        try
        {
            string? exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe)) return;

            var psi = new ProcessStartInfo(exe)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
            };
            psi.ArgumentList.Add("--screen-watchdog");
            psi.ArgumentList.Add(Environment.ProcessId.ToString());
            psi.ArgumentList.Add(ScreenGuard.StatePath());
            psi.ArgumentList.Add(ScreenGuard.LogPath());

            _watchdog = Process.Start(psi);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            UiDiagnostics.Trace("关屏看门狗没起来（不影响正常恢复）：" + ex.Message);
            _watchdog = null;
        }
    }

    /// <summary>
    /// 收掉看门狗。正常路径已经自己亮屏并删了现场，它看到「没有现场」会自己退；
    /// 这里再等它一下，免得它晚一步又去喊一次开屏。
    /// </summary>
    private void StopWatchdog()
    {
        Process? dog = _watchdog;
        _watchdog = null;
        if (dog == null) return;

        try
        {
            if (!dog.HasExited) dog.WaitForExit(3000);
        }
        catch (Exception ex) when (ex is InvalidOperationException or SystemException)
        {
            UiDiagnostics.Trace("等关屏看门狗退出时出错：" + ex.Message);
        }
    }
}
