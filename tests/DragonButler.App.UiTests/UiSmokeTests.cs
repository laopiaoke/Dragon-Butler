using System.Diagnostics;
using System.IO;
using System.Threading;
using DragonButler.Core;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Capturing;
using FlaUI.UIA3;
using Xunit;

namespace DragonButler.App.UiTests;

/// <summary>
/// v2 / M0 的唯一一条 UI 测试：真启动 App，断言灵魂句，点关闭，断言进程退出。
///
/// 这不是「渲染截图」——它起的是真的 <c>DragonButler.App.exe</c>，
/// 拿到的是真的 HWND，截图来自屏幕。无头渲染证明不了进程会退出，这条能。
///
/// <para>
/// 刻意<b>不用</b> <c>FlaUI.Core.Application</c>：它在 5.0 里既不暴露 Process
/// （拿不到退出码），<c>Dispose</c> 时还会顺手把传进去的进程句柄丢掉，
/// 于是收尾阶段的 <c>HasExited</c> 抛「No process is associated with this object」。
/// 这里改成自己 <see cref="Process.Start(ProcessStartInfo)"/> + 等主窗句柄 +
/// <c>UIA3Automation.FromHandle</c>，进程对象始终归测试所有。
/// </para>
/// </summary>
public sealed class UiSmokeTests
{
    /// <summary>
    /// 关窗到进程退出的宽限。WPF 关最后一个窗后消息循环收尾通常在几十毫秒内，
    /// 给 15 秒是因为 CI 机上第一次 JIT 之后可能更慢，超时才算真残留。
    /// </summary>
    private static readonly TimeSpan ExitTimeout = TimeSpan.FromSeconds(15);

    [Fact]
    public void 真启动_显示灵魂句_点关闭_进程退出()
    {
        string exe = LocateAppExe();
        string shotDir = LocateScreenshotDir();
        Directory.CreateDirectory(shotDir);

        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(exe)!,
        };

        using Process process = Process.Start(psi)
            ?? throw new InvalidOperationException($"起不来：{exe}");
        using var automation = new UIA3Automation();
        Window? window = null;

