using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;

namespace DragonButler.App.M1;

/// <summary>
/// 关机这件事的落盘记录。
///
/// <para>
/// 单独一份文件而不是塞进界面留痕，原因是关机之后进程就没了：
/// 用户第二天开机想知道「昨晚到底关了没有、为什么关」，只能靠磁盘上这一行。
/// 写在一个只追加的文件里，最省事也最经得起断电。
/// </para>
///
/// <para>
/// 路径可以用环境变量覆盖，UIA 测试靠它写进临时目录，不脏用户真实那份。
/// </para>
/// </summary>
internal static class ShutdownJournal
{
    /// <summary>覆盖日志路径的环境变量名。</summary>
    internal const string PathVariable = "DRAGONBUTLER_SHUTDOWN_LOG";

    private static readonly object Gate = new();

    /// <summary>
    /// 写进文件的中文保持中文。
    ///
    /// <para>
    /// <see cref="JsonSerializer"/> 默认把非 ASCII 转成 \uXXXX——那样这行记录对程序仍然是
    /// 合法 JSON，对人却是一串看不懂的转义。这份文件存在的理由就是「人第二天打开看一眼」，
    /// 所以宁可放弃那点转义安全，也不让用户去查码表。
    /// </para>
    /// </summary>
    private static readonly JsonSerializerOptions Json = new()
    {
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
    };

    internal static string ResolvePath()
    {
        string? over = Environment.GetEnvironmentVariable(PathVariable);
        if (!string.IsNullOrWhiteSpace(over)) return over;

        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DragonButler",
            "v2",
            "shutdown.log");
    }

    /// <summary>
    /// 记一条。**必须在发关机命令之前调用**——命令一发出，这句话就没机会写了。
    /// </summary>
    internal static void Write(string what, string detail)
    {
        string path = ResolvePath();
        string line = JsonSerializer.Serialize(
            new Dictionary<string, string>
            {
                ["at"] = DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                ["what"] = what,
                ["detail"] = detail ?? "",
            },
            Json);

        try
        {
            lock (Gate)
            {
                string? dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

                // 拿不到独占就当失败往外抛，让调用方决定要不要继续关机。
                using var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read);
                using var writer = new StreamWriter(stream, new UTF8Encoding(false));
                writer.WriteLine(line);
                writer.Flush();
                stream.Flush(flushToDisk: true);
            }
        }
        catch (Exception ex)
        {
            // 写不进去也要让上层知道，它会因此放弃关机——宁可没关，
            // 也不要关掉了却查不到为什么。
            throw new IOException("关机记录写不进磁盘：" + ex.Message, ex);
        }
    }

    /// <summary>读回来（自检与测试用）。读不到就是空。</summary>
    internal static IReadOnlyList<string> ReadAll()
    {
        string path = ResolvePath();
        try
        {
            return File.Exists(path) ? File.ReadAllLines(path) : Array.Empty<string>();
        }
        catch
        {
            return Array.Empty<string>();
        }
    }
}
