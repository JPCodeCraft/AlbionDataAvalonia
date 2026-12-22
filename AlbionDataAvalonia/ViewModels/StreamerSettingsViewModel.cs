using AlbionDataAvalonia.Settings;
using AlbionDataAvalonia.Ui;
using AlbionDataAvalonia.Views;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;

namespace AlbionDataAvalonia.ViewModels;

/// <summary>A streamer view in the selector above its settings, named after its number and period.</summary>
public sealed partial class StreamerViewTab(StreamerViewSettings view) : ObservableObject, IOption
{
    public StreamerViewSettings View { get; } = view;
    public string Label => $"View {View.Id} · {StreamerSettingsViewModel.PeriodName(View.Period, View.LastHours)}";
    public string? Tip => null;
    public void Refresh() => OnPropertyChanged(nameof(Label));
}

/// <summary>Settings › Streamer: up to three views, each with its own window, period and look, and a live preview of the one on show.</summary>
public sealed partial class StreamerSettingsViewModel : ViewModelBase
{
    private readonly UserSettings settings;
    private readonly ActivityStreamerWindowService? windows;
    private StreamerViewTab selectedTab;
    private bool isVisible;

    // A live copy of the selected view, read only while the Streamer tab is on screen.
    [ObservableProperty] private ActivityStreamerViewModel? preview;

    public StreamerSettingsViewModel() : this(new UserSettings(), null) { }

