using System;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using DragonButler.App.M1;
using DragonButler.Core;
using DragonButler.Core.M1;

namespace DragonButler.App;

/// <summary>
/// 「真机」那张卡：盯一个已经在跑的真实进程，读数取自磁盘。
///
/// <para>
/// 从 MainWindow.xaml.cs 抽出来，因为那个文件顶到 20 KB 了。
/// 断言与行为一字未改，只是换了所在文件。
/// </para>
/// </summary>
public partial class MainWindow
{
    /// <summary>
    /// 真机联调那一条：盯的是真实的启动器 / 下载进程，读数取自磁盘。
    /// 整窗只建一次——重建 session 会把已攒下的留痕丢掉。
    /// </summary>
    private RealRunSession? _real;

    private Action? _realRefresh;

    /// <summary>
    /// 真机模式盯谁：启动器进程组（HYP*）与它落盘的目录。
    /// 这两项都要能改——启动器路径将来会变，写死一个路径等于给自己埋一颗雷。
    /// </summary>
    private const string RealRunProcessNames = "HYP,launcher";

    private const string RealRunWatchDirectory = @"C:\Program Files\miHoYo Launcher\games\Genshin Impact Game";

    private void CardRealRun_Click(object sender, RoutedEventArgs e)
    {
        _real ??= new RealRunSession("真机", new NoChannelPushSink(), RealRunThreshold());

        AttachRealTarget(_real);

        UIElement body = RealRunPanel.Build(_real, () =>
        {
            AttachRealTarget(_real, force: true);
            return _real;
        }, out _realRefresh);

        // 每秒一拍的重绘：先退订再订，重复开这张卡也只有一个订阅者。
        _real.Changed -= OnRealChanged;
        _real.Changed += OnRealChanged;

        _manager!.Open(
            "real",
            "真机",
            body,
            "盯的是真实进程：进度读数来自磁盘上真实增长的文件字节，判定到哪一步都是事实。");
    }

    private void OnRealChanged() => _realRefresh?.Invoke();

    /// <summary>
    /// 无进展阈值。默认 30 分钟（产品裁决一）。
    ///
    /// <para>
    /// 联调时可以用 <c>DRAGONBUTLER_REALRUN_THRESHOLD_SECONDS</c> 临时调小——
    /// 否则验证一次「卡住会喊人」要在电脑前坐半小时。这个钩子只影响真机联调那张卡，
    /// 产品路径上的默认值一个字都没变。
    /// </para>
    /// </summary>
    private static TimeSpan RealRunThreshold()
    {
        string? raw = Environment.GetEnvironmentVariable("DRAGONBUTLER_REALRUN_THRESHOLD_SECONDS");
        if (!string.IsNullOrWhiteSpace(raw)
            && double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds)
            && seconds > 0)
        {
            return TimeSpan.FromSeconds(seconds);
        }

