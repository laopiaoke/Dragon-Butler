using System.Diagnostics;
using System.IO;
using System.Threading;
using Xunit;

namespace DragonButler.App.UiTests;

/// <summary>
/// v2 冒烟测试的截图与 DPI 那一条线：量物理分辨率、把窗口提到前面、抓一张真实桌面。
///
/// <para>
/// 单独一个文件是因为 <c>UiSmokeTests.cs</c> 顶到 20 KB 闸门了。行为断言一条没动，
/// 只是把这几个只管像素、不管业务的方法挪出来。
/// </para>
///
/// <para>
/// <c>[Collection]</c> 只写在主文件上：partial 类的特性写两处会报 CS0579。
/// </para>
/// </summary>
public sealed partial class UiSmokeTests
{
    /// <summary>
    /// 截图落到 <c>%TEMP%\dragon-butler-v2\</c>，与 v1 探针的 dragon-ui 分开，
    /// 免得两套图混在一起分不清哪张是真机、哪张是无头渲染。
    /// </summary>
    private static string LocateScreenshotDir() =>
        Path.Combine(Path.GetTempPath(), "dragon-butler-v2");

    /// <summary>
    /// 拍一张真实桌面：窗口镶边、桌面、任务栏全在画面里。
    ///
    /// <para>
    /// 关键在于先把自己切成 PerMonitorV2。<c>dotnet test</c> 的宿主进程默认是
    /// DPI UNAWARE，系统会把屏幕尺寸按缩放比虚拟化：125% 下报 1536×864，
    /// 按这个尺寸去 CopyFromScreen，底部那 60 个物理像素（任务栏所在）
    /// 正好被裁在画面外。M0 第一版就是这样，还误判成「任务栏被合成层挡住」。
    /// 切成 PerMonitorV2 之后拿到的是真实物理尺寸 1920×1080，任务栏自然就在里面。
    /// </para>
    ///
    /// <para>
    /// 这里<b>不</b>再去最小化其它窗口：那会把用户的桌面搅一遍，而且
    /// 拍出来的「干净桌面」反而不像真实运行态。App 窗口提到前面就够了。
    /// </para>
    /// </summary>
    private static void CaptureScreen(string path, nint appWindow)
    {
        try
        {
            // DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = -4。
            // 进程级设置，一次不成功后面每张图都会裁错，所以放在 try 外层也不行——
            // 但失败不该让行为断言红，记一行日志继续。
            if (!SetProcessDpiAwarenessContext(new nint(-4)))
            {
                Console.WriteLine("[M0] 切 PerMonitorV2 失败，截图可能按虚拟化尺寸裁剪");
            }

            nint previousForeground = GetForegroundWindow();
            SetForegroundWindow(appWindow);
            Thread.Sleep(500);

            int w = PhysicalWidth();
            int h = PhysicalHeight();
            if (w <= 0 || h <= 0)
            {
                Console.WriteLine($"[M0] 量不到物理分辨率（{w}×{h}），跳过截图");
                return;
            }

            using var bmp = new System.Drawing.Bitmap(w, h);
            using (var g = System.Drawing.Graphics.FromImage(bmp))
            {
                g.CopyFromScreen(0, 0, 0, 0, new System.Drawing.Size(w, h));
            }
            bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
            Console.WriteLine($"[M0] 截图 {w}×{h} → {path}");

            if (previousForeground != 0 && previousForeground != appWindow)
            {
                // 把焦点还回去，别因为跑测试抢走用户正在用的窗口
                try { SetForegroundWindow(previousForeground); } catch { /* 收尾用 */ }
            }
        }
        catch (Exception ex)
        {
            // 截图是证据不是断言：拿不到图不该让行为断言失败，
            // 但要在测试输出里留下痕迹，免得「没图」被当成「没跑」。
            Console.WriteLine($"[M0] 截图失败（不影响行为断言）：{ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>屏幕物理宽度。走 <c>DESKTOPHORZRES</c>，不受进程 DPI 感知影响。</summary>
    private static int PhysicalWidth() => DeviceCap(Desktophorzres);

    /// <summary>屏幕物理高度（<c>DESKTOPVERTRES</c>）。</summary>
    private static int PhysicalHeight() => DeviceCap(Desktopvertres);

    private static int DeviceCap(int index)
    {
        nint dc = GetDC(0);
        if (dc == 0) return 0;
        try { return GetDeviceCaps(dc, index); }
        finally { ReleaseDC(0, dc); }
    }

    private const int Desktophorzres = 118;
    private const int Desktopvertres = 117;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool SetProcessDpiAwarenessContext(nint value);

    [System.Runtime.InteropServices.DllImport("gdi32.dll")]
    private static extern int GetDeviceCaps(nint hdc, int index);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern nint GetDC(nint hWnd);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern int ReleaseDC(nint hWnd, nint hDC);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(nint hWnd);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(nint hWnd);

    /// <summary>
    /// 句柄还有效 = <c>IsWindow</c> 返回非 0 且窗口仍然可见。
    /// </summary>
    private static bool IsWindowHandleAlive(nint handle)
    {
        if (handle == 0) return false;
        return IsWindow(handle) && IsWindowVisible(handle);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool IsWindow(nint hWnd);

}
