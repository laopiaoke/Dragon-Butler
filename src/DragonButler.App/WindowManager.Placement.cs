using System;
using System.Windows;
using DragonButler.Core;

namespace DragonButler.App;

/// <summary>
/// 功能窗的摆位细节：接缝收边、按工作区收尺寸。
///
/// <para>
/// 从 <c>WindowManager.cs</c> 拆出来是文件大小的硬要求（单文件 ≤ 20 KB），
/// 顺带把「算位置」与「管窗口生命周期」分开：这里只看盒子和边框，
/// 不知道谁开着、谁关了，改摆位不会碰到开窗逻辑。
/// </para>
/// </summary>
public sealed partial class WindowManager
{
    /// <summary>
    /// 工作区比窗还小的时候，先把窗缩进去。
    ///
    /// <para>
    /// <see cref="WindowPlacement.Clamp"/> 只挪位置、不改尺寸——它保证的是
    /// 「左上角可见」。那对一扇 460×640 的窗在 1920×1080 上够用，因为窗本来
    /// 就装得下；换成 1366×768 加 125% 缩放，工作区只剩 1093×582 DIP，
    /// 640 高的窗底部会露到屏幕外，关窗和状态行都点不到。
    /// </para>
    /// <para>
    /// 这里只缩不放：窗本来就小的时候一个像素都不动，免得每台机器看起来都不一样。
    /// 算法在 <see cref="WindowPlacement.FitInside"/> 里，和摆位共用同一套盒模型。
    /// </para>
    /// </summary>
    private void FitWindowToWork(FeatureWindow window)
    {
        (double width, double height) = WindowPlacement.FitInside(window.Width, window.Height, WorkBox());

        if (width < window.Width) window.Width = width;
        if (height < window.Height) window.Height = height;

        // 下限也得跟着降，否则缩下去又被 MinWidth/MinHeight 顶回来，成了空操作。
        // 这和 MainWindow.FitToWorkArea 里那两行是同一个道理。
        if (window.MinWidth > window.Width) window.MinWidth = window.Width;
        if (window.MinHeight > window.Height) window.MinHeight = window.Height;
    }

    /// <summary>
    /// 让停泊窗把靠接缝那一侧的边框收掉。
    ///
    /// <para>
    /// 位置算对了还不够：两扇窗各画一条 1px 边框，挨在一起就是两条并排的暗线，
    /// 读起来还是「两个东西靠着」。收掉靠接缝那一侧，中间只剩启动器自己那条线，
    /// 才像一扇被分成两栏的窗——这是 QQ 那份真机参照里也能看到的分界处理。
    /// </para>
    /// <para>
    /// 每帧都调：拖动中被工作区夹住时窗口会离开原偏移，仍然贴着某一条边，
    /// 边框要跟着换过去，那几帧才不会突然冒出两道线。
    /// </para>
    /// </summary>
    private void ApplySeam()
    {
        if (_docked == null) return;
        if (double.IsNaN(_docked.Left) || double.IsNaN(_docked.Top)) return;
        if (double.IsNaN(_launcher.Left) || double.IsNaN(_launcher.Top)) return;

        SeamSide side = WindowPlacement.SeamFor(LauncherBox(), DockedBox());
        _docked.SetSeam(side);
    }

    private LayoutBox DockedBox()
        => new(_docked!.Left, _docked.Top, _docked.Width, _docked.Height);
}
