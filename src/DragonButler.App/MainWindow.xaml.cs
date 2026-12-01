using System;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using DragonButler.App.M1;
using DragonButler.Core;
using DragonButler.Core.M1;

namespace DragonButler.App;

/// <summary>
/// v2 / UI01 的启动器。窄长条，点卡片开功能窗，底部切模式与退出。
///
/// <para>
/// M0 留下的机制在这里继承：<see cref="FitToWorkArea"/> 让窄屏不越界。
/// 卡片上没有必须单行显示的文字——关于页按正常 WPF 规则换行，
/// 所以早年那套「逐级缩字号保单行」的做法已经不需要了。
/// </para>
/// </summary>
public partial class MainWindow : Window
{
    private readonly ShellSettingsStore _store;
    private WindowManager? _manager;

    public MainWindow()
    {
        InitializeComponent();

        _store = new ShellSettingsStore(ShellSettingsStore.ResolvePath());
        ShellSettings settings = _store.Load();

        // 复选框与单选按钮的初始态必须与读回来的设置一致，
        // 否则「重启后记得上次的选择」只是 UI 上看起来记得。
        ModeEfficiency.IsChecked = settings.Mode == LauncherMode.Efficiency;
        ModeClassic.IsChecked = settings.Mode == LauncherMode.Classic;

        _manager = new WindowManager(this, _store, settings);

        FitToWorkArea();

        ApplyDiagnosticSizeOverride();
        UiDiagnostics.DumpAfterFirstFrame(this);
    }

    /// <summary>
    /// 只给排查用的尺寸覆盖：<c>DRAGONBUTLER_DIAG_SIZE=WxH</c>。
    ///
    /// <para>
    /// 存在的理由：白屏只在这台机器的这个窗口尺寸上出现，要逐档排除
    /// 「是尺寸触发的呈现问题」还是「XAML 本身的问题」，改一次 XAML 重编一次太慢。
    /// 非诊断模式下这个方法直接返回，产品行为不受影响。
    /// </para>
    /// </summary>
    private void ApplyDiagnosticSizeOverride()
    {
        if (!UiDiagnostics.Enabled) return;

        string? spec = Environment.GetEnvironmentVariable("DRAGONBUTLER_DIAG_SIZE");
        if (string.IsNullOrWhiteSpace(spec)) return;

        string[] parts = spec.Split('x', 'X');
        if (parts.Length != 2) return;
        if (!double.TryParse(parts[0], out double w) || !double.TryParse(parts[1], out double h)) return;
        if (w < 100 || h < 100) return;

        MinWidth = 0;
        MinHeight = 0;
        Width = w;
        Height = h;
    }

    /// <summary>给测试与后续任务读的窗口管理器。</summary>
    public WindowManager Manager => _manager!;

    /// <summary>
    /// 把窗口收进当前工作区。M0 的同名方法在这里沿用，只是窗口从
    /// 880×440 变成了 320×672 的长条：越界的风险从「太宽」变成「太高」
    /// （800×600 时 672 DIP 已经快顶满，任务栏一压就出界）。
    /// </summary>
    private void FitToWorkArea()
    {
        const double Margin = 16;

        Rect work = SystemParameters.WorkArea;
        double workW = work.Width - Margin * 2;
        double workH = work.Height - Margin * 2;
        if (workW <= 0 || workH <= 0) return;

        if (Width > workW) Width = workW;
        if (Height > workH) Height = workH;

        // 下限跟着降，否则缩到 752 又被 MinWidth 顶回去，成了空操作。
        if (MinWidth > Width) MinWidth = Width;
        if (MinHeight > Height) MinHeight = Height;

        // 长条靠左站：QQ 的长条也从屏幕左侧起。夹进工作区，别贴到任务栏上。
        Left = Math.Max(work.Left + Margin, work.Left + Margin);
        Top = Math.Max(work.Top + Margin, work.Top + (work.Height - Height) / 2);
    }

