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
/// 关屏这件事的两份磁盘状态，形状与 <see cref="MuteGuard"/> 一致：
/// 一份是「屏幕是我们关的」（看门狗读），一份是给人看的流水账 <c>screen.log</c>。
///
/// <para>
/// 落盘的理由也一样：关屏是改了系统状态的动作。程序被任务管理器杀掉之后，
/// 内存里那句「我关过屏」跟着没了，就没人负责亮回来。
/// </para>
///
/// <para>
/// 与静音不同的是<b>兜底本来就有、我们只是让兜底更省事</b>：屏幕黑着的时候
/// 用户动一下鼠标，Windows 自己会点亮，不依赖我们任何一个进程还活着。
/// 看门狗在这里的价值是「不用用户抬手」。
/// </para>
/// </summary>
internal static class ScreenGuard
{
    /// <summary>覆盖「现场文件」路径的环境变量。自检与测试靠它不脏用户那份。</summary>
    internal const string StatePathVariable = "DRAGONBUTLER_SCREEN_STATE";

    /// <summary>覆盖流水账路径的环境变量。</summary>
    internal const string LogPathVariable = "DRAGONBUTLER_SCREEN_LOG";

    private static readonly object Gate = new();

    private static readonly JsonSerializerOptions Json = new()
    {
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
    };

    internal static string StatePath()
    {
        string? over = Environment.GetEnvironmentVariable(StatePathVariable);
        if (!string.IsNullOrWhiteSpace(over)) return over;

        return Path.Combine(BaseDir(), "screen-guard.json");
    }

    internal static string LogPath()
    {
        string? over = Environment.GetEnvironmentVariable(LogPathVariable);
        if (!string.IsNullOrWhiteSpace(over)) return over;

        return Path.Combine(BaseDir(), "screen.log");
    }

    private static string BaseDir()
    {
        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DragonButler",
            "v2");
    }

    /// <summary>写下现场。写不进去要往外抛——记不下来就不该关屏。</summary>
    internal static void Save(ScreenGuardState state)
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
            throw new IOException("关屏现场写不进磁盘：" + ex.Message, ex);
        }
    }

    /// <summary>读回现场。没有或读不懂就是 null。</summary>
    internal static ScreenGuardState? Load()
    {
        try
        {
            string path = StatePath();
            if (!File.Exists(path)) return null;

            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            return ScreenGuardState.TryParse(reader.ReadToEnd());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>删掉现场。亮屏之后必须删，否则看门狗会一直以为屏幕还是黑的。</summary>
    internal static void Clear()
    {
        try
        {
            string path = StatePath();
            if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            UiDiagnostics.Trace("关屏现场删不掉：" + ex.Message);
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
            UiDiagnostics.Trace("关屏记录写不进去：" + ex.Message);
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
    /// 看门狗：管家没了就把屏幕点亮。
    ///
    /// <para>
    /// 由管家在关屏之后用同一个 exe 另起一个进程（<c>--screen-watchdog</c>），
    /// 命令行带上主人进程号和现场文件路径。它只做一件事：盯着主人进程，
    /// 主人一没，就喊一次亮屏、记一条、删现场、退出。
    /// </para>
    ///
    /// <para>
    /// 它自己也必须能退：主人正常结束时会把现场删掉，看门狗看到「没有现场」就走，
    /// 不会留下一个常驻进程。
    /// </para>
    /// </summary>
    internal static int RunWatchdog(int parentPid, string statePath, string logPath)
    {
        // 看门狗继承的环境变量可能把路径指到别处，命令行给的更可信。
        Environment.SetEnvironmentVariable(StatePathVariable, statePath);
        Environment.SetEnvironmentVariable(LogPathVariable, logPath);

        // 主人自己亮屏完会删现场；等它一下再开始看，免得抢在主人前面动手。
        System.Threading.Thread.Sleep(1500);

        while (true)
        {
            ScreenGuardState? state = Load();
            if (state == null) return 0; // 现场没了：主人已经亮回来了，走人

            if (!MuteGuard.IsAlive(parentPid))
            {
                string? problem = SystemDisplay.Wake();

                Journal("崩溃后唤醒",
                    problem == null
                        ? "屏幕已经喊亮了（管家被结束了，看门狗替你开的光）"
                        : "亮屏没成功：" + problem + "（动一下鼠标或按一下键盘也能亮）");
                Clear();
                return 0;
            }

            System.Threading.Thread.Sleep(700);
        }
    }

    /// <summary>这个进程号还活着吗（复用静音那边的判断，两处逻辑别长歪）。</summary>
    internal static bool IsAlive(int pid) => MuteGuard.IsAlive(pid);
}
