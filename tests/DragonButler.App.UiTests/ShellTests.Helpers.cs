using System.Diagnostics;
using System.IO;
using System.Threading;
using DragonButler.Core;
using FlaUI.Core.AutomationElements;
using FlaUI.UIA3;
using Xunit;

namespace DragonButler.App.UiTests;

/// <summary>
/// ShellTests 的启动器与 UIA 小工具（拆出来是因为主文件顶到 20 KB 了）。
/// 同一个 partial 类，断言与工具方法都还是原来那一份。
/// </summary>
public sealed partial class ShellTests
{
    // ===== 下面是这组测试自己的启动器与 UIA 小工具 =====

    /// <summary>
    /// 一条真启动的 App：进程 + UIA + 它用的临时 settings 路径。
    /// 实现 <see cref="IDisposable"/>，测试失败时也会把进程收干净。
    /// </summary>
    private sealed class Shell : IDisposable
    {
        private readonly Process _process;
        private readonly UIA3Automation _automation;

        internal Shell(Process process, UIA3Automation automation, string settingsPath, Window launcher)
        {
            _process = process;
            _automation = automation;
            SettingsPath = settingsPath;
            Launcher = launcher;
        }

        internal Process Process => _process;
        internal string SettingsPath { get; }
        internal Window Launcher { get; }

        internal static Shell Launch(LauncherMode mode = LauncherMode.Efficiency, int attempt = 1)
        {
            string settingsPath = Path.Combine(
                Path.GetTempPath(),
                "dragon-butler-v2",
                "shell-test-" + Guid.NewGuid().ToString("N")[..8] + ".json");
            Directory.CreateDirectory(Path.GetDirectoryName(settingsPath)!);

            // v2 / E1：这里原来还写一个 FollowLauncher 字段。那个开关是「假模式」的来源——
            // 效率模式下把它关掉，拖动就不跟了，和经典模式一模一样。开关已从设置里删掉，
            // 现在「效率模式 = 贴着走」是定义，测试只决定模式。
            var store = new ShellSettingsStore(settingsPath);
            store.Save(new ShellSettings { Mode = mode });

            var psi = new ProcessStartInfo(LocateAppExe())
            {
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(LocateAppExe())!,
            };
            psi.Environment[ShellSettingsStore.PathVariable] = settingsPath;

            // 测试不碰真实注册表：否则跑完一轮，这台机器下次开机就会自己弹出管家。
            psi.Environment["DRAGONBUTLER_AUTOSTART_OFF"] = "1";

            var process = Process.Start(psi)!;
            var automation = new UIA3Automation();

            nint handle = WaitForMainWindow(process, LaunchTimeout);
            if (handle == 0)
            {
                TryKill(process);
                automation.Dispose();
                throw new InvalidOperationException("DragonButler.App 没有出现主窗口");
            }

            var launcher = automation.FromHandle(handle).AsWindow();

            // 等到卡片真的进了 UIA 树才算启动完成。窗口句柄出现得比内容早，
            // 这段时间里问子树会拿到空的；连续跑多条时 UIA 响应还会更慢。
            // 等不到就重来一次：这是环境抖，不是被测行为。
            //
            // 拿到的是「真正装着卡片的那扇窗」，不是 MainWindowHandle 挑的那扇：
            // 程序刚起时那个句柄可能指向一扇还没装内容的窗，后面拿它查控件会一直找不到。
            Window? ready = WaitForWindowContaining(automation, process.Id, "Launcher_Card_Demo", TimeSpan.FromSeconds(25));
            if (ready is null)
            {
                TryKill(process);
                automation.Dispose();
                // 5 次而不是 3 次：这台机器同时开着 IDE 和浏览器时，UIA 建树会慢到
                // 一次 25 秒都等不到。判据没变，只把重试次数放宽。
                if (attempt >= 5) throw new InvalidOperationException("启动器连续 5 次没有把卡片交给 UIA");
                return Launch(mode, attempt + 1);
            }

            Thread.Sleep(Settle);
            return new Shell(process, automation, settingsPath, ready);
        }

        /// <summary>
        /// 这个进程所有的顶层窗。包括启动器，也包括每一扇功能窗。
        ///
        /// <para>
        /// 效率模式下窗口标题会随内容变（演示 → 设置 → 关于），
        /// 所以断言「窗口数」不能按标题数，只能按<b>进程的所有顶层窗</b>数。
        /// </para>
        /// </summary>
        internal int CountAppWindows()
        {
            int count = 0;
            foreach (AutomationElement child in _automation.GetDesktop().FindAllChildren())
            {
                if (child.Properties.ProcessId.ValueOrDefault != _process.Id) continue;
                count++;
            }

            return count;
        }