    /// <summary>
    /// 「一条龙」这张卡：真的把 BetterGI 开起来跑一趟。
    ///
    /// <para>
    /// v1.47 之前这里挂的是 <see cref="DemoRun"/>——虚拟时钟推着走、崩溃靠按钮模拟。
    /// M1R 把它换成真实进程之后，演示那套留着只会让人以为程序在演，所以这张卡直接走真机；
    /// 想看判定机对三种故障的处置，下面的「真机」卡可以盯任何真实进程。
    /// </para>
    /// </summary>
    private void CardDragon_Click(object sender, RoutedEventArgs e)
    {
        _bgi ??= new BgiRunSession("一条龙", new NoChannelPushSink(), RealRunThreshold());

        UIElement body = BgiRunPanel.Build(
            _bgi,
            () => BgiRunPlan.For(DragonConfig.Executable, DragonConfig.ConfigName, DateTimeOffset.Now),
            () =>
            {
                DateTimeOffset now = DateTimeOffset.Now;
                BgiRunPlan plan = BgiRunPlan.For(DragonConfig.Executable, DragonConfig.ConfigName, now);
                _bgi.StartWith(plan, now);
                return _bgi;
            },
            () => _bgi.Stop("用户点了停下"),
            out _bgiRefresh);

        _bgi.Changed -= OnBgiChanged;
        _bgi.Changed += OnBgiChanged;

        _manager!.Open(
            "dragon",
            "一条龙",
            body,
            "真的把 BetterGI 开起来跑这条配置。认日志里那一行「一条龙和配置组任务结束」为跑完。");
    }

    private void OnBgiChanged() => _bgiRefresh?.Invoke();

    /// <summary>一条龙真跑的运行对象。整窗生命周期内只建一次，切卡回来还留着上一趟的记录。</summary>
    private BgiRunSession? _bgi;

    /// <summary>当前那条一条龙面板的刷新回调。窗口重建时会换成新的。</summary>
    private Action? _bgiRefresh;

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

    private void CardDemo_Click(object sender, RoutedEventArgs e)
        => _manager!.Open(
            "demo",
            "演示",
            DemoBody(),
            "功能窗口骨架，内容待后续任务填充。");

    private void CardSettings_Click(object sender, RoutedEventArgs e)
        => _manager!.Open(
            "settings",
            "设置",
            SettingsBody(),
            "本任务只有一项：移动主窗时功能窗跟随。");