    public StreamerSettingsViewModel(UserSettings settings, ActivityStreamerWindowService? windows)
    {
        this.settings = settings;
        this.windows = windows;
        Tabs = new(settings.StreamerViews.Select(view => new StreamerViewTab(view)));
        selectedTab = Tabs[0];
        View.PropertyChanged += OnViewChanged;
        settings.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(UserSettings.StreamerViews)) SyncTabs();
        };
        if (windows is not null) windows.Changed += (_, _) => OnPropertyChanged(nameof(WindowButtonText));
    }

    public ObservableCollection<StreamerViewTab> Tabs { get; }
    public StreamerViewSettings View => SelectedTab.View;

    public StreamerViewTab SelectedTab
    {
        get => selectedTab;
        set
        {
            // The selector offers null while its list changes.
            if (value is null || value == selectedTab) return;
            View.PropertyChanged -= OnViewChanged;
            selectedTab = value;
            View.PropertyChanged += OnViewChanged;
            OnPropertyChanged(nameof(SelectedTab));
            OnPropertyChanged(nameof(View));
            NotifyView();
            UpdatePreview();
        }
    }

    public bool CanAddView => Tabs.Count < StreamerViewSettings.MaxViews;
    // The first view always stays, so there is something to open.
    public bool CanRemoveView => View.Id != 1;
    public string RemoveViewText => $"Remove view {View.Id}";

    /// <summary>Adds a view that looks like the selected one and shows a period no other view does.</summary>
    [RelayCommand]
    private void AddView()
    {
        if (!CanAddView) return;
        var views = settings.StreamerViews;
        var id = Enumerable.Range(1, StreamerViewSettings.MaxViews).First(x => views.All(view => view.Id != x));
        var added = View.CopyAs(id);
        added.Period = new[] { StreamerPeriod.Today, StreamerPeriod.Stream, StreamerPeriod.CurrentRun }.First(x => views.All(view => view.Period != x));
        added.Label = DefaultLabel(added.Period, added.LastHours);
        settings.StreamerViews = [.. views, added];
        SelectedTab = Tabs.First(tab => tab.View == added);
    }

    [RelayCommand]
    private void RemoveView()
    {
        if (CanRemoveView) settings.StreamerViews = settings.StreamerViews.Where(view => view != View).ToArray();
    }

    public IReadOnlyList<Option<StreamerPeriod>> PeriodOptions { get; } =
        [new(StreamerPeriod.CurrentRun, "Current run"), new(StreamerPeriod.Session, "Session"), new(StreamerPeriod.LastHours, "Last X hours"),
         new(StreamerPeriod.Today, "Today"), new(StreamerPeriod.Stream, "This stream")];

    public Option<StreamerPeriod> SelectedPeriod
    {
        get => UiOptions.Find(PeriodOptions, View.Period);
        set { if (value is not null) ChangePeriod(value.Value, View.LastHours); }
    }

    public decimal LastHours
    {
        get => View.LastHours;
        set => ChangePeriod(View.Period, (int)Math.Clamp(Math.Round(value, 0, MidpointRounding.AwayFromZero), 1m, 168m));
    }

    public bool IsLastHours => View.Period == StreamerPeriod.LastHours;
    public bool IsStream => View.Period == StreamerPeriod.Stream;
    public string StartStreamText => View.StreamStartedAtUtc is null ? "Start now" : "Start over";
    [RelayCommand] private void StartStream() => View.StreamStartedAtUtc = DateTime.UtcNow;

    public string PeriodText => View.Period switch
    {
        StreamerPeriod.CurrentRun => "The run you're in, such as one dungeon or Mists visit.",
        StreamerPeriod.LastHours => $"Adds up your sessions from the last {UiFormat.Count(View.LastHours, "hour")}.",
        StreamerPeriod.Today => "Adds up your sessions since midnight, your time.",
        StreamerPeriod.Stream when View.StreamStartedAtUtc is { } started => $"Counting since {StartText(started)}. Start over counts from now.",
        StreamerPeriod.Stream => "Counts from when you press Start now.",
        _ => "Your current session, as on the Activity page."
    };

    private static string StartText(DateTime startedAtUtc) => UiFormat.ToLocal(startedAtUtc).Date == DateTime.Today
        ? UiFormat.LocalShortTime(startedAtUtc) : UiFormat.LocalDateTime(startedAtUtc);

    // A label the player didn't write follows the period.
    private void ChangePeriod(StreamerPeriod period, int lastHours)
    {
        var followsPeriod = View.Label == DefaultLabel(View.Period, View.LastHours);
        View.LastHours = lastHours;
        View.Period = period;
        if (followsPeriod) View.Label = DefaultLabel(period, lastHours);
    }

    internal static string PeriodName(StreamerPeriod period, int lastHours) => period switch
    {
        StreamerPeriod.CurrentRun => "Current run",
        StreamerPeriod.LastHours => $"Last {UiFormat.Count(lastHours, "hour")}",
        StreamerPeriod.Today => "Today",
        StreamerPeriod.Stream => "This stream",
        _ => "Session"
    };

    private static string DefaultLabel(StreamerPeriod period, int lastHours) =>
        period == StreamerPeriod.CurrentRun ? "This run" : PeriodName(period, lastHours);

    // From smallest to largest; their numbers are the order they were added in.
    public IReadOnlyList<Option<int>> SizeOptions { get; } = [new(StreamerViewSettings.MiniSize, "Mini"),
        new(StreamerViewSettings.OneLineSize, "One line"), new(0, "Small"), new(1, "Medium"), new(2, "Large")];

    public Option<int> SelectedSize
    {
        get => UiOptions.Find(SizeOptions, View.SizeIndex);
        set { if (value is not null) View.SizeIndex = value.Value; }
    }

    // Mini and one line always show the same three numbers, so the section switches don't apply to them.
    public bool SectionsApply => View.SizeIndex is not (StreamerViewSettings.MiniSize or StreamerViewSettings.OneLineSize);
    public IReadOnlyList<Option<int>> ChartModeOptions { get; } = [new(0, "Combat"), new(1, "Gathering"), new(2, "Fame")];

    public string SizeText => View.SizeIndex switch
    {
        StreamerViewSettings.MiniSize => "Time, total silver and silver per hour only, in three lines.",
        StreamerViewSettings.OneLineSize => "Time, total silver and silver per hour only, side by side.",
        0 => "Main numbers only, without the chart.",
        2 => "Adds breakdowns and the run's name.",
        _ => "Numbers and chart."
    };

    public string ChartText => View.SizeIndex is 1 or 2 ? "" : "Shows at Medium and Large sizes.";

    public bool CanOpenWindow => windows is not null;
    public string WindowButtonText => $"{(windows?.IsOpen(View) == true ? "Close" : "Open")} {(Tabs.Count > 1 ? $"view {View.Id}" : "streamer window")}";
    [RelayCommand] private void ToggleWindow() => windows?.Toggle(View);

    /// <summary>Starts the preview when the tab comes on screen and stops it when it leaves.</summary>
    public void SetVisible(bool visible)
    {
        if (isVisible == visible) return;
        isVisible = visible;
        UpdatePreview();
    }

    private void UpdatePreview()
    {
        var old = Preview;
        var opened = isVisible ? windows?.CreateViewModel(View) : null;
        Preview = opened;
        opened?.Start();
        old?.Dispose();
    }

    private void OnViewChanged(object? sender, PropertyChangedEventArgs args) => NotifyView();

    private void NotifyView()
    {
        SelectedTab.Refresh();
        OnPropertyChanged(nameof(CanAddView));
        OnPropertyChanged(nameof(CanRemoveView));
        OnPropertyChanged(nameof(RemoveViewText));
        OnPropertyChanged(nameof(SelectedPeriod));
        OnPropertyChanged(nameof(LastHours));
        OnPropertyChanged(nameof(IsLastHours));
        OnPropertyChanged(nameof(IsStream));
        OnPropertyChanged(nameof(StartStreamText));
        OnPropertyChanged(nameof(PeriodText));
        OnPropertyChanged(nameof(SelectedSize));
        OnPropertyChanged(nameof(SizeText));
        OnPropertyChanged(nameof(SectionsApply));
        OnPropertyChanged(nameof(ChartText));
        OnPropertyChanged(nameof(WindowButtonText));
    }

    // Follows the views in the settings. New ones join before old ones leave, so a selected view always exists.
    private void SyncTabs()
    {
        var views = settings.StreamerViews;
        if (Tabs.Select(tab => tab.View).SequenceEqual(views)) return;
        for (var i = 0; i < views.Count; i++)
            if (Tabs.All(tab => tab.View != views[i])) Tabs.Insert(Math.Min(i, Tabs.Count), new(views[i]));
        if (!views.Contains(View))
            SelectedTab = Tabs.LastOrDefault(tab => views.Contains(tab.View) && tab.View.Id < View.Id) ?? Tabs.First(tab => views.Contains(tab.View));
        foreach (var tab in Tabs.Where(tab => !views.Contains(tab.View)).ToArray()) Tabs.Remove(tab);
        NotifyView();
    }
}
