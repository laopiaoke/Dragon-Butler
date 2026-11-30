using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace DragonButler.App;

/// <summary>
/// 只给排查用的自检：环境变量 <c>DRAGONBUTLER_DIAG=1</c> 时才跑，正常启动零开销。
///
/// <para>
/// 起因：这台机器上 v2 主窗在屏幕上是纯白，而同一时刻 v1（同为 WPF / net8.0-windows）
/// 渲染正常，UIA 树里 17 个元素坐标全对。所以必须把「视觉树有没有内容」和
/// 「内容有没有出现在屏幕上」分开看：
/// </para>
/// <list type="bullet">
/// <item><see cref="RenderTargetBitmap"/> 走的是 WPF 自己的渲染管线，不经过 DWM 交换链。
/// 它出图有内容 → XAML 没问题，问题在呈现层。</item>
/// <item>它也白 → 视觉树本身就空，去看布局与资源。</item>
/// </list>
/// </summary>
internal static class UiDiagnostics
{
    private const string FlagName = "DRAGONBUTLER_DIAG";

    internal static bool Enabled =>
        Environment.GetEnvironmentVariable(FlagName) is "1" or "true";

    /// <summary>
    /// 首帧之后再取图，否则量到的是空白布局。用 <see cref="DispatcherPriority.ApplicationIdle"/>
    /// 而不是 Loaded：Loaded 时第一次 Arrange 未必完成。
    /// </summary>
    internal static void DumpAfterFirstFrame(Window window)
    {
        if (!Enabled) return;

        window.Dispatcher.BeginInvoke(
            DispatcherPriority.ApplicationIdle,
            new Action(() =>
            {
                try
                {
                    Dump(window);
                }
                catch (Exception ex)
                {
                    Log("[diag] 自检本身失败：" + ex);
                }
            }));
    }

    private static void Dump(Window window)
    {
        int tier = RenderCapability.Tier >> 16;
        Log($"[diag] Tier={tier} RenderMode={RenderOptions.ProcessRenderMode}"
            + $" Actual={window.ActualWidth:F0}x{window.ActualHeight:F0}"
            + $" Left/Top={window.Left:F0},{window.Top:F0}"
            + $" Content={window.Content?.GetType().Name ?? "null"}");

        if (window.Content is DependencyObject root)
        {
            Log($"[diag] 视觉子节点数={VisualTreeHelper.GetChildrenCount(root)}");
        }

        string dir = Path.Combine(Path.GetTempPath(), "dragon-butler-v2");
        Directory.CreateDirectory(dir);

        int w = (int)Math.Ceiling(window.ActualWidth);
        int h = (int)Math.Ceiling(window.ActualHeight);
        if (w <= 0 || h <= 0)
        {
            Log("[diag] 窗口尺寸为 0，跳过取图");
            return;
        }

        var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(window);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(rtb));

        string path = Path.Combine(dir, "diag-self.png");
        using (FileStream fs = File.Create(path))
        {
            encoder.Save(fs);
        }

        Log($"[diag] 自渲染 {w}x{h} → {path}（{new FileInfo(path).Length} B）");
    }

    /// <summary>
    /// 只在 <c>DRAGONBUTLER_DIAG=1</c> 时落一行轨迹。
    ///
    /// <para>
    /// 给「窗口该动却没动」这类问题用：拖一次没有副作用，光看界面分不出是
    /// 事件没到、分支没进、还是进去了算出来位移是 0。日志里三样都有。
    /// </para>
    /// </summary>
    internal static void Trace(string line)
    {
        if (!Enabled) return;
        Log("[trace] " + line);
    }
    private static void Log(string line)
    {
        Console.WriteLine(line);
        try
        {
            File.AppendAllText(
                Path.Combine(Path.GetTempPath(), "dragon-butler-v2-diag.log"),
                line + Environment.NewLine);
        }
        catch
        {
            // 自检写不了日志不该影响 App 本身。
        }
    }
}
