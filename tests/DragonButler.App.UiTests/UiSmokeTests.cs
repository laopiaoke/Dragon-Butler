using System.Diagnostics;
using System.IO;
using System.Threading;
using DragonButler.Core;
using FlaUI.Core.AutomationElements;
using FlaUI.UIA3;
using Xunit;

namespace DragonButler.App.UiTests;

/// <summary>
/// v2 冒烟测试：真启动 App，点开「关于」看说明文字与版本号，退出，断言进程干净结束。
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
/// <para>
/// v2 / UI01 起，启动器只负责开窗，说明文字住在「关于」窗里；
/// v2 / UI01b 起那段文字改成「功能说明 + 当前状态 + 版本号」，不再是标语，
/// 所以断言认的是控件在不在、版本号格式对不对，不绑具体措辞。
/// </para>
/// </summary>
/// </summary>
[Collection(ShellCollection.Name)]
public sealed partial class UiSmokeTests
{
    /// <summary>
    /// 关窗到进程退出的宽限。WPF 关最后一个窗后消息循环收尾通常在几十毫秒内，
    /// 给 15 秒是因为 CI 机上第一次 JIT 之后可能更慢，超时才算真残留。
    /// </summary>
    private static readonly TimeSpan ExitTimeout = TimeSpan.FromSeconds(15);

    /// <summary>
    /// 启动器上用来关掉整个程序的那个按钮。
    /// UI01 之前主窗自己有个「关闭」，现在主窗是长条，退出走它底部的退出项。
    /// </summary>
    private const string ExitButtonId = "Launcher_ExitButton";

