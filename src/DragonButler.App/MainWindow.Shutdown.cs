using System;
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
    /// 每趟结束都问一遍：这一趟该不该关机。
    ///
    /// <para>
    /// 两处调它：运行对象的 <c>Changed</c>（判定刚落定的那一刻立刻出现倒计时），
    /// 以及开跑前（顺手把上一轮没走完的倒计时撤掉）。两处都调是刻意的，
    /// 只靠一路会让倒计时要么晚出现、要么在用户刚点开始之后还挂着。
    /// </para>
    /// </summary>
    private void NoteRunForShutdown()
    {
        EnsureShutdown().NoteRun(_bgi);
    }
}
