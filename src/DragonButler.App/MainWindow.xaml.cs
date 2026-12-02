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
        _bgi ??= new BgiRunSession("一条龙", new NoChannelPushSink(), DragonThreshold(_store.Load()));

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

        // v2 / R1：「卡住」判据放在这里。用户要能看见、能改，并且知道它看的是什么。
        panel.Children.Add(new TextBlock
        {
            Text = "多久没动静算卡住",
            Style = (Style)Application.Current.FindResource("FeatureWindowText"),
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 20, 0, 0),
        });

        panel.Children.Add(new TextBlock
        {
            Text = "一条龙跑起来之后，管家会盯着两份日志有没有新内容。"
                 + "两份都长时间不写，就认为它卡住了，界面上写「卡住不动了」，"
                 + "并在留痕里记一条。"
                 + "\n\n为什么不看 CPU：BetterGI 在等游戏进场的时候 CPU 能占到一百多到四百多，"
                 + "拿「CPU 很低」当卡住判据，正常跑的时候反而永远不报。",
            Style = (Style)Application.Current.FindResource("FeatureWindowText"),
            FontSize = 11,
            LineHeight = 18,
            Margin = new Thickness(0, 6, 0, 0),
            TextWrapping = TextWrapping.Wrap,
            Foreground = new System.Windows.Media.SolidColorBrush(
                System.Windows.Media.Color.FromRgb(0x8A, 0x8F, 0x99)),
        });

        ShellSettings current = _store.Load();

        var threshold = new TextBox
        {
            Text = ShellSettings.ClampNoProgressMinutes(current.NoProgressMinutes)
                .ToString(System.Globalization.CultureInfo.InvariantCulture),
            Width = 56,
            Height = 28,
            Margin = new Thickness(0, 10, 0, 0),
            FontSize = 12,
            HorizontalAlignment = HorizontalAlignment.Left,
            TextAlignment = TextAlignment.Center,
            Background = new System.Windows.Media.SolidColorBrush(
                System.Windows.Media.Color.FromRgb(0x22, 0x2A, 0x35)),
            Foreground = new System.Windows.Media.SolidColorBrush(
                System.Windows.Media.Color.FromRgb(0xE8, 0xED, 0xF4)),
            BorderBrush = new System.Windows.Media.SolidColorBrush(
                System.Windows.Media.Color.FromRgb(0x35, 0x3F, 0x4D)),
        };
        System.Windows.Automation.AutomationProperties.SetAutomationId(threshold, "Settings_NoProgressMinutes");
        System.Windows.Automation.AutomationProperties.SetName(threshold, "多久没动静算卡住（分钟）");

        var thresholdRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 0, 0, 0),
        };
        thresholdRow.Children.Add(threshold);
        thresholdRow.Children.Add(new TextBlock
        {
            Text = "分钟（1–60，默认 10）",
            Style = (Style)Application.Current.FindResource("FeatureWindowText"),
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0),
            Foreground = new System.Windows.Media.SolidColorBrush(
                System.Windows.Media.Color.FromRgb(0x6E, 0x74, 0x7E)),
        });
        panel.Children.Add(thresholdRow);

        var hint = new TextBlock
        {
            Text = "改完按回车或点到别处就记住了。",
            Style = (Style)Application.Current.FindResource("FeatureWindowText"),
            FontSize = 10.5,
            Margin = new Thickness(0, 6, 0, 0),
            Foreground = new System.Windows.Media.SolidColorBrush(
                System.Windows.Media.Color.FromRgb(0x6E, 0x74, 0x7E)),
        };
        System.Windows.Automation.AutomationProperties.SetAutomationId(hint, "Settings_NoProgressHint");
        panel.Children.Add(hint);

        void Commit()
        {
            string raw = threshold.Text.Trim();
            if (!int.TryParse(raw, out int minutes))
            {
                hint.Text = "得填一个整数分钟数，已经按原来那个值留着。";
                threshold.Text = ShellSettings
                    .ClampNoProgressMinutes(_store.Load().NoProgressMinutes)
                    .ToString(System.Globalization.CultureInfo.InvariantCulture);
                return;
            }

            int clamped = ShellSettings.ClampNoProgressMinutes(minutes);
            ShellSettings s = _store.Load();
            s.NoProgressMinutes = clamped;
            _store.Save(s);

            threshold.Text = clamped.ToString(System.Globalization.CultureInfo.InvariantCulture);
            hint.Text = clamped == minutes
                ? $"记住了：{clamped} 分钟没动静就算卡住。下一趟生效。"
                : $"填的 {minutes} 超出范围，已按 {clamped} 分钟记下。下一趟生效。";
        }

        threshold.LostFocus += (_, _) => Commit();
        threshold.KeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Enter) Commit();
        };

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
