using System.Windows;

namespace DragonButler.App;

/// <summary>
/// v2 / UI01 的功能窗。一个壳，内容由 <c>WindowManager</c> 塞进来。
///
/// <para>
/// 它自己不管「该摆在哪儿」，也不管「跟不跟着启动器走」——那两件事归
/// <c>WindowManager</c>：位置策略要在多个窗口之间统一算，写进窗里就变成
/// 每个窗各算一遍，迟早不一致。
/// </para>
/// </summary>
public partial class FeatureWindow : Window
{
    public FeatureWindow()
    {
        InitializeComponent();
    }

    /// <summary>窗在管理器里的身份（卡片 id）。管理器靠它判断「这张卡是不是已经开着了」。</summary>
    public string CardId { get; init; } = "";

    public void SetCaption(string caption) => CaptionText.Text = caption;

    public void SetStatus(string status) => StatusText.Text = status;

    public void SetBody(object body) => BodyHost.Content = body;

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
}
