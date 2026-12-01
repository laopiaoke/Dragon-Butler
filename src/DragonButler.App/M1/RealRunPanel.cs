using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using DragonButler.Core.M1;

namespace DragonButler.App.M1;

/// <summary>
/// 真机联调那一屏：不说「演示」，只报事实——盯的是哪个 pid、磁盘涨到多少、
/// 判定到了哪一步、喊过几次人。
///
/// <para>
/// 和 <see cref="DragonRunPanel"/> 的区别是它不接受任何「按一下模拟崩溃」的按钮：
/// 这里的一切都由真实进程与真实磁盘决定。想验证崩溃就真的去杀那个进程。
/// </para>
/// </summary>
internal static class RealRunPanel
{
    private static readonly Brush Primary = new SolidColorBrush(Color.FromRgb(0xE8, 0xED, 0xF4));
    private static readonly Brush Secondary = new SolidColorBrush(Color.FromRgb(0x8A, 0x8F, 0x99));
    private static readonly Brush Dim = new SolidColorBrush(Color.FromRgb(0x6E, 0x74, 0x7E));
    private static readonly Brush Warn = new SolidColorBrush(Color.FromRgb(0xE0, 0x8C, 0x3A));
    private static readonly Brush Bad = new SolidColorBrush(Color.FromRgb(0xD8, 0x5C, 0x5C));
    private static readonly Brush Good = new SolidColorBrush(Color.FromRgb(0x5C, 0xB8, 0x7A));

    /// <summary>
    /// 造出整块正文。<paramref name="attach"/> 是「换一个进程去盯」的入口，
    /// 由调用方实现（它需要写 App 设置，Core 不管这件事）。
    /// </summary>
    public static UIElement Build(
        RealRunSession session,
        Func<RealRunSession?> attach,
        out Action refresh)
    {
        var host = new StackPanel();

        TextBlock state = Line("", 13, Primary, FontWeights.SemiBold);
        AutomationProperties.SetAutomationId(state, "Real_StateText");
        host.Children.Add(state);

        TextBlock watching = Line("", 11, Secondary);
        watching.Margin = new Thickness(0, 6, 0, 0);
        AutomationProperties.SetAutomationId(watching, "Real_WatchedText");
        host.Children.Add(watching);

        TextBlock attachNote = Line("", 11, Dim);
        attachNote.Margin = new Thickness(0, 4, 0, 0);
        attachNote.Visibility = Visibility.Collapsed;
        AutomationProperties.SetAutomationId(attachNote, "Real_AttachNote");
        host.Children.Add(attachNote);

        TextBlock bytes = Line("", 11, Secondary);
        bytes.Margin = new Thickness(0, 4, 0, 0);
        AutomationProperties.SetAutomationId(bytes, "Real_BytesText");
        host.Children.Add(bytes);

        TextBlock detail = Line("", 11, Secondary);
        detail.Margin = new Thickness(0, 4, 0, 0);
        detail.TextWrapping = TextWrapping.Wrap;
        AutomationProperties.SetAutomationId(detail, "Real_DetailText");
        host.Children.Add(detail);

        TextBlock threshold = Line(
            $"没有进展超过 {Describe(session.Supervisor.NoProgressThreshold)} 就喊你一次。"
            + "读数取自磁盘上真实增长的文件字节，不是下载器自己报的百分比。",
            11,
            Dim);
        threshold.Margin = new Thickness(0, 10, 0, 0);
        threshold.TextWrapping = TextWrapping.Wrap;
        AutomationProperties.SetAutomationId(threshold, "Real_ThresholdText");
        host.Children.Add(threshold);

        var repaint = new Action[1];

        var actions = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        actions.Children.Add(Button(
            "Real_Reattach", "重新找进程盯上",
            "启动器重启过、或者一开始没找到它，就点这里重新扫一遍。",
            () =>
            {
                attach();
                repaint[0]?.Invoke();
            }));
        host.Children.Add(actions);

        host.Children.Add(Spacer(14));
        host.Children.Add(Line("留痕", 12, Primary, FontWeights.SemiBold));

        var records = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        host.Children.Add(records);

        host.Children.Add(Spacer(14));
        host.Children.Add(Line("喊人记录", 12, Primary, FontWeights.SemiBold));

        var notices = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        host.Children.Add(notices);

        refresh = () =>
        {
            (string text, Brush brush) = DragonRunPanel.DescribePhase(session.Supervisor);
            state.Text = text;
            state.Foreground = brush;

            watching.Text = session.StartError != null
                ? "没有盯上任何进程：" + session.StartError
                : "盯着 " + session.DescribeWatched();
            watching.Foreground = session.StartError != null ? Warn : Secondary;

            // 手动重扫后回一句话。按钮按下去什么都没变，用户会以为它坏了。
            attachNote.Text = session.AttachNote ?? "";
            attachNote.Visibility = session.AttachNote == null ? Visibility.Collapsed : Visibility.Visible;

            // 没量过磁盘时就别提磁盘——「磁盘上已经 还没量」是一句读不通的话。
            var parts = new List<string>();
            if (session.CurrentBytes > 0) parts.Add("磁盘上已经 " + session.CurrentBytesText);
            if (session.ExitCode is int code) parts.Add($"进程退出码 {code}");
            bytes.Text = parts.Count == 0
                ? "这次没有盯磁盘，只盯进程。"
                : string.Join("，", parts);

            RunVerdict? verdict = session.Supervisor.Verdict;
            detail.Text = verdict == null
                ? "还没有结论。进程还在跑就是还在跑，这里不会替它下结论。"
                : verdict.Reason;

            records.Children.Clear();
            foreach (RunRecord record in session.Supervisor.Records)
            {
                records.Children.Add(Row(
                    $"{record.Phase} · {record.Reason}",
                    Stamp(record),
                    record.LatchedWithinOneSecond ? Secondary : Warn));
            }

            if (session.Supervisor.Records.Count == 0)
            {
                records.Children.Add(Row("还没有记录", "盯上进程之后才会开始记", Dim));
            }

            notices.Children.Clear();
            foreach (NotifyRecord notice in session.Supervisor.Notifications.Records)
            {
                Brush b = notice.Outcome switch
                {
                    NotifyOutcome.Sent => Good,
                    NotifyOutcome.Failed => Warn,
                    _ => Bad,
                };
                notices.Children.Add(Row(notice.Title, notice.Detail, b));
            }

            if (session.Supervisor.Notifications.Records.Count == 0)
            {
                notices.Children.Add(Row("还没有喊过", "只有出事的时候才会记一条", Dim));
            }
        };

        refresh();
        repaint[0] = refresh;
        return host;
    }

