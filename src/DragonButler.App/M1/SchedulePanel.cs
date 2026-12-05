using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using DragonButler.Core.M1;

namespace DragonButler.App.M1;

/// <summary>
/// 「每天几点跑」那一块：设时间、看下一次、取消。
///
/// <para>
/// 放在一条龙窗口里而不是另开一张卡：定时跑的就是这条一条龙，
/// 用户设完时间抬头就能看见「下一次：明天 02:00」，中间不用跳窗口。
/// </para>
///
/// <para>
/// 两句限制必须写在界面上而不是说明书里：电脑关着的时候没人能替你按开始，
/// 程序没开也一样。写了这两句，用户半夜发现没跑就不会以为是程序坏了。
/// </para>
/// </summary>
internal static class SchedulePanel
{
    private static readonly Brush Primary = new SolidColorBrush(Color.FromRgb(0xE8, 0xED, 0xF4));
    private static readonly Brush Secondary = new SolidColorBrush(Color.FromRgb(0x8A, 0x8F, 0x99));
    private static readonly Brush Dim = new SolidColorBrush(Color.FromRgb(0x6E, 0x74, 0x7E));
    private static readonly Brush Warn = new SolidColorBrush(Color.FromRgb(0xE0, 0x8C, 0x3A));
    private static readonly Brush Good = new SolidColorBrush(Color.FromRgb(0x5C, 0xB8, 0x7A));

    /// <summary>最近几条定时记录。跳过一次、跑过一次都要留下痕迹。</summary>
    private static readonly List<string> Notes = new();

    /// <summary>记一条定时相关的痕迹（到点开跑 / 跳过 / 取消）。</summary>
    public static void Note(string text)
    {
        Notes.Insert(0, $"{DateTimeOffset.Now:HH:mm:ss}　{text}");
        while (Notes.Count > 5) Notes.RemoveAt(Notes.Count - 1);
    }

