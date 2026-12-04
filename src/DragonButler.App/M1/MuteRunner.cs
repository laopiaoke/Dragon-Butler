using System;
using System.Diagnostics;
using System.IO;
using DragonButler.Core;
using DragonButler.Core.M1;

namespace DragonButler.App.M1;

/// <summary>
/// 「一条龙运行时静音」这一档的执行者。
///
/// <para>
/// 静音本身是 <see cref="SystemAudio"/> 干的，规矩写在 <see cref="MuteRules"/> 里。
/// 这里负责把它们排成一条正确的时序，并且保证「声音一定会回来」：
/// 静音之前先把现场写到磁盘、另起一个看门狗盯着自己；
/// 正常结束时自己恢复并删掉现场；自己被杀了，看门狗照现场恢复。
/// </para>
/// </summary>
internal sealed class MuteRunner
{
    private readonly ShellSettingsStore _store;

    /// <summary>正在静音的那一趟。null = 现在没静音。</summary>
    private MuteSnapshot? _active;

    /// <summary>看门狗进程。正常收尾时要先把它叫回来（删现场），它会自己退。</summary>
    private Process? _watchdog;

    /// <summary>上一轮怎么收的，界面直接显示。</summary>
    private string _lastNote = "";

    public MuteRunner(ShellSettingsStore store)
    {
        _store = store;
    }

    /// <summary>界面要重画的信号。</summary>
    public event Action? Changed;

    /// <summary>现在是不是我们静的音。</summary>
    public bool IsMuted => _active != null;

    /// <summary>开跑前是什么样（静着 / 35%），界面和留痕都用它。</summary>
    public MuteSnapshot? ActiveBefore => _active;

    /// <summary>最近一条说明。</summary>
    public string LastNote => _lastNote;

    /// <summary>
    /// 开跑时调。开关关着就什么都不做，返回 null。
    /// 返回非 null 表示「这一次静音没成功」，内容是给人看的原因。
    /// </summary>
    public string? OnRunStarted(string reason)
    {
        if (_active != null) return null; // 已经在静着，别叠第二次

        ShellSettings settings = _store.Load();
        if (!MuteRules.ShouldMute(settings.MuteEnabled)) return null;

        MuteSnapshot before = SystemAudio.Capture();
        DateTimeOffset now = DateTimeOffset.Now;

        // 先落盘再动手。反过来的话，静音成功、落盘失败，
        // 程序一崩就没人知道该恢复成什么样。
        MuteGuardState state = MuteGuardState.Create(
            Environment.ProcessId, before, now, reason);
        try
        {
            MuteGuard.Save(state);
        }
        catch (IOException ex)
        {
            _lastNote = "想静音，但现场写不进磁盘，这次没静。" + ex.Message;
            Changed?.Invoke();
            return _lastNote;
        }

        string? problem = SystemAudio.Mute();
        if (problem != null)
        {
            MuteGuard.Clear();
            _lastNote = problem;
            Changed?.Invoke();
            return problem;
        }

        _active = before;
        _lastNote = "";
        StartWatchdog();
        MuteGuard.Journal("已静音", before.DescribeMuted() + "；原因：" + reason);
        Changed?.Invoke();
        return null;
    }

    /// <summary>
    /// 一趟结束时调（跑完 / 失败 / 卡住后手动停 / 手动停，四种都算）。
    ///
    /// <para>
    /// 必须早于关机倒计时：万一用户在 60 秒里点了取消，声音得已经是回来的状态。
    /// </para>
    /// </summary>
    public void OnRunEnded(RunPhase phase)
    {
        if (_active == null) return;

        MuteSnapshot before = _active;
        _active = null;

        string? problem = SystemAudio.Restore(before);

        string ending = MuteRules.DescribeEnding(phase);
        _lastNote = problem == null
            ? before.DescribeRestored()
            : before.DescribeRestored() + " 没成功：" + problem + "（手动把音量调回来就行）";

        // 先记账，再做会等的事。
        //
        // 这里踩过一次：原来是「恢复 → 删现场 → 等看门狗退出（最多三秒）→ 记账」，
        // 结果手动停那一趟，用户点完停下就关程序，等看门狗的这三秒把记账挤掉了——
        // 声音确实回来了（真机量到 40%），账上却什么都没有。声音改了不记账，
        // 正是本项目的红线。所以记账提到删现场和等看门狗之前。
        MuteGuard.Journal(
            problem == null ? "已恢复" : "恢复失败",
            before.DescribeRestored() + "；" + ending + (problem == null ? "" : "；" + problem));

        MuteGuard.Clear();
        StopWatchdog();

        Changed?.Invoke();
    }

    /// <summary>
    /// 程序正常退出时兜底：还在静音就恢复。窗口关掉不等于一条龙结束，
    /// 但进程都没了，声音还静着更没道理。
    /// </summary>
    public void ReleaseOnExit()
    {
        if (_active == null) return;
        OnRunEnded(RunPhase.Stopped);
    }

    /// <summary>
    /// 另起一个看门狗进程。用同一个 exe，命令行带 <c>--mute-watchdog</c>。
    /// 起不来不算失败——只是「崩溃后自动恢复」这条兜底没有，正常路径照旧。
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
            psi.ArgumentList.Add("--mute-watchdog");
            psi.ArgumentList.Add(Environment.ProcessId.ToString());
            psi.ArgumentList.Add(MuteGuard.StatePath());
            psi.ArgumentList.Add(MuteGuard.LogPath());

            _watchdog = Process.Start(psi);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            UiDiagnostics.Trace("静音看门狗没起来（不影响正常恢复）：" + ex.Message);
            _watchdog = null;
        }
    }

    /// <summary>
    /// 收掉看门狗。正常路径已经自己恢复并删了现场，它看到「没有现场」会自己退；
    /// 这里再等它一下，免得它晚一步又把刚恢复好的声音改回去。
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
            UiDiagnostics.Trace("等看门狗退出时出错：" + ex.Message);
        }
    }
}
