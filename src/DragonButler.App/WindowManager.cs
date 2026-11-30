using System.IO;
using System.Windows;
using DragonButler.Core;

namespace DragonButler.App;

/// <summary>
/// 管功能窗：谁开着、摆在哪儿、跟不跟着启动器走。
///
/// <para>
/// 单独一层而不是塞进 <see cref="MainWindow"/>，是因为它要同时知道启动器
/// 和每个子窗的坐标。<b>接合靠位置同步，不用 <c>SetParent</c></b>——
/// 跨进程（将来托管本体时）设父会把消息泵和 owner 关系搅乱，
/// QQ 自己也没这么做（见 docs/plans/ui-reference-qq.md 的实测）。
/// </para>
/// </summary>
public sealed class WindowManager
{
    private readonly MainWindow _launcher;
    private readonly ShellSettingsStore _store;
    private readonly Dictionary<string, FeatureWindow> _open = new(StringComparer.Ordinal);

    /// <summary>启动器上一次被看到的左上角。跟随要用位移量，没有它就只剩重新贴靠。</summary>
    private Point _lastLauncherPos;

    private ShellSettings _settings;

    public WindowManager(MainWindow launcher, ShellSettingsStore store, ShellSettings settings)
    {
        _launcher = launcher;
        _store = store;
        _settings = settings;

        // 构造这一刻窗口还没布局：Left/Top 是 NaN。若拿它当基准，之后每次
        // 位移都算成 NaN，跟随就成了哑的——而且界面上一点异常都看不出来。
        // 先给 0，等窗口真出现再记一次真实位置。
        _lastLauncherPos = new Point(0, 0);
        launcher.Loaded += (_, _) => SyncLauncherPos();
        launcher.ContentRendered += (_, _) => SyncLauncherPos();
        _launcher.LocationChanged += OnLauncherMoved;
        _launcher.Closed += (_, _) => CloseAll();
    }

    public ShellSettings Settings => _settings;

    public LauncherMode Mode
    {
        get => _settings.Mode;
        set
        {
            if (_settings.Mode == value) return;
            _settings.Mode = value;
            Save();

            // 切模式要立刻兑现，不能等用户再点一次卡片：
            // 效率模式下所有窗贴回启动器右侧连成一体，经典模式下按错位排开——
            // 只是「换了个单选按钮」而窗口原地不动，等于这个开关没接上。
            if (value == LauncherMode.Efficiency)
            {
                Relayout();
            }
            else
            {
                int index = 0;
                foreach (FeatureWindow window in _open.Values) CascadeAt(window, index++);
            }
        }
    }

    public bool FollowLauncher
    {
        get => _settings.FollowLauncher;
        set
        {
            if (_settings.FollowLauncher == value) return;
            _settings.FollowLauncher = value;
            Save();
        }
    }

    /// <summary>这张卡现在有没有窗口开着。</summary>
    public bool IsOpen(string cardId) => _open.ContainsKey(cardId);

    /// <summary>已开窗口数。测试与状态行要读。</summary>
    public int OpenCount => _open.Count;

    /// <summary>
    /// 打开一张卡的窗口。已经开着就聚焦，不重复开——
    /// 「点两下开出两个一样的窗」是这类壳最容易犯的错。
    /// </summary>
    public FeatureWindow Open(string cardId, string caption, object body, string status)
    {
        if (_open.TryGetValue(cardId, out FeatureWindow? existing))
        {
            if (existing.WindowState == WindowState.Minimized)
            {
                existing.WindowState = WindowState.Normal;
            }

            existing.Activate();
            return existing;
        }

        var window = new FeatureWindow
        {
            CardId = cardId,
            Title = caption,
        };
        window.SetCaption(caption);
        window.SetBody(body);
        window.SetStatus(status);
        window.Closed += (_, _) => _open.Remove(cardId);

        _open[cardId] = window;

        Relayout();

        window.Show();
        return window;
    }

    public void Close(string cardId)
    {
        if (_open.TryGetValue(cardId, out FeatureWindow? window)) window.Close();
    }

    public void CloseAll()
    {
        foreach (FeatureWindow window in _open.Values.ToList())
        {
            window.Closed -= null;
            window.Close();
        }

        _open.Clear();
    }

    /// <summary>把窗贴到启动器右侧。切模式、首次打开都走这里，保证只有一个贴靠算法。</summary>
    /// <summary>
    /// 把已开的窗按 <see cref="ShellSettings.Mode"/> 重新摆一遍。
    ///
    /// <para>
    /// 开窗、切模式都走这一处：效率模式下按序号依次贴启动器右侧（不让第二扇盖住第一扇），
    /// 经典模式下按序号错位排开。两个入口各写一份的话，迟早一边改了另一边没改。
    /// </para>
    /// </summary>
    private void Relayout()
    {
        bool efficiency = _settings.Mode == LauncherMode.Efficiency;

        // 按卡 id 排序再摆，否则 Dictionary 的遍历顺序一变，窗口就跳位置。
        var ordered = _open
            .OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => pair.Value)
            .ToList();