    private void CardAbout_Click(object sender, RoutedEventArgs e)
        => _manager!.Open(
            "about",
            "关于",
            AboutBody(),
            "v2 / UI01 骨架。业务功能从 M1 开始。");
    /// <summary>
    /// 演示窗的正文：一句说明 + 一个按钮。按钮存在的意义是证明
    /// 「卡片 → 窗口 → 交互」这条链路真的通着，不是一个静态截图。
    /// </summary>
    private static UIElement DemoBody()
    {
        var panel = new StackPanel();

        panel.Children.Add(new TextBlock
        {
            Text = "功能窗口骨架，内容待后续任务填充",
            Style = (Style)Application.Current.FindResource("FeatureWindowText"),
            FontSize = 13,
            LineHeight = 22,
        });

        var button = new Button
        {
            Content = "点我一下",
            Width = 96,
            Height = 30,
            Margin = new Thickness(0, 14, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left,
            Style = (Style)Application.Current.FindResource("GhostBarButton"),
        };
        System.Windows.Automation.AutomationProperties.SetAutomationId(button, "Feature_DemoButton");
        System.Windows.Automation.AutomationProperties.SetName(button, "点我一下");
        button.Click += (_, _) => MessageBox.Show(
            "这条链路是通的：卡片 → 窗口 → 按钮。",
            "演示",
            MessageBoxButton.OK,
            MessageBoxImage.Information);

        panel.Children.Add(button);
        return panel;
    }

    /// <summary>
    /// 设置窗：本任务唯一一项真设置。开关直接改管理器里的值并落盘，
    /// 没有「保存」按钮——一个开关的窗再放个保存按钮，用户会怀疑它没保存。
    /// </summary>
    private UIElement SettingsBody()
    {
        var panel = new StackPanel();

        panel.Children.Add(new TextBlock
        {
            Text = "窗口摆法",
            Style = (Style)Application.Current.FindResource("FeatureWindowText"),
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
        });

        panel.Children.Add(new TextBlock
        {
            Text = "效率模式下，功能窗贴在启动器右侧；经典模式下各窗独立摆放。"
                 + "在启动器底部切换，这里只放跟随开关。",
            Style = (Style)Application.Current.FindResource("FeatureWindowText"),
            FontSize = 11,
            LineHeight = 19,
            Margin = new Thickness(0, 6, 0, 0),
            Foreground = new System.Windows.Media.SolidColorBrush(
                System.Windows.Media.Color.FromRgb(0x8A, 0x8F, 0x99)),
        });

        var follow = new CheckBox
        {
            Content = "移动主窗时功能窗跟随",
            IsChecked = _manager!.FollowLauncher,
            Margin = new Thickness(0, 16, 0, 0),
            FontSize = 12,
            Foreground = new System.Windows.Media.SolidColorBrush(
                System.Windows.Media.Color.FromRgb(0xE8, 0xED, 0xF4)),
        };
        System.Windows.Automation.AutomationProperties.SetAutomationId(follow, "Settings_FollowToggle");
        System.Windows.Automation.AutomationProperties.SetName(follow, "移动主窗时功能窗跟随");
        follow.Checked += (_, _) => _manager!.FollowLauncher = true;
        follow.Unchecked += (_, _) => _manager!.FollowLauncher = false;

        panel.Children.Add(follow);

        panel.Children.Add(new TextBlock
        {
            Text = "关掉之后，拖动启动器不会再带动已经打开的窗口——和 QQ 一样，"
                 + "长条与窗口只是视觉上挨着。",
            Style = (Style)Application.Current.FindResource("FeatureWindowText"),
            FontSize = 11,
            LineHeight = 18,
            Margin = new Thickness(0, 8, 0, 0),
            Foreground = new System.Windows.Media.SolidColorBrush(
                System.Windows.Media.Color.FromRgb(0x6E, 0x74, 0x7E)),
        });

        return panel;
    }

    /// <summary>
    /// 关于窗：写清这是什么、现在做到哪一步、版本号。
    ///
    /// <para>
    /// 这里不再放任何仪式性文案。用户点「关于」是想确认两件事——
    /// 这软件是干什么的、我这版到什么程度了，一行一句回答就够。
    /// 文字按正常 WPF 排版换行，不做「必须单行」之类的强约束。
    /// </para>
    /// </summary>
    private static UIElement AboutBody()
    {
        var panel = new StackPanel();

        panel.Children.Add(new TextBlock
        {
            Text = "Dragon-Butler 一条龙管家",
            Style = (Style)Application.Current.FindResource("FeatureWindowText"),
            FontSize = 16,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
        });

        panel.Children.Add(new TextBlock
        {
            Text = "替你在挂机软件里按下「开始」，盯着它跑完，跑完按你说的关机、睡眠或者叫你一声。"
                 + "托管、定时、失败推送都在这一个程序里，不需要另装服务端。",
            Style = (Style)Application.Current.FindResource("FeatureWindowText"),
            FontSize = 12,
            LineHeight = 20,
            Margin = new Thickness(0, 10, 0, 0),
            TextWrapping = TextWrapping.Wrap,
        });

        var state = new TextBlock
        {
            Text = "当前状态：骨架阶段，窗口与卡片已经能跑；一条龙、规则、推送等功能从 M1 起逐个接上。",
            Style = (Style)Application.Current.FindResource("FeatureWindowText"),
            FontSize = 12,
            LineHeight = 20,
            Margin = new Thickness(0, 14, 0, 0),
            TextWrapping = TextWrapping.Wrap,
        };
        System.Windows.Automation.AutomationProperties.SetAutomationId(state, "About_StateText");
        panel.Children.Add(state);

        var version = new TextBlock
        {
            Text = AboutVersion,
            Style = (Style)Application.Current.FindResource("FeatureWindowText"),
            FontSize = 11,
            Margin = new Thickness(0, 14, 0, 0),
            TextWrapping = TextWrapping.Wrap,
            Foreground = new System.Windows.Media.SolidColorBrush(
                System.Windows.Media.Color.FromRgb(0x6E, 0x74, 0x7E)),
        };
        System.Windows.Automation.AutomationProperties.SetAutomationId(version, "About_VersionText");
        panel.Children.Add(version);

        return panel;
    }

    /// <summary>
    /// 关于窗里显示的版本号。取程序集版本的第 3 段（<c>1.47.1.0</c> → <c>v1.47.1</c>），
    /// 与本软件一贯的叫法对齐；取不到就写「未知」，不抛。
    /// </summary>
    private static string AboutVersion
    {
        get
        {
            Version? v = typeof(MainWindow).Assembly.GetName().Version;
            if (v == null) return "未知";
            string text = $"v{v.Major}.{v.Minor}.{Math.Max(0, v.Build)}";
            return text;
        }
    }
    private void ModeEfficiency_Checked(object sender, RoutedEventArgs e)
    {
        if (_manager != null) _manager.Mode = LauncherMode.Efficiency;
    }

    private void ModeClassic_Checked(object sender, RoutedEventArgs e)
    {
        if (_manager != null) _manager.Mode = LauncherMode.Classic;
    }

    /// <summary>
    /// 退出：先关掉所有功能窗，再关启动器。
    ///
    /// <para>
    /// 顺序不能反。启动器是 <c>ShutdownMode</c> 的「最后一个窗口」，
    /// 先关它会让消息循环在功能窗还开着的时候就停下来，那些窗变成
    /// 没有消息泵的幽灵窗口——进程退不干净。
    /// </para>
    /// </summary>
    private void ExitButton_Click(object sender, RoutedEventArgs e)
    {
        _manager?.CloseAll();
        Close();
    }
}
