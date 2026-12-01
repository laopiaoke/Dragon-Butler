namespace DragonButler.Core.M1;

/// <summary>
/// 把一个真实启动的命令行描述成一次「可以开跑」的任务：
/// 用什么程序、带什么参数、在哪跑、盯哪个日志、认哪个完成锚点。
///
/// <para>
/// 单独抽这个类型，是因为参数拼错、锚点写错这类错误在界面上完全看不出来——
/// 程序照样启动，只是永远等不到结论。把它做成值对象，才好在测试里逐字段断言。
/// </para>
/// </summary>
public sealed record BgiRunPlan
{
    /// <summary>BetterGI 主程序。默认按常见安装位置，找不到要让用户自己填。</summary>
    public string Executable { get; init; } = DefaultExecutable;

    /// <summary>命令行参数。BGI 认的是 <c>startOneDragon "配置名"</c>。</summary>
    public string Arguments { get; init; } = "";

    /// <summary>工作目录。BGI 会按自己的目录找配置，指错了它就找不到那条配置。</summary>
    public string WorkingDirectory { get; init; } = "";

    /// <summary>要盯的日志文件。为空表示这次不认日志锚点。</summary>
    public string LogPath { get; init; } = "";

    /// <summary>
    /// 完成锚点。BGI 真正跑完一条龙时会写这一行；实测 2026-12-01 20:48:47.062 出现过。
    /// 为空表示这次不认日志信号，只等进程退出。
    /// </summary>
    public string CompletionPattern { get; init; } = DefaultPattern;

    public const string DefaultExecutable = @"C:\APP\BetterGI\BetterGI.exe";

    /// <summary>
    /// 这条锚点是实测出来的，不是猜的：BGI 源里没有稳定的完成事件，
    /// 而这一行在真跑完时会出现、在没跑成时不出现。
    /// </summary>
    public const string DefaultPattern = "一条龙和配置组任务结束";

    /// <summary>BGI 按天分文件写日志，文件名带当天日期。</summary>
    public static string LogPathFor(string bgiDirectory, DateTimeOffset day)
        => System.IO.Path.Combine(
            bgiDirectory,
            "log",
            $"better-genshin-impact{day:yyyyMMdd}.log");

    /// <summary>
    /// 拼出「跑这条配置」的完整计划。配置名为空时故意让参数只有 <c>startOneDragon</c>，
    /// 让 BGI 用它当前选中的那条——这比我们猜一条不存在的配置名安全。
    /// </summary>
    public static BgiRunPlan For(string bgiExecutable, string configName, DateTimeOffset now)
    {
        string exe = string.IsNullOrWhiteSpace(bgiExecutable) ? DefaultExecutable : bgiExecutable.Trim();
        string dir = System.IO.Path.GetDirectoryName(exe) ?? "";

        string args = string.IsNullOrWhiteSpace(configName)
            ? "startOneDragon"
            : $"startOneDragon \"{configName.Trim()}\"";

        return new BgiRunPlan
        {
            Executable = exe,
            Arguments = args,
            WorkingDirectory = dir,
            LogPath = LogPathFor(dir, now),
        };
    }

    /// <summary>
    /// 这句是给用户看的：说清这次到底会以什么方式跑、认什么算跑完。
    /// 界面只写「开始跑」而不写这两件事的话，用户没法判断它是不是跑对了。
    /// </summary>
    public string DescribeForUser()
        => $"开 {System.IO.Path.GetFileName(Executable)}，参数 {Arguments}；"
           + (LogPath.Length == 0
               ? "这次不认日志，只等它退出。"
               : $"认日志里出现「{CompletionPattern}」为跑完。");

    /// <summary>启动前的静态检查。返回 null 表示能开。</summary>
    public string? Validate()
    {
        if (string.IsNullOrWhiteSpace(Executable)) return "没有填 BetterGI 程序的位置。";
        if (!System.IO.File.Exists(Executable)) return $"找不到 {Executable}，先确认 BetterGI 装在哪儿。";
        return null;
    }
}