        try
        {
            // 1) 窗口真的出现了。等的是主窗句柄，不是「进程起来了」——
            //    后者在 WPF 里早于窗口创建，那时 UIA 什么都看不到。
            nint handle = WaitForMainWindow(process, TimeSpan.FromSeconds(30));
            Assert.NotEqual(0, handle);

            window = automation.FromHandle(handle).AsWindow();
            Assert.NotNull(window);
            Assert.False(window!.IsOffscreen, "主窗出现了但判定为不可见（IsOffscreen=true）");

            // 2) 灵魂句全文一字不差
            AutomationElement? soul = window.FindFirstDescendant(cf => cf.ByAutomationId("App_SoulText"));
            Assert.NotNull(soul);
            string actual = soul!.Name ?? string.Empty;
            Assert.Equal(SoulText.PluginEmpty, actual);

            // 3) 真截图（带窗口镶边与任务栏）
            CaptureScreen(Path.Combine(shotDir, "m0-main.png"), handle);

            // 4) 点关闭
            AutomationElement? close = window.FindFirstDescendant(cf => cf.ByAutomationId("App_CloseButton"));
            Assert.NotNull(close);
            close!.AsButton().Invoke();

            // 5) 进程退出，且退出码为 0（不留后台壳、不靠 Kill）。
            //    这一条同时覆盖「窗口消失」：窗口是进程唯一的窗，进程退了它必然没了。
            bool exited = WaitUntil(() => process.HasExited, ExitTimeout);
            Assert.True(exited, $"点了关闭后进程 {process.Id} 仍在运行（超时 {ExitTimeout.TotalSeconds:F0} 秒）");
            Assert.Equal(0, process.ExitCode);

            // 6) 进程没了，窗口句柄也就随之失效——再确认一次没有被谁兜住
            bool handleGone = WaitUntil(() => !IsWindowHandleAlive(handle), TimeSpan.FromSeconds(5));
            Assert.True(handleGone, "进程退出了，但窗口句柄仍然有效");
        }
        finally
        {
            // 断言失败时别把窗口留在屏幕上影响后续用例与截图
            try
            {
                if (!process.HasExited)
                {
                    try { window?.Close(); } catch { /* 收尾用，失败无所谓 */ }
                    if (!process.WaitForExit(3000)) process.Kill(entireProcessTree: true);
                }
            }
            catch { /* 收尾用，失败无所谓 */ }
        }
    }

    /// <summary>
    /// 等主窗句柄出现。<c>MainWindowHandle</c> 是缓存值，必须 <c>Refresh()</c>
    /// 才会更新，否则会一直读到 0。
    /// </summary>
    private static nint WaitForMainWindow(Process process, TimeSpan timeout)
    {
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < timeout)
        {
            if (process.HasExited) return 0;
            process.Refresh();
            if (process.MainWindowHandle != 0) return process.MainWindowHandle;
            Thread.Sleep(100);
        }
        return 0;
    }

    /// <summary>
    /// 从测试程序集位置往上找到仓库根，再拼到 App 的输出目录。
    /// 不写死绝对路径：换 clone 位置、换 Configuration 都能用。
    /// </summary>
    private static string LocateAppExe()
    {
        string? dir = AppContext.BaseDirectory;
        for (int i = 0; i < 8 && dir is not null; i++)
        {
            string candidate = Path.Combine(dir, "src", "DragonButler.App", "bin");
            if (Directory.Exists(candidate))
            {
                string? exe = Directory
                    .EnumerateFiles(candidate, "DragonButler.App.exe", SearchOption.AllDirectories)
                    .OrderByDescending(File.GetLastWriteTimeUtc)
                    .FirstOrDefault();
                if (exe is not null) return exe;
            }
            dir = Path.GetDirectoryName(dir);
        }
        throw new FileNotFoundException(
            "找不到 DragonButler.App.exe。UI 测试要求先构建 App 项目；" +
            "从测试目录往上 8 层都没找到 src/DragonButler.App/bin。");
    }

    /// <summary>
    /// 截图落到 <c>%TEMP%\dragon-butler-v2\</c>，与 v1 探针的 dragon-ui 分开，
    /// 免得两套图混在一起分不清哪张是真机、哪张是无头渲染。
    /// </summary>
    private static string LocateScreenshotDir() =>
        Path.Combine(Path.GetTempPath(), "dragon-butler-v2");

    private static void CaptureScreen(string path, nint appWindow)
    {
        // 本机的工作窗口（浏览器、编辑器）铺满整个工作区，任务栏被压在下面；
        // 只把任务栏置顶没用——实测 SetWindowPos(HWND_TOPMOST) 之后截图里
        // 仍然看不到它（DWM 合成顺序不吃这个）。所以换个更直接的办法：
        //   1. 把 App 窗口提到前面（证据主体）
        //   2. 暂时最小化其它可见顶层窗口，让桌面和任务栏露出来
        //   3. 拍完按原顺序还原，并把焦点还给之前那个窗口
        // 这是「自己操控电脑」的那一步，不是伪造：最小化前后都是真实桌面。
        nint tray = FindWindow("Shell_TrayWnd", null);
        nint previousForeground = GetForegroundWindow();
        List<nint> minimized = MinimizeOtherWindows(appWindow, tray);

        SetForegroundWindow(appWindow);
        Thread.Sleep(600);

        try
        {
            using var image = Capture.Screen();
            image.ToFile(path);
        }
        catch (Exception ex)
        {
            // 截图是证据不是断言：拿不到图不该让行为断言失败，
            // 但要在测试输出里留下痕迹，免得「没图」被当成「没跑」。
            Console.WriteLine($"[M0] 截图失败（不影响行为断言）：{ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            RestoreWindows(minimized);
            if (previousForeground != 0 && previousForeground != appWindow)
            {
                // 把焦点还回去，别因为跑测试抢走用户正在用的窗口
                try { SetForegroundWindow(previousForeground); } catch { /* 收尾用 */ }
            }
        }
    }

    /// <summary>
    /// 最小化除 App 与任务栏之外的可见顶层窗口。返回被最小化的句柄列表，
    /// 还原时按相反顺序处理。
    /// </summary>
    private static List<nint> MinimizeOtherWindows(nint appWindow, nint tray)
    {
        var result = new List<nint>();
        var self = Environment.ProcessId;

        EnumWindows((h, _) =>
        {
            if (h == appWindow || h == tray) return true;
            if (!IsWindowVisible(h)) return true;
            if (GetWindow(h, GwOwner) != 0) return true;          // 跳过有 owner 的弹窗
            if (GetWindowTextLength(h) == 0) return true;          // 跳过无标题的壳
            GetWindowThreadProcessId(h, out uint pid);
            if (pid == self) return true;

            long style = GetWindowLongPtr(h, GwlStyle);
            const long WsMinimizeBox = 0x00020000L;
            if ((style & WsMinimizeBox) == 0) return true;         // 不可最小化的窗口就别动

            if (ShowWindow(h, SwMinimize)) result.Add(h);
            return true;
        }, nint.Zero);

        return result;
    }

    private static void RestoreWindows(List<nint> handles)
    {
        for (int i = handles.Count - 1; i >= 0; i--)
        {
            try { ShowWindow(handles[i], SwRestore); } catch { /* 收尾用 */ }
        }
    }

    private const int GwOwner = 4;
    private const int GwlStyle = -16;
    private const int SwMinimize = 6;
    private const int SwRestore = 9;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoActivate = 0x0010;

    private delegate bool EnumWindowsProc(nint hWnd, nint lParam);

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern nint FindWindow(string? lpClassName, string? lpWindowName);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, nint lParam);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(nint hWnd);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern nint GetWindow(nint hWnd, int uCmd);

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int GetWindowTextLength(nint hWnd);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint hWnd, out uint lpdwProcessId);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern nint GetWindowLongPtr(nint hWnd, int nIndex);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool ShowWindow(nint hWnd, int nCmdShow);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(nint hWnd);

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

    private static bool WaitUntil(Func<bool> condition, TimeSpan timeout)
    {
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < timeout)
        {
            if (condition()) return true;
            Thread.Sleep(100);
        }
        return condition();
    }
}
