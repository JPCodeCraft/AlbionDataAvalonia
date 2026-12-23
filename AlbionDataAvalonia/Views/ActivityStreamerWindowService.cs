using AlbionDataAvalonia.Activity;
using AlbionDataAvalonia.Localization;
using AlbionDataAvalonia.Settings;
using AlbionDataAvalonia.ViewModels;
using System;
using System.Collections.Generic;
using System.Linq;

namespace AlbionDataAvalonia.Views;

/// <summary>Owns the streamer windows, one for each view in the settings. A window's view model reads activity only while it is open.</summary>
public sealed class ActivityStreamerWindowService
{
    private readonly ActivityTrackerService tracker;
    private readonly ActivityPersistence persistence;
    private readonly UserSettings user;
    private readonly Dictionary<StreamerViewSettings, SingleWindowHost<ActivityStreamerWindow, ActivityStreamerViewModel>> hosts = new();

    public ActivityStreamerWindowService(ActivityTrackerService tracker, ActivityPersistence persistence, SettingsManager settings)
    {
        this.tracker = tracker;
        this.persistence = persistence;
        user = settings.UserSettings;
        user.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName != nameof(UserSettings.StreamerViews)) return;
            CloseRemovedViews();
            Changed?.Invoke(this, EventArgs.Empty);
        };
    }

    public int OpenCount => hosts.Values.Count(host => host.IsOpen);
    /// <summary>For the button that opens and closes every view.</summary>
    public string ButtonText => AllOpen
        ? AppText.Get("activity.windows.closeStreamer", ("count", user.StreamerViews.Count))
        : AppText.Get("activity.windows.openStreamer", ("count", user.StreamerViews.Count));
    private bool AllOpen => user.StreamerViews.All(IsOpen);

    /// <summary>A window opened or closed, or the number of views changed.</summary>
    public event EventHandler? Changed;

    public bool IsOpen(StreamerViewSettings view) => hosts.TryGetValue(view, out var host) && host.IsOpen;

    public ActivityStreamerViewModel CreateViewModel(StreamerViewSettings view) => new(tracker, persistence, user, view);

    public void RestoreIfOpen()
    {
        foreach (var view in user.StreamerViews) Host(view).RestoreIfOpen();
    }

    public void Toggle(StreamerViewSettings view) => Host(view).Toggle();

    /// <summary>Opens the views that are closed, or closes them all when every one is open.</summary>
    public void ToggleAll()
    {
        var close = AllOpen;
        foreach (var view in user.StreamerViews)
            if (close || !IsOpen(view)) Toggle(view);
    }

    private SingleWindowHost<ActivityStreamerWindow, ActivityStreamerViewModel> Host(StreamerViewSettings view)
    {
        if (hosts.TryGetValue(view, out var host)) return host;
        // Its width follows the size setting and its height the sections shown, so only the spot is restored.
        host = new(() => CreateViewModel(view), model => model.Start(), new WindowMemory(
            () => view.WindowOpen, open => view.WindowOpen = open,
            () => view.WindowPlacement, placement => view.WindowPlacement = placement), restoreSize: false);
        host.IsOpenChanged += (_, _) => Changed?.Invoke(this, EventArgs.Empty);
        hosts.Add(view, host);
        return host;
    }

    private void CloseRemovedViews()
    {
        foreach (var (view, host) in hosts.Where(x => !user.StreamerViews.Contains(x.Key)).ToArray())
        {
            hosts.Remove(view);
            if (host.IsOpen) host.Toggle();
        }
    }
}
