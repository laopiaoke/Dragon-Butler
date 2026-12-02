using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using DragonButler.Core.M1;

namespace DragonButler.App.M1;

/// <summary>
/// 「一条龙真机」那一屏：真的把 BetterGI 开起来，真的等它跑完。
///
/// <para>
/// 与 <see cref="RealRunPanel"/> 的分工：那张盯的是一个**已经在跑**的东西（下载器、启动器），
/// 这张是我们自己按「开始跑」开出来的。界面上的每一句话都必须能被用户拿去核对：
/// 开的哪个程序、带的什么参数、认哪一行字算跑完。
/// </para>
/// </summary>
internal static class BgiRunPanel
{
    private static readonly Brush Primary = new SolidColorBrush(Color.FromRgb(0xE8, 0xED, 0xF4));
    private static readonly Brush Secondary = new SolidColorBrush(Color.FromRgb(0x8A, 0x8F, 0x99));
    private static readonly Brush Dim = new SolidColorBrush(Color.FromRgb(0x6E, 0x74, 0x7E));
    private static readonly Brush Warn = new SolidColorBrush(Color.FromRgb(0xE0, 0x8C, 0x3A));
    private static readonly Brush Bad = new SolidColorBrush(Color.FromRgb(0xD8, 0x5C, 0x5C));
    private static readonly Brush Good = new SolidColorBrush(Color.FromRgb(0x5C, 0xB8, 0x7A));

