using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using DragonButler.Core.M1;

namespace DragonButler.App.M1;

/// <summary>
/// 「一条龙」功能窗的正文：状态行 + 三个故障触发按钮 + 留痕列表 + 推送账本。
///
/// <para>
/// 这不是演示玩具——它是 M1 的验收界面。任务书要求「四种状态（运行中 / 已失败 /
/// 无进展 / 重跑）在 UI 与留痕中如实可见」，这里的每一行都直接读判定对象，
/// 不另存一份状态。
/// </para>
/// </summary>
internal static class DragonRunPanel
{
    private static readonly Brush Primary = new SolidColorBrush(Color.FromRgb(0xE8, 0xED, 0xF4));
    private static readonly Brush Secondary = new SolidColorBrush(Color.FromRgb(0x8A, 0x8F, 0x99));
    private static readonly Brush Dim = new SolidColorBrush(Color.FromRgb(0x6E, 0x74, 0x7E));
    private static readonly Brush Warn = new SolidColorBrush(Color.FromRgb(0xE0, 0x8C, 0x3A));
    private static readonly Brush Bad = new SolidColorBrush(Color.FromRgb(0xD8, 0x5C, 0x5C));
    private static readonly Brush Good = new SolidColorBrush(Color.FromRgb(0x5C, 0xB8, 0x7A));

    /// <summary>造出整块正文，并把各段控件的更新回调挂好。</summary>
    public static UIElement Build(DemoRun demo, out Action refresh)
    {
        var host = new StackPanel();

        TextBlock state = Line("", 13, Primary, FontWeights.SemiBold);
        AutomationProperties.SetAutomationId(state, "Dragon_StateText");
        host.Children.Add(state);

        TextBlock detail = Line("", 11, Secondary);
        detail.Margin = new Thickness(0, 6, 0, 0);
        AutomationProperties.SetAutomationId(detail, "Dragon_DetailText");
        host.Children.Add(detail);

        TextBlock threshold = Line(
            $"没有进展超过 {Describe(demo.Supervisor.NoProgressThreshold)} 就喊你一次。"
            + "这个数字在判定里是同一个值，不是界面上另写一个。",
            11,
            Dim);
        threshold.Margin = new Thickness(0, 10, 0, 0);
        threshold.TextWrapping = TextWrapping.Wrap;
        AutomationProperties.SetAutomationId(threshold, "Dragon_ThresholdText");
        host.Children.Add(threshold);

        // 「重跑」状态的常驻位置。不是重跑时这一段整块隐藏——
        // 一条永远挂着「本次不是重跑」的说明比不写更吵。
        TextBlock restart = Line("", 11, Warn);
        restart.Margin = new Thickness(0, 8, 0, 0);
        restart.TextWrapping = TextWrapping.Wrap;
        restart.Visibility = Visibility.Collapsed;
        AutomationProperties.SetAutomationId(restart, "Dragon_RestartText");
        host.Children.Add(restart);

        host.Children.Add(Spacer(14));
        host.Children.Add(Line("按真实形态触发看看", 12, Primary, FontWeights.SemiBold));

        // 按钮点完要立刻刷新界面，而 refresh 的赋值在下面——先占个位，
        // 让它指向「刷新一次」，赋值完成之前没人会点到。
        var repaint = new Action[1];

        var buttons = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        buttons.Children.Add(Trigger(
            "Dragon_Trigger_Crash", "崩溃退出（exit 3）",
            "进程非零退出。判定应在一秒内落账并喊人。",
            () => { demo.TriggerCrash(); repaint[0]?.Invoke(); }));
        buttons.Children.Add(Trigger(
            "Dragon_Trigger_AttachFail", "信号源挂不上",
            "进程退出信号挂不上。按裁决，这次直接判失败，不许静默开跑。",
            () => { demo.TriggerSignalSourceFailure(); repaint[0]?.Invoke(); }));
        buttons.Children.Add(Trigger(
            "Dragon_Trigger_NoProgress", "三十分钟没进展",
            "进程还活着但一直没有进展。拨的是时钟，阈值仍是配置值。",
            () => { demo.TriggerNoProgress(); repaint[0]?.Invoke(); }));
        buttons.Children.Add(Trigger(
            "Dragon_Trigger_Success", "正常跑完",
            "对照组：没事的时候不该喊人。",
            () => { demo.TriggerSuccess(); repaint[0]?.Invoke(); }));
        buttons.Children.Add(Trigger(
            "Dragon_Trigger_Restart", "第二天接着跑",
            "上一趟崩了、当天还没跑成任何一项，于是这次是整队重跑。",
            () => { demo.TriggerRestart(); repaint[0]?.Invoke(); }));
        host.Children.Add(buttons);

        host.Children.Add(Spacer(16));
        host.Children.Add(Line("留痕", 12, Primary, FontWeights.SemiBold));

        var records = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        host.Children.Add(records);

        host.Children.Add(Spacer(14));
        host.Children.Add(Line("喊人记录", 12, Primary, FontWeights.SemiBold));

        var notices = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        host.Children.Add(notices);

        refresh = () =>
        {
            (string text, Brush stateBrush) = DescribePhase(demo.Supervisor);
            state.Text = text;
            state.Foreground = stateBrush;

            RunVerdict? verdict = demo.Supervisor.Verdict;
            detail.Text = verdict == null
                ? "还没有结论。"
                : verdict.Reason;

            restart.Text = demo.RestartNotice;
            restart.Visibility = demo.IsRestart && demo.RestartNotice.Length > 0
                ? Visibility.Visible
                : Visibility.Collapsed;

            records.Children.Clear();
            foreach (RunRecord record in demo.History)
            {
                records.Children.Add(Row(
                    $"（上一轮）{record.Phase} · {record.Reason}",
                    Stamp(record),
                    Dim));
            }
            foreach (RunRecord record in demo.Supervisor.Records)
            {
                records.Children.Add(Row(
                    $"{record.Phase} · {record.Reason}",
                    Stamp(record),
                    record.LatchedWithinOneSecond ? Secondary : Warn));
            }

            if (demo.History.Count == 0 && demo.Supervisor.Records.Count == 0)
            {
                records.Children.Add(Row("还没有记录", "点上面的按钮走一遍", Dim));
            }

            notices.Children.Clear();
            foreach (NotifyRecord notice in demo.Supervisor.Notifications.Records)
            {
                Brush brush = notice.Outcome switch
                {
                    NotifyOutcome.Sent => Good,
                    NotifyOutcome.Failed => Warn,
                    _ => Bad,
                };
                notices.Children.Add(Row(notice.Title, notice.Detail, brush));
            }

            if (demo.Supervisor.Notifications.Records.Count == 0)
            {
                notices.Children.Add(Row("还没有喊过", "只有出事的时候才会记一条", Dim));
            }
        };

        refresh();
        repaint[0] = refresh;
        return host;
    }

