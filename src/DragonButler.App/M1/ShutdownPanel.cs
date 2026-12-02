using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using DragonButler.Core;
using DragonButler.Core.M1;

namespace DragonButler.App.M1;

/// <summary>
/// 「一条龙结束后自动关机」这一块。
///
/// <para>
/// 放在「一条龙」窗口里，紧跟在定时启动下面——它管的是同一件事的另一半：
/// 什么时候开始跑，什么时候让电脑休息。
/// </para>
///
/// <para>
/// 倒计时做成一块始终可见的横条，不是弹窗：弹窗会抢焦点，用户关掉之后
/// 就再也找不到「取消关机」在哪了。而这块横条只要窗口还在就一直在。
/// </para>
/// </summary>
internal static class ShutdownPanel
{
    private static readonly Brush Primary = new SolidColorBrush(Color.FromRgb(0xE8, 0xED, 0xF4));
    private static readonly Brush Secondary = new SolidColorBrush(Color.FromRgb(0x8A, 0x8F, 0x99));
    private static readonly Brush Dim = new SolidColorBrush(Color.FromRgb(0x6E, 0x74, 0x7E));
    private static readonly Brush Warn = new SolidColorBrush(Color.FromRgb(0xE0, 0x8C, 0x3A));
    private static readonly Brush Bad = new SolidColorBrush(Color.FromRgb(0xD8, 0x5C, 0x5C));
    private static readonly Brush Good = new SolidColorBrush(Color.FromRgb(0x5C, 0xB8, 0x7A));

