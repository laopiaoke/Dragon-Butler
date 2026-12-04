using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using DragonButler.Core.M1;

namespace DragonButler.App.M1;

/// <summary>
/// 静音这件事的两份磁盘状态：
/// 一份是「谁静的音、静之前什么样」（<b>看门狗</b>用，必须能被另一个进程读到），
/// 一份是给人看的流水账（<c>mute.log</c>，写法和 <c>shutdown.log</c> 一致）。
///
/// <para>
/// 为什么必须落盘：静音是改了系统状态的动作。程序被任务管理器杀掉、
/// 或者自己崩了，内存里那份「开跑前是 35%」跟着一起没——用户第二天开电脑
/// 发现没声音，还以为声卡坏了。所以静音之前先把现场写到磁盘上，
/// 另起一个看门狗进程盯着「管家还在不在」，管家没了就照现场恢复。
/// </para>
/// </summary>
internal static class MuteGuard
{
    /// <summary>覆盖「现场文件」路径的环境变量。自检与测试靠它不脏用户那份。</summary>
    internal const string StatePathVariable = "DRAGONBUTLER_MUTE_STATE";

    /// <summary>覆盖流水账路径的环境变量。</summary>
    internal const string LogPathVariable = "DRAGONBUTLER_MUTE_LOG";

    private static readonly object Gate = new();

    private static readonly JsonSerializerOptions Json = new()
    {
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
    };

    internal static string StatePath()
    {
        string? over = Environment.GetEnvironmentVariable(StatePathVariable);
        if (!string.IsNullOrWhiteSpace(over)) return over;

        return Path.Combine(BaseDir(), "mute-guard.json");
    }

    internal static string LogPath()
    {
        string? over = Environment.GetEnvironmentVariable(LogPathVariable);
        if (!string.IsNullOrWhiteSpace(over)) return over;

        return Path.Combine(BaseDir(), "mute.log");
    }

    private static string BaseDir()
    {
        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DragonButler",
            "v2");
    }

    /// <summary>写下现场。写不进去要往外抛——静音前记不下来，就不该静音。</summary>
    internal static void Save(MuteGuardState state)
    {
        string path = StatePath();
        try
        {
            lock (Gate)
            {
                string? dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

                using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read);
                using var writer = new StreamWriter(stream, new UTF8Encoding(false));
                writer.Write(state.ToJson());
                writer.Flush();
                stream.Flush(flushToDisk: true);
            }
        }
        catch (Exception ex)
        {
            throw new IOException("静音现场写不进磁盘：" + ex.Message, ex);
        }
    }

    /// <summary>读回现场。没有或读不懂就是 null。</summary>
    internal static MuteGuardState? Load()
    {
        try
        {
            string path = StatePath();
            if (!File.Exists(path)) return null;

            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            return MuteGuardState.TryParse(reader.ReadToEnd());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>删掉现场。恢复之后必须删，否则看门狗会一直以为还静着。</summary>
    internal static void Clear()
    {
        try
        {
            string path = StatePath();
            if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            UiDiagnostics.Trace("静音现场删不掉：" + ex.Message);
        }
    }

    /// <summary>记一条流水账。写不进去只留个痕，不影响主流程。</summary>
    internal static void Journal(string what, string detail)
    {
        string path = LogPath();
        string line = JsonSerializer.Serialize(
            new System.Collections.Generic.Dictionary<string, string>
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

                using var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read);
                using var writer = new StreamWriter(stream, new UTF8Encoding(false));
                writer.WriteLine(line);
                writer.Flush();
                stream.Flush(flushToDisk: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            UiDiagnostics.Trace("静音记录写不进去：" + ex.Message);
        }
    }

    /// <summary>读回流水账（自检与测试用）。</summary>
    internal static System.Collections.Generic.IReadOnlyList<string> ReadLog()
    {
        try
        {
            string path = LogPath();
            return File.Exists(path) ? File.ReadAllLines(path) : Array.Empty<string>();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Array.Empty<string>();
        }
    }

    /// <summary>
    /// 看门狗：管家没了就把声音恢复回来。
    ///
    /// <para>
    /// 由管家在静音之后用同一个 exe 另起一个进程
    /// （<c>--mute-watchdog</c>），命令行带上主人进程号和现场文件路径。
    /// 它只做一件事：盯着主人进程，主人一没，就照现场恢复、记一条、删现场、退出。
    /// </para>
    ///
    /// <para>
    /// 它自己也必须能退：主人正常结束时会把现场删掉，看门狗看到「没有现场」就退，
    /// 不会留下一个常驻进程——本任务明确不做托盘后台常驻。
    /// </para>
    /// </summary>
    internal static int RunWatchdog(int parentPid, string statePath, string logPath)
    {
        // 看门狗继承的环境变量可能把路径指到别处，命令行给的更可信。
        Environment.SetEnvironmentVariable(StatePathVariable, statePath);
        Environment.SetEnvironmentVariable(LogPathVariable, logPath);

        // 主人自己恢复完会删现场；等它一下再开始看，免得抢在主人前面动手。
        System.Threading.Thread.Sleep(1500);

        while (true)
        {
            MuteGuardState? state = Load();
            if (state == null) return 0; // 现场没了：主人已经恢复完，走人

            if (!IsAlive(parentPid))
            {
                MuteSnapshot before = state.ToSnapshot();
                string? problem = SystemAudio.Restore(before);

                Journal("崩溃后恢复",
                    problem == null
                        ? before.DescribeRestored() + "（管家被结束了，看门狗替你恢复的）"
                        : before.DescribeRestored() + " 没成功：" + problem);
                Clear();
                return 0;
            }

            System.Threading.Thread.Sleep(700);
        }
    }

    /// <summary>这个进程号还活着吗。</summary>
    internal static bool IsAlive(int pid)
    {
        if (pid <= 0) return false;

        try
        {
            using Process process = Process.GetProcessById(pid);
            return !process.HasExited;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return false;
        }
    }
}
