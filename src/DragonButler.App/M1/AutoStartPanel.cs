using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using DragonButler.Core;

namespace DragonButler.App.M1;

/// <summary>
/// 「开机后自动打开管家」这一块。
///
/// <para>
/// 放在设置窗里，和「窗口摆法」「多久没动静算卡住」并列——它们都是
/// 「这台电脑上的管家怎么运行」这一类设置，不掺一条龙的业务。
/// </para>
///
/// <para>
/// 默认关。会改变电脑行为的开关不该出厂就替用户打开，这一条和
/// 「结束后自动关机」是同一个理由。
/// </para>
/// </summary>
internal static class AutoStartPanel
{
    private static readonly Brush Primary = new SolidColorBrush(Color.FromRgb(0xE8, 0xED, 0xF4));
    private static readonly Brush Secondary = new SolidColorBrush(Color.FromRgb(0x8A, 0x8F, 0x99));
    private static readonly Brush Dim = new SolidColorBrush(Color.FromRgb(0x6E, 0x74, 0x7E));
    private static readonly Brush Bad = new SolidColorBrush(Color.FromRgb(0xD8, 0x5C, 0x5C));

    /// <summary>
    /// 造出整块。返回的 <c>refresh</c> 用来在别处改了设置之后重画这一块。
    /// </summary>
    /// <param name="store">设置仓库，读写同一份文件。</param>
    public static UIElement Build(ShellSettingsStore store, out Action refresh)
    {
        var host = new StackPanel();
        host.Margin = new Thickness(0, 20, 0, 0);

        host.Children.Add(Line("开机后自动打开管家", 13, Primary, FontWeights.SemiBold));

        TextBlock intro = Line(
            "勾上之后，登录 Windows 就会自己把管家打开，不用每次去双击。",
            11, Secondary);
        intro.Margin = new Thickness(0, 4, 0, 0);
        intro.LineHeight = 18;
        host.Children.Add(intro);

        // ---- 开关 ----
        var row = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var label = new StackPanel();
        label.Children.Add(Line("开机后自动打开管家", 11.5, Primary));
        TextBlock labelHint = Line("默认不勾，你自己决定要不要", 10.5, Dim);
        labelHint.Margin = new Thickness(0, 2, 0, 0);
        label.Children.Add(labelHint);
        Grid.SetColumn(label, 0);
        row.Children.Add(label);

        var toggle = new CheckBox
        {
            VerticalAlignment = VerticalAlignment.Center,
            IsThreeState = false,
            Content = "",
            MinWidth = 0,
        };
        AutomationProperties.SetAutomationId(toggle, "AutoStart_Enabled");
        Grid.SetColumn(toggle, 1);
        row.Children.Add(toggle);
        host.Children.Add(row);

        TextBlock hint = Line("改完立刻生效，不用重启管家。", 10.5, Dim);
        hint.Margin = new Thickness(0, 6, 0, 0);
        hint.TextWrapping = TextWrapping.Wrap;
        AutomationProperties.SetAutomationId(hint, "AutoStart_Hint");
        host.Children.Add(hint);

        // ---- 必须说清的限制 ----
        TextBlock limits = Line(
            "开机登录 Windows 之后才会打开；如果开机要输密码，得先输完密码它才会起来。\n"
            + "它只负责把窗口打开——不会自己开始跑一条龙，也不会自己关机。",
            10.5, Dim);
        limits.Margin = new Thickness(0, 10, 0, 0);
        limits.TextWrapping = TextWrapping.Wrap;
        limits.LineHeight = 17;
        AutomationProperties.SetAutomationId(limits, "AutoStart_Limits");
        host.Children.Add(limits);

        // ---------- 行为 ----------
        // C# 不允许局部函数直接碰 out 参数，用可变的中间人转一手。
        Action repaint = () => { };
        bool painting = false;

        void Apply()
        {
            // 重画的时候会给 IsChecked 赋值，那会触发 Checked，等于「只是打开设置窗」
            // 就顺手把注册表重写一遍。那是渲染阶段的副作用，不是用户的操作——
            // 真机实测撞到：换了位置的 exe 打开设置窗，它悄悄把 Run 项改成了自己，
            // 下面那条「没登记上」的红字就永远没机会出现。
            if (painting) return;

            bool wanted = toggle.IsChecked == true;
            ShellSettings settings = store.Load();
            settings.AutoStartEnabled = wanted;

            string? problem = AutoStart.Apply(wanted, ExecutablePath());

            if (problem is not null)
            {
                // 注册表改不动就把设置改回去：界面上显示「已开」而实际没开，
                // 比直接不给他开更坑。
                settings.AutoStartEnabled = !wanted;
                store.Save(settings);
                toggle.IsChecked = !wanted;
                hint.Text = "没能改成功：" + problem;
                hint.Foreground = Bad;
                repaint();
                return;
            }

            store.Save(settings);
            hint.Text = wanted
                ? "记住了：以后登录 Windows 就会自己打开管家。"
                : "记住了：以后不会自己打开，想用的时候双击它。";
            hint.Foreground = Dim;
            repaint();
        }

        // 监听 Checked + Unchecked 而不是 Click：UIA 的 TogglePattern 直接翻 IsChecked，
        // 不走鼠标，也就不触发 Click；只挂 Checked 又会「只进不出」。
        toggle.Checked += (_, _) => Apply();
        toggle.Unchecked += (_, _) => Apply();

        repaint = refresh = () =>
        {
            ShellSettings settings = store.Load();
            // 赋值会触发 Checked；用 painting 挡在 Apply() 门外，
            // 否则「打开设置窗」这个只读动作会变成一次写入。
            painting = true;
            try { toggle.IsChecked = settings.AutoStartEnabled; }
            finally { painting = false; }

            // 设置说开着、注册表里却没有（用户可能在别处手工删了，或者上次写失败），
            // 这种「我以为开着其实没开」要说出来，不然下次开机发现没起来还以为是坏了。
            //
            // 自检/测试模式下注册表根本没被碰过，这时候报「没登记上」是假警报。
            if (!AutoStart.Suppressed
                && settings.AutoStartEnabled
                && !AutoStart.IsRegisteredFor(ExecutablePath()))
            {
                hint.Text = "设置里开着，但系统里那一项没登记上。把它关掉再打开一次就补上了。";
                hint.Foreground = Bad;
            }
        };

        refresh();
        return host;
    }

    /// <summary>
    /// 程序自己的完整路径。
    ///
    /// <para>
    /// 用 <see cref="Environment.ProcessPath"/> 而不是 <c>Assembly.Location</c>：
    /// 打出来的包是单文件，<c>Assembly.Location</c> 在那种形态下返回空串，
    /// 写进注册表就成了一个空命令。
    /// </para>
    /// </summary>
    private static string ExecutablePath() => Environment.ProcessPath ?? "";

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
