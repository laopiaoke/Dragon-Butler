using System.Diagnostics;

namespace DragonButler.Core.M1;

/// <summary>
/// 把判定机接到一个**真实进程**上：真实启动、真实挂信号源、真实把退出码喂进去。
///
/// 和 DemoRun 的区别只有一句话：时间不再是 <c>Now += 20 秒</c>，而是墙上时间；
/// 退出码不再是写死的 3，而是操作系统给的。<see cref="Tick"/> 由界面按秒调用，
/// 这里不自己起 timer——Core 里没有消息循环，藏一个后台 timer 只会让测试变得不确定。
/// </summary>
public sealed class ProcessRun : IDisposable
{
    private readonly RunSupervisor _supervisor;
    private Process? _process;
    private bool _disposed;

    public ProcessRun(RunSupervisor supervisor) => _supervisor = supervisor;

    /// <summary>上一次 <see cref="Tick"/> 时拿到的进度读数。null 表示还没读过。</summary>
    public long? LastProgressReading { get; private set; }

    /// <summary>最近一次 <see cref="FeedProgress"/> 的说明，写进留痕用。</summary>
    public string LastProgressNote { get; private set; } = "";

    public int? ExitCode { get; private set; }

    public bool HasProcess => _process != null;

    /// <summary>被盯的进程号。还没启动/没盯上时是 0，写进界面让人能自己核对。</summary>
    public int Pid
    {
        get
        {
            try
            {
                return _process?.Id ?? 0;
            }
            catch (Exception)
            {
                return 0;
            }
        }
    }

    /// <summary>
    /// 启动一个新进程并开始盯它。返回 false 表示压根没起来（此时判定机已经收到「启动失败」）。
    ///
    /// <para>
    /// <paramref name="note"/> 是「谁按下的开始」，会作为第一条留痕写下来。
    /// 定时到点自己跑的那一趟，就靠这一行和手动点的区分开。
    /// </para>
    /// </summary>
    public bool Start(
        string fileName,
        string arguments,
        string? workingDirectory,
        DateTimeOffset now,
        string? note = null)
    {
        _supervisor.BeginRun(now, note);

        ProcessStartInfo psi = new(fileName)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        if (arguments.Length > 0) psi.Arguments = arguments;
        if (!string.IsNullOrEmpty(workingDirectory)) psi.WorkingDirectory = workingDirectory;

        Process? proc;
        try
        {
            proc = Process.Start(psi);
        }
        catch (Exception ex)
        {
            _supervisor.SignalSourceFailed($"进程没能启动：{ex.Message}", now);
            return false;
        }

        if (proc == null)
        {
            _supervisor.SignalSourceFailed("进程没能启动：系统没有返回进程句柄。", now);
            return false;
        }

        _process = proc;
        return Attach(proc, now);
    }

    /// <summary>
    /// 盯一个**已经在跑**的进程（比如用户在启动器里点了下载）。
    /// </summary>
    public bool Attach(int pid, DateTimeOffset now)
    {
        // 换一个进程盯之前，先把旧进程的退出订阅退掉。
        //
        // 不退的话：上一轮那个进程还没死，用户点「重新找进程」换到新 pid，
        // 旧进程过一会儿自己退出了，Exited 照样回调，把它的退出码当成**这一轮**的结论。
        // 那是拿别人的死讯给自己判死刑。
        DetachProcess();

        _supervisor.BeginRun(now);

        Process proc;
        try
        {
            proc = Process.GetProcessById(pid);
        }
        catch (Exception ex)
        {
            _supervisor.SignalSourceFailed($"找不到这个进程（pid {pid}）：{ex.Message}", now);
            return false;
        }

        _process = proc;
        return Attach(proc, now);
    }

    /// <summary>
    /// 挂退出信号。这里就是 X-06 裁决二落地的位置：挂不上就当场判失败，
    /// 绝不带着「只能等 120 分钟超时」的降级状态开跑。
    /// </summary>
    private bool Attach(Process proc, DateTimeOffset now)
    {
        try
        {
            proc.EnableRaisingEvents = true;
            proc.Exited += OnExited;
        }
        catch (Exception ex)
        {
            _supervisor.SignalSourceFailed($"进程退出信号源启动失败：{ex.Message}", now);
            return false;
        }

        // 挂上之前可能已经退出了（极短命的进程），补一次。
        try
        {
            if (proc.HasExited)
            {
                OnExited(proc, EventArgs.Empty);
                return true;
            }
        }
        catch (Exception ex)
        {
            _supervisor.SignalSourceFailed($"探测进程状态失败：{ex.Message}", now);
            return false;
        }

        _supervisor.SignalSourceAttached(now);
        return true;
    }

