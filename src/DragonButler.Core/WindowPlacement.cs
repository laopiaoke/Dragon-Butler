namespace DragonButler.Core;

/// <summary>一个矩形的左上角与宽高，全部是 DIP。用它代替 WPF 的 Rect，是为了让摆位算法待在 Core 里能被单测。</summary>
public readonly record struct LayoutBox(double Left, double Top, double Width, double Height)
{
    public double Right => Left + Width;
    public double Bottom => Top + Height;
}

/// <summary>
/// 功能窗该摆在哪。
///
/// <para>
/// 三件事都收在这里：首次贴靠、拖动跟随、越界夹回工作区。它们共用同一套
/// 坐标算法，分开写就会出现「首次贴得对、拖动之后差 1 像素」这种只有真机
/// 才看得出来、单测抓不到的毛病。
/// </para>
///
/// <para>
/// 任务书明确禁止 <c>SetParent</c>：跨进程设父会把子窗口的消息泵和 owner
/// 关系搅乱。所以「连成一体」靠的是位置同步，视觉上不留缝即可。
/// </para>
/// </summary>
public static class WindowPlacement
{
    /// <summary>Launcher 与功能窗之间不留间隙——接缝要靠 1px 边框自己交代，不靠留白。</summary>
    public const double SeamGap = 0;

    /// <summary>
    /// 效率模式下功能窗的落位：贴在启动器右边，顶端对齐。
    ///
    /// <para>
    /// 右边缘撞到工作区时往左翻到启动器左侧——宁可翻边也不让窗口有一半在屏幕外，
    /// 那样关闭按钮就点不到了。
    /// </para>
    /// </summary>
    public static LayoutBox AttachRight(LayoutBox launcher, double width, double height, LayoutBox work)
    {
        double left = launcher.Right + SeamGap;
        if (left + width > work.Right)
        {
            // 右侧塞不下，翻到左边，仍以启动器顶边对齐。
            double flipped = launcher.Left - SeamGap - width;
            left = flipped >= work.Left ? flipped : Math.Max(work.Left, work.Right - width);
        }

        return Clamp(new LayoutBox(left, launcher.Top, width, height), work);
    }

    /// <summary>
    /// 启动器被拖走之后，功能窗该跟到哪。
    ///
    /// <para>
    /// 用的是**相对偏移**（功能窗左上角减启动器左上角），不是逐帧累加位移量。
    /// 逐帧累加有个真机会踩到的毛病：拖到屏幕边缘时窗口被夹回工作区，
    /// 那一点点差额被永久留在偏移里；再拖回来，窗口就永远错开一截，
    /// 看起来像「贴着贴着就散了」。记住偏移、每帧重建，拖回来自动接上。
    /// </para>
    /// </summary>
    public static LayoutBox FollowAnchor(
        LayoutBox launcher, double offsetX, double offsetY, double width, double height, LayoutBox work)
        => Clamp(new LayoutBox(launcher.Left + offsetX, launcher.Top + offsetY, width, height), work);

    /// <summary>两个盒子的相对位置。贴靠之后用它记下「那样」是差多少。</summary>
    public static (double OffsetX, double OffsetY) OffsetOf(LayoutBox launcher, LayoutBox window)
        => (window.Left - launcher.Left, window.Top - launcher.Top);

    /// <summary>
    /// 把窗口整个夹进工作区。工作区比窗口还小时，只保证左上角可见——
    /// 那种情况下用户本来也没法把一个比屏幕还大的窗完整看到。
    /// </summary>
    public static LayoutBox Clamp(LayoutBox box, LayoutBox work)
    {
        double left = Math.Max(work.Left, Math.Min(box.Left, work.Right - box.Width));
        double top = Math.Max(work.Top, Math.Min(box.Top, work.Bottom - box.Height));
        return box with { Left = left, Top = top };
    }
}