    [Fact]
    public void 真启动_点开关于_看到说明与版本_退出后进程结束()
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
        try
        {
            // 1) 窗口真的出现了。等的是主窗句柄，不是「进程起来了」——
            //    后者在 WPF 里早于窗口创建，那时 UIA 什么都看不到。
            nint handle = WaitForMainWindow(process, TimeSpan.FromSeconds(30));
            Assert.NotEqual(0, handle);

            Window window = automation.FromHandle(handle).AsWindow();
            Assert.False(window.IsOffscreen, "主窗出现了但判定为不可见（IsOffscreen=true）");

            // 句柄那扇窗可能还没装内容，卡片在另一扇里。真正装着卡片的那扇才是启动器。
            Window? withCards = WaitUntil(
                () => window.FindFirstDescendant(cf => cf.ByAutomationId("Launcher_Card_About")) is null
                    ? null
                    : window,
                TimeSpan.FromSeconds(60));
            if (withCards is null)
            {
                withCards = WaitForWindowContaining(automation, process.Id, "Launcher_Card_About", TimeSpan.FromSeconds(20));
            }

            Assert.True(withCards is not null, "启动器把窗口交出来了，但卡片一直没进 UIA 树" + DescribeWindows(automation, process.Id));
            window = withCards!;



            // 2) 点开「关于」，说明文字与版本号在那一扇窗里
            Find(window, "Launcher_Card_About").AsButton().Invoke();

            // v2 / UI01b：关于页改成「功能说明 + 当前状态 + 版本号」，不再是一句标语。
            // 断言只认「这两样都在」，不绑具体措辞——文案会随版本改，控件在不在不会。
            AutomationElement state = Find(automation, process.Id, "关于", "About_StateText");
            Assert.False(string.IsNullOrWhiteSpace(state.Name), "关于页的当前状态那一行是空的");

            AutomationElement ver = Find(automation, process.Id, "关于", "About_VersionText");
            Assert.Matches(@"^v\d+\.\d+", ver.Name);

            // 3) 真截图（带窗口镶边与任务栏）
            CaptureScreen(Path.Combine(shotDir, "m0-main.png"), handle);

            // 4) 从启动器退出
            Find(window, ExitButtonId).AsButton().Invoke();

            // 5) 进程退出，且退出码为 0（不留后台壳、不靠 Kill）。
            bool exited = WaitUntil(() => process.HasExited, ExitTimeout);
            Assert.True(exited, $"点了退出后进程 {process.Id} 仍在运行（超时 {ExitTimeout.TotalSeconds:F0} 秒）");
            Assert.Equal(0, process.ExitCode);

            // 6) 进程没了，窗口句柄也就随之失效——再确认一次没有被谁兜住
            bool handleGone = WaitUntil(() => !IsWindowHandleAlive(handle), TimeSpan.FromSeconds(5));
            Assert.True(handleGone, "进程退出了，但窗口句柄仍然有效");
        }
        finally
        {
            // 断言失败时别把窗口留在屏幕上影响后续用例与截图
            TryClose(process.Id, automation);
        }
    }

    /// <summary>
    /// 在一个窗口里按 AutomationId 找元素。
    ///
    /// <para>
    /// 等 20 秒，不是 6 秒。原来给 6 秒，单跑这一条永远绿——冷启动的机器上 UIA 一秒内就答了。
    /// 但闸门里是「先跑完 27 组探针再跑这条」，那时 UIA 的响应慢一个量级，
    /// 6 秒刚好卡在边界上，于是出现了「本地绿、闸门红」的假红。
    /// 放宽到 20 秒只是把边界移开，不改变任何判据：真找不到，20 秒后照样红。
    /// </para>
    /// <para>
    /// 只查一次不够：WPF 的 UIA 树是懒构建的，刚 Show 出来时问它子元素常常是空的。
    /// </para>
    /// </summary>
    private static AutomationElement Find(Window window, string automationId)
    {
        AutomationElement? found = null;
        WaitUntil(
            () =>
            {
                found = window.FindFirstDescendant(cf => cf.ByAutomationId(automationId));
                return found is not null;
            },
            TimeSpan.FromSeconds(20));

        Assert.True(found is not null, $"{window.Title} 里找不到 {automationId}");
        return found!;
    }

    /// <summary>
    /// 在这个 App 进程的顶层窗里，按窗口标题找到某一扇，再在它里面按 AutomationId 找元素。
    /// 功能窗是后开的，所以要等它出现、等它的树建好。
    ///
    /// <para>
    /// 窗口本身等 20 秒（原来是 10 秒）：闸门里 UIA 慢一个量级，
    /// 「点了关于卡却没等到窗口」同样会变成假红。
    /// </para>
    /// </summary>
    private static AutomationElement Find(UIA3Automation automation, int processId, string title, string automationId)
    {
        Window? window = null;
        bool appeared = WaitUntil(
            () =>
            {
                foreach (AutomationElement child in automation.GetDesktop().FindAllChildren())
                {
                    if (child.Properties.ProcessId.ValueOrDefault != processId) continue;
                    if (child.Name != title) continue;
                    window = child.AsWindow();
                    return true;
                }

                return false;
            },
            TimeSpan.FromSeconds(20));

        Assert.True(appeared && window is not null, $"没等到「{title}」这扇窗");
        return Find(window!, automationId);
    }

    /// <summary>
    /// 断言失败时收拾现场：先按正常路径点退出，退不掉再杀。
    /// 留在屏幕上的窗口会让下一条用例拿错前台窗。
    /// </summary>
    private static void TryClose(int processId, UIA3Automation automation)
    {
        try
        {
            if (Process.GetProcessById(processId) is not { } process) return;

            foreach (AutomationElement child in automation.GetDesktop().FindAllChildren())
            {
                if (child.Properties.ProcessId.ValueOrDefault != processId) continue;
                if (child.Name != "一条龙管家") continue;

                AutomationElement? exit = child.FindFirstDescendant(cf => cf.ByAutomationId(ExitButtonId));
                exit?.AsButton().Invoke();
                break;
            }

            if (!process.WaitForExit(3000)) process.Kill(entireProcessTree: true);
        }
        catch (ArgumentException)
        {
            // 进程已经没了，这正是我们想要的
        }
        catch (InvalidOperationException)
        {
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
    /// 等这个进程的某扇顶层窗口里出现指定的 AutomationId。
    ///
    /// <para>
    /// 不能只盯 <see cref="Process.MainWindowHandle"/>：程序刚起、窗口还在建的时候，
    /// 那个句柄可能指向一扇还没装内容的窗，在那扇窗里找卡片永远找不到。整套用例
    /// 连着跑时 UI 线程被上一个用例拖慢，这个时间差会被放大——单跑三次都过、
    /// 整套偶尔红就是这个原因。这里每一轮按 pid 重新列顶层窗口，任一一扇里找到就算。
    /// </para>
    /// </summary>
    private static Window? WaitForWindowContaining(
        UIA3Automation automation, int processId, string automationId, TimeSpan timeout)
    {
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < timeout)
        {
            foreach (AutomationElement top in automation.GetDesktop().FindAllChildren())
            {
                int owner;
                try { owner = top.Properties.ProcessId.ValueOrDefault; }
                catch (Exception) { continue; }
                if (owner != processId) continue;
                if (top.FindFirstDescendant(cf => cf.ByAutomationId(automationId)) is null) continue;
                nint hwnd = top.Properties.NativeWindowHandle.ValueOrDefault;
                if (hwnd == 0) continue;
                Window? lib = automation.FromHandle(hwnd).AsWindow();
                if (lib is not null) return lib;
            }
            Thread.Sleep(150);
        }
        return null;
    }

    private static AutomationElement? WaitForAnyWindowChild(
        UIA3Automation automation, int processId, string automationId, TimeSpan timeout)
    {
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < timeout)
        {
            foreach (AutomationElement top in automation.GetDesktop().FindAllChildren())
            {
                int owner;
                try { owner = top.Properties.ProcessId.ValueOrDefault; }
                catch (Exception) { continue; }
                if (owner != processId) continue;

                AutomationElement? hit = top.FindFirstDescendant(cf => cf.ByAutomationId(automationId));
                if (hit is not null) return hit;
            }

            Thread.Sleep(150);
        }

        return null;
    }

    /// <summary>轮询到返回非 null 为止。</summary>
    private static T? WaitUntil<T>(Func<T?> probe, TimeSpan timeout) where T : class
    {
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < timeout)
        {
            T? hit = probe();
            if (hit is not null) return hit;
            Thread.Sleep(100);
        }

        return probe();
    }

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

    /// <summary>
    /// 断言失败时把「这个进程有哪些顶层窗、里面有多少子元素」写进消息，
    /// 免得下次再红的时候还得靠猜。
    /// </summary>
    private static string DescribeWindows(UIA3Automation automation, int processId)
    {
        var sb = new System.Text.StringBuilder();
        try
        {
            foreach (AutomationElement top in automation.GetDesktop().FindAllChildren())
            {
                int owner;
                try { owner = top.Properties.ProcessId.ValueOrDefault; }
                catch (Exception) { continue; }
                if (owner != processId) continue;
                int kids = top.FindAllDescendants().Length;
                sb.Append($"\\n  · 「{top.Properties.Name.ValueOrDefault}」 子元素 {kids} 个");
            }
        }
        catch (Exception ex)
        {
            sb.Append("\\n  （列窗口时出错：" + ex.GetType().Name + " " + ex.Message + "）");
        }

        return sb.Length == 0 ? "\\n  （这个进程一扇顶层窗都没有）" : sb.ToString();
    }
}
