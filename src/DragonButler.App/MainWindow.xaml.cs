using System.Windows;
using DragonButler.Core;

namespace DragonButler.App;

/// <summary>
/// v2 / M0 的主窗。只做两件事：把灵魂句摆出来、让「关闭」按钮真的关掉窗口。
/// </summary>
public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();

        // 直接赋值而不是设 DataContext：M0 没有 ViewModel，
        // 引入 Mvvm 是为了基建冻结，不是为了现在就用它。
        SoulTextBlock.Text = SoulText.PluginEmpty;
    }

    /// <summary>
    /// 关闭按钮的退出路径：<c>Close()</c> → 最后一个窗口关闭 →
    /// <c>Application.ShutdownMode</c>（默认 <c>OnLastWindowClose</c>）→
    /// 消息循环结束 → <see cref="App"/> 的 <c>Main</c> 返回 → 进程退出。
    /// 这条链上没有任何 <c>Process.Kill</c> 或后台线程，所以「关窗即退干净」
    /// 是结构保证，不是靠代码去清理。
    /// </summary>
    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();
}
