using System;
using System.Globalization;
using System.IO;
using System.Windows.Threading;
using DragonButler.Core.M1;

namespace DragonButler.App.M1;

/// <summary>
/// 把判定机接到**真机上的真进程**：这里没有虚拟时钟，每一拍都是墙上时间；
/// 进度读数来自磁盘上真实增长的文件字节。
///
/// <para>
/// 为什么进度要用目录大小而不是下载器自己报的百分比：那个百分比在启动器的 UI 线程里，
/// 拿不到；文件字节是落盘事实，卡住的下载它不动，于是无进展判定有了真实的依据。
/// </para>
/// </summary>
internal sealed class RealRunSession : IDisposable
{
    private readonly DispatcherTimer _timer;
    private readonly ProcessRun _run;

    /// <summary>盯着 BGI 日志的尾巴，认那个完成锚点。为空表示这次不认日志。</summary>
    private LogTailProbe? _log;

    /// <summary>完成锚点。命中一次就够了，命中之后不再重复喂信号。</summary>
    private string _completionPattern = "";

    private bool _completionHit;

    public RealRunSession(string title, IPushSink push, TimeSpan noProgressThreshold)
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

    /// <summary>
    /// 每拍一次通知界面重画。没有这条，判定机照常推进，但屏幕上的数字会永远停在
    /// 打开那一刻——用户看到的和程序实际知道的不是同一件事。
    /// </summary>
    public event Action? Changed;

    public IPushSink Push { get; }

    public RunSupervisor Supervisor { get; }

    /// <summary>要盯的目录。为空表示这次不量磁盘（比如盯一个纯进程）。</summary>
    public string? WatchDirectory { get; private set; }

    /// <summary>监听的进程号，写进界面让用户能自己核对。</summary>
    public int WatchedPid { get; private set; }

    public string? StartError { get; private set; }

    /// <summary>
    /// 上一次「找进程」这件事的结果，写给人看。
    ///
    /// <para>
    /// 有这个字段是因为「重新找进程盯上」按下去可能什么都不用变（还是那一个）。
    /// 按钮点了没反应，用户会以为它坏了——所以无论换没换，都要留一句能看见的话。
    /// </para>
    /// </summary>
    public string? AttachNote { get; private set; }

    /// <summary>记一句「刚才找人这件事怎么样了」，并让界面重画。</summary>
    public void NoteAttach(string note)
    {
        AttachNote = note;
        Changed?.Invoke();
    }

