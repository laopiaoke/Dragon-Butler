using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows.Threading;
using DragonButler.Core.M1;

namespace DragonButler.App.M1;

/// <summary>
/// 「一条龙真机」那一趟的运行对象：真的启动 BetterGI、真的认日志里的完成锚点。
///
/// <para>
/// 与 <see cref="RealRunSession"/> 的区别只是「谁开的进程」——那边盯一个已经在跑的东西，
/// 这边自己开。两边的判定规则完全同一套（都在 <see cref="RunSupervisor"/> 里），
/// 所以「怎么算跑完」这件事只有一个答案。
/// </para>
/// </summary>
internal sealed class BgiRunSession : IDisposable
{
    private readonly DispatcherTimer _timer;
    private readonly ProcessRun _run;

    private LogTailProbe? _log;
    private string _completionPattern = "";
    private bool _completionHit;

    /// <summary>
    /// 游戏自己那份 output_log.txt，用来当「活儿还在动」的细粒度证据。
    ///
    /// <para>
    /// BGI 的日志在执行任务的几分钟里一行都不写，只盯它的话「正常跑」和「卡死」长得一样。
    /// 这份日志在游玩期间一直在写，正好补上那段空白。读不到就当没有，不影响判定。
    /// </para>
    /// </summary>
    private GrowingFileProbe? _gameLog;

    /// <summary>
    /// 开跑之前游戏是不是已经开着。
    ///
    /// <para>
    /// 这个记号决定收尾时该不该动游戏：如果用户本来就在玩，我们没资格关它；
    /// 如果是这一趟自己拉起来的（BGI 会去启动游戏），跑失败时留着它就是个孤儿进程——
    /// 实测杀掉 BGI 之后原神还在跑，占着显卡不放。
    /// </para>
    /// </summary>
    private bool _gameWasRunningBefore;