    /// <summary>
    /// 造出整块。所有状态都由 <see cref="ShutdownRunner"/> 说了算，这里只负责画。
    /// </summary>
    public static UIElement Build(ShutdownRunner runner, ShellSettingsStore store, out Action refresh)
    {
        var host = new StackPanel();

        TextBlock title = Line("一条龙结束后自动关机", 12, Primary, FontWeights.SemiBold);
        host.Children.Add(title);

        TextBlock intro = Line(
            "跑完或者失败都算结束，结束时关机。半夜挂机跑完，不用再爬起来关电脑。",
            11, Secondary);
        intro.Margin = new Thickness(0, 4, 0, 0);
        host.Children.Add(intro);

        // ---- 倒计时横条：一直在这里，没开的时候高度为 0 ----
        var bar = new Border
        {
            Margin = new Thickness(0, 10, 0, 0),
            Padding = new Thickness(12, 10, 12, 10),
            CornerRadius = new CornerRadius(8),
            Background = new SolidColorBrush(Color.FromRgb(0x3A, 0x2E, 0x1E)),
            BorderBrush = Warn,
            BorderThickness = new Thickness(1, 1, 1, 1),
            Visibility = Visibility.Collapsed,
        };

        var barStack = new StackPanel();

        TextBlock barHead = Line("", 13, Warn, FontWeights.SemiBold);
        barHead.TextWrapping = TextWrapping.Wrap;
        AutomationProperties.SetAutomationId(barHead, "Shutdown_CountdownText");
        barStack.Children.Add(barHead);

        TextBlock barWhy = Line("", 11, Secondary);
        barWhy.Margin = new Thickness(0, 4, 0, 0);
        AutomationProperties.SetAutomationId(barWhy, "Shutdown_CountdownWhy");
        barStack.Children.Add(barWhy);

        var cancelButton = new Button
        {
            Content = "取消关机",
            Height = 30,
            Margin = new Thickness(0, 8, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(14, 0, 14, 0),
            FontSize = 12,
        };
        AutomationProperties.SetAutomationId(cancelButton, "Shutdown_Cancel");
        barStack.Children.Add(cancelButton);

        bar.Child = barStack;
        host.Children.Add(bar);

        // ---- 开关 ----
        var toggleRow = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        toggleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        toggleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var toggleLabel = new StackPanel();
        toggleLabel.Children.Add(Line("一条龙结束后自动关机", 11.5, Primary));
        TextBlock toggleHint = Line("跑完或失败都算结束，结束时关机", 10.5, Dim);
        toggleHint.Margin = new Thickness(0, 2, 0, 0);
        toggleLabel.Children.Add(toggleHint);
        Grid.SetColumn(toggleLabel, 0);
        toggleRow.Children.Add(toggleLabel);

        var toggle = new CheckBox
        {
            VerticalAlignment = VerticalAlignment.Center,
            IsThreeState = false,
            Content = "",
            MinWidth = 0,
        };
        AutomationProperties.SetAutomationId(toggle, "Shutdown_Enabled");
        Grid.SetColumn(toggle, 1);
        toggleRow.Children.Add(toggle);
        host.Children.Add(toggleRow);

        // ---- 手动停止也关机（默认关） ----
        var manualRow = new Grid { Margin = new Thickness(0, 6, 0, 0) };
        manualRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        manualRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var manualLabel = new StackPanel();
        manualLabel.Children.Add(Line("手动停止也关机", 11.5, Primary));
        TextBlock manualHint = Line(
            "默认不勾：你点「停下」的时候人就在电脑前，那时候替你关机等于没听你的。",
            10.5, Dim);
        manualHint.TextWrapping = TextWrapping.Wrap;
        manualHint.Margin = new Thickness(0, 2, 0, 0);
        manualLabel.Children.Add(manualHint);
        Grid.SetColumn(manualLabel, 0);
        manualRow.Children.Add(manualLabel);

        var manual = new CheckBox
        {
            VerticalAlignment = VerticalAlignment.Center,
            IsThreeState = false,
            Content = "",
            MinWidth = 0,
        };
        AutomationProperties.SetAutomationId(manual, "Shutdown_OnManualStop");
        Grid.SetColumn(manual, 1);
        manualRow.Children.Add(manual);
        host.Children.Add(manualRow);

        // ---- 反悔时间 ----
        var secRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
        secRow.Children.Add(Line("关之前给我 ", 11.5, Primary));

        var secBox = new TextBox
        {
            Width = 52,
            Height = 26,
            TextAlignment = TextAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Margin = new Thickness(4, 0, 4, 0),
        };
        AutomationProperties.SetAutomationId(secBox, "Shutdown_Seconds");
        AutomationProperties.SetName(secBox, "关机前等几秒");
        secRow.Children.Add(secBox);

        secRow.Children.Add(Line(" 秒反悔时间（1–600，默认 60）", 11.5, Primary));
        host.Children.Add(secRow);

        TextBlock hint = Line("改完按回车或者点到别处就记住了。", 10.5, Dim);
        hint.Margin = new Thickness(0, 6, 0, 0);
        hint.TextWrapping = TextWrapping.Wrap;
        AutomationProperties.SetAutomationId(hint, "Shutdown_Hint");
        host.Children.Add(hint);

        // ---- 最近一次的结果 ----
        TextBlock last = Line("", 11, Secondary);
        last.Margin = new Thickness(0, 8, 0, 0);
        last.TextWrapping = TextWrapping.Wrap;
        AutomationProperties.SetAutomationId(last, "Shutdown_LastNote");
        host.Children.Add(last);

        // ---- 两条必须说清的限制 ----
        TextBlock limits = Line(
            "关机走的是 Windows 自己的关机流程，和你点开始菜单里的关机一样。\n"
            + "发出关机命令之后这个程序就跟着一起退了，所以每次关机前都会先在磁盘上记一条。",
            10.5, Dim);
        limits.Margin = new Thickness(0, 10, 0, 0);
        limits.TextWrapping = TextWrapping.Wrap;
        limits.LineHeight = 17;
        AutomationProperties.SetAutomationId(limits, "Shutdown_Limits");
        host.Children.Add(limits);

        // ---------- 行为 ----------
        // C# 不允许匿名方法直接碰 out 参数，而上面几个开关的回调都要重画。
        // 用这个可变的中间人转一手：声明在这里，等下面 refresh 真正赋值之后再指过去。
        Action repaint = () => { };

        void Commit()
        {
            ShellSettings settings = store.Load();

            if (!int.TryParse(secBox.Text.Trim(), out int seconds))
            {
                hint.Text = "秒数得填一个整数。现在还是原来那个。";
                hint.Foreground = Bad;
                secBox.Text = ShutdownCountdown.ClampSeconds(settings.ShutdownSeconds).ToString();
                return;
            }

            int clamped = ShutdownCountdown.ClampSeconds(seconds);
            settings.ShutdownSeconds = clamped;
            store.Save(settings);

            hint.Text = clamped == seconds
                ? $"记住了：关机前等 {clamped} 秒。下一趟生效。"
                : $"填的 {seconds} 秒超出范围，已按 {clamped} 秒记下。下一趟生效。";
            hint.Foreground = Dim;
            secBox.Text = clamped.ToString();
        }

        // 监听 Checked + Unchecked 而不是 Click：UIA 的 TogglePattern 直接翻 IsChecked，
        // 不走鼠标，也就不触发 Click。用 Click 的话，「键盘空格」和「无障碍工具」这两条
        // 路会静默失效——设置看着改了、磁盘没改，下一次启动还是旧的。
        // 只挂 Checked 也不行：取消勾选时 Checked 不响，开关就成了只进不出。
        void ApplyToggle()
        {
            ShellSettings settings = store.Load();
            settings.ShutdownEnabled = toggle.IsChecked == true;
            store.Save(settings);

            hint.Text = settings.ShutdownEnabled
                ? "记住了：一条龙结束（跑完或失败）就关电脑，关之前有反悔时间。"
                : "记住了：结束后不关机。";
            hint.Foreground = Dim;
            repaint();
        }

        toggle.Checked += (_, _) => ApplyToggle();
        toggle.Unchecked += (_, _) => ApplyToggle();

        void ApplyManual()
        {
            ShellSettings settings = store.Load();
            settings.ShutdownOnManualStop = manual.IsChecked == true;
            store.Save(settings);

            hint.Text = settings.ShutdownOnManualStop
                ? "记住了：你点「停下」也算结束，同样会关机。"
                : "记住了：你点「停下」不关机。";
            hint.Foreground = Dim;
            repaint();
        }

        manual.Checked += (_, _) => ApplyManual();
        manual.Unchecked += (_, _) => ApplyManual();

        secBox.LostFocus += (_, _) => Commit();
        secBox.KeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Enter) Commit();
        };