    /// <summary>
    /// 真的把 BGI 跑起来，然后盯它。
    ///
    /// <para>
    /// 和 <see cref="Watch"/> 的分工：Watch 盯一个**已经在跑**的进程（用户自己点的），
    /// 这里是我们自己开的那一个。两者都挂到同一台判定机上，所以判定规则只有一套。
    /// </para>
    ///
    /// <para>
    /// 日志尾巴在启动**之前**就把偏移记到当前末尾：BGI 启动时会先把今天的旧日志补写一遍
    /// （实测启动那几秒会冒出十几行），那些是上一趟的账，不该算进这一趟。
    /// </para>
    /// </summary>
    public bool StartWithPlan(BgiRunPlan plan, DateTimeOffset now)
    {
        string? bad = plan.Validate();
        if (bad != null)
        {
            StartError = bad;
            Changed?.Invoke();
            return false;
        }

        _timer.Stop();

        WatchedPid = 0;
        WatchDirectory = null;
        StartError = null;
        AttachNote = null;
        _completionHit = false;
        _completionPattern = plan.CompletionPattern ?? "";

        // 先记下日志末尾，再启动：反过来的话，BGI 启动那几秒写的旧账会被当成本趟进展。
        if (!string.IsNullOrEmpty(plan.LogPath))
        {
            _log = new LogTailProbe(plan.LogPath);
            _log.StartAtEnd();
        }
        else
        {
            _log = null;
        }

        bool ok = _run.Start(plan.Executable, plan.Arguments, plan.WorkingDirectory, now);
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
    /// 盯一个已经在跑的进程。返回 false 时 <see cref="StartError"/> 有话说。
    ///
    /// <para>
    /// 可以反复调：启动器重启过、或者一开始没找到它，点「重新找进程盯上」就再走一遍。
    /// 换进程时判定机从头开始——上一轮那个进程的结论不该算到这一轮头上。
    /// </para>
    /// </summary>
    public bool Watch(int pid, string? watchDirectory, DateTimeOffset now)
    {
        // 盯的还是同一个进程、而且这一轮还没定案：什么都不做。
        //
        // 底下 Attach 会调 BeginRun 把判定机重置，留痕从零开始。
        // 用户点「重新找进程盯上」的意思通常只是「再看一眼」，
        // 不该因此把已经记下的那几条抹掉。
        if (pid != 0 && pid == WatchedPid && !Supervisor.IsDecided && _timer.IsEnabled)
        {
            Changed?.Invoke();
            return true;
        }

        _timer.Stop();

        WatchedPid = pid;
        WatchDirectory = watchDirectory;
        StartError = null;

        bool ok = _run.Attach(pid, now);
        if (!ok)
        {
            StartError = Supervisor.Verdict?.Reason ?? "没能盯上这个进程。";
            _timer.Stop();
            Changed?.Invoke();
            return false;
        }

        // 立刻量一次，把「起步读数」落下来。不做这一步的话，第一次 Tick 会把
        // 从零到现在的全部字节当成「这一秒的进展」，白白推后一次告警。
        if (!string.IsNullOrEmpty(WatchDirectory))
        {
            long first = DirectorySizeProbe.Measure(WatchDirectory);
            _run.FeedProgress(first, DirectorySizeProbe.Describe(first), now);
        }

        _timer.Start();
        Changed?.Invoke();
        return true;
    }

    /// <summary>把当前真实状态往前推一拍。</summary>
    public void Pulse()
    {
        DateTimeOffset now = DateTimeOffset.Now;

        // 日志锚点先看：它比进程退出早出现（实测 20:48:47.062 命中，进程 20:48:49.838 才退）。
        // 先看日志，结论就能在进程还没退的时候就落下，用户不用等到进程收尾。
        ScanLogForCompletion(now);

        if (!string.IsNullOrEmpty(WatchDirectory))
        {
            long reading = DirectorySizeProbe.Measure(WatchDirectory);
            _run.FeedProgress(reading, DirectorySizeProbe.Describe(reading), now);
        }

        _run.Tick(now);

        // 判定已定（进程退出 / 没盯上）就停表，别让一个死掉的进程永久占着一个 timer。
        if (Supervisor.IsDecided) _timer.Stop();

        Changed?.Invoke();
    }

    /// <summary>
    /// 读一遍日志新行，找那个完成锚点。
    ///
    /// <para>
    /// 只认一次：同一趟里锚点出现两次（补写旧日志之类）也只喂一个信号。
    /// 喂第二个信号时判定机已经定案，那边会直接把它丢掉，但留痕会多一条噪音。
    /// </para>
    /// </summary>
    private void ScanLogForCompletion(DateTimeOffset now)
    {
        if (_log == null || _completionHit || _completionPattern.Length == 0) return;
        if (Supervisor.IsDecided) return;

        foreach (string line in _log.DrainCompleteLines())
        {
            if (!line.Contains(_completionPattern, StringComparison.Ordinal)) continue;

            _completionHit = true;
            CompletionLine = line;
            _run.FeedSignal(RunSignalKind.LogPattern, now);
            return;
        }
    }

    /// <summary>
    /// 命中锚点的那一整行原文，给界面核对用。
    ///
    /// <para>
    /// 界面只写「已跑完」是不够的：用户没法判断程序是不是认错了。把原行贴出来，
    /// 他自己一眼就能看出这是不是真的那条。
    /// </para>
    /// </summary>
    public string? CompletionLine { get; private set; }

    /// <summary>这次认的锚点原文。界面要把它写出来，否则「认的什么」是个黑盒。</summary>
    public string CompletionPattern => _completionPattern;

    public long CurrentBytes => _run.LastProgressReading ?? 0;

    public string CurrentBytesText => _run.LastProgressReading == null
        ? "还没量"
        : DirectorySizeProbe.Describe(_run.LastProgressReading.Value);

    public int? ExitCode => _run.ExitCode;

    public string DescribeWatched() =>
        WatchDirectory == null
            ? $"pid {WatchedPid}"
            : $"pid {WatchedPid}，盯 {Shorten(WatchDirectory)}";

    private static string Shorten(string path)
    {
        // 只留末两级，完整路径长到会把界面撑开。
        try
        {
            string? leaf = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar));
            string? parent = Path.GetFileName(Path.GetDirectoryName(path.TrimEnd(Path.DirectorySeparatorChar)));
            if (string.IsNullOrEmpty(parent)) return leaf ?? "…";
            return string.Create(CultureInfo.InvariantCulture, $"{parent}\\{leaf}");
        }
        catch (Exception)
        {
            return "…";
        }
    }

    public void Dispose()
    {
        _timer.Stop();
        _run.Dispose();
    }
}
