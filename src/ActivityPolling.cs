using System.Windows;

namespace Efur.Desktop;

internal static class ActivityPolling
{
    internal static TimeSpan Interval(ClientPreferences preferences,bool foreground,bool chat,int failures)
    {
        int seconds=foreground?(chat?15:Math.Clamp(preferences.IdlePollSeconds,30,300)):Math.Clamp(preferences.BackgroundPollSeconds,60,900);
        return TimeSpan.FromSeconds(Math.Max(seconds,failures>0?Math.Min(900,30*Math.Pow(2,Math.Min(5,failures-1))):0));
    }
}

public partial class MainWindow
{
    private int activityFailures;
    private DateTime nextUnreadRefresh;
    private Func<DateTime> activityClock=()=>DateTime.UtcNow;
    private void UpdateActivityInterval()
    {
        var interval=ActivityPolling.Interval(preferences,IsActive&&IsVisible&&WindowState!=WindowState.Minimized,mode=="chat"&&activeChat is not null,activityFailures);
        if(Api.CooldownRemaining>interval)interval=TimeSpan.FromSeconds(Math.Min(900,Api.CooldownRemaining.TotalSeconds));
        if(activityTimer.Interval!=interval)activityTimer.Interval=interval;
    }
}