        cancelButton.Click += (_, _) =>
        {
            if (runner.Cancel()) repaint();
        };

        // 上一拍横条是不是可见的。用来分辨「刚跳出来」和「已经在倒数」，
        // 只在刚跳出来那一下滚一次，不然用户往回翻的时候会被每秒拽回去。
        bool barWasUp = false;

        repaint = refresh = () =>
        {
            ShellSettings settings = store.Load();

            toggle.IsChecked = settings.ShutdownEnabled;
            manual.IsChecked = settings.ShutdownOnManualStop;
            if (!secBox.IsKeyboardFocusWithin)
            {
                secBox.Text = ShutdownCountdown.ClampSeconds(settings.ShutdownSeconds).ToString();
            }

            ShutdownCountdown cd = runner.Countdown;
            if (cd.IsActive)
            {
                int left = cd.RemainingSeconds(DateTimeOffset.Now);
                bar.Visibility = Visibility.Visible;
                // 大字：倒计时数字要一眼看得清，所以整句放大，秒数再放大不现实（同一段文本）。
                barHead.Text = $"电脑将在 {left} 秒后关机";
                barHead.FontSize = 15;
                barWhy.Text = $"{ShutdownCountdown.DescribeKind(cd.Kind)}（{cd.Reason}）→ 点下面这个按钮就不关了";

                // 横条在整块的最后面，而上面还有定时、说明、记录几段——
                // 不滚过去的话，「取消关机」正好被窗口下边缘切掉一半，
                // 这 60 秒里用户看得见倒计时却按不到取消，比不显示更糟。
                if (!barWasUp)
                {
                    barWasUp = true;
                    // 这里没有 Window 可用（面板是纯静态构建），所以让元素自己排队。
                    bar.Dispatcher.BeginInvoke(
                        new Action(() => bar.BringIntoView()),
                        System.Windows.Threading.DispatcherPriority.Loaded);
                }
            }
            else
            {
                barWasUp = false;
                bar.Visibility = Visibility.Collapsed;
            }

            string note = runner.LastNote;
            last.Text = note.Length > 0 ? note : "";
            last.Foreground = note.Contains("取消", StringComparison.Ordinal) ? Good
                : note.Contains("没关", StringComparison.Ordinal) || note.Contains("没能", StringComparison.Ordinal) ? Bad
                : Secondary;
        };

        refresh();
        return host;
    }

    private static TextBlock Line(string text, double size, Brush brush, FontWeight? weight = null)
        => new()
        {
            Text = text,
            FontSize = size,
            Foreground = brush,
            TextWrapping = TextWrapping.Wrap,
            FontWeight = weight ?? FontWeights.Normal,
        };
}