        /// <summary>功能窗数量 = 所有顶层窗 − 启动器。</summary>
        internal int CountFeatureWindows() => Math.Max(0, CountAppWindows() - 1);

        /// <summary>
        /// 唯一那扇功能窗。效率模式下它的标题会变，所以按「不是启动器」来找，
        /// 而不是按标题。
        /// </summary>
        internal Window? SingleFeatureWindow()
        {
            foreach (AutomationElement child in _automation.GetDesktop().FindAllChildren())
            {
                if (child.Properties.ProcessId.ValueOrDefault != _process.Id) continue;
                if (child.Name == LauncherTitle) continue;
                return child.AsWindow();
            }

            return null;
        }

        internal bool WaitForFeatureWindow(int total)
            => WaitUntil(() => CountFeatureWindows() >= total, TimeSpan.FromSeconds(20));

        /// <summary>
        /// 挪启动器。真实拖动走 WindowChrome 的拖动循环，UI 测试里模拟不出来，
        /// 这里直接改窗口位置——<c>LocationChanged</c> 一样会触发，跟随逻辑照跑。
        /// </summary>
        internal void MoveLauncherBy(int dx, int dy)
        {
            var rect = Launcher.BoundingRectangle;
            nint handle = (nint)Launcher.Properties.NativeWindowHandle.Value;
            NativeMethods.SetWindowPos(
                handle,
                nint.Zero,
                (int)rect.Left + dx,
                (int)rect.Top + dy,
                0,
                0,
                NativeMethods.SwpNoSize | NativeMethods.SwpNoZOrder);
        }

        /// <summary>
        /// 直接挪那扇功能窗，模拟「用户把它拖走了」。
        ///
        /// <para>
        /// 走 <c>SetWindowPos</c> 而不是模拟鼠标拖动：真拖动是系统的同步循环，
        /// UIA 脚本驱动不了；而这里要验的是「挪了之后程序怎么反应」，
        /// 位置变更事件<b>一样会触发</b>，被验的那条逻辑照跑。
        /// </para>
        /// <para>
        /// 效率模式下它不该动成——所以这条同时是「拖不动」的验证手段；
        /// 经典模式下它就该老老实实待在挪到的位置。
        /// </para>
        /// </summary>
        internal void MoveFeatureBy(int dx, int dy)
        {
            Window? window = SingleFeatureWindow();
            if (window == null) return;

            var rect = window.BoundingRectangle;
            nint handle = (nint)window.Properties.NativeWindowHandle.Value;
            NativeMethods.SetWindowPos(
                handle,
                nint.Zero,
                (int)rect.Left + dx,
                (int)rect.Top + dy,
                0,
                0,
                NativeMethods.SwpNoSize | NativeMethods.SwpNoZOrder);
        }

        public void Dispose()
        {
            TryKill(_process);
            _automation.Dispose();
            try
            {
                if (File.Exists(SettingsPath)) File.Delete(SettingsPath);
            }
            catch (IOException)
            {
                // 临时文件删不掉不影响测试结论。
            }
        }
    }

    private static void Click(Window window, string automationId)
    {
        AutomationElement element = Find(window, automationId);

        if (element.Patterns.Invoke.IsSupported)
        {
            element.Patterns.Invoke.Pattern.Invoke();
        }
        else if (element.Patterns.Toggle.IsSupported)
        {
            element.Patterns.Toggle.Pattern.Toggle();
        }
        else
        {
            element.Click();
        }
    }

    /// <summary>
    /// 单选按钮走 SelectionItemPattern：<c>Invoke</c> 在 RadioButton 上不一定支持，
    /// 直接 <c>Click()</c> 又会要求元素真的在屏幕上露出（被遮住就点空）。
    /// </summary>
    private static void Select(Window window, string automationId)
    {
        Find(window, automationId).Patterns.SelectionItem.Pattern.Select();
    }

