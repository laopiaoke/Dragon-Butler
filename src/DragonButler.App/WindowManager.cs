using System;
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
///
/// <para>
/// <b>两种模式的窗口数是不同的</b>。经典模式下每张卡一扇独立窗，用户可以随便摆；
/// 效率模式下只有一扇停泊窗，点别的卡是<b>换内容</b>，不是再开一扇——
/// 这是 QQ 的真实形态：点另一个群聊，右侧那一栏整个换成新的会话，
/// 不会越点越多。早期版本按「贴右侧横向并排」做，点三张卡就有三扇窗，
/// 与用户看到的 QQ 不是一回事。
/// </para>
/// </summary>
public sealed partial class WindowManager
{
    /// <summary>效率模式那扇唯一的停泊窗。字段为 null 表示还没开过。</summary>
    private FeatureWindow? _docked;

    /// <summary>停泊窗现在装的是哪张卡。换卡时只换内容，不动窗口。</summary>
    private string? _dockedCardId;

    private readonly MainWindow _launcher;
    private readonly ShellSettingsStore _store;

    /// <summary>经典模式下每张卡各自那扇窗。</summary>
    private readonly Dictionary<string, FeatureWindow> _open = new(StringComparer.Ordinal);

    /// <summary>启动器上一次被看到的左上角。用它算位移，判断这次动是不是真的动了。</summary>
    private Point _lastLauncherPos;

    /// <summary>
    /// 停泊窗相对启动器左上角的偏移。效率模式的「贴着」就是这个偏移保持不变。
    ///
    /// <para>
    /// 记偏移而不是每帧累加位移：拖到屏幕边缘被夹回工作区时，累加会把差额永久留在里面，
    /// 再拖回来窗口就永远错开一截。每帧用「启动器位置 + 偏移」重建，拖回来自动接上。
    /// </para>
    /// </summary>
    private Point _dockedOffset;

    /// <summary>正在按启动器位置摆停泊窗。这期间它自己的 LocationChanged 不算「用户挪了」。</summary>
    private bool _placingDocked;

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
            LauncherMode previous = _settings.Mode;
            _settings.Mode = value;
            Save();