        return TimeSpan.FromMinutes(30);
    }

    /// <summary>
    /// 一条龙那张卡用的「卡住」阈值：读设置里那一项（默认 10 分钟）。
    ///
    /// <para>
    /// 与环境变量分开：留 <c>DRAGONBUTLER_REALRUN_THRESHOLD_SECONDS</c> 是给真机卡联调用的，
    /// 它要能秒级触发才测得动；用户面这一项走设置，最小 1 分钟，免得手滑成 0 之后一直在喊。
    /// </para>
    /// </summary>
    private TimeSpan DragonThreshold(ShellSettings settings)
    {
        string? raw = Environment.GetEnvironmentVariable("DRAGONBUTLER_DRAGON_THRESHOLD_SECONDS");
        if (!string.IsNullOrWhiteSpace(raw)
            && double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds)
            && seconds > 0)
        {
            return TimeSpan.FromSeconds(seconds);
        }

        return TimeSpan.FromMinutes(ShellSettings.ClampNoProgressMinutes(settings.NoProgressMinutes));
    }

    /// <summary>
    /// 联调钩子：把「要盯哪个 pid」从环境变量里读出来。
    /// 只在真机联调时设，产品路径上这两个变量永远是空的。
    /// </summary>
    private static bool TryReadPinnedTarget(out int pid, out string? directory)
    {
        pid = 0;
        directory = null;

        string? raw = Environment.GetEnvironmentVariable("DRAGONBUTLER_REALRUN_PID");
        if (string.IsNullOrWhiteSpace(raw) || !int.TryParse(raw, out int parsed) || parsed <= 0) return false;

        string? dirOverride = Environment.GetEnvironmentVariable("DRAGONBUTLER_REALRUN_DIR");
        pid = parsed;
        directory = string.IsNullOrWhiteSpace(dirOverride) ? null : dirOverride;
        return true;
    }

    /// <summary>
    /// 找一次要盯的进程。找不到就如实说找不到——不许假装盯上了。
    ///
    /// <para>
    /// 全部找不到时**不换 session**：换掉会把已经攒下的留痕整份丢掉，
    /// 而用户点「重新找进程盯上」的意图是「再扫一遍」，不是「把账本清了重来」。
    /// </para>
    ///
    /// <paramref name="force"/> 为 true 表示这是用户手动按的按钮：
    /// 一定要真的重扫一遍并回一句话，哪怕最后扫到的还是同一个进程。
    /// 自动路径（开卡时）才走「已经盯着就不动」的短路。
    /// </summary>
    private static void AttachRealTarget(RealRunSession session, bool force = false)
    {
        if (!force && session.WatchedPid != 0 && !session.Supervisor.IsDecided) return;

        // 联调钩子：真机验证时要能指定「盯哪个进程」。
        // 只在设了钩子时生效，产品默认路径不受影响。
        if (TryReadPinnedTarget(out int pinnedPid, out string? pinnedDir))
        {
            bool ok = session.Watch(pinnedPid, pinnedDir, DateTimeOffset.Now);
            session.NoteAttach(ok ? $"重新扫过：盯上 pid {pinnedPid}。" : "重新扫过，但没能盯上它：" + session.StartError);
            return;
        }

        int pid = 0;
        foreach (string name in RealRunProcessNames.Split(','))
        {
            Process? found = Process.GetProcessesByName(name.Trim())
                .Where(p => p.MainWindowHandle != IntPtr.Zero)
                .OrderByDescending(p => p.WorkingSet64)
                .FirstOrDefault();
            if (found != null)
            {
                pid = found.Id;
                break;
            }
        }

        if (pid == 0)
        {
            // 没有窗口的那个（HYPHelper 之类）也可能是干活的那个，退一步按内存挑最大的。
            foreach (string name in RealRunProcessNames.Split(','))
            {
                Process? found = Process.GetProcessesByName(name.Trim())
                    .OrderByDescending(p => p.WorkingSet64)
                    .FirstOrDefault();
                if (found != null)
                {
                    pid = found.Id;
                    break;
                }
            }
        }

        int previous = session.WatchedPid;
        bool wasDecided = session.Supervisor.IsDecided;
        bool attached = session.Watch(pid, RealRunWatchDirectory, DateTimeOffset.Now);
        if (!force) return;

        if (attached && pid != 0 && pid == previous && !wasDecided)
        {
            // 扫到的还是同一个进程，而且这一轮还没定案：判定机被 Watch 重置了，
            // 但留痕是从零开始的——把刚才那句「还是它」说清楚，别让人以为出了新事。
            session.NoteAttach($"重新扫过：还是 pid {pid}，没换。");
            return;
        }

        session.NoteAttach(attached
            ? pid == 0
                ? "重新扫过：启动器现在没在跑，什么都没盯上。等你打开它再点一次。"
                : $"重新扫过：盯上 pid {pid}。"
            : "重新扫过，但没能盯上：" + session.StartError);
    }
}
