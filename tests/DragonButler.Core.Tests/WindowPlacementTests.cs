using DragonButler.Core;
using Xunit;

namespace DragonButler.Core.Tests;

/// <summary>
/// 窗口摆放的算法：首次贴靠、拖动跟随、越界夹回。
///
/// <para>
/// 这三件事以前一个单测都没有，全靠 UI 测试「拖一下看跟不跟」。UI 测试跑一次要几秒，
/// 而且只在大窗拖一次——「拖到屏幕边缘被夹回、再拖回来接不上」那种累积误差它抓不到
/// （v2 / E1 之前用的正是逐帧累加位移量）。算法本身是纯函数，在这里钉死最便宜。
/// </para>
/// </summary>
public class WindowPlacementTests
{
    // 一块干净的 1920×1040 工作区（1080 屏减掉 40 任务栏）。
    private static readonly LayoutBox Work = new(0, 0, 1920, 1040);

    // 启动器 320×672，摆在左边偏上。
    private static readonly LayoutBox Launcher = new(40, 80, 320, 672);

    // ---------------------------------------------------------------- 首次贴靠

    [Fact]
    public void 贴靠_贴着启动器右边缘_顶端对齐()
    {
        LayoutBox box = WindowPlacement.AttachRight(Launcher, 460, 640, Work);

        Assert.Equal(Launcher.Right, box.Left);
        Assert.Equal(Launcher.Top, box.Top);
        Assert.Equal(460, box.Width);
        Assert.Equal(640, box.Height);
    }

    [Fact]
    public void 贴靠_接缝为零_不放留白()
    {
        Assert.Equal(0, WindowPlacement.SeamGap);
    }

    [Fact]
    public void 贴靠_右边塞不下就翻到启动器左边()
    {
        // 启动器挪到最右，右边只剩 20px，放不下 460 宽的功能窗。
        var launcher = new LayoutBox(1580, 80, 320, 672);
        LayoutBox box = WindowPlacement.AttachRight(launcher, 460, 640, Work);

        Assert.Equal(launcher.Left - 460, box.Left);
        Assert.Equal(launcher.Top, box.Top);
    }

    [Fact]
    public void 贴靠_两边都塞不下就夹进工作区()
    {
        // 启动器横跨整屏，左边右边都没地方。
        var launcher = new LayoutBox(0, 80, 1920, 672);
        LayoutBox box = WindowPlacement.AttachRight(launcher, 460, 640, Work);

        Assert.Equal(Work.Right - 460, box.Left);
        Assert.InRange(box.Right, Work.Right - 0.001, Work.Right);
    }

    [Fact]
    public void 贴靠_功能窗比启动器高时顶端仍然对齐()
    {
        LayoutBox box = WindowPlacement.AttachRight(Launcher, 460, 900, Work);

        Assert.Equal(Launcher.Top, box.Top);
        Assert.Equal(900, box.Height);
    }

    [Fact]
    public void 贴靠_启动器贴顶时功能窗不会跑到屏幕上方()
    {
        var launcher = new LayoutBox(40, 0, 320, 672);
        LayoutBox box = WindowPlacement.AttachRight(launcher, 460, 640, Work);

        Assert.True(box.Top >= Work.Top, $"功能窗顶边跑到了 {box.Top}");
    }

    [Fact]
    public void 贴靠_启动器在屏幕下方时功能窗被夹回()
    {
        // 启动器下缘已越过工作区，功能窗跟着走到屏幕外就没法点了。
        var launcher = new LayoutBox(40, 900, 320, 672);
        LayoutBox box = WindowPlacement.AttachRight(launcher, 460, 640, Work);

        Assert.True(box.Bottom <= Work.Bottom + 0.001, $"功能窗下缘 {box.Bottom} 越过了工作区 {Work.Bottom}");
    }

    // ---------------------------------------------------------------- 拖动跟随

    [Fact]
    public void 跟随_偏移不变_就是贴着的()
    {
        LayoutBox attached = WindowPlacement.AttachRight(Launcher, 460, 640, Work);
        (double ox, double oy) = WindowPlacement.OffsetOf(Launcher, attached);

        // 启动器被往右下拖 120/80。
        var moved = new LayoutBox(Launcher.Left + 120, Launcher.Top + 80, Launcher.Width, Launcher.Height);
        LayoutBox followed = WindowPlacement.FollowAnchor(moved, ox, oy, 460, 640, Work);

        Assert.Equal(attached.Left + 120, followed.Left);
        Assert.Equal(attached.Top + 80, followed.Top);
    }

    [Fact]
    public void 跟随_连续拖十段_偏移一次都不漂()
    {
        LayoutBox attached = WindowPlacement.AttachRight(Launcher, 460, 640, Work);
        (double ox, double oy) = WindowPlacement.OffsetOf(Launcher, attached);

        double left = Launcher.Left;
        double top = Launcher.Top;
        for (int i = 0; i < 10; i++)
        {
            left += 13;
            top += 7;
            var moved = new LayoutBox(left, top, Launcher.Width, Launcher.Height);
            LayoutBox followed = WindowPlacement.FollowAnchor(moved, ox, oy, 460, 640, Work);

            Assert.Equal(left + ox, followed.Left);
            Assert.Equal(top + oy, followed.Top);
        }
    }

