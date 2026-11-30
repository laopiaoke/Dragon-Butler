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

        FitToWorkArea();
        FitSoulTextToOneLine();
    }

    /// <summary>
    /// 灵魂句要一行放得下。
    ///
    /// <para>
    /// 它是这一屏唯一的内容，换行之后「——管家自己就能跑完一套」会被切到第二行，
    /// 800×600 实测就是这样。缩字号比换行好：句子读起来还是一整句，
    /// 而且 22 号在 880 宽的窗里本来就偏大，缩到 20 仍然好读。
    /// </para>
    ///
    /// <para>
    /// 只在这个窗口上缩，不去动 XAML 的默认值——大屏上就该用 22 号。
    /// 缩到 14 还放不下就停手，让它换行：再小下去就不像给人看的字了。
    /// </para>
    /// </summary>
    private void FitSoulTextToOneLine()
    {
        const double MinFontSize = 14;
        const double OriginalFontSize = 22;

        // 布局还没算完时 AvailableWidth 是 0，量出来的宽度没有意义。
        // 先把当前值记下来，等 Loaded 之后再算一遍。
        SoulTextBlock.Loaded += (_, _) =>
        {
            double fontSize = OriginalFontSize;
            while (fontSize > MinFontSize && !FitsOnOneLine(fontSize))
            {
                fontSize -= 1;
            }
            SoulTextBlock.FontSize = fontSize;
        };
    }

    private bool FitsOnOneLine(double fontSize)
    {
        var probe = new System.Windows.Controls.TextBlock
        {
            Text = SoulTextBlock.Text,
            FontFamily = SoulTextBlock.FontFamily,
            FontSize = fontSize,
            FontWeight = SoulTextBlock.FontWeight,
            TextWrapping = TextWrapping.NoWrap,
        };
        probe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return probe.DesiredSize.Width <= SoulTextBlock.ActualWidth + 0.5;
    }

    /// <summary>
    /// 把窗口收进当前工作区。
    ///
    /// <para>
    /// XAML 里写的是 880×440 DIP，那是「按 100% 缩放、1920×1080 时该多大」。
    /// 但 DIP 会随缩放放大成物理像素：125% 时 880 DIP = 1100 物理像素，
    /// 在 1024×768 的屏上就超出去了，用户看不到右边那一截。
    /// 分辨率矩阵实测有三组会越界（800×600@100%、1024×768@125%、1280×1024@150%），
    /// 所以这里按工作区兜底。
    /// </para>
    ///
    /// <para>
    /// 只缩小、不放大：放大等于替用户决定「你有大屏就该用大窗」，
    /// 而 M0 的窗口本来就只有一句字。
    /// </para>
    /// </summary>
    private void FitToWorkArea()
    {
        // SystemParameters.WorkArea 的单位就是 DIP，和 XAML 里的 Width/Height 同单位，
        // 直接比即可。留 24 DIP 是为了不贴着任务栏和屏幕边缘。
        const double Margin = 24;

        Rect work = SystemParameters.WorkArea;
        double workW = work.Width - Margin * 2;
        double workH = work.Height - Margin * 2;
        if (workW <= 0 || workH <= 0) return;

        if (Width > workW) Width = workW;
        if (Height > workH) Height = workH;

        // MinWidth/MinHeight 也得跟着降，否则窗口会被这两个下限顶回去，
        // 缩小就成了空操作。
        if (MinWidth > Width) MinWidth = Width;
        if (MinHeight > Height) MinHeight = Height;

        // 位置自己算，不用 WindowStartupLocation="CenterScreen"：
        // 系统是按 XAML 里那个 880×440 居中的，等我们把它缩到 752，
        // 窗口就贴在左边、右边空一块（800×600 实测就是这样）。
        // 这里按缩小后的尺寸重新居中，并夹进工作区，别让它跑到屏幕外。
        Left = Math.Max(work.Left + Margin, work.Left + (work.Width - Width) / 2);
        Top = Math.Max(work.Top + Margin, work.Top + (work.Height - Height) / 2);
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
