using AlbionDataAvalonia.Activity;
using AlbionDataAvalonia.Activity.Models;
using AlbionDataAvalonia.Settings;
using AlbionDataAvalonia.Ui;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using Serilog;
using System;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;

namespace AlbionDataAvalonia.ViewModels;

/// <summary>Totals of the open play session for the streamer window, read on its own timer while the window is open.</summary>
public sealed partial class ActivityStreamerViewModel : ViewModelBase, IDisposable
{
    private const int ChartWindowSeconds = 5 * 60;
    private readonly ActivityTrackerService? tracker;
    private readonly ActivityPersistence? persistence;
    private readonly DispatcherTimer refreshTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly CancellationTokenSource cancellation = new();
    private ActivityPeriodSnapshot? snapshot;
    private ActivityQuery? snapshotQuery;
    private DateTime snapshotReadAtUtc;
    private int tickCount;
    private bool refreshing;
    private bool readFailed;
    private bool isDisposed;

    [ObservableProperty] private bool hasSession;
    [ObservableProperty] private string titleText = "Waiting for activity";
    [ObservableProperty] private string durationText = "";
    [ObservableProperty] private string sessionTimeText = "Waiting for activity";
    [ObservableProperty] private string combatTimeText = "";
    [ObservableProperty] private string clockText = "";
    [ObservableProperty] private ActivitySummaryPresentation summary = ActivitySummaryPresentation.Empty;
    [ObservableProperty] private ActivityLiveTimelineSnapshot? timeline;

    public UserSettings Settings { get; }
    public ActivityTimelineChartMode ChartMode => (ActivityTimelineChartMode)Math.Clamp(Settings.StreamerChartModeIndex, 0, 2);
    public bool UseChromaKey => Settings.StreamerChromaKey;
    public bool IsPersonalScope
    {
        get => !Settings.StreamerPartyTotals;
        set { if (value) Settings.StreamerPartyTotals = false; }
    }
    public bool IsPartyScope
    {
        get => Settings.StreamerPartyTotals;
        set { if (value) Settings.StreamerPartyTotals = true; }
    }
    public string SilverBreakdownText => $"Picked up {Summary.Silver} · Loot EMV {Summary.LootValue} · Gathering EMV {Summary.ResourceValueText}";
    public string KillsText => $"Mobs {Summary.MobKills} · PvP {Summary.PlayerKills}" +
        (string.IsNullOrEmpty(Summary.DeathsAndKnockdowns) ? "" : $" · {Summary.DeathsAndKnockdowns}");
    // Mini is three lines (session clock, total silver, silver per hour) without the switch; small shows one card of
    // headline numbers; large adds the session name and breakdown lines.
    public bool IsMini => Settings.StreamerSizeIndex == 3;
    public bool IsSmall => Settings.StreamerSizeIndex == 0;
    public bool IsLarge => Settings.StreamerSizeIndex == 2;
    public bool ShowCards => Settings.StreamerSizeIndex is 1 or 2;
    // Mini has a fixed width that fits totals in the hundreds of millions, so a crop in the streaming app stays put as numbers grow.
    // Each silver decimal more than one widens the sizes whose silver lines have no room for another digit.
    public double WindowWidth
    {
        get
        {
            var extraDigits = Settings.SilverDecimals - 1;
            return Settings.StreamerSizeIndex switch { 3 => 96 + 8 * extraDigits, 0 => 250 + 22 * extraDigits, 1 => 330, _ => 380 + 24 * extraDigits };
        }
    }
    public string SilverPerHourShortText => SilverPerHourShort(Summary.Rates.SilverPerHour + Summary.Rates.LootValuePerHour + Summary.Rates.ResourceValuePerHour);
    // Small's fame is the total, as on the Activity page, so it shows with either section it comes from.
    public bool ShowFame => Settings.StreamerShowCombat || Settings.StreamerShowGathering;
    public string FamePerHourShortText => Summary.HasRecordedDuration ? $"{UiFormat.Compact(Summary.Rates.FamePerHour)} / h" : "";
    public string DpsShortText => Summary.IsImported ? "" : $"{UiFormat.Compact(Summary.Rates.DamagePerSecond)} DPS";
    public string GatheredPerHourShortText => SilverPerHourShort(Summary.Rates.ResourceValuePerHour);
    public bool ShowChart => Settings.StreamerShowChart && HasSession && !IsSmall && !IsMini;
    public bool ShowNothingSelected => !IsMini && !Settings.StreamerShowSilver && !Settings.StreamerShowCombat &&
        !Settings.StreamerShowGathering && !Settings.StreamerShowChart;

    public ActivityStreamerViewModel() => Settings = new UserSettings();

    public ActivityStreamerViewModel(ActivityTrackerService tracker, ActivityPersistence persistence, UserSettings settings)
    {
        this.tracker = tracker;
        this.persistence = persistence;
        Settings = settings;
        refreshTimer.Tick += OnRefreshTick;
        settings.PropertyChanged += OnSettingsChanged;
    }

    public void Start()
    {
        if (isDisposed || tracker is null) return;
        refreshTimer.Start();
        _ = RefreshSafelyAsync();
    }

    partial void OnSummaryChanged(ActivitySummaryPresentation value)
    {
        OnPropertyChanged(nameof(SilverBreakdownText));
        OnPropertyChanged(nameof(KillsText));
        OnPropertyChanged(nameof(SilverPerHourShortText));
        OnPropertyChanged(nameof(FamePerHourShortText));
        OnPropertyChanged(nameof(DpsShortText));
        OnPropertyChanged(nameof(GatheredPerHourShortText));
    }

    private string SilverPerHourShort(double rate) => Summary.HasRecordedDuration ? $"{UiFormat.Silver(rate)} / h" : "";