    public BgiRunSession(string title, IPushSink push, TimeSpan noProgressThreshold)
    {
        Title = title;
        Push = push;
        Supervisor = new RunSupervisor(push, noProgressThreshold);
        _run = new ProcessRun(Supervisor);

        _timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(1),
        };
        _timer.Tick += (_, _) => Pulse();
    }

    public string Title { get; }

    /// <summary>每一拍通知界面重画。没有它，判定机在动、屏幕上的字不动。</summary>
    public event Action? Changed;

    public IPushSink Push { get; }

    public RunSupervisor Supervisor { get; }

    /// <summary>这一次要跑的东西（程序、参数、日志、锚点）。开跑之后界面拿它显示。</summary>
    public BgiRunPlan CurrentPlan { get; private set; } = new();

    /// <summary>
    /// 这一趟到底开没开过。
    ///
    /// <para>
    /// 不能拿 <see cref="CurrentPlan"/> 是不是默认值来判断：默认值里程序路径本来就填好了，
    /// 于是「没跑过」和「跑过」看起来一样，界面就会在开跑前写出半句话
    /// （实测：「参数 ；这次不认日志，只等它退出。」——参数是空的，还说自己不认日志）。
    /// </para>
    /// </summary>
    public bool HasStarted { get; private set; }

    public int WatchedPid { get; private set; }

    public string? StartError { get; private set; }

    /// <summary>命中锚点的那一整行原文，给用户核对用。</summary>
    public string? CompletionLine { get; private set; }

    public string CompletionPattern => _completionPattern;

    /// <summary>正在跑（没定案）。界面据此禁掉「开始跑」。</summary>
    public bool IsRunning => _timer.IsEnabled && !Supervisor.IsDecided;

    /// <summary>收尾时关掉的游戏进程名。与 BGI 自己拉起来的那个一致。</summary>
    private static readonly string[] GameProcessNames = { "YuanShen", "GenshinImpact" };

    /// <summary>
    /// 游戏自己写的运行日志。原神这份从启动写到退出，是比 BGI 日志细得多的进展证据。
    /// 路径按官方安装位置写死，读不到就退化成一个永远返回 0 的探针。
    /// </summary>
    private static string GameLogPath =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "AppData", "LocalLow", "miHoYo", "原神", "output_log.txt");

    /// <summary>界面显示的日志文件名。完整路径太长，会把一行撑爆。</summary>
    public string LogNameForUser
    {
        get
        {
            if (CurrentPlan.LogPath.Length == 0) return "（这次不认日志）";
            try
            {
                return Path.GetFileName(CurrentPlan.LogPath);
            }
            catch (Exception)
            {
                return "（日志路径读不出来）";
            }
        }
    }

    /// <summary>
    /// 真开一趟。
    ///
    /// <para>
    /// 日志偏移在启动**之前**就记到末尾：BGI 启动那几秒会先把今天的旧日志补写一遍
    /// （实测十几行），那是上一趟的账。反过来的话，这一趟一开跑就以为自己「有进展」。
    /// </para>
    ///
    /// <para>
    /// <paramref name="note"/> 是「谁按下的开始」。手动点的时候传 null（界面自己知道），
    /// 定时到点时传「定时触发：每天 02:00」——这一行会落进留痕，
    /// 第二天用户翻的时候能一眼看出昨晚不是自己按的。
    /// </para>
    /// </summary>
    public bool StartWith(BgiRunPlan plan, DateTimeOffset now, string? note = null)
    {
        if (IsRunning) return false;

        string? bad = plan.Validate();
        if (bad != null)
        {
            StartError = bad;
            Changed?.Invoke();
            return false;
        }

        _timer.Stop();

        CurrentPlan = plan;
        HasStarted = true;
        WatchedPid = 0;
        StartError = null;
        CompletionLine = null;
        _completionHit = false;
        _completionPattern = plan.CompletionPattern ?? "";

        _gameWasRunningBefore = GameIsRunning();

        if (plan.LogPath.Length > 0)
        {
            _log = new LogTailProbe(plan.LogPath);
            _log.StartAtEnd();
        }
        else
        {
            _log = null;
        }

        // 游戏日志也从当前长度起算，理由同 BGI 日志：上一次运行留下的内容不是这一趟的进展。
        _gameLog = new GrowingFileProbe(GameLogPath);
        _gameLog.StartAtCurrent();

        bool ok = _run.Start(plan.Executable, plan.Arguments, plan.WorkingDirectory, now, note);
        if (!ok)
        {
            StartError = Supervisor.Verdict?.Reason ?? "没能把 BetterGI 启动起来。";
            Changed?.Invoke();
            return false;
        }

        WatchedPid = _run.Pid;
        _timer.Start();
        Changed?.Invoke();
        return true;
    }

    /// <summary>
    /// 停下这一趟。
    ///
    /// <para>
    /// 走判定机的 <see cref="RunSupervisor.Abort"/>，不是直接杀进程：用户点「停下」的意思是
    /// 「这一趟不算了」，得在留痕里留下这么一句，而不是让它事后显示成一趟正常的结束。
    /// 进程本身也停掉——不然 BGI 会继续玩那个游戏。
    /// </para>
    /// </summary>
    public void Stop(string reason)
    {
        if (Supervisor.IsDecided) return;

        _timer.Stop();
        Supervisor.Abort(reason, DateTimeOffset.Now);
        _run.Kill();

        // v2 / R1：停下也要收干净。以前这里只杀 BGI，游戏会留在前台占显卡——
        // 用户按停止的时候人就在电脑前，屏幕上还亮着游戏等于没停。
        // 清场规矩与跑完一致：只在「开跑前游戏没在跑」时才关。
        CleanUpGame();

        Changed?.Invoke();
    }

    /// <summary>推进一拍：先看日志锚点，再看进程退出，最后看无进展。</summary>
    public void Pulse()
    {
        DateTimeOffset now = DateTimeOffset.Now;

        ScanLogForCompletion(now);
        _run.Tick(now);

        if (Supervisor.IsDecided)
        {
            _timer.Stop();
            // 判定已定就顺手把进程收干净：BGI 跑完有时会自己退，有时会留在托盘上。
            _run.Kill();
            CleanUpGame();
        }

        Changed?.Invoke();
    }

    private void ScanLogForCompletion(DateTimeOffset now)
    {
        // 两个进展源都看：BGI 日志有新行、或者游戏日志在长，都算「活儿还在动」。
        // 只看 BGI 日志会漏掉整段执行期（实测那几分钟它一行都不写）。
        bool grew = false;

        if (_log != null && !Supervisor.IsDecided)
        {
            IReadOnlyList<string> lines = _log.DrainCompleteLines();
            if (lines.Count > 0) grew = true;
            CheckPattern(lines, now);
        }

        if (_gameLog != null && _gameLog.Grew()) grew = true;

        if (grew && !Supervisor.IsDecided) _run.FeedSignal(RunSignalKind.Progress, now);
    }

    private void CheckPattern(IReadOnlyList<string> lines, DateTimeOffset now)
    {
        if (lines.Count == 0 || _completionHit || _completionPattern.Length == 0) return;
        if (Supervisor.IsDecided) return;

        foreach (string line in lines)
        {
            if (!line.Contains(_completionPattern, StringComparison.Ordinal)) continue;

            _completionHit = true;
            CompletionLine = line.Trim();
            _run.FeedSignal(RunSignalKind.LogPattern, now);
            return;
        }
    }

    /// <summary>
    /// 这一趟自己把游戏拉起来的，收尾时把它关掉。
    ///
    /// <para>
    /// 只在「开跑前游戏没在跑」时才动手：用户本来就在玩的时候，我们没资格替他关游戏。
    /// 关的是进程名而不是 pid，因为 BGI 是先起启动器再起游戏，
    /// 真正占显卡的那个进程不一定和启动器同名。
    /// </para>
    /// </summary>
    private void CleanUpGame()
    {
        if (_gameWasRunningBefore) return;

        foreach (string name in GameProcessNames)
        {
            Process[] found;
            try
            {
                found = Process.GetProcessesByName(name);
            }
            catch (Exception)
            {
                continue;
            }

            foreach (Process p in found)
            {
                try
                {
                    // 先请求正常退出：游戏要写存档和配置，强杀等于让用户丢一次设置。
                    if (!p.CloseMainWindow() || !p.WaitForExit(5000))
                    {
                        p.Kill(entireProcessTree: true);
                    }
                }
                catch (Exception)
                {
                    // 关不掉就算了：这是收尾，不是判定，不能因为它把整趟结论改掉。
                }
                finally
                {
                    p.Dispose();
                }
            }
        }
    }

    private static bool GameIsRunning()
        => GameProcessNames.Any(name =>
        {
            try
            {
                return Process.GetProcessesByName(name).Length > 0;
            }
            catch (Exception)
            {
                return false;
            }
        });

    /// <summary>
    /// 上一次是不是没跑成。
    ///
    /// <para>
    /// 只认「失败 / 超时 / 判了没跑成」，不认「用户主动停下」：主动停是用户的决定，
    /// 他下一趟接着跑不需要被提醒。这条区别写在 <see cref="DescribeRestartForUser"/> 里。
    /// </para>
    /// </summary>
    public bool LastRunFailed => Supervisor.Verdict is { } v && v.Phase == RunPhase.Failed;

    /// <summary>
    /// 下一趟要不要在界面上方挂一条橙色的「这次是从头重跑」。
    ///
    /// <para>
    /// 产品裁决 4 要求 M1 只做诚实化：行为不改（照样从头跑），但必须说清楚。
    /// 这一趟还没开始、而上一趟判过失败时返回文案；否则返回 null。
    /// </para>
    /// </summary>
    public string? DescribeRestartForUser()
    {
        if (!HasStarted || IsRunning) return null;
        if (!LastRunFailed) return null;

        return ResumeHonesty.DescribeRestart(Supervisor.Verdict?.Reason);
    }

    public void Dispose()
    {
        _timer.Stop();
        _run.Dispose();
    }
}
