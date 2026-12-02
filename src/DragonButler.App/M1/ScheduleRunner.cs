using System;
using System.Windows.Threading;
using DragonButler.Core;
using DragonButler.Core.M1;

namespace DragonButler.App.M1;

/// <summary>
/// 定时的表：每秒看一眼到点没有，到点就喊一声，喊完把下一次排到明天。
///
/// <para>
/// 为什么用 <see cref="DispatcherTimer"/> 而不是 <c>System.Threading.Timer</c>：
/// 到点要做的事是「开一趟一条龙」，那件事必须在界面线程上跑（要建控件、要改状态）。
/// 用后台定时器就得自己往 Dispatcher 上转一手，多一处可以写错的地方。
/// </para>
///
/// <para>
/// 每 500 毫秒探一次。一秒一次也够，但半秒能让「设一分钟后的时间」这件事误差更小——
/// 用户填 10:31，10:31:00.9 才响，看起来像晚了。
/// </para>
/// </summary>
internal sealed class ScheduleRunner : IDisposable
{
    private readonly ShellSettingsStore _store;
    private readonly DispatcherTimer _timer;
    private readonly ScheduleClock _clock = new();

    public ScheduleRunner(ShellSettingsStore store)
    {
        _store = store;
        Schedule = store.Load().Schedule();

        _timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(500),
        };
        _timer.Tick += (_, _) => Pulse();

        _clock.Reset(Schedule, DateTimeOffset.Now);
    }

    /// <summary>当前的定时设置。</summary>
    public DailySchedule Schedule { get; private set; }

    /// <summary>下一次响铃的时刻。没设定时是 null。</summary>
    public DateTimeOffset? NextAt => _clock.NextAt;

    /// <summary>定时到点且该开跑。<see cref="BusyCheck"/> 说还在跑时不会触发。</summary>
    public event Action? Fire;

    /// <summary>到点了但上一趟还在跑，这一轮跳过。参数是给用户看的一句话。</summary>
    public event Action<string>? Skipped;

    /// <summary>到点了要开跑之前问一句「现在忙不忙」。</summary>
    public Func<bool>? BusyCheck { get; set; }

    /// <summary>界面要重画时喊一声。</summary>
    public event Action? Changed;

    public void Start()
    {
        if (Schedule.Enabled) _timer.Start();
    }

    public void Dispose() => _timer.Stop();

    /// <summary>
    /// 换一个定时（保存或取消都走这里）。写盘是顺带的——「关掉程序再打开，定时还在」
    /// 靠的就是这一步。
    /// </summary>
    public void Apply(DailySchedule schedule)
    {
        Schedule = schedule;
        _clock.Reset(schedule, DateTimeOffset.Now);

        ShellSettings settings = _store.Load();
        settings.ApplySchedule(schedule);
        _store.Save(settings);

        if (schedule.Enabled) _timer.Start();
        else _timer.Stop();

        Changed?.Invoke();
    }

    private void Pulse()
    {
        if (!Schedule.Enabled) return;

        DateTimeOffset now = DateTimeOffset.Now;
        bool busy = BusyCheck?.Invoke() == true;
        ScheduleOutcome outcome = _clock.Check(Schedule, now, busy);

        switch (outcome)
        {
            case ScheduleOutcome.Fire:
                Fire?.Invoke();
                Changed?.Invoke();
                break;

            case ScheduleOutcome.SkippedBusy:
                // 时间戳由 SchedulePanel.Note 统一加，这里不再写一遍——
                // 两边都写会让记录变成「19:16:00　19:16:00 到点了…」。
                Skipped?.Invoke($"到点了，但上一趟还在跑，这一轮跳过。{DescribeNext()}");
                Changed?.Invoke();
                break;
        }
    }

    /// <summary>「下一次：明天 02:00」。界面与跳过提示共用同一句话，免得两处写得不一样。</summary>
    public string DescribeNext() => Schedule.DescribeNext(DateTimeOffset.Now);
}
