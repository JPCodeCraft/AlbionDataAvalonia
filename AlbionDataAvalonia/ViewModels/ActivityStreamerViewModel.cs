using AFMDataClient.Core.Localization;
using AlbionDataAvalonia.Activity;
using AlbionDataAvalonia.Activity.Models;
using AlbionDataAvalonia.Localization;
using AlbionDataAvalonia.Settings;
using AlbionDataAvalonia.Ui;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using Serilog;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;

namespace AlbionDataAvalonia.ViewModels;

/// <summary>Totals of one streamer view's period, read on its own timer while its window or preview is open.</summary>
public sealed partial class ActivityStreamerViewModel : ViewModelBase, IDisposable
{
    private const int ChartWindowSeconds = 5 * 60;
    private readonly ActivityTrackerService? tracker;
    private readonly ActivityPersistence? persistence;
    private readonly UserSettings settings;
    private readonly DispatcherTimer refreshTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly CancellationTokenSource cancellation = new();
    private ActivityPeriodSnapshot? snapshot;
    private PeriodKey? snapshotKey;
    private IReadOnlyList<ActivityPlaySession> savedPlaySessions = [];
    private DateTime snapshotReadAtUtc;
    private int tickCount;
    private bool refreshing;
    private bool readFailed;
    private bool isDisposed;

    [ObservableProperty] private bool hasSession;
    [ObservableProperty] private string titleText = AppText.Get("streamer.waiting");
    [ObservableProperty] private string durationText = "";
    [ObservableProperty] private string sessionTimeText = AppText.Get("streamer.waiting");
    [ObservableProperty] private string combatTimeText = "";
    [ObservableProperty] private string clockText = "";
    [ObservableProperty] private ActivitySummaryPresentation summary = ActivitySummaryPresentation.Empty;
    [ObservableProperty] private ActivityLiveTimelineSnapshot? timeline;