    /// <summary>
    /// 找一个后代元素，最多等 6 秒。
    ///
    /// <para>
    /// 不能只查一次：WPF 的 UIA 树是懒构建的，窗口刚 Show 出来时问它子元素，
    /// 经常拿空——手动跑不出问题，是因为人手点之前那几百毫秒已经把树建好了。
    /// </para>
    /// <para>
    /// 找不到就把整棵树打出来。只报「找不到 X」的话，下一个人还得再猜一遍是
    /// id 写错、还是根本没渲染、还是查早了。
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
            TimeSpan.FromSeconds(12));

        if (found is null)
        {
            var tree = new System.Text.StringBuilder();
            foreach (AutomationElement element in window.FindAllDescendants())
            {
                tree.Append("\n  ")
                    .Append(element.ControlType)
                    .Append(" id=")
                    .Append(element.Properties.AutomationId.ValueOrDefault)
                    .Append(" name=")
                    .Append(element.Name);
            }

            Assert.Fail($"{window.Title} 里找不到 {automationId}。当前树：{tree}");
        }

        return found!;
    }

    /// <summary>
    /// 查一个<b>可能不该存在</b>的元素：找不到就返回 null，不刷整棵树、也不失败。
    ///
    /// <para>
    /// 「这个控件现在应该藏着」这类断言必须用它。用 <see cref="Find"/> 的话，
    /// 元素不存在会直接 Assert.Fail，断言永远绿不了——判据看着像在守，实际什么也没验。
    /// </para>
    /// </summary>
    private static AutomationElement? FindOrNull(Window window, string automationId)
    {
        AutomationElement? found = null;
        WaitUntil(
            () =>
            {
                // Collapsed 的元素不在 UIA 树里，一次查询就够；等一小会儿只是防渲染慢。
                found = window.FindFirstDescendant(cf => cf.ByAutomationId(automationId));
                return found is not null;
            },
            TimeSpan.FromMilliseconds(400));

        return found;
    }

    private static nint WaitForMainWindow(Process process, TimeSpan timeout)
    {
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < timeout)
        {
            process.Refresh();
            if (process.MainWindowHandle != 0) return process.MainWindowHandle;
            if (process.HasExited) return 0;
            Thread.Sleep(150);
        }

        return 0;
    }

    /// <summary>
    /// 等这个进程里出现装着指定 AutomationId 的那扇顶层窗，并把那扇窗返回。
    ///
    /// <para>
    /// 为什么不能直接拿 <see cref="Process.MainWindowHandle"/> 当启动器：那个句柄
    /// 由 Windows 挑，程序刚起、窗口还在建的时候它可能指向一扇还没装内容的窗。
    /// 之前只在那里等卡片，等不到就重试整条用例，整套串行跑时抖得厉害。
    /// 这里每一轮按 pid 重新列顶层窗口，谁里面有卡片就返回谁——调用方拿到的
    /// 一定是一扇真能查到控件的窗。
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

    /// <summary>
    /// 等某个进程的活动窗口里出现指定的 AutomationId。
    ///
    /// <para>
    /// 不能只盯 <see cref="Process.MainWindowHandle"/>：那一个值是 Windows 挑出来的
    /// 「主窗」，程序刚起、窗口还在建的时候它可能指向一扇还没装内容的窗，而
    /// <c>FindFirstDescendant</c> 在那扇窗里永远找不到卡片。整套用例连着跑时
    /// UI 线程被上一个用例拖慢，这个时间差就被放大——单跑三次都过、整套偶尔红，
    /// 就是这么来的。这里改成每一轮都按 pid 重新列顶层窗口，任一一扇里找到就算。
    /// </para>
    /// <para>
    /// FlaUI 的 <c>AutomationElement</c> 不是 System.Windows.Automation 那个同名类型，
    /// 走 <c>automation.GetDesktop().FindAllChildren()</c>，所以这套辅助要显式传一个 automation。
    /// </para>
    /// </summary>
    private static AutomationElement? WaitForAnyWindowChild(UIA3Automation automation, int processId, string automationId, TimeSpan timeout)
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

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
            // 已经退了。
        }
    }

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

        throw new FileNotFoundException("找不到 DragonButler.App.exe，先构建 src/DragonButler.App");
    }

    private static class NativeMethods
    {
        internal const uint SwpNoSize = 0x0001;
        internal const uint SwpNoZOrder = 0x0004;

        [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
        internal static extern bool SetWindowPos(
            nint hWnd,
            nint hWndInsertAfter,
            int x,
            int y,
            int cx,
            int cy,
            uint uFlags);
    }
}
