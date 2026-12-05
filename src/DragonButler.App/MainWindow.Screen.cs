using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using DragonButler.App.M1;
using DragonButler.Core;
using DragonButler.Core.M1;

namespace DragonButler.App;

/// <summary>
/// 启动器里与「一条龙运行时关屏」有关的那部分。
///
/// <para>
/// 单独一个 partial 文件的理由同 <c>MainWindow.Mute.cs</c>：主文件贴着 20 KB 的
/// 闸门上限，而关屏这一块自成一段。
/// </para>
///
/// <para>
/// 时序是这一档最容易做坏的地方，而且任务书点名了顺序：
/// <b>结束 → 先亮屏 → 恢复声音 → 再挂关机倒计时</b>。
/// 万一用户在 60 秒里点取消，屏幕和声音都必须是已经回来的状态——
/// 谁也不想在「关机已取消」的提示旁边面对一块黑屏。
/// </para>
/// </summary>
public partial class MainWindow
{
    private static readonly Brush ScreenPrimary = new SolidColorBrush(Color.FromRgb(0xE8, 0xED, 0xF4));
    private static readonly Brush ScreenSecondary = new SolidColorBrush(Color.FromRgb(0x8A, 0x8F, 0x99));
    private static readonly Brush ScreenDim = new SolidColorBrush(Color.FromRgb(0x6E, 0x74, 0x7E));
    private static readonly Brush ScreenGood = new SolidColorBrush(Color.FromRgb(0x5C, 0xB8, 0x7A));

    /// <summary>关屏这件事的执行者。整窗生命周期内只建一次。</summary>
    private ScreenRunner? _screen;

    /// <summary>关屏那一块的刷新回调。窗口重建时会换成新的。</summary>
    private Action? _screenRefresh;

    /// <summary>关屏这一档的磁盘流水账路径（自检脚本要读它）。</summary>
    internal static string ScreenLogPath => ScreenGuard.LogPath();

    /// <summary>最近一次关屏没成功的原因，界面直接显示。</summary>
    private string _screenLastProblem = "";

    /// <summary>拿到（必要时建出）关屏执行者。</summary>
    private ScreenRunner EnsureScreen()
    {
        if (_screen != null) return _screen;

        _screen = new ScreenRunner(_store);
        _screen.Changed += () => _screenRefresh?.Invoke();
        return _screen;
    }

    /// <summary>
    /// 开跑那一刻：先把屏幕关掉，再真正启动。
    ///
    /// <para>
    /// 关屏失败不拦开跑——用户要的是跑一条龙，不是关灯。失败原因写进界面上那一行。
    /// </para>
    /// </summary>
    private string? ScreenBeforeRun(string reason)
    {
        ScreenRunner screen = EnsureScreen();
        string? problem = screen.OnRunStarted(reason);
        _screenLastProblem = problem ?? "";
        return problem;
    }

    /// <summary>规则表里的「关屏」动作：只负责关，不负责还（还原跟着这一趟的生命周期走）。</summary>
    private string? ScreenBeforeRunRule(string reason) => ScreenBeforeRun(reason);

    /// <summary>
    /// 一趟结束时：先把屏幕点亮，再让别的事情继续。
    ///
    /// <para>
    /// 必须比 <see cref="RestoreAfterRun"/>（恢复声音）和关机倒计时都早。
    /// 只亮屏不做别的，所以这里不需要判断 verdict——屏幕黑着就要亮。
    /// </para>
    /// </summary>
    private void RestoreScreenAfterRun()
    {
        if (_screen == null || !_screen.IsBlanked) return;

        RunVerdict? verdict = _bgi?.Supervisor.Verdict;
        if (verdict != null)
        {
            _screen.OnRunEnded(verdict.Phase);
        }
        else if (_bgi?.IsRunning != true)
        {
            // 没有判定、也没有在跑：这一趟压根没起来，屏幕得还回去。
            _screen.OnRunEnded(RunPhase.Stopped);
        }
        else
        {
            return;
        }

        _screenLastProblem = "";
    }