    /// <summary>
    /// 四种状态说人话。顺序与 <see cref="RunPhase"/> 一致，但界面只给四种：
    /// 运行中 / 已失败 / 无进展 / 已完成——种子阶段（Launching、WaitingAfterExit）
    /// 归到「运行中」，因为用户不关心内部走到哪一步。
    /// </summary>
    internal static (string Text, Brush Brush) DescribePhase(RunSupervisor sup) => sup.Phase switch
    {
        RunPhase.Idle => ("还没开始", Secondary),
        RunPhase.Launching => ("正在启动", Secondary),
        RunPhase.Running => ("运行中", Primary),
        RunPhase.WaitingAfterExit => ("运行中 · 进程已退出，等完成信号", Warn),
        RunPhase.Succeeded => ("已完成", Good),
        RunPhase.Failed => ("已失败", Bad),
        RunPhase.NoProgress => ("卡住不动了 · 已经喊过你一次", Warn),
        RunPhase.Stopped => ("已停止", Secondary),
        _ => ("未知", Secondary),
    };

    /// <summary>
    /// 一条留痕的第二行：信号时刻 → 落账时刻，以及真实延迟。
    ///
    /// <para>
    /// 把三个时刻摊开写，是因为「1 秒内留痕」这条判据最容易被写成「看起来是 0 毫秒」——
    /// 演示里的虚拟时钟不走，量出来永远是当场；写出来才能看出这一轮到底等了多久。
    /// </para>
    /// </summary>
    private static string Stamp(RunRecord record)
    {
        string latency = record.Latency.TotalMilliseconds < 1
            ? "当场"
            : $"{record.Latency.TotalMilliseconds:F0} 毫秒";
        return $"信号 {record.SignalAt:HH:mm:ss} → 留痕 {record.RecordedAt:HH:mm:ss}（{latency}）";
    }

    private static string Describe(TimeSpan span)    {
        if (span.TotalMinutes >= 1 && span.TotalMinutes % 1 == 0) return $"{(int)span.TotalMinutes} 分钟";
        return span.TotalSeconds >= 60
            ? $"{(int)span.TotalMinutes} 分 {span.Seconds} 秒"
            : $"{(int)span.TotalSeconds} 秒";
    }

    private static TextBlock Line(string text, double size, Brush brush, FontWeight? weight = null)
        => new()
        {
            Text = text,
            FontSize = size,
            Foreground = brush,
            FontWeight = weight ?? FontWeights.Normal,
            TextWrapping = TextWrapping.Wrap,
        };

    private static Border Spacer(double height) => new() { Height = height };

    private static UIElement Row(string title, string detail, Brush detailBrush)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        panel.Children.Add(Line(title, 11.5, Primary));
        TextBlock second = Line(detail, 10.5, detailBrush);
        second.Margin = new Thickness(0, 2, 0, 0);
        panel.Children.Add(second);
        return panel;
    }

    private static Button Trigger(string automationId, string text, string tip, Action onClick)
    {
        var button = new Button
        {
            Content = text,
            Height = 30,
            Margin = new Thickness(0, 0, 0, 6),
            HorizontalAlignment = HorizontalAlignment.Left,
            MinWidth = 170,
            Padding = new Thickness(10, 0, 10, 0),
            FontSize = 11.5,
            ToolTip = tip,
            Style = (Style)Application.Current.FindResource("GhostBarButton"),
        };
        AutomationProperties.SetAutomationId(button, automationId);
        AutomationProperties.SetName(button, text);
        button.Click += (_, _) => onClick();
        return button;
    }
}
