using System;
using System.Diagnostics;
using System.IO;
using DragonButler.Core.M1;
using Xunit;

namespace DragonButler.Core.Tests;

/// <summary>
/// 换进程盯的那条路：重新盯上必须是一场新的开始，不能被上一场的死讯污染。
///
/// <para>
/// 这两条都是真机联调时暴露出来的：旧版本换 pid 时没退订旧进程，
/// 旧进程过一会儿自己退出，退出码被当成新一轮的结论；另一个是「找不到进程」
/// 时上层直接把整个 session 换掉，已经攒下的留痕整份丢掉。
/// </para>
/// </summary>
public sealed class ProcessRunReattachTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 9, 0, 0, TimeSpan.FromHours(8));

    private static string Cmd => Path.Combine(Environment.SystemDirectory, "cmd.exe");

    [Fact]
    public void 换进程之后_旧进程的退出不再影响这一轮()
    {
        var sup = new RunSupervisor(new NoChannelPushSink());
        using var run = new ProcessRun(sup);

        // 第一个进程：活 2 秒就退，退出码 7。
        Assert.True(run.Attach(StartSleeping(2), Now));

        // 立刻换到第二个进程：活 30 秒，退得比第一个晚。
        int second = StartSleeping(30);
        try
        {
            Assert.True(run.Attach(second, Now.AddSeconds(1)));
            Assert.True(run.HasProcess);

            // 等到第一个进程早就该退出了。
            System.Threading.Thread.Sleep(3_500);
            DateTimeOffset later = Now.AddSeconds(5);
            run.Tick(later);

            // 这一轮还在等第二个进程，不该被第一个的退出码（7）判成失败。
            Assert.False(sup.IsDecided);
            Assert.Equal(RunPhase.Running, sup.Phase);
            Assert.Null(run.ExitCode);
        }
        finally
        {
            Kill(second);
        }
    }

    [Fact]
    public void 换进程之后_这一轮的退出码是新的那个()
    {
        var sup = new RunSupervisor(new NoChannelPushSink());
        using var run = new ProcessRun(sup);

        Assert.True(run.Attach(StartSleeping(30), Now));
        Assert.True(run.Attach(StartExiting(4), Now.AddSeconds(1)));

        // 这个循环等的是真墙钟，不是夹具里那个 09:00 的 Now。
        DateTimeOffset deadline = DateTimeOffset.Now.AddSeconds(20);
        while (!sup.IsDecided && DateTimeOffset.Now < deadline)
        {
            System.Threading.Thread.Sleep(100);
            run.Tick(DateTimeOffset.Now);
        }

        Assert.True(sup.IsDecided);
        Assert.Equal(4, run.ExitCode);
        Assert.Equal(RunPhase.Failed, sup.Verdict!.Phase);
    }

    private static int StartSleeping(int seconds)
    {
        using Process p = Process.Start(new ProcessStartInfo(Cmd, $"/c ping -n {seconds + 1} 127.0.0.1 > nul")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        })!;
        return p.Id;
    }

    private static int StartExiting(int code)
    {
        // 先活两秒再退。直接 `/c exit 4` 会在 Attach 之前就没影，
        // 那时 GetProcessById 抛异常、Attach 返回 false——那是另一条正确行为，
        // 不在这个用例要验的范围里。
        using Process p = Process.Start(new ProcessStartInfo(Cmd, $"/c ping -n 3 127.0.0.1 > nul & exit {code}")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        })!;
        return p.Id;
    }

    private static void Kill(int pid)
    {
        try
        {
            using Process p = Process.GetProcessById(pid);
            if (!p.HasExited) p.Kill();
        }
        catch (Exception)
        {
            // 已经退了。
        }
    }
}