    /// <summary>造出「一条龙运行时关闭屏幕」那一块，并把它接进当前的刷新链。</summary>
    private UIElement BuildScreenSection()
    {
        ScreenRunner screen = EnsureScreen();
        var host = new StackPanel { Margin = new Thickness(0, 20, 0, 0) };

        var title = new TextBlock
        {
            Text = "一条龙运行时关闭屏幕",
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Foreground = ScreenPrimary,
        };
        host.Children.Add(title);

        var intro = new TextBlock
        {
            Text = "开跑的时候把显示器关掉，结束再点亮——半夜挂机省电，也不刺眼。"
                 + "关的是显示器本身，不是盖一层黑窗口：背光真的灭了。",
            FontSize = 11,
            Foreground = ScreenSecondary,
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 18,
            Margin = new Thickness(0, 6, 0, 10),
        };
        host.Children.Add(intro);

        // 运行中一眼能看出「现在是管家把屏幕关了」。这条常驻，不黑屏时藏起来。
        var bar = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(0x22, 0x2A, 0x2E)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x2A, 0x4A, 0x5A)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(2),
            Padding = new Thickness(10, 8, 10, 8),
            Margin = new Thickness(0, 0, 0, 10),
            Visibility = Visibility.Collapsed,
        };
        var barText = new TextBlock
        {
            FontSize = 11.5,
            Foreground = new SolidColorBrush(Color.FromRgb(0x5C, 0xAE, 0xD8)),
            TextWrapping = TextWrapping.Wrap,
        };
        AutomationProperties.SetAutomationId(barText, "Screen_ActiveText");
        bar.Child = barText;
        host.Children.Add(bar);

        var toggleRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
        var toggle = new CheckBox
        {
            Content = "一条龙运行时关闭屏幕",
            FontSize = 11.5,
            Foreground = ScreenPrimary,
            VerticalAlignment = VerticalAlignment.Center,
            IsChecked = _store.Load().ScreenOffEnabled,
        };
        AutomationProperties.SetAutomationId(toggle, "Screen_Enabled");
        toggleRow.Children.Add(toggle);
        host.Children.Add(toggleRow);

        var hint = new TextBlock
        {
            Text = "跑完、失败、卡住、你自己点停，这四种收尾都会把屏幕点亮。"
                 + "中途想看进度，动一下鼠标或按一下键盘就亮，一条龙不会因此停下。",
            FontSize = 10.5,
            Foreground = ScreenDim,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 8),
        };
        AutomationProperties.SetAutomationId(hint, "Screen_Hint");
        host.Children.Add(hint);

        var limits = new TextBlock
        {
            Text = "关屏用的是系统那条「关闭显示器」的路，和电源选项里到点关屏是同一条。\n"
                 + "屏幕黑着的时候动鼠标、按键盘，Windows 自己就会点亮——这一步不经过管家，"
                 + "所以就算管家被强行结束、连看门狗也一起被杀，抬手碰一下就能亮。"
                 + "我们另外还配了一个看门狗进程：管家被结束时它替你把屏幕喊亮，并记一笔。"
                 + "亮屏失败不会瞒着你，会写在下面那行。",
            FontSize = 10.5,
            Foreground = ScreenDim,
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 17,
        };
        AutomationProperties.SetAutomationId(limits, "Screen_Limits");
        host.Children.Add(limits);

        var last = new TextBlock
        {
            FontSize = 10.5,
            Foreground = ScreenSecondary,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 8, 0, 0),
        };
        AutomationProperties.SetAutomationId(last, "Screen_LastNote");
        host.Children.Add(last);

        Action repaint = () => { };

        void Apply()
        {
            ShellSettings settings = _store.Load();
            bool wanted = toggle.IsChecked == true;
            if (settings.ScreenOffEnabled == wanted) return;

            settings.ScreenOffEnabled = wanted;
            _store.Save(settings);

            hint.Text = wanted
                ? "记住了：以后一条龙开跑就把屏幕关掉，结束再点亮。"
                : "记住了：以后不碰你的屏幕。";
        }

        // UIA 的 TogglePattern 直接翻 IsChecked，不走鼠标，也就不触发 Click。
        // 两个都要挂——只挂 Checked 会「只进不出」，取消勾选不响。
        toggle.Checked += (_, _) => Apply();
        toggle.Unchecked += (_, _) => Apply();

        bool barWasUp = false;

        repaint = () =>
        {
            ScreenRunner runner = EnsureScreen();

            if (runner.IsBlanked)
            {
                // 屏幕黑着、但用户已经自己碰亮过：这时候还说「黑屏中」就是在说谎。
                barText.Text = runner.WokenByUser
                    ? "屏幕是管家关的，你已经把它碰亮了——一条龙还在跑。"
                    : "黑屏中 —— 屏幕是管家关的，一条龙结束就点亮";
                bar.Visibility = Visibility.Visible;

                // 第一次出现时滚进视野，只滚一次：用户往回翻的时候不该被每秒拽回来。
                if (!barWasUp)
                {
                    barWasUp = true;
                    bar.Dispatcher.BeginInvoke(
                        new Action(() => bar.BringIntoView()),
                        System.Windows.Threading.DispatcherPriority.Loaded);
                }
            }
            else
            {
                bar.Visibility = Visibility.Collapsed;
                barWasUp = false;
            }

            if (_screenLastProblem.Length > 0)
            {
                last.Text = _screenLastProblem;
                last.Foreground = new SolidColorBrush(Color.FromRgb(0xD8, 0x5C, 0x5C));
            }
            else if (runner.LastNote.Length > 0)
            {
                last.Text = runner.LastNote;
                last.Foreground = ScreenGood;
            }
            else
            {
                last.Text = "还没关过你的屏幕。";
                last.Foreground = ScreenDim;
            }
        };

        _screenRefresh = repaint;
        repaint();
        return host;
    }
}