    [Fact]
    public void 跟随_拖到右边缘被夹住_拖回来还能接上()
    {
        LayoutBox attached = WindowPlacement.AttachRight(Launcher, 460, 640, Work);
        (double ox, double oy) = WindowPlacement.OffsetOf(Launcher, attached);

        // 一路拖到最右：功能窗被夹在工作区右边缘，实际偏移已经不是 ox 了。
        var far = new LayoutBox(1920 - 320, Launcher.Top, 320, 672);
        LayoutBox clamped = WindowPlacement.FollowAnchor(far, ox, oy, 460, 640, Work);
        Assert.Equal(Work.Right - 460, clamped.Left);

        // 再拖回原位：因为偏移是记下来的、每帧重建，窗口必须精确回到当初的位置。
        LayoutBox back = WindowPlacement.FollowAnchor(Launcher, ox, oy, 460, 640, Work);
        Assert.Equal(attached.Left, back.Left);
        Assert.Equal(attached.Top, back.Top);
    }

    [Fact]
    public void 跟随_窗口比工作区还高时只保证顶边可见()
    {
        var tall = new LayoutBox(0, 0, 460, 1400);
        LayoutBox followed = WindowPlacement.FollowAnchor(Launcher, 0, 0, tall.Width, tall.Height, Work);

        Assert.Equal(Work.Top, followed.Top);
    }

    // ---------------------------------------------------------------- 偏移换算

    [Fact]
    public void 偏移_反着算回去得到原窗口位置()
    {
        LayoutBox window = new(500, 220, 460, 640);
        (double ox, double oy) = WindowPlacement.OffsetOf(Launcher, window);

        Assert.Equal(460, ox);   // 500 - 40
        Assert.Equal(140, oy);   // 220 - 80

        LayoutBox rebuilt = WindowPlacement.FollowAnchor(Launcher, ox, oy, 460, 640, Work);
        Assert.Equal(window.Left, rebuilt.Left);
        Assert.Equal(window.Top, rebuilt.Top);
    }

    [Fact]
    public void 偏移_用户把窗口挪开之后跟着新位置走()
    {
        // 用户把功能窗拖到启动器下面去了，然后拖启动器——它应该跟新位置一起走。
        var window = new LayoutBox(40, 800, 460, 240);
        (double ox, double oy) = WindowPlacement.OffsetOf(Launcher, window);

        var movedLauncher = new LayoutBox(Launcher.Left + 50, Launcher.Top, 320, 672);
        LayoutBox followed = WindowPlacement.FollowAnchor(movedLauncher, ox, oy, 460, 240, Work);

        Assert.Equal(window.Left + 50, followed.Left);
    }

    // ---------------------------------------------------------------- 夹回工作区

    [Fact]
    public void 夹回_越左越上都拉回来()
    {
        LayoutBox box = WindowPlacement.Clamp(new LayoutBox(-100, -60, 460, 640), Work);

        Assert.Equal(Work.Left, box.Left);
        Assert.Equal(Work.Top, box.Top);
    }

    [Fact]
    public void 夹回_越右越下都推回来()
    {
        LayoutBox box = WindowPlacement.Clamp(new LayoutBox(1800, 900, 460, 640), Work);

        Assert.Equal(Work.Right - 460, box.Left);
        Assert.Equal(Work.Bottom - 640, box.Top);
    }

    [Fact]
    public void 夹回_已经在内就不动它()
    {
        var box = new LayoutBox(500, 200, 460, 640);
        LayoutBox after = WindowPlacement.Clamp(box, Work);

        Assert.Equal(box.Left, after.Left);
        Assert.Equal(box.Top, after.Top);
    }

    [Fact]
    public void 夹回_窗口比工作区还宽时只保证左边可见()
    {
        LayoutBox box = WindowPlacement.Clamp(new LayoutBox(10, 10, 3000, 640), Work);

        Assert.Equal(Work.Left, box.Left);
    }

    // ===== 接缝：哪一侧该收边框 =====

    [Fact]
    public void 接缝_贴在右边时收左边框()
    {
        var launcher = new LayoutBox(40, 80, 320, 672);
        var window = new LayoutBox(360, 80, 460, 640);

        Assert.Equal(SeamSide.Left, WindowPlacement.SeamFor(launcher, window));
    }

    [Fact]
    public void 接缝_翻到左边时收右边框()
    {
        var launcher = new LayoutBox(1400, 80, 320, 672);
        var window = new LayoutBox(940, 80, 460, 640);

        Assert.Equal(SeamSide.Right, WindowPlacement.SeamFor(launcher, window));
    }

    [Fact]
    public void 接缝_离开之后四条边框都留()
    {
        var launcher = new LayoutBox(40, 80, 320, 672);
        var window = new LayoutBox(500, 80, 460, 640);

        Assert.Equal(SeamSide.None, WindowPlacement.SeamFor(launcher, window));
    }

