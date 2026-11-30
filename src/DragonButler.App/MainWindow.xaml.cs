using System.Windows;
using System.Windows.Controls;
using DragonButler.Core;

namespace DragonButler.App;

/// <summary>
/// v2 / UI01 的启动器。窄长条，点卡片开功能窗，底部切模式与退出。
///
/// <para>
/// M0 留下的两条机制在这里继承：<see cref="FitToWorkArea"/> 让窄屏不越界，
/// <see cref="FitSoulTextToOneLine"/> 保单行——只是现在灵魂句搬进了「关于」窗，
/// 缩字号那套跟着搬过去（见 <see cref="AboutBody"/>）。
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
    /// 关于窗：这里放完整版灵魂句，一字不改。
    ///
    /// <para>
    /// 单行缩字号的逻辑跟着搬过来：关于窗比 M0 那个 880 宽的窗窄，
    /// 22 号必然放不下，所以从 22 逐级降到 14 直到一行装得下。
    /// </para>
    /// </summary>
    private static UIElement AboutBody()
    {
        var panel = new StackPanel();

        var soul = new TextBlock
        {
            Text = SoulText.PluginEmpty,
            Style = (Style)Application.Current.FindResource("FeatureWindowText"),
            FontSize = 22,
            LineHeight = 34,
            TextWrapping = TextWrapping.Wrap,
        };
        System.Windows.Automation.AutomationProperties.SetAutomationId(soul, "About_SoulText");
        // 刻意不写 SetName：UIA 的 Name 会优先取显式设的名字，
        // 写了它就再也读不到文本本身，而测试要断言的正是那 31 个字。

        soul.Loaded += (_, _) => FitToOneLine(soul, 22, 12);
        panel.Children.Add(soul);

        panel.Children.Add(new TextBlock
        {
            Text = "v2 / UI01 骨架。业务功能从 M1 开始，这一版只有窗口与卡片。",
            Style = (Style)Application.Current.FindResource("FeatureWindowText"),
            FontSize = 11,
            LineHeight = 18,
            Margin = new Thickness(0, 16, 0, 0),
            Foreground = new System.Windows.Media.SolidColorBrush(
                System.Windows.Media.Color.FromRgb(0x6E, 0x74, 0x7E)),
        });

        return panel;
    }

    private static void FitToOneLine(TextBlock target, double original, double min)
    {
        if (target.ActualWidth <= 0) return;

        double fontSize = original;
        while (fontSize > min && !Fits(target, fontSize))
        {
            fontSize -= 1;
        }

        target.FontSize = fontSize;
    }

    private static bool Fits(TextBlock target, double fontSize)
    {
        var probe = new TextBlock
        {
            Text = target.Text,
            FontFamily = target.FontFamily,
            FontSize = fontSize,
            FontWeight = target.FontWeight,
            TextWrapping = TextWrapping.NoWrap,
        };
        probe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return probe.DesiredSize.Width <= target.ActualWidth + 0.5;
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
