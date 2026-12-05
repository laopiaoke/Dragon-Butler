namespace DragonButler.Core;

/// <summary>一个矩形的左上角与宽高，全部是 DIP。用它代替 WPF 的 Rect，是为了让摆位算法待在 Core 里能被单测。</summary>
public readonly record struct LayoutBox(double Left, double Top, double Width, double Height)
{
    public double Right => Left + Width;
    public double Bottom => Top + Height;
}

/// <summary>
/// 接缝在哪一侧。用来决定功能窗要收掉哪一条边框。
///
/// <para>
/// 两扇窗各画一条 1px 边框，挨在一起就是两条并排的暗线，看起来像「两个东西
/// 靠着」而不是「一扇窗分成两栏」。收掉靠接缝那一侧的边框，中间只剩启动器
/// 自己那条线，才读得出是一体的。
/// </para>
/// </summary>
public enum SeamSide
{
    /// <summary>没有接缝（经典模式，或者被夹得跟启动器重叠了）。四条边框都留。</summary>
    None = 0,

    /// <summary>接缝在本窗左边（本窗在启动器右测，常态）。收掉左边框。</summary>
    Left = 1,

    /// <summary>接缝在本窗右边（右侧放不下、翻到了启动器左边）。收掉右边框。</summary>
    Right = 2,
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
    /// <para>
    /// 左右都塞不下时（窄屏 + 高缩放：1366×768 在 200% 下工作区只剩约 683 DIP，
    /// 而窄条 320 + 功能窗 460 要 780），不再硬塞——硬塞的结果是两扇窗叠在一起，
    /// 底下的内容被盖住又看不出为什么。这时把窗口收窄到放得下，站在空间大的那一侧。
    /// 「并排」这条视觉契约优先于「保持原宽度」。
    /// </para>
    /// </summary>
    public static LayoutBox AttachRight(LayoutBox launcher, double width, double height, LayoutBox work)
    {
        double seam = launcher.Right + SeamGap;
        double rightSpace = work.Right - seam;
        double leftSpace = (launcher.Left - SeamGap) - work.Left;

        if (width <= rightSpace)
        {
            return Clamp(new LayoutBox(seam, launcher.Top, width, height), work);
        }

        if (width <= leftSpace)
        {
            return Clamp(new LayoutBox(launcher.Left - SeamGap - width, launcher.Top, width, height), work);
        }

        // 但收窄得有个下限：窄成一条缝等于这扇窗不存在，用户点开关闭按钮都找不到。
        // 连下限都留不出来（比如启动器本身占满整个工作区这种病态尺寸），
        // 就退回最早的兜底——保持原宽、夹进工作区，允许它压在启动器上。
        //
        // 下限取 300 而不是随手一个数：它和 FeatureWindow.xaml 的 MinWidth 一致。
        // 收窄到 300 以下没有意义——WPF 会按 MinWidth 把窗撑回 300，算出来的位置
        // 反而让窗口伸出工作区。
        const double MinUsefulWidth = 300;

        double best = Math.Max(rightSpace, leftSpace);
        if (best < MinUsefulWidth)
        {
            double fallback = Math.Max(work.Left, work.Right - width);
            return Clamp(new LayoutBox(fallback, launcher.Top, width, height), work);
        }

        if (rightSpace >= leftSpace)
        {
            return Clamp(new LayoutBox(seam, launcher.Top, rightSpace, height), work);
        }

        return Clamp(
            new LayoutBox(launcher.Left - SeamGap - leftSpace, launcher.Top, leftSpace, height),
            work);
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
    /// 这个功能窗现在跟启动器是不是挨着的、挨在哪一侧。
    ///
    /// <para>
    /// 判据是「边贴边」而不是「左上角对得上」：拖动被工作区夹住的瞬间，窗口会
    /// 离开启动器先前的相对位置，但仍然紧贴它的一条边。<b>挨着就算接了缝</b>，
    /// 那 1px 边框就该收掉，否则夹住的那几帧会突然冒出两道线，看起来像闪了一下。
    /// </para>
    /// <para>
    /// 上下完全不重叠时不算接缝：那时候两扇窗只是恰好左右相邻，中间是空白，
    /// 收边框反而让它看起来缺了一条边。
    /// </para>
    /// </summary>
    public static SeamSide SeamFor(LayoutBox launcher, LayoutBox window)
    {
        const double Tolerance = 1.5;

        bool sideBySide = window.Top < launcher.Bottom - Tolerance
                          && window.Bottom > launcher.Top + Tolerance;
        if (!sideBySide) return SeamSide.None;

        if (Math.Abs(window.Left - launcher.Right) <= Tolerance) return SeamSide.Left;
        if (Math.Abs(window.Right - launcher.Left) <= Tolerance) return SeamSide.Right;
        return SeamSide.None;
    }

    /// <summary>
    /// 把窗口尺寸塞进工作区。只缩不放——窗本来就装得下时一个像素都不改，
    /// 否则同一份界面的观感会随机器的分辨率变来变去。
    ///
    /// <para>
    /// 为什么需要它：<see cref="Clamp"/> 只挪位置、不改尺寸，保证的是「左上角可见」。
    /// 460×640 在 1920×1080 上（工作区 1920×1040）装得下，看不出问题；
    /// 换成 1366×768 加 125% 缩放，工作区只剩约 1093×582 DIP，640 高的窗底部
    /// 会露到屏幕外，关窗按钮和状态行都点不到。
    /// </para>
    /// </summary>
    public static (double Width, double Height) FitInside(double width, double height, LayoutBox work)
        => (Math.Min(width, work.Width), Math.Min(height, work.Height));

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
