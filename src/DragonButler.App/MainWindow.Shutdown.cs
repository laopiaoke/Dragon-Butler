using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using DragonButler.App.M1;
using DragonButler.Core;
using DragonButler.Core.M1;

namespace DragonButler.App;

/// <summary>
/// 启动器里与「一条龙结束后自动关机」有关的那部分。
///
/// <para>
/// 单独一个 partial 文件的理由同 <c>MainWindow.Schedule.cs</c>：那个文件已经贴着
/// 20 KB 的闸门上限，而关机这一块自成一段。放在一起看，反而更难在
/// <c>MainWindow.xaml.cs</c> 里找到「一条龙到底做了什么」。
/// </para>
/// </summary>
public partial class MainWindow
{
    /// <summary>关机这件事的执行者。整窗生命周期内只建一次。</summary>
    private ShutdownRunner? _shutdown;

    /// <summary>关机那一块的刷新回调。窗口重建时会换成新的。</summary>
    private Action? _shutdownRefresh;

    /// <summary>关机这块的磁盘记录路径（自检脚本要读它，所以从这里统一给）。</summary>
    internal static string ShutdownLogPath => ShutdownJournal.ResolvePath();

    /// <summary>拿到（必要时建出）关机执行者，并把「一趟结束」这条链接上。</summary>
    private ShutdownRunner EnsureShutdown()
    {
        if (_shutdown != null) return _shutdown;

        _shutdown = new ShutdownRunner(_store);
        _shutdown.Changed += () => _shutdownRefresh?.Invoke();
        return _shutdown;
    }

    /// <summary>造出「一条龙结束后自动关机」那一块，并把它接进当前的刷新链。</summary>
    private UIElement BuildShutdownSection()
    {
        ShutdownRunner runner = EnsureShutdown();
        UIElement section = ShutdownPanel.Build(runner, _store, out Action refresh);
        _shutdownRefresh = () =>
        {
            refresh();
            _bgiRefresh?.Invoke();
        };
        return section;
    }

    /// <summary>
    /// 规则引擎认出「关机」这个动作之后调用：开一个能取消的倒计时。
    ///
    /// <para>
    /// v2 / M2-2 之前这里叫 <c>NoteRunForShutdown</c>，它自己判「这一趟该不该关」。
    /// 现在该不该关由规则表决定（<c>builtin-shutdown</c>），这里只负责把倒计时开起来。
    /// </para>
    /// </summary>
    private string? StartShutdownCountdown(RunVerdict verdict, string ruleName)
    {
        ShutdownRunner runner = EnsureShutdown();
        string? problem = runner.StartCountdown(verdict.Phase, verdict.Reason);
        if (problem == null)
        {
            JournalShutdown(ruleName, verdict);
            return null;
        }
        return problem;
    }

    /// <summary>把「这次是规则让它关的」写进关机流水账，第二天回头看才知道是谁决定的。</summary>
    private static void JournalShutdown(string ruleName, RunVerdict verdict)
    {
        try
        {
            M1.ShutdownJournal.Write("规则触发关机", $"「{ruleName}」｜{verdict.Phase}｜{verdict.Reason}");
        }
        catch (IOException)
        {
            // 这条是补充说明，真正必须写成的那条在倒计时结束时（ShutdownRunner.Fire）。
        }
    }

    /// <summary>开跑前把上一轮没走完的倒计时撤掉。</summary>
    private void AbortShutdownIfRunning() => EnsureShutdown().AbortIfRunning();
}