    private static string Describe(TimeSpan span)
        => span.TotalMinutes >= 1
            ? $"{span.TotalMinutes:F0} 分钟"
            : $"{span.TotalSeconds:F0} 秒";

    private static string Stamp(RunRecord record)
    {
        string latency = record.Latency.TotalSeconds < 1
            ? $"{record.Latency.TotalMilliseconds:F0} 毫秒"
            : $"{record.Latency.TotalSeconds:F1} 秒";
        return $"信号 {record.SignalAt:HH:mm:ss} → 留痕 {record.RecordedAt:HH:mm:ss}（{latency}）";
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

    private static Border Spacer(double height)
        => new() { Height = height };

    private static Grid Row(string left, string right, Brush brush)
    {
        var grid = new Grid { Margin = new Thickness(0, 3, 0, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var l = Line(left, 11, brush);
        l.TextTrimming = TextTrimming.CharacterEllipsis;
        Grid.SetColumn(l, 0);
        grid.Children.Add(l);

        var r = Line(right, 10.5, Dim);
        Grid.SetColumn(r, 1);
        r.Margin = new Thickness(12, 0, 0, 0);
        grid.Children.Add(r);

        return grid;
    }

    private static Button Button(string automationId, string text, string tip, Action onClick)
    {
        var b = new Button
        {
            Content = text,
            Height = 34,
            HorizontalAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(14, 0, 14, 0),
            Margin = new Thickness(0, 0, 0, 6),
            FontSize = 12,
            ToolTip = tip,
        };
        b.Click += (_, _) => onClick();
        AutomationProperties.SetAutomationId(b, automationId);
        return b;
    }
}