        for (int i = 0; i < ordered.Count; i++)
        {
            if (efficiency) DockToLauncher(ordered[i], i);
            else CascadeAt(ordered[i], i);
        }
    }
    /// <summary>
    /// 效率模式下这一扇该放哪：沿启动器右侧依次横向排开，排到工作区右边缘就换行往下。
    ///
    /// <para>
    /// 全都贴同一坐标的话，开第二张卡就把第一扇整个盖住；
    /// 只错开二三十像素也还是盖住，用户看不出「其实开了两个」。
    /// 横向并排能一眼看到开了几扇，这也是 QQ 双栏那种「连成一片」的样子。
    /// </para>
    /// </summary>
    private void DockToLauncher(FeatureWindow window, int index = 0)
    {
        LayoutBox work = WorkBox();
        LayoutBox first = WindowPlacement.AttachRight(
            LauncherBox(),
            window.Width,
            window.Height,
            work);

        double left = first.Left;
        double top = first.Top;
        int perRow = Math.Max(1, (int)((work.Right - first.Left) / Math.Max(1, window.Width)));

        for (int i = 0; i < index; i++)
        {
            int column = (i + 1) % perRow;
            int row = (i + 1) / perRow;
            left = first.Left + (column * window.Width);
            top = first.Top + (row * window.Height);
            if (left + window.Width > work.Right + 0.5 || top + window.Height > work.Bottom + 0.5)
            {
                left = first.Left;
                top = first.Top + ((i + 1) * 28);
            }
        }

        LayoutBox target = WindowPlacement.Clamp(
            new LayoutBox(left, top, window.Width, window.Height),
            work);

        window.Left = target.Left;
        window.Top = target.Top;
    }
    /// <summary>
    /// 按序号错位摆一个窗。切到经典模式要重排已开的窗，那时序号由调用方给——
    /// 拿 <c>_open.Count - 1</c> 会让所有窗算出同一个位置，叠成一摞。
    /// </summary>
    private void CascadeAt(FeatureWindow window, int index)
    {
        const double Step = 28;

        LayoutBox work = WorkBox();
        var start = new LayoutBox(
            work.Left + (_launcher.Width + 24),
            work.Top + 24,
            window.Width,
            window.Height);

        LayoutBox placed = WindowPlacement.Clamp(
            start with { Left = start.Left + Step * index, Top = start.Top + Step * index },
            work);

        window.Left = placed.Left;
        window.Top = placed.Top;
    }
    /// <summary>
    /// 启动器被拖走。
    ///
    /// <para>
    /// 只有「效率模式 + 跟随开关打开」时才动别人的窗。经典模式下窗口各走各的，
    /// 跟随开关关掉之后也一样——那正是「= QQ 原生行为」的意思。
    /// </para>
    /// </summary>
    /// <summary>
    /// 窗口有没有被真正摆到某个位置。WPF 在布局前把 Left/Top 报成 NaN，
    /// 拿 NaN 去做加减得到的还是 NaN，最后赋值给 Left 会被静默忽略。
    /// </summary>
    private bool IsPlaced()
        => !double.IsNaN(_launcher.Left) && !double.IsNaN(_launcher.Top);

    /// <summary>把「启动器现在在哪」记成基准。窗口第一次出现时调一次。</summary>
    private void SyncLauncherPos()
    {
        if (!IsPlaced()) return;
        _lastLauncherPos = new Point(_launcher.Left, _launcher.Top);
        UiDiagnostics.Trace($"sync launcher={_lastLauncherPos}");
    }
    private void OnLauncherMoved(object? sender, EventArgs e)
    {
        if (!IsPlaced()) return;

        var now = new Point(_launcher.Left, _launcher.Top);
        double dx = now.X - _lastLauncherPos.X;
        double dy = now.Y - _lastLauncherPos.Y;
        _lastLauncherPos = now;

        UiDiagnostics.Trace($"moved now={now} d=({dx},{dy}) mode={_settings.Mode} follow={_settings.FollowLauncher} open={_open.Count}");

        if (dx == 0 && dy == 0) return;
        if (_settings.Mode != LauncherMode.Efficiency || !_settings.FollowLauncher) return;

        LayoutBox work = WorkBox();
        var before = new LayoutBox(now.X - dx, now.Y - dy, 0, 0);
        var after = new LayoutBox(now.X, now.Y, 0, 0);

        foreach (FeatureWindow window in _open.Values)
        {
            if (window.WindowState == WindowState.Minimized) continue;

            LayoutBox moved = WindowPlacement.FollowBy(
                new LayoutBox(window.Left, window.Top, window.Width, window.Height),
                before,
                after,
                work);

            if (double.IsNaN(moved.Left) || double.IsNaN(moved.Top))
            {
                // 功能窗自己还没摆过位，跟着算没有意义——直接按接缝重新贴上去。
                UiDiagnostics.Trace($"follow {window.Title} 未就位，改为重新贴靠");
                DockToLauncher(window, 0);
                continue;
            }

            UiDiagnostics.Trace($"follow {window.Title} {window.Left},{window.Top} -> {moved.Left},{moved.Top}");
            window.Left = moved.Left;
            window.Top = moved.Top;
        }
    }

    private LayoutBox LauncherBox()
        => new(_launcher.Left, _launcher.Top, _launcher.Width, _launcher.Height);

    /// <summary>
    /// 工作区。用 <c>SystemParameters.WorkArea</c> 而不是 <c>SystemParameters.PrimaryScreenWidth</c>：
    /// 后者含任务栏，贴着算会让窗口落到任务栏底下。
    /// </summary>
    private static LayoutBox WorkBox()
    {
        Rect work = SystemParameters.WorkArea;
        return new LayoutBox(work.Left, work.Top, work.Width, work.Height);
    }

    private void Save()
    {
        try
        {
            _store.Save(_settings);
        }
        catch (IOException)
        {
            // 设置写不进去不该让用户的操作失败：这次的选择仍然生效，只是重启后不记得。
            // 这里不弹框——任务书没要求，弹了反而打断拖动。
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
