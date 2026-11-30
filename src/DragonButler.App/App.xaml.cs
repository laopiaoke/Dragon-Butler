using System.Windows;

namespace DragonButler.App;

/// <summary>
/// v2 / M0 的应用入口。
///
/// 这里刻意不做任何事：没有只启动一次的检查、没有托盘、没有主题、
/// 没有全局异常兜底——那些都属于 M5+ 与 UI01。本任务只要证明
/// 「窗口能出来、能关掉、关掉之后进程干净退出」。
/// </summary>
public partial class App : Application
{
}
