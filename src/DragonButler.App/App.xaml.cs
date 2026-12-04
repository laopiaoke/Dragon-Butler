using System;
using System.Windows;
using DragonButler.App.M1;
using DragonButler.Core.M1;

namespace DragonButler.App;

/// <summary>
/// v2 / M0 的应用入口。
///
/// <para>
/// M0 时这里刻意什么都不做。到了 R4，这里多了一件事：认出「静音看门狗」这条命令行
/// （<c>--mute-watchdog &lt;pid&gt; &lt;statePath&gt; &lt;logPath&gt;</c>）。
/// 那个模式不建窗口、不开消息循环，只看一眼主人进程还在不在，
/// 主人没了就把声音恢复回来，然后立刻退出。
/// </para>
///
/// <para>
/// 除了这条分支，正常启动仍然是「建一扇窗」。没有只启动一次的检查、没有托盘、
/// 没有主题、没有全局异常兜底——那些属于 M5+ 与后续轮次。
/// </para>
/// </summary>
public partial class App : Application
{
    /// <summary>看门狗模式的命令行开关。</summary>
    internal const string WatchdogSwitch = "--mute-watchdog";

    /// <summary>
    /// 静音自检：读一次、静一次、再恢复一次，把每一步的实测值写出来。
    ///
    /// <para>
    /// 存在的理由：静音走的是系统音频接口，单元测试碰不到它（碰了就会把测试机的
    /// 声音搅乱）。而「接口到底通不通」又是这一档最容易假绿的一环——代码写得再对，
    /// 拿不到默认设备就等于没做。所以要有一个能一键跑、跑完自己恢复的入口。
    /// </para>
    ///
    /// <para>
    /// 它不进界面、不进托盘，只在命令行里显式调用时出现。
    /// </para>
    /// </summary>
    /// <summary>只读一次当前音量，不动任何东西。用来在真机取证时逐条核对。</summary>
    internal const string SelfTestSwitch = "--mute-selftest";

    /// <summary>只读一次当前音量，什么都不改。</summary>
    internal const string ReadSwitch = "--mute-read";

    /// <summary>关屏看门狗模式的命令行开关。</summary>
    internal const string ScreenWatchdogSwitch = "--screen-watchdog";

    /// <summary>
    /// 关屏自检：关一次、等三秒、开回来，把每一步的实测结果写出来。
    ///
    /// <para>
    /// 和静音自检同一个道理：关屏走的是系统那条 <c>WM_SYSCOMMAND</c> 广播，
    /// 单元测试碰不到。而「这台机器上这条命令到底有没有人接」正是最容易假绿的一环，
    /// 所以留一个一键跑、跑完自己亮回来的入口。
    /// </para>
    ///
    /// <para>
    /// 它只黑三秒，且一定会自己亮回来——不会把测试机整夜留在黑屏上。
    /// </para>
    /// </summary>
    internal const string ScreenSelfTestSwitch = "--screen-selftest";

    /// <summary>WPF 还没建主窗，先把命令行看一遍。</summary>
    protected override void OnStartup(StartupEventArgs e)
    {
        if (TryRunWatchdog(e.Args)) return;

        if (TryRunScreenWatchdog(e.Args)) return;

        if (TryRunScreenSelfTest(e.Args)) return;

        if (TryRunSelfTest(e.Args)) return;

        if (TryRunRead(e.Args)) return;

        base.OnStartup(e);

        var window = new MainWindow();
        MainWindow = window;
        window.Show();
    }

    /// <summary>
    /// 关屏自检：关 → 等三秒 → 开回来。
    ///
    /// <para>
    /// 三秒是给「关屏」那一下淡出留的余量：命令发出去之后屏幕会渐暗，
    /// 紧接着又亮回来，看起来像闪了一下——这是正常的，说明命令真的到了。
    /// </para>
    /// </summary>
    private bool TryRunScreenSelfTest(string[] args)
    {
        if (args.Length == 0 || !string.Equals(args[0], ScreenSelfTestSwitch, StringComparison.Ordinal))
            return false;

        var lines = new System.Collections.Generic.List<string>();

        void Say(string what)
        {
            lines.Add(what);
            try
            {
                Console.WriteLine(what);
            }
            catch (System.IO.IOException)
            {
                // 没有控制台就算了，文件里已经有了。
            }
        }

        int tick = Environment.TickCount;

        string? blankProblem = SystemDisplay.Blank();
        Say("关屏：" + (blankProblem ?? "命令已发出"));

        try
        {
            System.Threading.Thread.Sleep(3000);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Say("等待时出错：" + ex.Message);
        }

        // 这三秒里用户没动过输入，就说明屏幕是被我们关掉的（而不是碰巧锁屏了）。
        Say("判定/这三秒里没有用户输入=" + !SystemDisplay.InputSince(tick));

        string? wakeProblem = SystemDisplay.Wake();
        Say("亮屏：" + (wakeProblem ?? "命令已发出"));
        Say("判定/关屏没报错=" + (blankProblem == null));
        Say("判定/亮屏没报错=" + (wakeProblem == null));

        try
        {
            string path = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(), "dragon-screen-selftest.txt");
            System.IO.File.WriteAllLines(path, lines);
            Say("结果已写入：" + path);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            Say("结果写不进文件：" + ex.Message);
        }