    public StreamerViewSettings View { get; }
    // Streaming apps find a window by its title, so each view has its own and the first keeps the one it always had.
    public string WindowTitle => View.Id == 1 ? "AFM Streamer" : $"AFM Streamer {View.Id}";
    public ActivityTimelineChartMode ChartMode => (ActivityTimelineChartMode)Math.Clamp(View.ChartModeIndex, 0, 2);
    public bool UseChromaKey => View.ChromaKey;
    public bool HasLabel => !string.IsNullOrWhiteSpace(View.Label);
    public bool IsPersonalScope
    {
        get => !View.PartyTotals;
        set { if (value) View.PartyTotals = false; }
    }
    public bool IsPartyScope
    {
        get => View.PartyTotals;
        set { if (value) View.PartyTotals = true; }
    }
    public string SilverBreakdownText => AppText.Get("streamer.breakdown", ("silver", Summary.Silver), ("loot", Summary.LootValue), ("gathering", Summary.ResourceValueText));
    public string KillsText => AppText.Get("streamer.kills", ("mobs", Summary.MobKills), ("players", Summary.PlayerKills)) +
        (string.IsNullOrEmpty(Summary.DeathsAndKnockdowns) ? "" : $" · {Summary.DeathsAndKnockdowns}");
    // Mini is three lines (clock, total silver, silver per hour) without the switch, and one line puts them side by side;
    // small shows one card of headline numbers; large adds the run's name and breakdown lines.
    public bool IsMini => View.SizeIndex == StreamerViewSettings.MiniSize;
    public bool IsOneLine => View.SizeIndex == StreamerViewSettings.OneLineSize;
    // The card-less sizes, padded by the window's own edge.
    public bool IsBare => IsMini || IsOneLine;
    public bool IsSmall => View.SizeIndex == 0;
    public bool IsLarge => View.SizeIndex == 2;
    public bool ShowCards => View.SizeIndex is 1 or 2;
    // Mini has a fixed width that fits totals in the hundreds of millions, so a crop in the streaming app stays put as numbers grow.
    // Each decimal more than one widens the sizes whose lines have no room for another digit.
    // One line is as wide as its label and its columns, which have the same room for numbers; not a number means automatic.
    public double WindowWidth => View.SizeIndex switch
    {
        StreamerViewSettings.MiniSize => 96 + 8 * ExtraDigits + Math.Max(SilverUnitRoom, RateUnitRoom),
        StreamerViewSettings.OneLineSize => double.NaN,
        0 => 250 + 22 * ExtraDigits + SmallHeaderRoom,
        1 => 330,
        _ => 380 + 24 * ExtraDigits
    };
    public double OneLineSilverWidth => 84 + 8 * ExtraDigits + SilverUnitRoom;
    public double OneLineRateWidth => 74 + 8 * ExtraDigits + RateUnitRoom;
    private int ExtraDigits => settings.NumberDecimals - 1;
    // The widths above fit the English texts; a longer one in another language adds what it needs.
    private static double SilverUnitRoom => ExtraWidth(11, texts => texts.Get("streamer.unitSilver"));
    private static double RateUnitRoom => ExtraWidth(11, texts => texts.Get("streamer.unitPerHour"));
    // Small has the session time and the Personal/Party switch on one line.
    private static double SmallHeaderRoom => ExtraWidth(12, texts =>
        texts.Get("streamer.session", ("time", texts.Duration(TimeSpan.FromSeconds(28 * 60 + 48)))) + texts.Get("streamer.personal") + texts.Get("streamer.party"));
    private static double ExtraWidth(double fontSize, Func<TextCatalog, string> text)
    {
        double Width(TextCatalog texts) => ChartDrawing.Text(text(texts), fontSize, ActivityPalette.Silver).Width;
        return Math.Max(0, Math.Ceiling(Width(AppText.Texts) - Width(AppText.English)));
    }
    public string SilverPerHourShortText => PerHourShort(Summary.Rates.SilverPerHour + Summary.Rates.LootValuePerHour + Summary.Rates.ResourceValuePerHour);
    // Small's fame is the total, as on the Activity page, so it shows with either section it comes from.
    public bool ShowFame => View.ShowCombat || View.ShowGathering;
    public string FamePerHourShortText => PerHourShort(Summary.Rates.FamePerHour);
    public string DpsShortText => Summary.IsImported ? "" : UiText.Dps(Summary.Rates.DamagePerSecond);
    public string GatheredPerHourShortText => PerHourShort(Summary.Rates.ResourceValuePerHour);
    public bool ShowChart => View.ShowChart && HasSession && ShowCards;
    public bool ShowNothingSelected => !IsBare && !View.ShowSilver && !View.ShowCombat && !View.ShowGathering && !View.ShowChart;
    // Short, so Mini's first line keeps its height and the window doesn't jump when the numbers start.
    public string WaitingShortText => IsStreamNotStarted ? AppText.Get("streamer.notStarted") : AppText.Get("streamer.waitingShort");
    private bool IsStreamNotStarted => View.Period == StreamerPeriod.Stream && View.StreamStartedAtUtc is null;
    // The current session and run are one stretch of play; the other periods add up every session inside them.
    private bool AddsUpSessions => View.Period is not (StreamerPeriod.Session or StreamerPeriod.CurrentRun);

    public ActivityStreamerViewModel() : this(null, null, new UserSettings(), new StreamerViewSettings()) { }

