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
/// 启动器里与「一条龙运行时静音」有关的那部分。
///
/// <para>
/// 单独一个 partial 文件的理由同 <c>MainWindow.Schedule.cs</c>：那个文件已经贴着
/// 20 KB 的闸门上限，而静音这一块自成一段。
/// </para>
///
/// <para>
/// 时序是这一档最容易做坏的地方，写在 <see cref="CardDragonMuteHooks"/> 与
/// <see cref="OnBgiChanged"/> 里：<b>开跑前静音</b>、<b>判定落定那一刻先恢复声音、
/// 再让关机倒计时去挂</b>。顺序反了，用户在 60 秒里点取消就会遇到「关机取消了，
/// 但声音还没回来」。
/// </para>
/// </summary>
public partial class MainWindow
{
    private static readonly Brush MutePrimary = new SolidColorBrush(Color.FromRgb(0xE8, 0xED, 0xF4));
    private static readonly Brush MuteSecondary = new SolidColorBrush(Color.FromRgb(0x8A, 0x8F, 0x99));
    private static readonly Brush MuteDim = new SolidColorBrush(Color.FromRgb(0x6E, 0x74, 0x7E));
    private static readonly Brush MuteGood = new SolidColorBrush(Color.FromRgb(0x5C, 0xB8, 0x7A));

    /// <summary>静音这件事的执行者。整窗生命周期内只建一次。</summary>
    private MuteRunner? _mute;

    /// <summary>静音那一块的刷新回调。窗口重建时会换成新的。</summary>
    private Action? _muteRefresh;

    /// <summary>静音这一档的磁盘流水账路径（自检脚本要读它）。</summary>
    internal static string MuteLogPath => MuteGuard.LogPath();

    /// <summary>拿到（必要时建出）静音执行者。</summary>
    private MuteRunner EnsureMute()
    {
        if (_mute != null) return _mute;

        _mute = new MuteRunner(_store);
        _mute.Changed += () => _muteRefresh?.Invoke();
        return _mute;
    }

    /// <summary>
    /// 开跑那一刻：先静音，再真正启动。
    ///
    /// <para>
    /// 静音失败不拦开跑——用户要的是跑一条龙，不是静音。
    /// 失败原因会写进界面上那一行，让他知道这次没静下来。
    /// </para>
    /// </summary>
    private void MuteBeforeRun(string reason)
    {
        MuteRunner mute = EnsureMute();
        string? problem = mute.OnRunStarted(reason);
        if (problem != null) _muteLastProblem = problem;
        else _muteLastProblem = "";
    }

    /// <summary>最近一次静音没成功的原因，界面直接显示。</summary>
    private string _muteLastProblem = "";

    /// <summary>
    /// 一趟结束时：先把声音恢复回来，再让别的事情（关机倒计时）继续。
    ///
    /// <para>
    /// 顺序不许换。关机倒计时一旦挂上，60 秒之后电脑就没了；
    /// 用户在那一分钟里点取消，听到的必须是已经回来的声音。
    /// </para>
    ///
    /// <para>
    /// 没判定也要能恢复：开跑失败（进程没起来）那种情况根本不会有 verdict，
    /// 而那时候声音已经被我们关掉了——不还回去，用户就是「点了开始、
    /// 看到没能启动、然后电脑没声音了」。
    /// </para>
    /// </summary>
    private void RestoreAfterRun()
    {
        if (_mute == null || !_mute.IsMuted) return;

        RunVerdict? verdict = _bgi?.Supervisor.Verdict;
        if (verdict != null)
        {
            _mute.OnRunEnded(verdict.Phase);
        }
        else if (_bgi?.IsRunning != true)
        {
            // 没有判定、也没有在跑：说明这一趟压根没起来。
            _mute.OnRunEnded(RunPhase.Stopped);
        }
        else
        {
            return;
        }

        _muteLastProblem = "";
    }

