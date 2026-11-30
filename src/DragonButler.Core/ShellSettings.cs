using System.Text.Json;
using System.Text.Json.Serialization;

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
/// 窗口大小、滚动位置这类一次性的状态不进来。
/// </summary>
public sealed class ShellSettings
{
    public LauncherMode Mode { get; set; } = LauncherMode.Efficiency;

    /// <summary>效率模式下功能窗是否跟着启动器走。默认开。</summary>
    public bool FollowLauncher { get; set; } = true;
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