    public ActivityStreamerViewModel(ActivityTrackerService? tracker, ActivityPersistence? persistence, UserSettings settings, StreamerViewSettings view)
    {
        this.tracker = tracker;
        this.persistence = persistence;
        this.settings = settings;
        View = view;
        refreshTimer.Tick += OnRefreshTick;
        view.PropertyChanged += OnViewChanged;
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

    private string PerHourShort(double rate) => Summary.HasRecordedDuration ? UiText.PerHourShort(rate) : "";

    partial void OnHasSessionChanged(bool value) => OnPropertyChanged(nameof(ShowChart));

    private void OnSettingsChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(UserSettings.NumberDecimals)) Dispatcher.UIThread.Post(NotifyLayout);
    }

    private void OnViewChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(StreamerViewSettings.WindowOpen) or nameof(StreamerViewSettings.WindowPlacement)) return;
        var name = args.PropertyName;
        Dispatcher.UIThread.Post(() =>
        {
            NotifyLayout();
            if (isDisposed || name is not (nameof(StreamerViewSettings.Period) or nameof(StreamerViewSettings.LastHours) or
                nameof(StreamerViewSettings.StreamStartedAtUtc) or nameof(StreamerViewSettings.PartyTotals) or
                nameof(StreamerViewSettings.ShowChart) or nameof(StreamerViewSettings.SizeIndex))) return;
            if (name is not (nameof(StreamerViewSettings.ShowChart) or nameof(StreamerViewSettings.SizeIndex))) snapshot = null;
            if (!ShowChart) Timeline = null;
            tickCount = 0;
            _ = RefreshSafelyAsync();
        });
    }

    private void NotifyLayout()
    {
        if (isDisposed) return;
        OnPropertyChanged(nameof(ChartMode));
        OnPropertyChanged(nameof(UseChromaKey));
        OnPropertyChanged(nameof(HasLabel));
        OnPropertyChanged(nameof(IsPersonalScope));
        OnPropertyChanged(nameof(IsPartyScope));
        OnPropertyChanged(nameof(ShowChart));
        OnPropertyChanged(nameof(ShowNothingSelected));
        OnPropertyChanged(nameof(ShowFame));
        OnPropertyChanged(nameof(IsMini));
        OnPropertyChanged(nameof(IsOneLine));
        OnPropertyChanged(nameof(IsBare));
        OnPropertyChanged(nameof(IsSmall));
        OnPropertyChanged(nameof(IsLarge));
        OnPropertyChanged(nameof(ShowCards));
        OnPropertyChanged(nameof(WaitingShortText));
        OnPropertyChanged(nameof(OneLineSilverWidth));
        OnPropertyChanged(nameof(OneLineRateWidth));
        OnPropertyChanged(nameof(WindowWidth));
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

    // Where the period starts, or null while there is nothing to total yet.
    private DateTime? PeriodStartUtc(ActivityCurrentContext context, DateTime nowUtc) => context.Owner is null ? null : View.Period switch
    {
        StreamerPeriod.CurrentRun => context.Session?.StartedAtUtc,
        StreamerPeriod.LastHours => nowUtc.AddHours(-View.LastHours),
        StreamerPeriod.Today => DateTime.SpecifyKind(nowUtc.ToLocalTime().Date, DateTimeKind.Local).ToUniversalTime(),
        StreamerPeriod.Stream => View.StreamStartedAtUtc,
        _ => context.PlaySession?.StartedAtUtc
    };

    // What the view totals: the same key shows the same period. The last hours have no fixed start, so their number stands for it.
    // The play session is here for the periods that add up sessions: once it ends, its saved time replaces the running clock.
    private sealed record PeriodKey(ActivityQuery Query, int? LastHours, Guid? PlaySessionId);

    private PeriodKey? GetPeriodKey(ActivityCurrentContext context, DateTime nowUtc)
    {
        if (context.Owner is not { } owner || PeriodStartUtc(context, nowUtc) is not { } fromUtc) return null;
        var hours = View.Period == StreamerPeriod.LastHours ? View.LastHours : (int?)null;
        return new(new()
        {
            PlaySessionId = View.Period == StreamerPeriod.Session ? context.PlaySession?.Id : null,
            SessionId = View.Period == StreamerPeriod.CurrentRun ? context.Session?.Id : null,
            Server = owner.Server,
            CharacterId = string.IsNullOrWhiteSpace(owner.CharacterId) ? null : owner.CharacterId,
            CharacterName = owner.CharacterName,
            MatchCharacterNameExactly = true,
            Scope = View.PartyTotals ? ActivityScope.Party : ActivityScope.Personal,
            FromUtc = hours is null ? fromUtc : null
        }, hours, context.PlaySession?.Id);
    }

    private void ShowWaiting(string text)
    {
        HasSession = false;
        TitleText = SessionTimeText = text;
        DurationText = CombatTimeText = ClockText = "";
        Summary = ActivitySummaryPresentation.Empty;
        Timeline = null;
    }

    private async Task RefreshAsync(CancellationToken cancellationToken)
    {
        if (tracker is null || persistence is null) return;
        var nowUtc = DateTime.UtcNow;
        var context = tracker.GetCurrentContext();
        if (GetPeriodKey(context, nowUtc) is not { } key || PeriodStartUtc(context, nowUtc) is not { } fromUtc)
        {
            snapshot = null;
            ShowWaiting(context.Owner is null ? AppText.Get("streamer.waitingCharacter") : IsStreamNotStarted ? AppText.Get("streamer.notStarted")
                : context.PlaySession is null ? AppText.Get("streamer.waiting") : AppText.Get("streamer.betweenRuns"));
            return;
        }

        var query = key.Query with { FromUtc = fromUtc, ToUtc = nowUtc };
        // Totals follow the journal; the clock and rates move every tick from the last read. Longer periods take longer to
        // read, so they do it less often.
        var interval = TimeSpan.FromSeconds(AddsUpSessions ? 5 : 2);
        var expired = View.Period == StreamerPeriod.LastHours && nowUtc >= snapshot?.NextEventExpiryUtc;
        if (snapshot is null || snapshotKey != key ||
            (expired || snapshot.Version != tracker.CurrentReadVersion) && nowUtc - snapshotReadAtUtc >= interval)
        {
            var read = await tracker.GetPeriodSnapshotAsync(query, nowUtc, cancellationToken);
            var playSessions = AddsUpSessions ? await persistence.GetPlaySessionsSinceAsync(context.Owner!, fromUtc, cancellationToken) : [];
            // The character, session, run or settings may have changed during the read.
            if (isDisposed || GetPeriodKey(tracker.GetCurrentContext(), nowUtc) != key) return;
            snapshot = read;
            snapshotKey = key;
            savedPlaySessions = playSessions;
            snapshotReadAtUtc = nowUtc;
        }

        var end = nowUtc;
        double seconds;
        Func<string, string> named;
        if (AddsUpSessions)
        {
            seconds = ActivityPlaySessionProjection.SecondsInPeriod(savedPlaySessions, context.PlaySession, fromUtc, nowUtc);
            named = time => AppText.Get("streamer.played", ("time", time));
            // Nothing in the period yet.
            if (seconds <= 0 && context.PlaySession is null) { ShowWaiting(AppText.Get("streamer.waiting")); return; }
        }
        else if (View.Period == StreamerPeriod.CurrentRun)
        {
            seconds = ActivityProjection.GetDurationSeconds(context.Session!, nowUtc);
            named = time => AppText.Get("streamer.run", ("time", time));
        }
        else
        {
            // The session's time runs on the clock from its start, less any time away.
            end = ActivityPlaySessionProjection.End(context.PlaySession!, nowUtc);
            seconds = ActivityPlaySessionProjection.Seconds(fromUtc, end, context.PlaySession!.AwaySeconds);
            // The label above can already say Session.
            var labelSaysSession = View.Label == StreamerSettingsViewModel.PeriodName(StreamerPeriod.Session, View.LastHours);
            named = time => AppText.Get(labelSaysSession ? "streamer.played" : "streamer.session", ("time", time));
        }
        var combatSeconds = ActivityPeriodProjection.GetRates(snapshot, fromUtc, end).CombatDurationSeconds;
        Summary = new(snapshot.Summary, ActivityProjection.GetRates(snapshot.Summary, seconds, combatSeconds), true);
        HasSession = true;
        TitleText = context.Session is { } run ? ActivityDisplay.SessionTitle(run) : AppText.Get("streamer.betweenRuns");
        SessionTimeText = named(UiFormat.Duration(seconds));
        CombatTimeText = AppText.Get("streamer.combat", ("time", UiFormat.Duration(combatSeconds)));
        DurationText = $"{SessionTimeText} · {CombatTimeText}";
        ClockText = UiFormat.Clock(TimeSpan.FromSeconds(Math.Floor(seconds)));

        // The chart scrolls between reads, so it is read every other tick.
        if (!ShowChart || tickCount++ % 2 != 0) return;
        var timeline = await tracker.GetLiveTimelineAsync(query, nowUtc, cancellationToken, ChartWindowSeconds);
        if (isDisposed || GetPeriodKey(tracker.GetCurrentContext(), nowUtc) != key || !ShowChart) return;
        Timeline = timeline with { ContextKey = $"{timeline.ContextKey}|streamer|{query.Scope}" };
    }

    public void Dispose()
    {
        if (isDisposed) return;
        isDisposed = true;
        refreshTimer.Stop();
        refreshTimer.Tick -= OnRefreshTick;
        cancellation.Cancel();
        cancellation.Dispose();
        View.PropertyChanged -= OnViewChanged;
        settings.PropertyChanged -= OnSettingsChanged;
    }
}