    [Fact]
    public void 接缝_上下错开就不算接缝()
    {
        var launcher = new LayoutBox(40, 80, 320, 672);
        var window = new LayoutBox(360, 900, 460, 640);

        Assert.Equal(SeamSide.None, WindowPlacement.SeamFor(launcher, window));
    }

    [Fact]
    public void 接缝_差一像素也算贴着()
    {
        var launcher = new LayoutBox(40, 80, 320, 672);
        var window = new LayoutBox(361, 80, 460, 640);

        Assert.Equal(SeamSide.Left, WindowPlacement.SeamFor(launcher, window));
    }

    [Fact]
    public void 接缝_差得多了就不算()
    {
        var launcher = new LayoutBox(40, 80, 320, 672);
        var window = new LayoutBox(364, 80, 460, 640);

        Assert.Equal(SeamSide.None, WindowPlacement.SeamFor(launcher, window));
    }

    // ===== 窗口尺寸塞进工作区 =====

    /// <summary>
    /// 1366×768 加 125% 缩放：工作区约 1093×582 DIP，而功能窗是 460×640。
    /// 640 高的窗如果原样摆上去，底部 58 DIP 会露在屏幕外，关窗按钮和状态行都点不到。
    /// </summary>
    [Fact]
    public void 塞进工作区_矮屏上把高度收进来()
    {
        var work = new LayoutBox(0, 0, 1093, 582);

        (double w, double h) = WindowPlacement.FitInside(460, 640, work);

        Assert.Equal(460, w);
        Assert.Equal(582, h);
    }

    /// <summary>1920×1080 上窗本来就装得下——一个像素都不许改，否则每台机器观感都不一样。</summary>
    [Fact]
    public void 塞进工作区_装得下就一个像素都不动()
    {
        (double w, double h) = WindowPlacement.FitInside(460, 640, Work);

        Assert.Equal(460, w);
        Assert.Equal(640, h);
    }

    /// <summary>窄屏同理：窗比工作区宽时收到工作区宽度。</summary>
    [Fact]
    public void 塞进工作区_窄屏上把宽度收进来()
    {
        var work = new LayoutBox(0, 0, 400, 1040);

        (double w, double h) = WindowPlacement.FitInside(460, 640, work);

        Assert.Equal(400, w);
        Assert.Equal(640, h);
    }

    // ===== 两侧都放不下：宁可窄，也不叠 =====

    /// <summary>
    /// 1366×768 在 200% 缩放下工作区只剩约 683×344 DIP。窄条 320 + 功能窗 460 = 780，
    /// 左右都塞不下。早先的写法会把它夹回来，结果压在窄条上——内容被盖住，
    /// 而用户看不出是分辨率的问题。
    /// </summary>
    [Fact]
    public void 挤不下_右侧留得下就站右边并且接上缝()
    {
        var launcher = new LayoutBox(0, 0, 320, 344);
        var work = new LayoutBox(0, 0, 683, 344);

        LayoutBox box = WindowPlacement.AttachRight(launcher, 460, 300, work);

        // 右侧只有 363，窗被收窄到 363，但不叠到窄条上。
        Assert.Equal(launcher.Right, box.Left);
        Assert.Equal(363, box.Width);
        Assert.True(box.Left >= launcher.Right - 0.5);
    }

    /// <summary>左侧空间更大时站左边，右边那条边框才是接缝。</summary>
    [Fact]
    public void 挤不下_左侧留得下就翻到左边()
    {
        var launcher = new LayoutBox(500, 0, 320, 344);
        var work = new LayoutBox(0, 0, 900, 344);

        LayoutBox box = WindowPlacement.AttachRight(launcher, 460, 300, work);

        Assert.Equal(launcher.Left - 460, box.Left);
        Assert.Equal(460, box.Width);
    }

    [Fact]
    public void 挤不下_两边一样大时选右边()
    {
        // 启动器 350..650，工作区 0..1000：左右各留下 350，窗要 400——两边都不够，
        // 但 350 够得着「还能用」的下限，于是站右边并收窄到 350。
        var launcher = new LayoutBox(350, 0, 300, 344);
        var work = new LayoutBox(0, 0, 1000, 344);

        LayoutBox box = WindowPlacement.AttachRight(launcher, 400, 300, work);

        Assert.Equal(launcher.Right, box.Left);
        Assert.Equal(350, box.Width);
    }

    /// <summary>
    /// 窄成一条缝等于这扇窗不存在。两侧都留不出可用宽度时退回兜底：
    /// 保持原宽、夹进工作区，允许压在启动器上——比给用户一条 0 宽的窗强。
    /// </summary>
    [Fact]
    public void 挤不下_窄到没法用时退回夹进工作区()
    {
        var launcher = new LayoutBox(0, 0, 320, 344);
        var work = new LayoutBox(0, 0, 400, 344);

        LayoutBox box = WindowPlacement.AttachRight(launcher, 460, 300, work);

        // 右侧只剩 80、左侧是 0——都够不着下限，退回原宽并夹进工作区（左上角可见）。
        Assert.Equal(460, box.Width);
        Assert.Equal(work.Left, box.Left);
    }
}
