using System;
using System.Diagnostics;

namespace DragonButler.App.M1;

/// <summary>
/// 真发关机命令的那一层。
///
/// <para>
/// 单独抽出来只为一件事：测试要能把「到点了该关机」这件事验到底，同时不能真把
/// 开发机（以及跑测试的这台）关掉。所以真正的命令走 <see cref="Runner"/>，
/// 单元测试把它换成一个记账用的假实现。
/// </para>
///
/// <para>
/// 命令本身用 <c>shutdown /s /t 0</c>：/t 0 表示立刻，反悔时间由我们自己的倒计时负责。
/// 不走 <c>/t 60</c> 是因为那样就出现了两个倒计时，取消时要同时撤两边，
/// 而用户只会看到其中一个。
/// </para>
/// </summary>
internal static class SystemShutdown
{
    /// <summary>
    /// 真正执行关机的地方。默认起一个 <c>shutdown</c> 进程。
    ///
    /// <para>
    /// 测试把它换掉之后要记得还原，否则后面真会关机。
    /// </para>
    /// </summary>
    internal static Func<bool> Runner { get; set; } = RunShutdownCommand;

    /// <summary>测试里 parasit 一下：把真实的关机命令换成一个只记账的假货。</summary>
    internal static Func<bool>? ReplaceForTest(Func<bool> runner)
    {
        Func<bool> previous = Runner;
        Runner = runner;
        return previous;
    }

    /// <summary>恢复成真的关机。</summary>
    internal static void Restore(Func<bool>? previous)
    {
        if (previous != null) Runner = previous;
    }

    /// <summary>
    /// 真机自检里用来把「发命令」这一步换成记一笔，别真的关掉自测这台机器。
    ///
    /// <para>
    /// 只影响这一层：倒计时、留痕、界面、取消全走真实路径，唯一被替换的是最后那一下
    /// <c>shutdown</c>。值写的是记到哪儿。不设这个变量时行为与正式版完全一致。
    /// </para>
    /// </summary>
    internal const string DryRunVariable = "DRAGONBUTLER_SHUTDOWN_DRYRUN";

    private static bool RunShutdownCommand()
    {
        string dry = Environment.GetEnvironmentVariable(DryRunVariable) ?? "";
        if (dry.Length > 0)
        {
            try
            {
                System.IO.File.AppendAllText(
                    dry,
                    DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  shutdown /s /t 0（自检模式下不真执行）" + Environment.NewLine);
                return true;
            }
            catch (Exception ex)
            {
                UiDiagnostics.Trace("自检记录写不进去：" + ex.Message);
                return false;
            }
        }

        try
        {
            var psi = new ProcessStartInfo("shutdown", "/s /t 0")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            };

            using Process? proc = Process.Start(psi);
            if (proc == null) return false;

            // 等它退出再报结果：启动成功不等于关机被接受（权限、策略都可能拒）。
            if (!proc.WaitForExit(5000)) return false;
            return proc.ExitCode == 0;
        }
        catch (Exception ex)
        {
            UiDiagnostics.Trace("关机命令没能执行：" + ex.Message);
            return false;
        }
    }
}
