using System.Text.Json;
using System.Text.Json.Serialization;
using DragonButler.Core.M1;

namespace DragonButler.Core;

/// <summary>启动器的窗口摆法。</summary>
public enum LauncherMode
{
    /// <summary>功能窗贴在启动器右侧，连成一块。</summary>
    Efficiency = 0,

    /// <summary>功能窗各自独立悬浮，用户自由摆放。</summary>
    Classic = 1,
}

/// <summary>
/// 启动器外壳的可持久化设置。只放「重启之后还要记住」的东西；
/// 窗口大小、滚动位置这类一次性的状态不进这里。
/// </summary>
public sealed class ShellSettings
{
    public LauncherMode Mode { get; set; } = LauncherMode.Efficiency;

    // v2 / E1：这里原来还有一个 FollowLauncher 开关，效率模式下用它决定「窗口跟不跟着走」。
    // 它正是「假模式」的来源：Mode 写着效率，把那个开关关掉，拖动就不跟了，
    // 和经典模式的体验完全一样——用户看到的是两个按钮的皮。
    // 「贴在旁边、一起走」是效率模式的定义，不该再被第二个开关否决，所以字段整个去掉。
    // 旧 shell.json 里残留的 "FollowLauncher" 读进来会被忽略，不需要迁移。

    /// <summary>
    /// 多久没有任何动静算「卡住不动了」，单位分钟。
    ///
    /// <para>
    /// 默认 10 分钟：一趟正常的一条龙只要一分多钟（实测 77 秒），十分钟纹丝不动
    /// 基本就是真卡了。判据只看两份日志有没有新内容，不看 CPU——BGI 等游戏进场时
    /// CPU 能到 150%–470%，拿它当判据永远不会报。
    /// </para>
    ///
    /// <para>允许范围 1–60；越界一律夹回范围内，不让一个手滑的 0 把判定变成永远在喊。</para>
    /// </summary>
    public int NoProgressMinutes { get; set; } = DefaultNoProgressMinutes;

    /// <summary>「卡住」判据的默认值。</summary>
    public const int DefaultNoProgressMinutes = 10;

    /// <summary>把设置里的分钟数收进合法范围。</summary>
    public static int ClampNoProgressMinutes(int minutes)
        => minutes < 1 ? 1 : minutes > 60 ? 60 : minutes;

    /// <summary>
    /// 定时启动开着没有。
    ///
    /// <para>
    /// 关着的时候 <see cref="ScheduleTime"/> 仍然留着：用户临时关掉一周再打开，
    /// 不该发现时间被清空了。
    /// </para>
    /// </summary>
    public bool ScheduleEnabled { get; set; }

    /// <summary>定时启动的时刻，「HH:mm」。读不出来就按默认值算。</summary>
    public string ScheduleTime { get; set; } = "02:00";

    /// <summary>设置里的定时，读成一个可以直接用的对象。</summary>
    public DailySchedule Schedule()
        => new(ScheduleEnabled, DailySchedule.ParseOrDefault(ScheduleTime));

    /// <summary>把定时写回设置。</summary>
    public void ApplySchedule(DailySchedule schedule)
    {
        ScheduleEnabled = schedule.Enabled;
        ScheduleTime = DailySchedule.Format(schedule.Time);
    }

    /// <summary>
    /// 开机登录 Windows 之后自动把管家打开。
    ///
    /// <para>
    /// 默认关，理由和关机开关一样：会改变电脑行为的开关，不该出厂就替用户打开。
    /// </para>
    ///
    /// <para>
    /// 红线：这个开关只负责「把窗口打开」。它绝不触发一条龙、也绝不触发关机——
    /// 跑不跑只听定时启动和用户手动点。
    /// </para>
    /// </summary>
    public bool AutoStartEnabled { get; set; }

    /// <summary>
    /// 一条龙结束后自动关机。
    ///
    /// <para>
    /// 默认关。这是一个会让电脑消失的动作，不该出厂就替他打开。
    /// </para>
    /// </summary>
    public bool ShutdownEnabled { get; set; }

