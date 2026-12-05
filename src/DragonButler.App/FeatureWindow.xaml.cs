using System.Windows;
using DragonButler.Core;

namespace DragonButler.App;

/// <summary>
/// v2 / UI01 的功能窗。一个壳，内容由 <c>WindowManager</c> 塞进来。
///
/// <para>
/// 它自己不管「该摆在哪儿」，也不管「跟不跟着启动器走」——那两件事归
/// <c>WindowManager</c>：位置策略要在多个窗口之间统一算，写进窗里就变成
/// 每个窗各算一遍，迟早不一致。
/// </para>
///
/// <para>
/// 效率模式下这扇窗会被<b>反复换内容</b>（点另一张卡不换窗只换内容），
/// 所以体和状态必须是可读回再设的，不能只写不读。
/// </para>
/// </summary>
public partial class FeatureWindow : Window
{
    public FeatureWindow()
    {
        InitializeComponent();
    }

    /// <summary>
    /// 窗在管理器里的身份（卡片 id）。效率模式下换内容时要跟着改，
    /// 所以不能是 <c>init</c>。
    /// </summary>
    public string CardId { get; set; } = "";

    /// <summary>标题栏上那行字。切模式收敛窗口时要能读回来重设。</summary>
    public string CaptionText => CaptionLabel.Text;

    /// <summary>底部状态行。同上。</summary>
    public string StatusText => StatusLabel.Text;

    /// <summary>当前塞进来的内容。切模式复用窗口时要把它搬到新角色上。</summary>
    public object? Body { get; private set; }

    /// <summary>
    /// 标题栏那行字。窗口自身的 <see cref="Window.Title"/> 必须一起改：
    /// 效率模式换卡时用户看的是窗内那行，但 UIA 与任务栏读的是窗口标题，
    /// 只改一处就会出现「界面已经换成设置、辅助工具还念着演示」。
    /// </summary>
    public void SetCaption(string caption)
    {
        CaptionLabel.Text = caption;
        Title = caption;
    }

    public void SetStatus(string status) => StatusLabel.Text = status;

    public void SetBody(object body)
    {
        Body = body;
        BodyHost.Content = body;

        // 换内容必须回到顶部。ScrollViewer 会记住上一次的偏移量，而
        // 「同一个窗换一张卡」是效率模式下的常态——不归零的话，用户点开新卡
        // 看到的会是这张卡中间的某一段，最上面那行状态直接被切在可视区外。
        Dispatcher.BeginInvoke(
            new Action(() => ScrollToTop()),
            System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>把内容区滚回最上面。换内容、重开窗都走这里，别在别处另写一份。</summary>
    public void ScrollToTop() => BodyScroll.ScrollToVerticalOffset(0);

    /// <summary>
    /// 最小化。用 <see cref="WindowState"/> 而不是 Win32 <c>ShowWindow</c>：
    /// 后者会让 WPF 的状态与本机状态不同步，恢复时窗口有时会闪一下。
    /// </summary>
    private void MinimizeButton_Click(object sender, RoutedEventArgs e)
        => WindowState = WindowState.Minimized;

    /// <summary>
    /// 只关自己，不关 App。App 的退出走启动器的「退出」——
    /// 这条边界要是破了，用户在功能窗上点叉会连启动器一起带走。
    /// </summary>
    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

    /// <summary>
    /// 现在靠接缝那一侧要不要收掉边框。默认全留（经典模式、独立窗都是这样）。
    /// </summary>
    private SeamSide _seam = SeamSide.None;

    /// <summary>测试与诊断读它，确认「合体」真的兑现到边框上，而不只是位置算对了。</summary>
    public SeamSide Seam => _seam;

    /// <summary>
    /// 按接缝方向决定哪几条边框留着。
    ///
    /// <para>
    /// 收掉一侧的边框不只是少画一条线：那条线的 1px 宽度一起消失，窗口内容会
    /// 往外挪 1px。视觉上正是想要的——两扇窗的边缘严丝合缝地接在一起，中间只有
    /// 启动器自己那条线交代边界。
    /// </para>
    /// <para>
    /// 幂等：同一个值重复设不做任何事，拖动途中每帧都会调它。
    /// </para>
    /// </summary>
    public void SetSeam(SeamSide side)
    {
        if (_seam == side) return;
        _seam = side;

        Frame.BorderThickness = side switch
        {
            SeamSide.Left => new Thickness(0, 1, 1, 1),
            SeamSide.Right => new Thickness(1, 1, 0, 1),
            _ => new Thickness(1),
        };
    }

    /// <summary>
    /// 这扇窗的标题栏还能不能当拖动条用。默认能（经典模式、独立窗）。
    ///
    /// <para>
    /// 停靠在启动器旁边时关掉。做法是把 <c>WindowChrome.CaptionHeight</c> 设成 0：
    /// 标题栏那一片就退回普通客户区，系统不再把它当 <c>HTCAPTION</c> 处理，
    /// 按下去既不会进入窗口拖动循环，也不会在拖动途中重设窗口位置。
    /// </para>
    /// <para>
    /// 为什么不用「鼠标事件里把事件吃掉」：那会把标题栏上的最小化、关闭两个按钮
    /// 一起吃掉——它们在同一片区域里。也不在 <c>Move</c> 之后把它摆回去：
    /// 系统拖动是同步循环，松手才知道结果，中间那一路「两扇窗已经分开」会被人看见。
    /// </para>
    /// </summary>
    public void SetDraggable(bool draggable)
    {
        double height = draggable ? CaptionHeight : 0;
        if (Math.Abs(Chrome.CaptionHeight - height) < 0.5) return;

        Chrome.CaptionHeight = height;
    }

    private const double CaptionHeight = 38;
}
