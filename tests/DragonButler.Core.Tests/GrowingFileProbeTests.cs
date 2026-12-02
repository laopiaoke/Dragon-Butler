using System;
using System.IO;
using Xunit;
using DragonButler.Core.M1;

namespace DragonButler.Core.Tests;

/// <summary>
/// 「这条日志还在长吗」这个判据本身。
///
/// <para>
/// 它存在的理由：BetterGI 自己的日志在任务执行的那几分钟里一行都不写，
/// 只有游戏那份 output_log.txt 一直在写。两个都只看长度变化，不读内容——
/// 每秒读一遍几百 KB 的日志，等于是自己给自己制造卡顿。
/// </para>
/// </summary>
public sealed class GrowingFileProbeTests : IDisposable
{
    private readonly string _dir;

    public GrowingFileProbeTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "dragon-probe-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
            // 临时目录删不掉不影响结论，系统盘迟早会清。
        }
    }

    private string Write(string name, string content)
    {
        string path = Path.Combine(_dir, name);
        File.WriteAllText(path, content);
        return path;
    }

    [Fact]
    public void 起算之后没变_不算长()
    {
        string path = Write("a.log", "hello");
        var probe = new GrowingFileProbe(path);
        probe.StartAtCurrent();

        Assert.False(probe.Grew());
    }

    [Fact]
    public void 追加内容_算长了一次()
    {
        string path = Write("a.log", "hello");
        var probe = new GrowingFileProbe(path);
        probe.StartAtCurrent();

        File.AppendAllText(path, "world");

        Assert.True(probe.Grew());
        Assert.False(probe.Grew());
    }

    [Fact]
    public void 起算前的内容_不算这一趟的进展()
    {
        // 上一次运行留下的几百 KB 不该被当成「这一秒它在干活」。
        string path = Write("a.log", new string('x', 4096));
        var probe = new GrowingFileProbe(path);
        probe.StartAtCurrent();

        Assert.False(probe.Grew());
    }

    [Fact]
    public void 文件被清空_也算动了并且重置基准()
    {
        string path = Write("a.log", "hello world");
        var probe = new GrowingFileProbe(path);
        probe.StartAtCurrent();

        File.WriteAllText(path, "");
        Assert.True(probe.Grew());

        // 重置之后，长度没再变就不该继续说「在长」。
        Assert.False(probe.Grew());
    }

    [Fact]
    public void 文件不存在_不抛也不说在长()
    {
        var probe = new GrowingFileProbe(Path.Combine(_dir, "nope.log"));
        probe.StartAtCurrent();

        Assert.False(probe.Grew());
        Assert.Equal(0, probe.Length);
    }

    [Fact]
    public void 文件后来出现了_从零起算并算长()
    {
        string path = Path.Combine(_dir, "late.log");
        var probe = new GrowingFileProbe(path);
        probe.StartAtCurrent();

        File.WriteAllText(path, "now here");

        Assert.True(probe.Grew());
    }
}
