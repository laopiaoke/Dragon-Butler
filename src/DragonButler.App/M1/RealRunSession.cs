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
    private bool _started;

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

    /// <summary>盯一个已经在跑的进程。返回 false 时 <see cref="StartError"/> 有话说。</summary>
    public bool Watch(int pid, string? watchDirectory, DateTimeOffset now)
    {
        if (_started) return true;
        _started = true;

        WatchedPid = pid;
        WatchDirectory = watchDirectory;

        bool ok = _run.Attach(pid, now);
        if (!ok)
        {
            StartError = Supervisor.Verdict?.Reason ?? "没能盯上这个进程。";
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
        return true;
    }

    /// <summary>把当前真实状态往前推一拍。</summary>
    public void Pulse()
    {
        DateTimeOffset now = DateTimeOffset.Now;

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
