using System;
using System.Runtime.InteropServices;

namespace DragonButler.App.M1;

/// <summary>
/// 让显示器真的关掉、真的亮回来。
///
/// <para>
/// 用的是 Windows 自己那套显示器省电机制：向所有顶层窗口广播
/// <c>WM_SYSCOMMAND / SC_MONITORPOWER</c>，参数 2 是关屏、-1 是开屏。
/// 这和「电源选项里的多少分钟后关闭显示器」走的是同一条路——显示器真的断电，
/// 背光真的灭，不是拿一块黑布盖上去。
/// </para>
///
/// <para>
/// <b>为什么不用全屏黑窗</b>：那种假黑屏挡不住背光，省不了电，半夜照样晃眼；
/// 而且它是一扇置顶的窗口，会盖住 BetterGI 要认的画面，等于把功能搞坏。
/// </para>
///
/// <para>
/// <b>为什么不怕崩溃</b>：关屏是系统状态，不是我们自己维持的状态。
/// 程序被杀掉之后屏幕保持黑着，但这时候用户动一下鼠标、按一下键盘，
/// Windows 自己就会点亮它——这一条是系统行为，我们既没法破坏也不需要维护。
/// 看门狗的作用是「连手都不用抬」，不是「唯一的退路」。
/// </para>
///
/// <para>
/// <b>实测出来的一个坑（2026-12-04）</b>：显示器已经黑着的时候，只发
/// <c>SC_MONITORPOWER -1</c> 会返回成功，但屏幕并不会亮——命令发出去了，
/// 屏还是黑的。真正点亮它的是「有输入事件发生」这件事本身，所以
/// <see cref="Wake"/> 改成先合成一次极小的鼠标移动，再补那条命令。
/// 如果哪天发现屏幕没亮，看这里的顺序，别去相信返回值。
/// </para>
/// </summary>
internal static class SystemDisplay
{
    private const int WmSysCommand = 0x0112;
    private const int ScMonitorPower = 0xF170;

    /// <summary>SC_MONITORPOWER 的三个取值。</summary>
    private const nint MonitorOn = -1;
    private const nint MonitorOff = 2;

    private const uint SmtoAbortIfHung = 0x0002;

    private static readonly nint HwndBroadcast = 0xFFFF;

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInputInfo
    {
        public uint Size;
        public uint Time;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetLastInputInfo(ref LastInputInfo info);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint SendMessageTimeout(
        nint hWnd, uint msg, nint wParam, nint lParam, uint flags, uint timeout, out nint result);

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int Dx;
        public int Dy;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public nint ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint Type;
        public MouseInput Mouse;
    }

    private const uint InputMouse = 0;
    private const uint MouseMove = 0x0001;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, Input[] inputs, int size);

    /// <summary>
    /// 合成一次「动了 1 像素又动回来」的鼠标输入。
    ///
    /// <para>
    /// 两个方向各 1 像素、立刻复原，光标肉眼看不出来；但它会让 Windows 认定
    /// 「有人在用电脑」，从而点亮显示器。这是 <see cref="Wake"/> 真正起作用的
    /// 那一下——单靠 SC_MONITORPOWER 在关着的屏上无效（见类注释里的实测）。
    /// </para>
    /// </summary>
    private static bool NudgeMouse()
    {
        try
        {
            var inputs = new Input[2];
            inputs[0].Type = InputMouse;
            inputs[0].Mouse.Dx = 1;
            inputs[0].Mouse.Flags = MouseMove;
            inputs[1].Type = InputMouse;
            inputs[1].Mouse.Dx = -1;
            inputs[1].Mouse.Flags = MouseMove;

            return SendInput(2, inputs, Marshal.SizeOf<Input>()) == 2;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return false;
        }
    }

    /// <summary>
    /// 自从 <paramref name="tickAtBlank"/> 那一刻之后，用户动过鼠标或键盘吗。
    ///
    /// <para>
    /// 用来避免界面说谎：屏幕黑着的时候用户随手一碰就亮了，可我们还挂着「黑屏中」，
    /// 那就成了「显示的和现实不是一回事」。这里比较的是「最后一次输入距现在多久」
    /// 与「关屏距现在多久」——前者更短，就说明关屏之后有人动过。
    /// </para>
    ///
    /// <para>
    /// 它只是个近似：用户可能只是路过碰了一下鼠标又走开。但那个方向的误差
    /// 只会让我们少说一句「还黑着」，不会反过来骗人说屏幕黑着。
    /// </para>
    /// </summary>
    internal static bool InputSince(int tickAtBlank)
    {
        try
        {
            var info = new LastInputInfo { Size = (uint)Marshal.SizeOf<LastInputInfo>() };
            if (!GetLastInputInfo(ref info)) return false;

            int now = Environment.TickCount;
            uint sinceBlank = unchecked((uint)(now - tickAtBlank));
            uint sinceInput = unchecked((uint)(now - (int)info.Time));
            return sinceInput < sinceBlank;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return false;
        }
    }

    /// <summary>关屏。返回 null 表示命令发出去了，非 null 是给人看的失败原因。</summary>
    internal static string? Blank()
    {
        try
        {
            nint ok = SendMessageTimeout(
                HwndBroadcast, WmSysCommand, ScMonitorPower, MonitorOff,
                SmtoAbortIfHung, 1000, out _);

            if (ok != nint.Zero) return null;

            int err = Marshal.GetLastWin32Error();
            return err != 0
                ? "关屏命令没人接（Win32 " + err + "）"
                : "关屏命令发出去没有回应";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return "关屏失败：" + ex.Message;
        }
    }

    /// <summary>
    /// 亮屏。返回 null 表示屏幕亮回来了，非 null 是给人看的失败原因。
    ///
    /// <para>
    /// 这一条是「无条件安全」的：屏幕本来就亮着，再喊一次开屏不会有任何副作用。
    /// 所以它被放在收尾路径上，宁可多发一次也不要漏发。
    /// </para>
    /// </summary>
    /// <remarks>
    /// 顺序是有讲究的：先合成一次鼠标输入，再补 SC_MONITORPOWER -1。
    /// 只发命令不合成输入时，屏黑着的情况下命令会「成功」但屏幕不亮（实测）。
    /// </remarks>
    internal static string? Wake()
    {
        try
        {
            NudgeMouse();

            nint ok = SendMessageTimeout(
                HwndBroadcast, WmSysCommand, ScMonitorPower, MonitorOn,
                SmtoAbortIfHung, 1000, out _);

            if (ok != nint.Zero) return null;

            int err = Marshal.GetLastWin32Error();
            return err != 0
                ? "亮屏命令没人接（Win32 " + err + "），合成输入已经发过了"
                : "亮屏命令发出去没有回应，合成输入已经发过了";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return "亮屏失败：" + ex.Message;
        }
    }
}