    /// <summary>
    /// 手动点「停下」也要关机。
    ///
    /// <para>
    /// 默认关：用户点停止的那一刻人就在电脑前，替他关机等于没听他的。
    /// 想让它关，自己勾。
    /// </para>
    /// </summary>
    public bool ShutdownOnManualStop { get; set; }

    /// <summary>关机前的反悔时间，默认 60 秒。</summary>
    public int ShutdownSeconds { get; set; } = ShutdownCountdown.DefaultSeconds;

    /// <summary>
    /// 一条龙运行时把系统声音静音，结束再照原样恢复。
    ///
    /// <para>
    /// 默认开。这一条和上面两个开关不一样：它改的是本机的一个可逆状态，
    /// 不改电脑的开关机行为，而且用户原话就是这个需求（半夜挂机怕吵人）。
    /// </para>
    ///
    /// <para>
    /// 恢复的是「开跑前的状态」，不是「一律取消静音」——开跑前用户自己静着音，
    /// 结束之后仍然是静音。这一点写在 <see cref="M1.MuteRules"/> 里，有单元测试守。
    /// </para>
    /// </summary>
    public bool MuteEnabled { get; set; } = true;

    /// <summary>
    /// 一条龙运行时把显示器关掉，结束再点亮。
    ///
    /// <para>
    /// 默认开。理由和静音那一条一样：它动的是本机一个可逆状态，不改电脑的开关机行为，
    /// 而且正是用户提的需求。它的风险还比静音更低——屏幕黑着的时候动一下鼠标，
    /// Windows 自己就点亮了，不依赖我们任何一个进程还活着。
    /// </para>
    ///
    /// <para>
    /// 这里说的关屏是系统那条「关闭显示器」的路（<c>WM_SYSCOMMAND / SC_MONITORPOWER</c>），
    /// 背光真的灭。不是盖一层黑窗口那种假黑屏——那种省不了电，还会挡住
    /// BetterGI 要认的画面。
    /// </para>
    /// </summary>
    public bool ScreenOffEnabled { get; set; } = true;
}

/// <summary>
/// 读写 <see cref="ShellSettings"/>。
///
/// <para>
/// 路径可以用环境变量覆盖：UIA 测试靠这个把状态写进临时目录，
/// 免得测试之间互相污染，也免得动到用户真实的那一份设置。
/// </para>
/// </summary>
public sealed class ShellSettingsStore
{
    /// <summary>覆盖设置文件路径的环境变量名。</summary>
    public const string PathVariable = "DRAGONBUTLER_SHELL_SETTINGS";

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public ShellSettingsStore(string path) => Path = path;

    public string Path { get; }

    public static string DefaultPath => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "DragonButler",
        "v2",
        "shell.json");

    /// <summary>取实际要用的路径：有环境变量就用它，否则用默认位置。</summary>
    public static string ResolvePath()
    {
        string? over = Environment.GetEnvironmentVariable(PathVariable);
        return string.IsNullOrWhiteSpace(over) ? DefaultPath : over;
    }

    public ShellSettings Load()
    {
        try
        {
            if (!File.Exists(Path)) return new ShellSettings();
            return JsonSerializer.Deserialize<ShellSettings>(File.ReadAllText(Path), Options)
                   ?? new ShellSettings();
        }
        catch (JsonException)
        {
            // 设置文件坏了不该让程序起不来：回到默认值，下次保存时覆盖掉。
            return new ShellSettings();
        }
        catch (IOException)
        {
            return new ShellSettings();
        }
        catch (UnauthorizedAccessException)
        {
            return new ShellSettings();
        }
    }

    public void Save(ShellSettings settings)
    {
        string? dir = System.IO.Path.GetDirectoryName(Path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(Path, JsonSerializer.Serialize(settings, Options));
    }
}