        Shutdown(0);
        return true;
    }

    /// <summary>
    /// 关屏看门狗：主人进程没了就把屏幕喊亮。
    ///
    /// <para>
    /// 结构与 <see cref="TryRunWatchdog"/> 一模一样，理由也一样——
    /// 认出这条命令行之后不能调 <c>base.OnStartup</c>，否则 WPF 会去建主窗闪一下。
    /// </para>
    /// </summary>
    private bool TryRunScreenWatchdog(string[] args)
    {
        if (args.Length == 0 || !string.Equals(args[0], ScreenWatchdogSwitch, StringComparison.Ordinal))
            return false;

        if (args.Length < 4 || !int.TryParse(args[1], out int parentPid) || parentPid <= 0)
        {
            Shutdown(2);
            return true;
        }

        ScreenGuard.RunWatchdog(parentPid, args[2], args[3]);
        Shutdown(0);
        return true;
    }

    /// <summary>
    /// 只读当前音量，什么都不改。
    ///
    /// <para>
    /// 真机取证要逐条核对「开跑前多少、静音后多少、恢复后多少」。每次都跑
    /// <c>--mute-selftest</c> 会反过来改系统状态，把被观测的东西搅乱；
    /// 所以单开一个只读入口，它只打印不动作。
    /// </para>
    /// </summary>
    private bool TryRunRead(string[] args)
    {
        if (args.Length == 0 || !string.Equals(args[0], ReadSwitch, StringComparison.Ordinal))
            return false;

        string line;
        try
        {
            MuteSnapshot now = SystemAudio.Capture();
            line = "muted=" + now.Muted + " 音量=" + now.Describe() + " 原始=" + now.Volume.ToString("0.###");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            line = "读不到：" + ex.GetType().Name + " " + ex.Message;
        }

        try
        {
            Console.WriteLine(line);
        }
        catch (System.IO.IOException)
        {
            // 没有控制台就写文件，调用方去文件里看。
        }

        try
        {
            System.IO.File.WriteAllText(
                System.IO.Path.Combine(System.IO.Path.GetTempPath(), "dragon-mute-read.txt"),
                line);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            // 写不出就算了，控制台那行已经出去了。
        }

        Shutdown(0);
        return true;
    }

    /// <summary>
    /// 静音自检：每一步都印出来，最后一定恢复回去。
    ///
    /// <para>
    /// 结果同时写进标准输出和一份文本文件——GUI 子系统（WinExe）没有控制台，
    /// 直接跑是看不到 stdout 的，得靠文件。
    /// </para>
    /// </summary>
    private bool TryRunSelfTest(string[] args)
    {
        if (args.Length == 0 || !string.Equals(args[0], SelfTestSwitch, StringComparison.Ordinal))
            return false;

        var lines = new System.Collections.Generic.List<string>();

        void Say(string what)
        {
            lines.Add(what);
            try
            {
                Console.WriteLine(what);
            }
            catch (System.IO.IOException)
            {
                // 没有控制台就算了，文件里已经有了。
            }
        }

        try
        {
            MuteSnapshot before = SystemAudio.Capture();
            Say("读当前：muted=" + before.Muted + " 音量=" + before.Describe());

            string? muteProblem = SystemAudio.Mute();
            Say("静音：" + (muteProblem ?? "成功"));

            MuteSnapshot during = SystemAudio.Capture();
            Say("静音后读回：muted=" + during.Muted + " 音量=" + during.Describe());
            Say("判定/静音真的生效=" + (muteProblem != null || during.Muted));

            string? restoreProblem = SystemAudio.Restore(before);
            Say("恢复：" + (restoreProblem ?? "成功"));

            MuteSnapshot after = SystemAudio.Capture();
            Say("恢复后读回：muted=" + after.Muted + " 音量=" + after.Describe());
            Say("判定/静音标志回到原样=" + (after.Muted == before.Muted));
            Say("判定/音量回到原样="
                + (!before.HasVolume || !after.HasVolume
                    ? "没拿到音量，跳过"
                    : Math.Abs(after.Volume - before.Volume) < 0.02f ? "是" : "否"));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Say("自检中断：" + ex.GetType().Name + " " + ex.Message);
        }

        try
        {
            string path = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(), "dragon-mute-selftest.txt");
            System.IO.File.WriteAllLines(path, lines);
            Say("结果已写入：" + path);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            Say("结果写不进文件：" + ex.Message);
        }

        Shutdown(0);
        return true;
    }

    /// <summary>
    /// 命令行像看门狗就跑它，跑完直接关掉整个应用。
    ///
    /// <para>
    /// 这里不能调 <c>base.OnStartup</c>：那一步会让 WPF 去建 <c>StartupUri</c> 那扇窗，
    /// 于是看门狗会在屏幕上闪一下再消失。认出来之后自己 <c>Shutdown</c> 更干净。
    /// </para>
    /// </summary>
    private bool TryRunWatchdog(string[] args)
    {
        if (args.Length == 0 || !string.Equals(args[0], WatchdogSwitch, StringComparison.Ordinal))
            return false;

        if (args.Length < 4 || !int.TryParse(args[1], out int parentPid) || parentPid <= 0)
        {
            Shutdown(2);
            return true;
        }

        string statePath = args[2];
        string logPath = args[3];

        MuteGuard.RunWatchdog(parentPid, statePath, logPath);
        Shutdown(0);
        return true;
    }
}
