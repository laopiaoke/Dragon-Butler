using System;
using System.IO;

namespace DragonButler.App.M1;

/// <summary>
/// 一条龙要跑什么：BetterGI 装在哪、跑哪一条配置。
///
/// <para>
/// 这两项都允许用环境变量临时覆盖，因为联调时要换着配置跑；
/// 产品路径上变量永远是空的，落到 <see cref="ExecutableDefault"/> 与「不指定配置名」。
/// </para>
///
/// <para>
/// 配置名故意允许留空：留空时 BGI 用它当前选中的那条，比我们猜一个不存在的名字安全——
/// 猜错了 BGI 会开起来然后什么都不做，用户看到的却是「跑了」。
/// </para>
/// </summary>
internal static class DragonConfig
{
    public const string ExecutableDefault = @"C:\APP\BetterGI\BetterGI.exe";

    /// <summary>BGI 程序位置。先看 <c>DRAGONBUTLER_BGI_EXE</c>，没有就用默认安装位置。</summary>
    public static string Executable
    {
        get
        {
            string? raw = Environment.GetEnvironmentVariable("DRAGONBUTLER_BGI_EXE");
            return string.IsNullOrWhiteSpace(raw) ? ExecutableDefault : raw.Trim();
        }
    }

    /// <summary>
    /// 一条龙配置名。先看 <c>DRAGONBUTLER_BGI_CONFIG</c>，没有就空着让 BGI 用它选中的那条。
    /// </summary>
    public static string ConfigName => Environment.GetEnvironmentVariable("DRAGONBUTLER_BGI_CONFIG")?.Trim() ?? "";

    /// <summary>给界面用的一句话：这次到底跑哪条配置。</summary>
    public static string DescribeForUser()
        => ConfigName.Length == 0 ? "用 BetterGI 里当前选中的那条配置" : $"配置「{ConfigName}」";

    /// <summary>BGI 装没装。界面要在按「开始跑」之前就能看出来。</summary>
    public static bool ExecutableExists
    {
        get
        {
            try
            {
                return File.Exists(Executable);
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}