    public static UIElement Build(ScheduleRunner runner, out Action refresh)
    {
        var host = new StackPanel { Margin = new Thickness(0, 16, 0, 0) };

        host.Children.Add(new TextBlock
        {
            Text = "定时启动",
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = Primary,
        });

        host.Children.Add(new TextBlock
        {
            Text = "到点自己开跑，不用你爬起来按。时间按这台电脑的钟算。",
            FontSize = 11,
            LineHeight = 18,
            Margin = new Thickness(0, 5, 0, 0),
            TextWrapping = TextWrapping.Wrap,
            Foreground = Secondary,
        });

        // 现在设的是什么。这一行是用户确认「我设对了没」的唯一依据。
        var next = new TextBlock
        {
            FontSize = 12,
            Margin = new Thickness(0, 8, 0, 0),
            TextWrapping = TextWrapping.Wrap,
            Foreground = Secondary,
        };
        AutomationProperties.SetAutomationId(next, "Schedule_NextText");
        host.Children.Add(next);

        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 8, 0, 0),
        };

        var box = new TextBox
        {
            Text = DailySchedule.Format(runner.Schedule.Time),
            Width = 64,
            Height = 28,
            FontSize = 12,
            TextAlignment = TextAlignment.Center,
            Background = new SolidColorBrush(Color.FromRgb(0x22, 0x2A, 0x35)),
            Foreground = Primary,
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x35, 0x3F, 0x4D)),
        };
        AutomationProperties.SetAutomationId(box, "Schedule_TimeBox");
        AutomationProperties.SetName(box, "每天几点跑（HH:mm）");
        row.Children.Add(box);

        Button save = Small("Schedule_Save", "每天这个点跑", "把这个时间记下来，到点自己开跑。", null);
        save.Margin = new Thickness(8, 0, 0, 0);
        row.Children.Add(save);

        Button cancel = Small("Schedule_Cancel", "取消定时", "取消之后到点不会再跑，设的时间还留着。", null);
        cancel.Margin = new Thickness(8, 0, 0, 0);
        row.Children.Add(cancel);

        host.Children.Add(row);

        var hint = new TextBlock
        {
            FontSize = 10.5,
            LineHeight = 17,
            Margin = new Thickness(0, 6, 0, 0),
            TextWrapping = TextWrapping.Wrap,
            Foreground = Dim,
        };
        AutomationProperties.SetAutomationId(hint, "Schedule_HintText");
        host.Children.Add(hint);

        // 两句限制。写在界面上，不藏在说明书里。
        var limits = new TextBlock
        {
            Text = "电脑关机或者睡眠的时候不会跑——那时候没有程序能替你按开始。"
                 + "需要电脑开机，并且管家开着。"
                 + "\n管家被关掉之后到点也没人触发；想让它一直在，先别关它。",
            FontSize = 10.5,
            LineHeight = 17,
            Margin = new Thickness(0, 8, 0, 0),
            TextWrapping = TextWrapping.Wrap,
            Foreground = Dim,
        };
        AutomationProperties.SetAutomationId(limits, "Schedule_LimitsText");
        host.Children.Add(limits);

        var logTitle = new TextBlock
        {
            Text = "定时记录",
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 12, 0, 0),
            Foreground = Primary,
        };
        host.Children.Add(logTitle);

        // 汇总行。做成 TextBlock 而不是给下面的 StackPanel 挂 id：
        // WPF 的 StackPanel 默认不进 UIA 树（纯布局元素不暴露），挂上去等于没挂，
        // 自动测试会以为这一块丢了。
        var logSummary = new TextBlock
        {
            Text = "",
            FontSize = 10.5,
            Margin = new Thickness(0, 3, 0, 0),
            Foreground = Dim,
            TextWrapping = TextWrapping.Wrap,
        };
        AutomationProperties.SetAutomationId(logSummary, "Schedule_LogSummary");
        host.Children.Add(logSummary);

        var logHost = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
        // v2 / M2 补测：记录区要给个标识。取证脚本要能把它滚进视野再截图——
        // 否则「规则触发」那条永远在视口下面，截图里看不见，等于没有证据。
        AutomationProperties.SetAutomationId(logHost, "Schedule_LogHost");
        host.Children.Add(logHost);

        // 先把刷新逻辑放进一个变量：C# 不许在 lambda 里碰 out 参数，
        // 而 Save / Cancel 都要在保存或取消之后立刻重画。
        Action repaint = () => { };

        refresh = () =>
        {
            DailySchedule schedule = runner.Schedule;
            next.Text = schedule.Enabled ? runner.DescribeNext() : "定时已取消。";
            next.Foreground = schedule.Enabled ? Good : Dim;
            if (schedule.Enabled) box.Text = DailySchedule.Format(schedule.Time);

            logHost.Children.Clear();
            if (Notes.Count == 0)
            {
                logSummary.Text = "还没有记录。";
                logHost.Children.Add(new TextBlock
                {
                    Text = "到点跑过、跳过一次，都会记在这里。",
                    FontSize = 10.5,
                    Foreground = Dim,
                    TextWrapping = TextWrapping.Wrap,
                });
            }
            else
            {
                logSummary.Text = $"最近 {Notes.Count} 条：";
                foreach (string note in Notes)
                {
                    logHost.Children.Add(new TextBlock
                    {
                        Text = note,
                        FontSize = 10.5,
                        LineHeight = 17,
                        Foreground = Secondary,
                        TextWrapping = TextWrapping.Wrap,
                    });
                }
            }
        };

        repaint = refresh;


        void Save()
        {
            if (!DailySchedule.TryParse(box.Text, out TimeOnly time))
            {
                hint.Text = "时间得写成 02:00 这样（24 小时制）。现在还是原来那个点。";
                hint.Foreground = Warn;
                return;
            }

            box.Text = DailySchedule.Format(time);
            runner.Apply(new DailySchedule(true, time));

            hint.Text = $"记住了：每天 {DailySchedule.Format(time)} 跑。"
                      + "到点这一趟会在留痕里写「定时触发」，和手动点的分得开。";
            hint.Foreground = Secondary;
            repaint();
        }

        void Cancel()
        {
            runner.Apply(new DailySchedule(false, runner.Schedule.Time));
            Note("定时已取消。");
            hint.Text = "定时已取消。到点不会再跑，上面那个时间还留着，随时能再开。";
            hint.Foreground = Secondary;
            repaint();
        }

        save.Click += (_, _) => Save();
        cancel.Click += (_, _) => Cancel();
        box.KeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Enter) Save();
        };

        refresh();
        return host;
    }

    private static Button Small(string automationId, string text, string tip, Action? onClick)
    {
        var b = new Button
        {
            Content = text,
            Height = 28,
            Padding = new Thickness(12, 0, 12, 0),
            FontSize = 11.5,
            ToolTip = tip,
        };
        if (onClick != null) b.Click += (_, _) => onClick();
        AutomationProperties.SetAutomationId(b, automationId);
        return b;
    }
}