    partial void OnHasSessionChanged(bool value) => OnPropertyChanged(nameof(ShowChart));

    private void OnSettingsChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (isDisposed || args.PropertyName is not { } name ||
            !name.StartsWith("Streamer", StringComparison.Ordinal) && name != nameof(UserSettings.SilverDecimals)) return;
        Dispatcher.UIThread.Post(() =>
        {
            if (isDisposed) return;
            OnPropertyChanged(nameof(ChartMode));
            OnPropertyChanged(nameof(UseChromaKey));
            OnPropertyChanged(nameof(IsPersonalScope));
            OnPropertyChanged(nameof(IsPartyScope));
            OnPropertyChanged(nameof(ShowChart));
            OnPropertyChanged(nameof(ShowNothingSelected));
            OnPropertyChanged(nameof(ShowFame));
            OnPropertyChanged(nameof(IsMini));
            OnPropertyChanged(nameof(IsSmall));
            OnPropertyChanged(nameof(IsLarge));
            OnPropertyChanged(nameof(ShowCards));
            OnPropertyChanged(nameof(WindowWidth));
            if (name is nameof(UserSettings.StreamerPartyTotals) or nameof(UserSettings.StreamerShowChart) or nameof(UserSettings.StreamerSizeIndex))
            {
                if (!ShowChart) Timeline = null;
                tickCount = 0;
                _ = RefreshSafelyAsync();
            }
        });
    }

    private async void OnRefreshTick(object? sender, EventArgs args)
    {
        if (App.IsShuttingDown) { refreshTimer.Stop(); return; }
        await RefreshSafelyAsync();
    }

    private async Task RefreshSafelyAsync()
    {
        if (isDisposed || refreshing) return;
        refreshing = true;
        try
        {
            await RefreshAsync(cancellation.Token);
            readFailed = false;
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (ObjectDisposedException) when (isDisposed || App.IsShuttingDown) { }
        catch (Exception exception)
        {
            if (!readFailed) Log.Warning(exception, "Unable to refresh the streamer window");
            readFailed = true;
        }
        finally { refreshing = false; }
    }

    private async Task RefreshAsync(CancellationToken cancellationToken)
    {
        if (tracker is null || persistence is null) return;
        var nowUtc = DateTime.UtcNow;
        var context = tracker.GetCurrentContext();
        if (context.Owner is not { } owner || context.PlaySession is not { } playSession)
        {
            HasSession = false;
            TitleText = SessionTimeText = context.Owner is null ? "Waiting for character" : "Waiting for activity";
            DurationText = CombatTimeText = ClockText = "";
            Summary = ActivitySummaryPresentation.Empty;
            Timeline = null;
            snapshot = null;
            return;
        }

        var scope = Settings.StreamerPartyTotals ? ActivityScope.Party : ActivityScope.Personal;
        var query = new ActivityQuery
        {
            PlaySessionId = playSession.Id,
            Server = owner.Server,
            CharacterId = string.IsNullOrWhiteSpace(owner.CharacterId) ? null : owner.CharacterId,
            CharacterName = owner.CharacterName,
            MatchCharacterNameExactly = true,
            Scope = scope,
            FromUtc = playSession.StartedAtUtc
        };
        // Totals follow the journal; the clock and rates move every tick from the last read.
        if (snapshot is null || snapshotQuery != query ||
            snapshot.Version != tracker.CurrentReadVersion && nowUtc - snapshotReadAtUtc >= TimeSpan.FromSeconds(2))
        {
            var read = await tracker.GetPeriodSnapshotAsync(query with { ToUtc = nowUtc }, nowUtc, cancellationToken);
            if (isDisposed || tracker.CurrentPlaySessionId != playSession.Id) return;
            snapshot = read;
            snapshotQuery = query;
            snapshotReadAtUtc = nowUtc;
        }
        // The session's time runs on the clock from its start, less any time away.
        var end = ActivityPlaySessionProjection.End(playSession, nowUtc);
        var seconds = ActivityPlaySessionProjection.Seconds(playSession.StartedAtUtc, end, playSession.AwaySeconds);
        var combatSeconds = ActivityPeriodProjection.GetRates(snapshot, playSession.StartedAtUtc, end).CombatDurationSeconds;
        Summary = new(snapshot.Summary, ActivityProjection.GetRates(snapshot.Summary, seconds, combatSeconds), true);
        HasSession = true;
        TitleText = context.Session is { } run ? ActivityDisplay.SessionTitle(run) : "Between runs";
        SessionTimeText = $"Session {UiFormat.Duration(seconds)}";
        CombatTimeText = $"Combat {UiFormat.Duration(combatSeconds)}";
        DurationText = $"{SessionTimeText} · {CombatTimeText}";
        ClockText = UiFormat.Clock(TimeSpan.FromSeconds(Math.Floor(seconds)));

        // The chart scrolls between reads, so it is read every other tick.
        if (!ShowChart || tickCount++ % 2 != 0) return;
        var timeline = await tracker.GetLiveTimelineAsync(query with { ToUtc = nowUtc }, nowUtc, cancellationToken, ChartWindowSeconds);
        if (isDisposed || tracker.CurrentPlaySessionId != playSession.Id || !ShowChart) return;
        Timeline = timeline with { ContextKey = $"{timeline.ContextKey}|streamer|{scope}" };
    }

    public void Dispose()
    {
        if (isDisposed) return;
        isDisposed = true;
        refreshTimer.Stop();
        refreshTimer.Tick -= OnRefreshTick;
        cancellation.Cancel();
        cancellation.Dispose();
        Settings.PropertyChanged -= OnSettingsChanged;
    }
}