    private void OnExited(object? sender, EventArgs e)
    {
        // 读不到退出码时传 null，而不是塞一个 -1 进去：
        // 判定机靠「有没有值」区分「程序返回了 -1」和「我们根本读不到」。
        // 强制结束（Stop-Process -Force）就是读不到的那一类，实测 .NET 也回 -1，
        // 两者在数值上分不开，只有在信号里留空才说得清。
        int? code;
        try
        {
            code = ((Process?)sender)?.ExitCode;
        }
        catch (Exception)
        {
            code = null;
        }

        ExitCode = code ?? -1;
        _supervisor.OnSignal(new RunSignal(RunSignalKind.ProcessExit, DateTimeOffset.Now, code), DateTimeOffset.Now);
    }

    /// <summary>
    /// 喂一次进度。返回 true 表示读数比上次大——真的往前走了。
    ///
    /// 判据是「读数变大」，不是「读数存在」。一个卡住的下载照样有文件大小，
    /// 拿它当进展就永远等不到无进展告警。
    /// </summary>
    public bool FeedProgress(long reading, string note, DateTimeOffset now)
    {
        bool advanced = LastProgressReading == null || reading > LastProgressReading.Value;
        LastProgressReading = reading;
        LastProgressNote = note;

        if (advanced)
        {
            _supervisor.OnSignal(new RunSignal(RunSignalKind.Progress, now), now);
        }

        return advanced;
    }

    /// <summary>
    /// 把进程收干净。
    ///
    /// <para>
    /// 先礼后兵：先请求它关主窗，等一会儿；还在就整棵树杀掉。
    /// BGI 被强杀时有时会把游戏一起带走，有时不会——所以杀完还要再确认一次游戏有没有留下。
    /// </para>
    /// </summary>
    public void Kill()
    {
        Process? proc = _process;
        if (proc == null) return;

        try
        {
            if (proc.HasExited) return;
        }
        catch (Exception)
        {
            return;
        }

        try
        {
            if (proc.CloseMainWindow()) proc.WaitForExit(3000);
        }
        catch (Exception)
        {
            // 没有主窗、或者已经死了：交给下面的强杀。
        }

        try
        {
            if (!proc.HasExited) proc.Kill(entireProcessTree: true);
        }
        catch (Exception)
        {
            // 进程已经不在了也算成功。
        }
    }

    /// <summary>每拍一次墙钟：让判定机有机会看一眼「多久没进展了」。</summary>
    public bool Tick(DateTimeOffset now) => _supervisor.Tick(now);

    /// <summary>
    /// 把一个非进程类的完成信号喂进去（日志锚点、时长、Webhook）。
    ///
    /// <para>
    /// 单独开这个口子而不是让调用方直接碰判定机：判定机是 internal 的协作面，
    /// 谁都能往里塞信号的话，「哪个信号源在说话」这件事就没人管了。
    /// </para>
    /// </summary>
    public void FeedSignal(RunSignalKind kind, DateTimeOffset now, int? exitCode = null)
        => _supervisor.OnSignal(new RunSignal(kind, now, exitCode), now);

    public bool IsFinished
    {
        get
        {
            if (_supervisor.IsDecided) return true;
            try
            {
                return _process != null && _process.HasExited;
            }
            catch (Exception)
            {
                return true;
            }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        DetachProcess();
    }

    /// <summary>退掉旧进程的退出订阅并释放句柄。换进程和收尾都要走这一步。</summary>
    private void DetachProcess()
    {
        try
        {
            if (_process != null) _process.Exited -= OnExited;
        }
        catch (Exception)
        {
            // 进程早就不在了，退订失败无所谓。
        }

        try
        {
            _process?.Dispose();
        }
        catch (Exception)
        {
            // 句柄已经没了也一样无所谓。
        }

        _process = null;
    }
}
