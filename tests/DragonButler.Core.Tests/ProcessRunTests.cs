using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using DragonButler.Core.M1;
using Xunit;

namespace DragonButler.Core.Tests;

/// <summary>
/// 真实进程上的判定链。这里刻意用真的 <see cref="Process"/>——
/// M1 的核心承诺是「崩溃不可能被当成功」，而这件事只有在真进程上才算数。
/// </summary>
public sealed class ProcessRunTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 9, 0, 0, TimeSpan.FromHours(8));

    /// <summary>用 cmd 起一个立刻退出的进程，退出码可控。</summary>
    private static (string File, string Args) Cmd(int exitCode)
        => (Path.Combine(Environment.SystemDirectory, "cmd.exe"), $"/c exit {exitCode}");

    /// <summary>用 cmd 起一个会停留一会儿的进程。</summary>
    private static (string File, string Args) CmdSleeping(int seconds)
        => (Path.Combine(Environment.SystemDirectory, "cmd.exe"), $"/c ping -n {seconds + 1} 127.0.0.1 > nul");

    [Fact]
    public void 真进程非零退出_判失败并带上真实退出码()
    {
        RunSupervisor sup = new(new SilentSink(), TimeSpan.FromMinutes(30));
        using ProcessRun run = new(sup);

        (string file, string args) = Cmd(3);
        Assert.True(run.Start(file, args, null, Now));

        Assert.True(SpinWait.SpinUntil(() => sup.IsDecided, TimeSpan.FromSeconds(10)));
        Assert.Equal(RunPhase.Failed, sup.Phase);
        Assert.Equal(3, sup.Verdict!.ExitCode);
    }

    [Fact]
    public void 真进程零退出_不判成功_只进等待态()
    {
        RunSupervisor sup = new(new SilentSink(), TimeSpan.FromMinutes(30));
        using ProcessRun run = new(sup);

        (string file, string args) = Cmd(0);
        Assert.True(run.Start(file, args, null, Now));

        Assert.True(SpinWait.SpinUntil(() => sup.Phase != RunPhase.Running, TimeSpan.FromSeconds(10)));
        Assert.False(sup.IsDecided);
        Assert.Equal(RunPhase.WaitingAfterExit, sup.Phase);
    }

    [Fact]
    public void 进程根本起不来_当场判失败而不是静默开跑()
    {
        RunSupervisor sup = new(new SilentSink(), TimeSpan.FromMinutes(30));
        using ProcessRun run = new(sup);

        bool ok = run.Start(@"Z:\根本\不存在的\程序.exe", "", null, Now);

        Assert.False(ok);
        Assert.True(sup.IsDecided);
        Assert.Equal(RunPhase.Failed, sup.Phase);
        Assert.DoesNotContain(sup.Records, r => r.Phase == RunPhase.Running);
    }

    [Fact]
    public void 盯一个不存在的进程号_当场判失败()
    {
        RunSupervisor sup = new(new SilentSink(), TimeSpan.FromMinutes(30));
        using ProcessRun run = new(sup);

        bool ok = run.Attach(2_000_000_000, Now);

        Assert.False(ok);
        Assert.True(sup.IsDecided);
        Assert.Equal(RunPhase.Failed, sup.Phase);
    }

    [Fact]
    public void 进程挂上之后_读数变大才算进展()
    {
        RunSupervisor sup = new(new SilentSink(), TimeSpan.FromMinutes(30));
        using ProcessRun run = new(sup);

        (string file, string args) = CmdSleeping(3);
        Assert.True(run.Start(file, args, null, Now));

        Assert.True(run.FeedProgress(100, "第一次", Now));
        Assert.False(run.FeedProgress(100, "没动", Now));
        Assert.False(run.FeedProgress(50, "反而小了", Now));
        Assert.True(run.FeedProgress(200, "真动了", Now));
    }

    [Fact]
    public void 读数一直不变_超过阈值就喊一次()
    {
        RunSupervisor sup = new(new SilentSink(), TimeSpan.FromMinutes(2));
        using ProcessRun run = new(sup);

        (string file, string args) = CmdSleeping(20);
        Assert.True(run.Start(file, args, null, Now));

        run.FeedProgress(1000, "起步", Now);

        // 一分钟：还没到阈值。
        run.Tick(Now.AddMinutes(1));
        Assert.Empty(sup.Notifications.Records);
        Assert.Equal(RunPhase.Running, sup.Phase);

        // 两分半：过了。注意这里断言的是「喊了一次」，不是「判死了」——
        // 无进展是叫人过来看看，跑本身还在继续，后面真跑成了照样算成功。
        Assert.True(run.Tick(Now.AddMinutes(2.5)));
        Assert.Equal(RunPhase.NoProgress, sup.Phase);
        Assert.False(sup.IsDecided);
        Assert.Single(sup.Notifications.Records);

        // 再等更久也不会喊第二遍。
        Assert.False(run.Tick(Now.AddMinutes(10)));
        Assert.Single(sup.Notifications.Records);
    }

    [Fact]
    public void 进程退出了_就不必再等无进展阈值()
    {
        RunSupervisor sup = new(new SilentSink(), TimeSpan.FromMinutes(30));
        using ProcessRun run = new(sup);

        (string file, string args) = Cmd(7);
        Assert.True(run.Start(file, args, null, Now));

        Assert.True(SpinWait.SpinUntil(() => sup.IsDecided, TimeSpan.FromSeconds(10)));

        // 即使立刻调 Tick（远不到 30 分钟），判定也已经完成。
        run.Tick(Now.AddSeconds(1));
        Assert.Equal(RunPhase.Failed, sup.Phase);
        Assert.Equal(7, sup.Verdict!.ExitCode);
    }

    [Fact]
    public void 目录大小探针_把真实文件加起来()
    {
        string dir = Path.Combine(Path.GetTempPath(), "dragon-probe-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            Assert.Equal(0, DirectorySizeProbe.Measure(dir));

            File.WriteAllBytes(Path.Combine(dir, "a.bin"), new byte[1000]);
            Assert.Equal(1000, DirectorySizeProbe.Measure(dir));

            // 子目录也要算进去——真实下载是分层落盘的。
            string sub = Path.Combine(dir, "sub");
            Directory.CreateDirectory(sub);
            File.WriteAllBytes(Path.Combine(sub, "b.bin"), new byte[500]);
            Assert.Equal(1500, DirectorySizeProbe.Measure(dir));
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
    }

    [Fact]
    public void 目录不存在_读数是零而不是报错()
    {
        string missing = Path.Combine(Path.GetTempPath(), "dragon-missing-" + Guid.NewGuid().ToString("N")[..8]);
        Assert.Equal(0, DirectorySizeProbe.Measure(missing));
        Assert.Equal(0, DirectorySizeProbe.Measure(""));
    }

    [Fact]
    public void 大小的说法要能看懂()
    {
        Assert.Equal("0 字节", DirectorySizeProbe.Describe(0));
        Assert.Equal("1.0 KB", DirectorySizeProbe.Describe(1024));
        Assert.Equal("1.0 MB", DirectorySizeProbe.Describe(1024L * 1024));
        Assert.Equal("2.50 GB", DirectorySizeProbe.Describe((long)(2.5 * 1024 * 1024 * 1024)));
    }

    private sealed class SilentSink : IPushSink
    {
        public PushResult Send(string title, string body) => PushResult.Sent();
    }
}