            // 切模式要立刻兑现，不能等用户再点一次卡片。
            // 两个方向都靠这套收敛：回效率模式必须把多扇窗并成一扇。
            if (value == LauncherMode.Efficiency) CollapseToDocked();
            else RestoreFromDocked(previous);
        }
    }

    // v2 / E1：原来这里有个 FollowLauncher 开关，能在效率模式下把跟随关掉。
    // 那正是「假模式」的来源——模式写着效率、拖动却不跟，和经典模式一样。
    // 「贴在旁边、一起走」是效率模式的定义，不能由第二个开关否决，属性已删除。

    /// <summary>当前总共开了几扇功能窗。测试数窗口用。</summary>
    public int OpenCount => _settings.Mode == LauncherMode.Efficiency
        ? (_docked == null ? 0 : 1)
        : _open.Count;

    /// <summary>停泊窗现在装的是哪张卡；没开或经典模式时为 null。</summary>
    public string? DockedCardId => _settings.Mode == LauncherMode.Efficiency ? _dockedCardId : null;

    /// <summary>这张卡现在是不是正被显示着。</summary>
    public bool IsOpen(string cardId) => _settings.Mode == LauncherMode.Efficiency
        ? _dockedCardId == cardId
        : _open.ContainsKey(cardId);

    /// <summary>
    /// 打开一张卡。
    ///
    /// <para>
    /// 效率模式：<b>永远只有一扇窗</b>。已经开着就换内容 + 聚焦，位置尺寸一律不动
    /// （类 QQ 换会话不换窗）；还没开就开一扇，贴在启动器右侧。
    /// </para>
    /// <para>
    /// 经典模式：每张卡各自一扇，已经开着就聚焦，不重复开。
    /// </para>
    /// </summary>
    public FeatureWindow Open(string cardId, string caption, object body, string status)
    {
        if (_settings.Mode == LauncherMode.Efficiency)
        {
            if (_docked == null)
            {
                _docked = CreateWindow(cardId, caption, body, status);
                _dockedCardId = cardId;
                _docked.Closed += (_, _) => OnDockedClosed();
                _docked.LocationChanged += OnDockedMoved;
                _docked.SizeChanged += (_, _) => RememberDockedOffset();

                // v2 / E1-R：停泊窗的标题栏不当拖动条。两扇窗是一个整体，
                // 能单独拖走就等于「贴靠随时可以失效」——而用户看不出是自己弄的。
                _docked.SetDraggable(false);

                // 先摆位再 Show：Show 之后再设 Left/Top 会有一段可见的跳位。
                DockToLauncher(_docked);
                _docked.Show();
                return _docked;
            }

            // 已经有停泊窗：只换内容。位置、尺寸、窗口句柄都不动。
            if (_dockedCardId != cardId)
            {
                _dockedCardId = cardId;
                _docked.CardId = cardId;
                _docked.SetCaption(caption);
                _docked.SetBody(body);
                _docked.SetStatus(status);
                UiDiagnostics.Trace($"docked 跳转 {cardId}");
            }

            if (_docked.WindowState == WindowState.Minimized) _docked.WindowState = WindowState.Normal;
            _docked.Activate();
            return _docked;
        }

        if (_open.TryGetValue(cardId, out FeatureWindow? existing))
        {
            // v2 / R3-B+：经典模式下同一个卡被点第二次时，必须把这次新拼的内容换进去。
            //
            // 以前这里只 Activate。可调用方每次点卡都会重新 Build 一份面板，并把刷新的
            // 委托挂在那份新控件上——面板被丢掉之后，屏幕上那份绑的是上一批委托，
            // 而 App 手里刷的是没人看得见的那一份。表现是「后台真的在跑，界面一直写还没开始」，
            // 而且怎么点都刷不回来（只有关掉那扇窗再开才会好）。
            // 真机实测踩到过：BetterGI 已经起来了，面板仍停在「还没开始」。
            if (existing.WindowState == WindowState.Minimized) existing.WindowState = WindowState.Normal;
            existing.SetBody(body);
            existing.SetCaption(caption);
            existing.SetStatus(status);
            existing.Activate();
            return existing;
        }

        var window = CreateWindow(cardId, caption, body, status);
        _open[cardId] = window;
        window.Closed += (_, _) => _open.Remove(cardId);

        CascadeAt(window, _open.Count - 1);
        window.Show();
        return window;
    }

    private FeatureWindow CreateWindow(string cardId, string caption, object body, string status)
    {
        var window = new FeatureWindow
        {
            CardId = cardId,
            Title = caption,
        };

        FitWindowToWork(window);

        window.SetCaption(caption);
        window.SetBody(body);
        window.SetStatus(status);
        return window;
    }

    private void OnDockedClosed()
    {
        // 用户自己关掉了停泊窗：回到「一扇都没开」的状态。
        // 下次点卡片会重新开一扇——而不是记住刚才装的是哪张，那样看起来像没关掉。
        _docked = null;
        _dockedCardId = null;
        UiDiagnostics.Trace("docked 已关闭");
    }

    /// <summary>
    /// 用户自己把停泊窗拖开了。
    ///
    /// <para>
    /// <b>效率模式下这扇窗不该能单独走</b>：它是启动器的一部分。早先的写法是
    /// 「你挪了就以新位置为基准，之后从这儿跟」——结果拖过一次之后贴靠就名存实亡，
    /// 缝变宽、顶端不再对齐，而且用户看不出是自己弄的。
    /// </para>
    /// <para>
    /// 现在两层保证：① <see cref="FeatureWindow.SetDraggable"/> 把停泊窗的标题栏拖动
    /// 关掉，正常路径下根本拖不动；② 万一从别的路径（快捷键、系统辅助工具、DPI 变化）
    /// 让它挪了，这里立刻按记下的偏移摆回去。**不认用户手改的新位置**——
    /// 想各摆各的，切经典模式。
    /// </para>
    /// </summary>
    private void OnDockedMoved(object? sender, EventArgs e)
    {
        if (_placingDocked) return;
        if (_settings.Mode != LauncherMode.Efficiency) return;

        UiDiagnostics.Trace("docked 位置被改动，按偏移摆回");
        FollowDocked();
    }

    public void Close(string cardId)
    {
        if (_settings.Mode == LauncherMode.Efficiency)
        {
            if (_dockedCardId == cardId) _docked?.Close();
            return;
        }

        if (_open.TryGetValue(cardId, out FeatureWindow? window)) window.Close();
    }

    public void CloseAll()
    {
        _docked?.Close();
        _docked = null;
        _dockedCardId = null;

        foreach (FeatureWindow window in _open.Values.ToList()) window.Close();
        _open.Clear();
    }

    /// <summary>
    /// 效率模式：把多扇窗收成一扇。
    ///
    /// <para>
    /// 从经典模式切回来时，用户可能开着好几扇。收敛规则是「留下最后打开的那扇」——
    /// 它最可能是用户正在看的那扇。其余的直接关掉，不是藏起来：
    /// 藏起来会留下一堆看不见的窗口，退出时要一个个关，还容易漏。
    /// </para>
    /// </summary>
    private void CollapseToDocked()
    {
        if (_open.Count == 0)
        {
            if (_docked != null) DockToLauncher(_docked);
            return;
        }

        // 最后打开的那扇 = 最近 Show 的那扇。Dictionary 保序，取末尾。
        FeatureWindow keep = _open.Last().Value;
        string keepId = _open.Last().Key;
        string caption = keep.CaptionText;
        string status = keep.StatusText;

        foreach (var pair in _open.Where(p => !ReferenceEquals(p.Value, keep)).ToList())
        {
            pair.Value.Close();
        }

        _open.Clear();

        // 复用那一扇窗，换角色当停泊窗：句柄与已加载的内容都不白费。
        _docked = keep;
        _dockedCardId = keepId;
        _docked.CardId = keepId;
        _docked.Closed += (_, _) => OnDockedClosed();
        _docked.LocationChanged += OnDockedMoved;
        _docked.SizeChanged += (_, _) => RememberDockedOffset();

        // v2 / E1-R：从独立窗收编成停泊窗，标题栏拖动要一起关掉——
        // 否则这一扇是「能拖的停泊窗」，和其余走 Open 进来的不一致。
        _docked.SetDraggable(false);

        DockToLauncher(_docked);

        UiDiagnostics.Trace($"收敛为停泊窗 {keepId}（内容 {caption} / {status}）");
    }

    /// <summary>
    /// 经典模式：把停泊窗还原成独立窗。
    ///
    /// <para>
    /// 直接把那一扇切成经典模式的独立窗最省事——用户看到的还是同一页内容，
    /// 只是它不再贴着启动器。切过去之后它就可以被随便摆了。
    /// </para>
    /// </summary>
    private void RestoreFromDocked(LauncherMode previous)
    {
        if (_docked == null) return;
        _docked.LocationChanged -= OnDockedMoved;

        // 变成独立窗了：四条边框回来，标题栏重新能拖。
        _docked.SetSeam(SeamSide.None);
        _docked.SetDraggable(true);

        if (previous == LauncherMode.Efficiency && _dockedCardId != null)
        {
            _open[_dockedCardId] = _docked;
            FeatureWindow window = _docked;
            window.Closed += (_, _) => _open.Remove(window.CardId);
            CascadeAt(window, _open.Count - 1);
        }

        _docked = null;
        _dockedCardId = null;
    }

    /// <summary>
    /// 效率模式下停泊窗该放哪：贴启动器右侧，接缝不留缝。
    /// 窗口位置尺寸在跳转内容时<b>不动</b>——只有这里会改它。
    /// </summary>
    private void DockToLauncher(FeatureWindow window)
    {
        LayoutBox target = WindowPlacement.AttachRight(
            LauncherBox(),
            window.Width,
            window.Height,
            WorkBox());

        PlaceDocked(window, target.Left, target.Top);
        RememberDockedOffset();
        ApplySeam();
    }

    /// <summary>
    /// 按启动器当前位置 + 记下的偏移摆放停泊窗。
    /// 拖动途中每一帧都走这里，所以「贴着」是每帧重建的，不会累积误差。
    /// </summary>
    private void FollowDocked()
    {
        if (_docked == null || _docked.WindowState == WindowState.Minimized) return;
        if (double.IsNaN(_docked.Width) || double.IsNaN(_docked.Height)) return;

        LayoutBox target = WindowPlacement.FollowAnchor(
            LauncherBox(),
            _dockedOffset.X,
            _dockedOffset.Y,
            _docked.Width,
            _docked.Height,
            WorkBox());

        PlaceDocked(_docked, target.Left, target.Top);
        ApplySeam();
    }

    /// <summary>
    /// 摆停泊窗的位置。摆的过程中把它自己的移动事件屏蔽掉，
    /// 否则「跟着走」会被误判成「用户手动挪窗」，偏移就记乱了。
    /// </summary>
    private void PlaceDocked(FeatureWindow window, double left, double top)
    {
        _placingDocked = true;
        try
        {
            if (!double.IsNaN(left)) window.Left = left;
            if (!double.IsNaN(top)) window.Top = top;
        }
        finally
        {
            _placingDocked = false;
        }
    }

    /// <summary>记下当前停泊窗相对启动器的偏移。贴靠、切模式、用户手动挪之后都要记一次。</summary>
    private void RememberDockedOffset()
    {
        if (_docked == null) return;
        if (double.IsNaN(_docked.Left) || double.IsNaN(_docked.Top)) return;
        if (double.IsNaN(_launcher.Left) || double.IsNaN(_launcher.Top)) return;

        _dockedOffset = new Point(_docked.Left - _launcher.Left, _docked.Top - _launcher.Top);
    }

    /// <summary>
    /// 按序号错位摆一扇独立窗。经典模式下开窗与切换都要重排，
    /// 序号由调用方给——拿 <c>_open.Count - 1</c> 会让所有窗算出同一个位置，叠成一摞。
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

    /// <summary>
    /// 启动器被拖走。
    ///
    /// <para>
    /// 只有效率模式才动别人的窗：停泊窗按记下的偏移跟着走。经典模式下各走各的
    /// ——那正是两种模式唯一的行为差别，也是「效率模式」这个说法成立的全部依据。
    /// </para>
    /// </summary>
    private void OnLauncherMoved(object? sender, EventArgs e)
    {
        if (!IsPlaced()) return;

        var now = new Point(_launcher.Left, _launcher.Top);
        double dx = now.X - _lastLauncherPos.X;
        double dy = now.Y - _lastLauncherPos.Y;
        _lastLauncherPos = now;

        UiDiagnostics.Trace($"moved now={now} d=({dx},{dy}) mode={_settings.Mode} docked={_dockedCardId ?? "-"} open={OpenCount}");

        if (dx == 0 && dy == 0) return;

        // v2 / E1：效率模式恒跟随。原来这里还有 `|| !_settings.FollowLauncher`，
        // 那个开关一关，效率模式和经典模式的行为就一样了——正是「假模式」的来源。
        if (_settings.Mode != LauncherMode.Efficiency) return;

        FollowDocked();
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
