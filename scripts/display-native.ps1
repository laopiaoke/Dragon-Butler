# Dragon Butler v2 · 分辨率与缩放的 P/Invoke 底座
#
# 为什么单独一个文件：
#   capture-dpi-matrix.ps1、capture-resolution-matrix.ps1、reset-display.ps1
#   三份脚本都要 EnumDisplaySettings / ChangeDisplaySettings / GetDeviceCaps /
#   SPI_SETLOGICALDPIOVERRIDE。各抄一份的结果是三份都吃 20 KB 的闸门，
#   改一处还得改三处——上一轮就因为多抄一份把矩阵脚本顶过了限额。
#
# 用法：
#   . "$PSScriptRoot\display-native.ps1"
#   if (-not ('DisplayNative' -as [type])) { Add-Type -Language CSharp -TypeDefinition $script:DisplayNativeSource }
#
# 这里只提供源码字符串，Add-Type 由各脚本自己判断要不要做。

$script:DisplayNativeSource = @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

/// <summary>
/// 分辨率与缩放的底层调用。三个截图脚本共用这一份。
/// 全部 static、没有状态；切换之后的效果要靠 SystemParameters / 注册表回读。
/// </summary>
public static class DisplayNative
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct DEVMODE
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
        public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
        public int dmFields;
        public int dmPositionX, dmPositionY, dmDisplayOrientation, dmDisplayFixedOutput;
        public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
        public short dmLogPixels;
        public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
        public int dmICMMethod, dmICMIntent, dmMediaType, dmDitherType;
        public int dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplaySettings(string dev, int mode, ref DEVMODE dm);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int ChangeDisplaySettings(ref DEVMODE dm, int flags);
    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool SystemParametersInfo(uint action, uint param, IntPtr pv, uint winIni);
    [DllImport("user32.dll")]
    public static extern bool SystemParametersInfo(uint action, uint param, ref RECT r, uint winIni);
    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool SetProcessDpiAwarenessContext(IntPtr ctx);
    [DllImport("user32.dll")] public static extern IntPtr GetThreadDpiAwarenessContext();
    [DllImport("user32.dll")] public static extern int GetAwarenessFromDpiAwarenessContext(IntPtr ctx);
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]
    public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] public static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] public static extern int GetDeviceCaps(IntPtr dc, int index);

    private const int ENUM_CURRENT_SETTINGS = -1;
    private const int DM_PELSWIDTH = 0x00080000;
    private const int DM_PELSHEIGHT = 0x00100000;
    private const int DM_BITSPERPEL = 0x00040000;
    private const int CDS_TEST = 0x00000002;
    private const int CDS_UPDATEREGISTRY = 0x00000001;
    private const int DESKTOPHORZRES = 118;
    private const int DESKTOPVERTRES = 117;

    public const uint SPI_SETLOGICALDPIOVERRIDE = 0x009F;
    public const uint SPIF_UPDATEINIFILE = 0x01;
    public const uint SPIF_SENDCHANGE = 0x02;
    public static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
    public const uint SWP_NOSIZE = 0x0001;
    public const uint SWP_NOMOVE = 0x0002;
    public const uint SWP_SHOWWINDOW = 0x0040;

    /// <summary>当前模式，形如 "1920x1080"。读不到返回空串。</summary>
    public static string ModeString()
    {
        DEVMODE dm = new DEVMODE();
        dm.dmSize = (short)Marshal.SizeOf(typeof(DEVMODE));
        if (!EnumDisplaySettings(null, ENUM_CURRENT_SETTINGS, ref dm)) return "";
        return dm.dmPelsWidth + "x" + dm.dmPelsHeight;
    }

    public static DEVMODE CurrentMode()
    {
        DEVMODE dm = new DEVMODE();
        dm.dmSize = (short)Marshal.SizeOf(typeof(DEVMODE));
        EnumDisplaySettings(null, ENUM_CURRENT_SETTINGS, ref dm);
        return dm;
    }

    /// <summary>这台机器报的每一个分辨率，宽降序。用来挑「原生最大」。</summary>
    public static string[] All()
    {
        List<string> list = new List<string>();
        HashSet<string> seen = new HashSet<string>();
        for (int i = 0; i < 512; i++)
        {
            DEVMODE dm = new DEVMODE();
            dm.dmSize = (short)Marshal.SizeOf(typeof(DEVMODE));
            if (!EnumDisplaySettings(null, i, ref dm)) break;
            if (dm.dmBitsPerPel < 24) continue;
            string key = dm.dmPelsWidth + "x" + dm.dmPelsHeight;
            if (seen.Add(key)) list.Add(key);
        }
        list.Sort((a, b) =>
        {
            string[] pa = a.Split('x'), pb = b.Split('x');
            int wa = int.Parse(pa[0]), wb = int.Parse(pb[0]);
            return wb != wa ? wb.CompareTo(wa) : int.Parse(pb[1]).CompareTo(int.Parse(pa[1]));
        });
        return list.ToArray();
    }

    /// <summary>
    /// 0 = 成功，-1 = CDS_TEST 就不通过（这个模式这台机器给不了），
    /// 其它非 0 = ChangeDisplaySettings 的 DISP_CHANGE_* 错误码。
    ///
    /// dmDeviceName 必须留 null：ChangeDisplaySettings 收到 NULL 才表示「当前显示设备」，
    /// 写成空串会被当成一个名叫 "" 的设备，CDS_TEST 直接失败。
    /// </summary>
    public static int SetResolution(int w, int h)
    {
        DEVMODE dm = new DEVMODE();
        dm.dmSize = (short)Marshal.SizeOf(typeof(DEVMODE));
        dm.dmFields = DM_PELSWIDTH | DM_PELSHEIGHT | DM_BITSPERPEL;
        dm.dmPelsWidth = w;
        dm.dmPelsHeight = h;
        dm.dmBitsPerPel = 32;
        if (ChangeDisplaySettings(ref dm, CDS_TEST) != 0) return -1;
        return ChangeDisplaySettings(ref dm, CDS_UPDATEREGISTRY);
    }

    /// <summary>0 = 成功，非 0 = Win32 错误码。level 要 unchecked 传负数。</summary>
    public static int SetDpiLevel(int level)
    {
        bool ok = SystemParametersInfo(SPI_SETLOGICALDPIOVERRIDE,
                                       unchecked((uint)level), IntPtr.Zero,
                                       SPIF_UPDATEINIFILE | SPIF_SENDCHANGE);
        return ok ? 0 : Marshal.GetLastWin32Error();
    }

    /// <summary>真实物理像素，不受调用进程 DPI 感知影响。</summary>
    public static int PhysicalWidth()
    {
        IntPtr dc = GetDC(IntPtr.Zero);
        try { return GetDeviceCaps(dc, DESKTOPHORZRES); } finally { ReleaseDC(IntPtr.Zero, dc); }
    }

    public static int PhysicalHeight()
    {
        IntPtr dc = GetDC(IntPtr.Zero);
        try { return GetDeviceCaps(dc, DESKTOPVERTRES); } finally { ReleaseDC(IntPtr.Zero, dc); }
    }

    /// <summary>工作区（扣掉任务栏）。取不到时返回全 0，调用方自己兜底。</summary>
    public static RECT WorkArea()
    {
        RECT r = new RECT();
        SystemParametersInfo(0x0030, 0, ref r, 0);
        return r;
    }
}
'@
