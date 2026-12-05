using System;
using System.IO;
using Microsoft.Win32;

namespace DragonButler.App.M1;

/// <summary>
/// 开机登录后自动把管家打开。
///
/// <para>
/// 走的是注册表 <c>HKCU\Software\Microsoft\Windows\CurrentVersion\Run</c>。
/// 为什么不用「启动」文件夹：那个目录的显示名在中文 Windows 上是「启动」，
/// 真实路径要靠 <c>Environment.SpecialFolder.Startup</c> 拿，放进去的是一个快捷方式——
/// 快捷方式要额外维护目标路径和图标，路径一换就成了死链，而且用户很难看出它指向哪。
/// 注册表这一项就是「可执行文件路径 + 参数」一行字，写错了看得见、删得掉，
/// 也不需要管理员权限（HKCU 是当前用户自己的）。
/// </para>
///
/// <para>
/// 红线：这里只负责「登录后把窗口打开」。参数里只有启动器本身，不带任何自动开跑、
/// 不带任何关机、不带任何命令行开关——跑不跑只听定时启动和用户手动点。
/// </para>
/// </summary>
internal static class AutoStart
{
    /// <summary>注册表里那一项的名字。</summary>
    /// <remarks>
    /// v2 / N1 改名时**故意没跟着改**。这一项是「机器上已经登记过的自启条目」的键，
    /// 改了名字等于让老版本登记的那一条变成孤儿：设置里还写着「已开」，系统里那一条
    /// 却再也删不掉，而且新旧两个名字会同时存在、开机拉起两个进程。
    /// 对外显示的名字换了，这里留旧值并把它当成数据格式的一部分。
    /// </remarks>
    internal const string ValueName = "DragonButler";

    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";

    /// <summary>
    /// 本机能不能改这一项（读得到 HKCU 的 Run 键就算能）。
    ///
    /// <para>
    /// 用自检变量把整个写注册表的行为关掉：测试和截图不该往真实注册表里塞东西，
    /// 否则一次 CI 跑完，跑测试的机器下次开机就会自己弹出管家。
    /// </para>
    /// </summary>
    internal const string DisableVariable = "DRAGONBUTLER_AUTOSTART_OFF";

    /// <summary>自检/测试模式下不碰真实注册表。</summary>
    internal static bool Suppressed
        => !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(DisableVariable));

    /// <summary>当前系统里登记的自启命令；没登记返回 null。</summary>
    internal static string? ReadRegistered()
    {
        if (Suppressed) return null;

        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            return key?.GetValue(ValueName) as string;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return null;
        }
    }

    /// <summary>
    /// 登记开机自启。返回 null 表示成功，否则是失败原因（拿去显示给人看）。
    ///
    /// <para>
    /// 写进去的是「带引号的 exe 全路径」。加引号是必须的：这个程序会出现在
    /// <c>C:\Users\Some Name\...</c> 这种带空格的路径下，不加引号 Windows 会
    /// 按空格把路径切开，找到一个不存在的 exe。
    /// </para>
    /// </summary>
    internal static string? Register(string executablePath)
    {
        if (Suppressed) return null;
        if (string.IsNullOrWhiteSpace(executablePath)) return "找不到程序自己的路径，没能登记开机自启。";

        try
        {
            using RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true)!;
            key.SetValue(ValueName, "\"" + executablePath + "\"", RegistryValueKind.String);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return "没能写进注册表：" + ex.Message;
        }
    }

    /// <summary>撤掉开机自启。返回 null 表示成功，否则是失败原因。</summary>
    internal static string? Unregister()
    {
        if (Suppressed) return null;

        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
            key?.DeleteValue(ValueName, throwOnMissingValue: false);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return "没能从注册表里删掉：" + ex.Message;
        }
    }

    /// <summary>
    /// 把「设置里写了什么」和「注册表里实际是什么」对齐。
    ///
    /// <para>
    /// 返回 null 表示一致，否则是失败原因。这个方法在程序启动时也会跑一次：
    /// 用户可能在别的工具里手工删掉了那一项，界面上却还显示着「已开」——
    /// 那种「我以为开着其实没开」比直接关着更坑。
    /// </para>
    /// </summary>
    internal static string? Apply(bool enabled, string executablePath)
        => enabled ? Register(executablePath) : Unregister();

    /// <summary>注册表里那一项是不是正指着这个程序。</summary>
    internal static bool IsRegisteredFor(string executablePath)
    {
        string? value = ReadRegistered();
        if (string.IsNullOrWhiteSpace(value) || string.IsNullOrWhiteSpace(executablePath)) return false;
        return string.Equals(value.Trim().Trim('"'), executablePath, StringComparison.OrdinalIgnoreCase);
    }
}
