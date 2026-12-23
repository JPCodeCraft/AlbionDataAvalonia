using AlbionDataAvalonia.Activity;
using AlbionDataAvalonia.Activity.Models;
using AlbionDataAvalonia.Localization;
using AlbionDataAvalonia.Settings;
using AlbionDataAvalonia.Ui.Services;
using AlbionDataAvalonia.ViewModels;
using System;

namespace AlbionDataAvalonia.Views;

/// <summary>
/// Owns the single damage meter window, a normal window (never kept above the game). Its view model reads the live meter only
/// while the window is open; its third range is the open session.
/// </summary>
public sealed class ActivityMeterWindowService
{
    private readonly SingleWindowHost<ActivityMeterWindow, ActivityMeterViewModel> host;

    public ActivityMeterWindowService(ActivityTrackerService tracker, ActivityPersistence persistence, SettingsManager settings,
        IClipboardService clipboard)
    {
        var user = settings.UserSettings;
        host = new(() => new ActivityMeterViewModel(tracker, persistence, clipboard, _ => tracker.CurrentPlaySessionId is { } id
                ? new ActivityMeterPeriod(AppText.Get("activity.period.session"), new ActivityQuery { PlaySessionId = id, Scope = ActivityScope.Party })
                : null, user),
            model => model.Start(), new WindowMemory(
                () => user.MeterWindowOpen, open => user.MeterWindowOpen = open,
                () => user.MeterWindowPlacement, placement => user.MeterWindowPlacement = placement), restoreSize: true);
    }

    public bool IsOpen => host.IsOpen;
    public string ButtonText => IsOpen ? AppText.Get("activity.windows.closeMeter") : AppText.Get("activity.windows.openMeter");

    public event EventHandler? IsOpenChanged
    {
        add => host.IsOpenChanged += value;
        remove => host.IsOpenChanged -= value;
    }

    public void RestoreIfOpen() => host.RestoreIfOpen();

    public void Toggle() => host.Toggle();
}
