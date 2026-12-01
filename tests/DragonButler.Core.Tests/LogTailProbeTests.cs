using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using DragonButler.Core.M1;
using Xunit;

namespace DragonButler.Core.Tests;

/// <summary>
/// 日志尾巴探针的断言。它存在的全部理由，是拿真实写日志的方式去撞它：
/// 半行、追加、截断、文件还不存在。
/// </summary>
public sealed class LogTailProbeTests : IDisposable
{
    private readonly string _dir;

    public LogTailProbeTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "dragon-logtail-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
        }
        catch (Exception)
        {
            // 临时目录删不掉不算测试失败。
        }
    }

    private string File1 => Path.Combine(_dir, "run.log");

    private static void Append(string path, string text)
        => File.AppendAllText(path, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

    [Fact]
    public void 启动时已经在文件里的内容不算新进展()
    {
        Append(File1, "旧的一行\n旧的另一行\n");

        var probe = new LogTailProbe(File1);
        probe.StartAtEnd();

        Assert.Empty(probe.DrainCompleteLines());
    }

    [Fact]
    public void 只交出启动之后新写进来的行()
    {
        Append(File1, "旧的一行\n");

        var probe = new LogTailProbe(File1);
        probe.StartAtEnd();

        Append(File1, "一条龙和配置组任务结束\n");

        IReadOnlyList<string> lines = probe.DrainCompleteLines();
        Assert.Single(lines);
        Assert.Equal("一条龙和配置组任务结束", lines[0]);
    }

    [Fact]
    public void 半行不交出_等写完再一起给()
    {
        var probe = new LogTailProbe(File1);
        probe.StartAtEnd();

        Append(File1, "一条龙和配置组");
        Assert.Empty(probe.DrainCompleteLines());

        Append(File1, "任务结束\n");
        IReadOnlyList<string> lines = probe.DrainCompleteLines();
        Assert.Single(lines);
        Assert.Equal("一条龙和配置组任务结束", lines[0]);
    }

    [Fact]
    public void 分两次读不会把同一行交两遍()
    {
        var probe = new LogTailProbe(File1);
        probe.StartAtEnd();

        Append(File1, "第一行\n第二行\n");

        Assert.Equal(2, probe.DrainCompleteLines().Count);
        Assert.Empty(probe.DrainCompleteLines());
    }

    [Fact]
    public void 文件被截断后从头读_不丢新内容()
    {
        Append(File1, "很长的旧内容".PadRight(400, 'x') + "\n");

        var probe = new LogTailProbe(File1);
        probe.StartAtEnd();

        // 模拟按天分文件后同名文件被清空重写。
        File.WriteAllText(File1, "重写后的第一行\n", new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        IReadOnlyList<string> lines = probe.DrainCompleteLines();
        Assert.Single(lines);
        Assert.Equal("重写后的第一行", lines[0]);
    }

    [Fact]
    public void 文件还不存在时不抛异常_建好之后照样能读()
    {
        var probe = new LogTailProbe(File1);
        probe.StartAtEnd();

        Assert.Empty(probe.DrainCompleteLines());

        Append(File1, "文件建好了\n");

        IReadOnlyList<string> lines = probe.DrainCompleteLines();
        Assert.Single(lines);
        Assert.Equal("文件建好了", lines[0]);
    }

    [Fact]
    public void 中文与空白行都按UTF8读对()
    {
        var probe = new LogTailProbe(File1);
        probe.StartAtEnd();

        Append(File1, "邮件：\"全部领取\"\n\n检查每日奖励结果：\"今日奖励已领取\"\n");

        IReadOnlyList<string> lines = probe.DrainCompleteLines();
        Assert.Equal(2, lines.Count);
        Assert.Contains("全部领取", lines[0], StringComparison.Ordinal);
        Assert.Contains("今日奖励已领取", lines[1], StringComparison.Ordinal);
    }
}