    /// <summary>
    /// 造出整块正文。<paramref name="start"/> 是「开始跑」的入口，
    /// <paramref name="stop"/> 是「停下」的入口——两个都由调用方实现，Core 不碰界面。
    /// </summary>
    public static UIElement Build(
        BgiRunSession session,
        Func<BgiRunPlan> preview,
        Func<BgiRunSession?> start,
        Action stop,
        out Action refresh)
    {
        var host = new StackPanel();

        TextBlock state = Line("", 13, Primary, FontWeights.SemiBold);
        AutomationProperties.SetAutomationId(state, "Bgi_StateText");
        host.Children.Add(state);

        // 「跑了多久」是运行中最常被问的一句。放在状态下面一行，
        // 跑着的时候每秒跟着走，停下之后停在结束那一刻不动。
        TextBlock elapsed = Line("", 11, Secondary);
        elapsed.Margin = new Thickness(0, 3, 0, 0);
        AutomationProperties.SetAutomationId(elapsed, "Bgi_ElapsedText");
        host.Children.Add(elapsed);

        // 上一趟没跑成时挂在这里的那条橙字。产品裁决 4：行为不改（照样从头跑），但必须说清楚，
        // 否则用户以为自己点的是「继续上次没跑完的那一半」。
        var restartNote = new Border
        {
            Margin = new Thickness(0, 8, 0, 0),
            Padding = new Thickness(10, 8, 10, 8),
            CornerRadius = new CornerRadius(6),
            Background = new SolidColorBrush(Color.FromRgb(0x3A, 0x2E, 0x1E)),
            BorderBrush = Warn,
            BorderThickness = new Thickness(0, 0, 0, 0),
            Visibility = Visibility.Collapsed,
        };
        TextBlock restartText = Line("", 11, Warn);
        restartText.TextWrapping = TextWrapping.Wrap;
        AutomationProperties.SetAutomationId(restartText, "Bgi_RestartNote");
        restartNote.Child = restartText;
        host.Children.Add(restartNote);

        // 这一行是「我认的什么算跑完」。不写出来的话，用户没法判断它是不是认错了。
        TextBlock plan = Line("", 11, Secondary);
        plan.Margin = new Thickness(0, 6, 0, 0);
        AutomationProperties.SetAutomationId(plan, "Bgi_PlanText");
        host.Children.Add(plan);

        TextBlock watching = Line("", 11, Secondary);
        watching.Margin = new Thickness(0, 4, 0, 0);
        AutomationProperties.SetAutomationId(watching, "Bgi_WatchedText");
        host.Children.Add(watching);

        TextBlock detail = Line("", 11, Secondary);
        detail.Margin = new Thickness(0, 4, 0, 0);
        detail.TextWrapping = TextWrapping.Wrap;
        AutomationProperties.SetAutomationId(detail, "Bgi_DetailText");
        host.Children.Add(detail);

        // 命中锚点的那一整行原文。只写「跑完了」用户没法核对，得把原话贴出来。
        TextBlock evidence = Line("", 10.5, Dim);
        evidence.Margin = new Thickness(0, 4, 0, 0);
        evidence.TextWrapping = TextWrapping.Wrap;
        AutomationProperties.SetAutomationId(evidence, "Bgi_EvidenceText");
        host.Children.Add(evidence);

        TextBlock threshold = Line("", 11, Dim);
        threshold.Margin = new Thickness(0, 10, 0, 0);
        threshold.TextWrapping = TextWrapping.Wrap;
        AutomationProperties.SetAutomationId(threshold, "Bgi_ThresholdText");
        host.Children.Add(threshold);

        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 12, 0, 0),
        };

        Button startButton = Button("Bgi_Start", "开始跑", "真的把 BetterGI 开起来，跑这一条配置。", () => start());
        startButton.Margin = new Thickness(0, 0, 8, 0);
        actions.Children.Add(startButton);

        Button stopButton = Button("Bgi_Stop", "停下", "只停这一次，不动你配好的东西。", stop);
        actions.Children.Add(stopButton);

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

            elapsed.Text = DescribeElapsed(session);
            elapsed.Foreground = Secondary;

            BgiRunPlan current = session.CurrentPlan;
            // 没跑过的时候也要说清楚「按下去会发生什么」。等到跑起来才写，
            // 用户就是在盲按——他没法在动手之前核对这个程序到底会不会去开 BetterGI。
            plan.Text = session.HasStarted
                ? current.DescribeForUser()
                : "准备好跑：" + preview().DescribeForUser();
            plan.Foreground = Secondary;

            watching.Text = session.StartError != null
                ? "没有跑起来：" + session.StartError
                : session.WatchedPid > 0
                    ? $"盯着 pid {session.WatchedPid}，日志 {session.LogNameForUser}"
                    : "还没有盯任何进程。";
            watching.Foreground = session.StartError != null ? Warn : Secondary;

            RunVerdict? verdict = session.Supervisor.Verdict;
            detail.Text = verdict == null
                ? "还没有结论。它还在跑就是还在跑，这里不会替它下结论。"
                : verdict.Reason;

            evidence.Text = session.CompletionLine == null
                ? session.CompletionPattern.Length == 0
                    ? ""
                    : $"认定的完成标志：「{session.CompletionPattern}」——还没见到这一行。"
                : "认定依据：" + session.CompletionLine;

            threshold.Text =
                $"没有进展超过 {Describe(session.Supervisor.NoProgressThreshold)} 就喊你一次"
                + "（只看日志有没有新内容，不看 CPU——BGI 等游戏进场时 CPU 能到几百，"
                + "拿它当判据永远不会报）。"
                + "一条龙跑起来之后日志常常几分钟不写一行，所以「没进展」不等于「卡住了」，"
                + "它只是提醒你过来看一眼。";

            // 跑着的时候不许再点「开始跑」：第二次点会在同一台判定机上重开一轮，
            // 上一轮已经攒下的留痕会被清空，而用户以为自己只是催了一下。
            startButton.IsEnabled = !session.IsRunning;

            string? restart = session.DescribeRestartForUser();
            restartNote.Visibility = restart == null ? Visibility.Collapsed : Visibility.Visible;
            restartText.Text = restart ?? "";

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
                records.Children.Add(Row("还没有记录", "点「开始跑」之后才会开始记", Dim));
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
        return host;
    }

    private static string Describe(TimeSpan span)
        => span.TotalMinutes >= 1
            ? $"{span.TotalMinutes:F0} 分钟"
            : $"{span.TotalSeconds:F0} 秒";

    /// <summary>
    /// 「已经跑了 M 分 S 秒」这一行。
    ///
    /// <para>
    /// 没跑过就说还没开始；跑完了停住不再涨，并说清是从几点跑到几点——
    /// 用户回头看截图时，一个静止的「2 分 17 秒」比一个还在跳的数字有用得多。
    /// </para>
    /// </summary>
    private static string DescribeElapsed(BgiRunSession session)
    {
        if (!session.HasStarted) return "还没开始跑。";

        TimeSpan span = session.Supervisor.Elapsed(DateTimeOffset.Now);
        string duration = span.TotalMinutes >= 1
            ? $"{(int)span.TotalMinutes} 分 {span.Seconds} 秒"
            : $"{Math.Max(0, (int)span.TotalSeconds)} 秒";

        if (!session.Supervisor.IsDecided) return $"已经跑了 {duration}。";

        DateTimeOffset start = session.Supervisor.StartedAt;
        DateTimeOffset end = session.Supervisor.EndedAt;
        return $"这一趟跑了 {duration}（{start:HH:mm:ss} 到 {end:HH:mm:ss}）。";
    }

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

    private static Border Spacer(double height) => new() { Height = height };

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
            FontSize = 12,
            ToolTip = tip,
        };
        b.Click += (_, _) => onClick();
        AutomationProperties.SetAutomationId(b, automationId);
        return b;
    }
}