    /// <summary>造出「一条龙运行时静音」那一块，并把它接进当前的刷新链。</summary>
    private UIElement BuildMuteSection()
    {
        MuteRunner mute = EnsureMute();
        var host = new StackPanel { Margin = new Thickness(0, 20, 0, 0) };

        var title = new TextBlock
        {
            Text = "一条龙运行时静音",
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Foreground = MutePrimary,
        };
        host.Children.Add(title);

        var intro = new TextBlock
        {
            Text = "开跑的时候把电脑声音关掉，结束再照原样恢复——半夜挂机不吵人。"
                 + "恢复的是开跑前的状态：开跑前本来就静着音，结束之后仍然是静音。",
            FontSize = 11,
            Foreground = MuteSecondary,
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 18,
            Margin = new Thickness(0, 6, 0, 10),
        };
        host.Children.Add(intro);

        // 运行中一眼能看出「现在是管家把声音关了」。这条常驻，不静音时藏起来。
        var bar = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(0x2A, 0x2A, 0x22)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x5A, 0x4A, 0x2A)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(2),
            Padding = new Thickness(10, 8, 10, 8),
            Margin = new Thickness(0, 0, 0, 10),
            Visibility = Visibility.Collapsed,
        };
        var barText = new TextBlock
        {
            FontSize = 11.5,
            Foreground = new SolidColorBrush(Color.FromRgb(0xE0, 0x8C, 0x3A)),
            TextWrapping = TextWrapping.Wrap,
        };
        AutomationProperties.SetAutomationId(barText, "Mute_ActiveText");
        bar.Child = barText;
        host.Children.Add(bar);

        var toggleRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
        var toggle = new CheckBox
        {
            Content = "一条龙运行时静音",
            FontSize = 11.5,
            Foreground = MutePrimary,
            VerticalAlignment = VerticalAlignment.Center,
            IsChecked = _store.Load().MuteEnabled,
        };
        AutomationProperties.SetAutomationId(toggle, "Mute_Enabled");
        toggleRow.Children.Add(toggle);
        host.Children.Add(toggleRow);

        var hint = new TextBlock
        {
            Text = "开跑前是什么样，结束就恢复成什么样：本来有声音就恢复音量，本来就静着音就继续静着。",
            FontSize = 10.5,
            Foreground = MuteDim,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 8),
        };
        AutomationProperties.SetAutomationId(hint, "Mute_Hint");
        host.Children.Add(hint);

        var limits = new TextBlock
        {
            Text = "声音是整台电脑一起静的，不是只静游戏——按程序静音在游戏多进程时总会漏一个。\n"
                 + "如果管家被强行结束（任务管理器里结束进程、蓝屏），会由一个配套的看门狗进程"
                 + "替你恢复；连它也一起被杀掉的话，手动按一下键盘上的静音键就行，音量值我们没动过。"
                 + "恢复失败不会瞒着你，会写在下面那行。",
            FontSize = 10.5,
            Foreground = MuteDim,
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 17,
        };
        AutomationProperties.SetAutomationId(limits, "Mute_Limits");
        host.Children.Add(limits);

        var last = new TextBlock
        {
            FontSize = 10.5,
            Foreground = MuteSecondary,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 8, 0, 0),
        };
        AutomationProperties.SetAutomationId(last, "Mute_LastNote");
        host.Children.Add(last);

        Action repaint = () => { };

        void Apply()
        {
            ShellSettings settings = _store.Load();
            bool wanted = toggle.IsChecked == true;
            if (settings.MuteEnabled == wanted) return;

            settings.MuteEnabled = wanted;
            _store.Save(settings);

            hint.Text = wanted
                ? "记住了：以后一条龙开跑就把声音关掉，结束再照原样恢复。"
                : "记住了：以后不碰你的声音。";
        }

        // UIA 的 TogglePattern 直接翻 IsChecked，不走鼠标，也就不触发 Click。
        // 两个都要挂——只挂 Checked 会「只进不出」，取消勾选不响。
        toggle.Checked += (_, _) => Apply();
        toggle.Unchecked += (_, _) => Apply();

        bool barWasUp = false;

        repaint = () =>
        {
            MuteRunner mute = EnsureMute();

            if (mute.IsMuted)
            {
                MuteSnapshot? before = mute.ActiveBefore;
                barText.Text = "静音中 —— 声音是管家关的，一条龙结束就恢复"
                             + (before != null ? "（开跑前是 " + before.Describe() + "）" : "");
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

            if (_muteLastProblem.Length > 0)
            {
                last.Text = _muteLastProblem;
                last.Foreground = new SolidColorBrush(Color.FromRgb(0xD8, 0x5C, 0x5C));
            }
            else if (mute.LastNote.Length > 0)
            {
                last.Text = mute.LastNote;
                last.Foreground = MuteGood;
            }
            else
            {
                // 还没跑过：说「还没动过」，而不是「现在没静音」——
                // 后者听起来像刚刚发生过什么又被恢复了。
                last.Text = "还没动过你的声音。";
                last.Foreground = MuteDim;
            }
        };

        _muteRefresh = repaint;
        repaint();
        return host;
    }
}
