using AFMDataClient.Core.Localization;
using AlbionDataAvalonia.Activity;
using AlbionDataAvalonia.Activity.Models;
using AlbionDataAvalonia.Localization;
using AlbionDataAvalonia.Settings;
using AlbionDataAvalonia.Ui;
using AlbionDataAvalonia.Ui.Services;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace AlbionDataAvalonia.ViewModels;

public enum ActivityMeterMetric { Damage, Healing, DamageTaken }

// This fight and Since reset come from the tracker's live meter; Period reads the saved hits of a session or time range.
public enum ActivityMeterRange { Fight, SinceReset, Period }

/// <summary>What the meter's third choice reads: the Current tab's period, or the open session in the meter window.</summary>
public sealed record ActivityMeterPeriod(string Label, ActivityQuery Query);

public static class ActivityMeterPresentation
{
    public static readonly Option<string?> AllTargets = new(null, AppText.Get("meter.allTargets"));
    public static Option<string?> TargetOption(string name) => new(name, GameNames.Current.Mob(name));
}

/// <summary>One player on the meter, ranked by their rate (DPS, HPS or damage taken per second).</summary>
public sealed class ActivityMeterRow(int rank, ActivityMeterPlayer player, ActivityMeterWeapon? weapon, double amount, double total,
    double topAmount, double rate, double topRate, bool isExpanded = false)
{
    public int Rank { get; } = rank;
    public string ActorId => player.ActorId;
    public string Name { get; } = ActivityDisplay.ActorName(player.Name);
    public bool IsYou => player.Relationship == ActorRelationship.Self;
    public string? Weapon { get; } = weapon?.UniqueName;
    public string? WeaponName { get; } = weapon is null ? null : GameNames.Current.Item(weapon.UniqueName, weapon.Name);
    public double Amount { get; } = amount;
    public double Share { get; } = total > 0 ? amount / total : 0;
    // Bars compare each player with the top one: the table by amount, the window by rate.
    public double ShareBar { get; } = topAmount > 0 ? amount / topAmount : 0;
    public double RateBar { get; } = topRate > 0 ? rate / topRate : 0;
    public double Rate { get; } = rate;
    public double FightSeconds => player.FightSeconds;
    // The row whose breakdown by spell is open.
    public bool IsExpanded { get; } = isExpanded;
    public double Overheal => player.Overheal;
    public string OverhealText => player.Healing > 0 ? $"{UiFormat.Compact(player.Overheal)} · {UiFormat.Percent(player.Overheal / player.Healing)}" : "";
    public string RankText => UiFormat.Whole(Rank);
    public string RankedName => $"{RankText}. {Name}";
    public string AmountText => UiFormat.Compact(Amount);
    public string ShareText => UiFormat.Percent(Share);
    public string RateText => FightSeconds > 0 ? UiFormat.Whole(Rate) : UiText.None;
    public string FightTimeText => UiFormat.Duration(FightSeconds);
    public string FightClockText => UiFormat.Clock(TimeSpan.FromSeconds(FightSeconds));
    public string DetailText => $"{AmountText} · {ShareText}";
}

/// <summary>
/// The damage meter: you and your party ranked by DPS (or HPS, or damage taken per second), each over their own
/// fight time, with damage, share and time. It shows on the Current tab and in its own window. This fight and Since
/// reset update every second from the tracker's live meter; the third choice reads the saved hits of a period.
/// A target keeps only the hits on, and from, one mob, such as a world boss. Choosing a player opens their numbers
/// by spell (<see cref="ActivitySpellBreakdown"/>) under their row.
/// </summary>
public sealed partial class ActivityMeterViewModel : ObservableObject, IDisposable
{
    public const int CompactPlayers = 5;
    private static readonly TimeSpan PeriodReadInterval = TimeSpan.FromSeconds(5);
    private readonly ActivityTrackerService? tracker;
    private readonly ActivityPersistence? persistence;
    private readonly Func<DateTime, ActivityMeterPeriod?> period;
    private readonly DispatcherTimer? timer;
    private readonly CancellationTokenSource cancellation = new();
    private object? shownKey;
    private (ActivityQuery Query, string Label, string? Expanded)? periodKey;
    private (string ActorId, ActivityPlayerDetail Detail)? periodDetail;
    // The player whose breakdown is open; it stays theirs while the rows refill every second.
    private string? expandedActorId;
    private bool applyingSelection;
    private long periodReadVersion = -1;
    private DateTime periodReadAtUtc;
    private DateTime? periodReadFromUtc;
    private ActivityMeterSnapshot periodSnapshot = ActivityMeterSnapshot.Empty;
    private long periodSnapshotVersion;
    private bool readingPeriod;
    private double shownSeconds;
    private bool applyingRanges;
    private bool applyingTargets;
    private bool isDisposed;

    [ObservableProperty] private Option<ActivityMeterMetric> selectedMetric;
    [ObservableProperty] private Option<ActivityMeterRange>? selectedRange;
    [ObservableProperty] private Option<string?>? selectedTarget = ActivityMeterPresentation.AllTargets;
    [ObservableProperty] private string clockText = "0:00";
    [ObservableProperty] private bool isFighting;
    [ObservableProperty] private string totalsText = "";
    [ObservableProperty] private string titleText = "";
    [ObservableProperty] private string youText = "";
    [ObservableProperty] private bool hasRows;
    [ObservableProperty] private string emptyText = "";
    [ObservableProperty] private ActivityMeterRow? selectedRow;
    [ObservableProperty] private ActivitySpellBreakdown? detail;

    public ActivityMeterViewModel() : this(null, null, null, _ => null) { }

    public ActivityMeterViewModel(ActivityTrackerService? tracker, ActivityPersistence? persistence, IClipboardService? clipboard,
        Func<DateTime, ActivityMeterPeriod?> period, UserSettings? windowSettings = null)
    {
        this.tracker = tracker;
        this.persistence = persistence;
        this.period = period;
        Settings = windowSettings;
        ChatCopy = new ActivityChatCopy(clipboard);
        selectedMetric = MetricOptions[0];
        RangeOptions.ReplaceAll([new(ActivityMeterRange.Fight, AppText.Get("meter.range.fight")), new(ActivityMeterRange.SinceReset, AppText.Get("meter.range.sinceReset")),
            new(ActivityMeterRange.Period, AppText.Get("activity.period.session"))]);
        selectedRange = RangeOptions[1];
        if (tracker is not null)
        {
            tracker.Meter.WasReset += OnMeterReset;
            tracker.Meter.PauseChanged += OnPauseChanged;
            tracker.Spells.Loaded += OnSpellsLoaded;
        }
        if (windowSettings is not null)
        {
            windowSettings.PropertyChanged += OnSettingsChanged;
            timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            timer.Tick += (_, _) => Tick(DateTime.UtcNow);
        }
    }

    public IReadOnlyList<Option<ActivityMeterMetric>> MetricOptions { get; } =
        [new(ActivityMeterMetric.Damage, AppText.Get("meter.metric.damage")), new(ActivityMeterMetric.Healing, AppText.Get("meter.metric.healing")), new(ActivityMeterMetric.DamageTaken, AppText.Get("meter.metric.damageTaken"))];
    public ReplaceableCollection<Option<ActivityMeterRange>> RangeOptions { get; } = new();
    public ReplaceableCollection<Option<string?>> Targets { get; } = new() { ActivityMeterPresentation.AllTargets };
    public ReplaceableCollection<ActivityMeterRow> Rows { get; } = new();
    // The compact window lists the top five, plus you when you are lower.
    public ReplaceableCollection<ActivityMeterRow> TopRows { get; } = new();
    public ActivityChatCopy ChatCopy { get; }
    public UserSettings? Settings { get; }

    public ActivityMeterMetric Metric => SelectedMetric.Value;
    public ActivityMeterRange Range => SelectedRange?.Value ?? ActivityMeterRange.SinceReset;
    public string AmountHeader => SelectedMetric.Label;
    public string RateHeader => Metric switch { ActivityMeterMetric.Healing => AppText.Get("meter.hps"), ActivityMeterMetric.DamageTaken => AppText.Get("meter.takenPerSecond"), _ => AppText.Get("meter.dps") };
    public string RateName => Metric switch { ActivityMeterMetric.Healing => AppText.Get("meter.hps"), ActivityMeterMetric.DamageTaken => AppText.Get("meter.takenRate"), _ => AppText.Get("meter.dps") };
    public bool IsHealing => Metric == ActivityMeterMetric.Healing;
    public bool IsTaken => Metric == ActivityMeterMetric.DamageTaken;
    // Healing has no target, so the target choice applies to damage dealt and taken.
    public bool CanChooseTarget => Metric != ActivityMeterMetric.Healing;
    public bool IsCompact
    {
        get => Settings?.MeterWindowCompact ?? false;
        set { if (Settings is not null) Settings.MeterWindowCompact = value; }
    }
    public bool IsLarge => !IsCompact;
    public string SizeButtonText => IsCompact ? AppText.Get("meter.large") : AppText.Get("meter.compact");
    public bool IsPaused => tracker?.Meter.IsPaused == true;
    public string PauseButtonText => IsPaused ? AppText.Get("meter.resume") : AppText.Get("meter.pause");
    public string FootnoteText => AppText.Get("meter.footnote");

    public void Start()
    {
        if (isDisposed) return;
        timer?.Start();
        Tick(DateTime.UtcNow);
    }

    /// <summary>Updates the meter; the Current tab calls this every second while it shows, the window on its own timer.</summary>
    public void Tick(DateTime nowUtc)
    {
        if (isDisposed || tracker is null) return;
        IsFighting = !IsPaused && tracker.GetCurrentContext().Encounter is not null;
        var periodChoice = period(nowUtc);
        UpdatePeriodLabel(periodChoice);
        var target = CanChooseTarget ? SelectedTarget?.Value : null;
        if (Range == ActivityMeterRange.Period)
        {
            _ = ReadPeriodAsync(periodChoice, target, nowUtc);
            Show(periodSnapshot, periodSnapshotVersion, periodChoice?.Label ?? AppText.Get("activity.period.session"), target,
                actor => periodDetail is { } read && read.ActorId == actor ? read.Detail : null);
            return;
        }
        var span = Range == ActivityMeterRange.Fight ? ActivityMeterSpan.Fight : ActivityMeterSpan.SinceReset;
        Show(tracker.Meter.Snapshot(span, target), tracker.Meter.Version, SelectedRange?.Label ?? "", target,
            actor => tracker.Meter.Detail(span, actor, target));
    }

    // The third choice is named after what it reads: "Session", "Current run" or "Last 3 hours".
    private void UpdatePeriodLabel(ActivityMeterPeriod? choice)
    {
        var label = choice?.Label ?? AppText.Get("activity.period.session");
        if (RangeOptions.Count == 3 && RangeOptions[2].Label == label) return;
        var selected = Range;
        applyingRanges = true;
        try
        {
            RangeOptions.ReplaceAll([RangeOptions[0], RangeOptions[1], new(ActivityMeterRange.Period, label)]);
            SelectedRange = RangeOptions.First(x => x.Value == selected);
        }
        finally { applyingRanges = false; }
    }

    private async Task ReadPeriodAsync(ActivityMeterPeriod? choice, string? target, DateTime nowUtc)
    {
        if (persistence is null || tracker is null || readingPeriod) return;
        if (choice is null)
        {
            if (periodKey is null && periodSnapshot.Players.Count == 0) return;
            periodKey = null;
            periodDetail = null;
            periodSnapshot = ActivityMeterSnapshot.Empty;
            periodSnapshotVersion++;
            return;
        }
        // A rolling range moves every second. Throttle its reads while still letting old hits expire during idle time.
        var query = choice.Query with { Scope = ActivityScope.Party, ActorKey = null, CombatTarget = target };
        var expanded = expandedActorId;
        var key = (query with { FromUtc = null, ToUtc = null }, choice.Label, expanded);
        var version = tracker.CurrentReadVersion;
        if (key == periodKey && !PeriodRefreshDue(nowUtc - periodReadAtUtc, version != periodReadVersion, periodReadFromUtc, query.FromUtc)) return;
        readingPeriod = true;
        // Stamped before reading, so a read that fails is tried again after the interval, not on every tick.
        periodKey = key;
        periodReadVersion = version;
        periodReadAtUtc = nowUtc;
        periodReadFromUtc = query.FromUtc;
        try
        {
            var (snapshot, opened) = await persistence.GetMeterAsync(query, expanded, cancellation.Token);
            if (isDisposed) return;
            periodDetail = opened is null ? null : (expanded!, opened);
            periodSnapshot = snapshot;
            periodSnapshotVersion++;
        }
        catch (OperationCanceledException) { return; }
        catch (Exception error)
        {
            periodReadVersion = -1;
            Log.Warning(error, "Could not read the damage meter's period.");
            return;
        }
        finally { readingPeriod = false; }
        // Shows the result; a choice made while this was reading starts its own read.
        if (!isDisposed && Range == ActivityMeterRange.Period) Tick(DateTime.UtcNow);
    }

    internal static bool PeriodRefreshDue(TimeSpan elapsed, bool dataChanged, DateTime? previousStart, DateTime? start) =>
        elapsed >= PeriodReadInterval && (dataChanged || previousStart != start);

    private void Show(ActivityMeterSnapshot snapshot, long version, string rangeLabel, string? target, Func<string, ActivityPlayerDetail?> detailOf)
    {
        shownSeconds = snapshot.PartySeconds;
        ClockText = UiFormat.Clock(TimeSpan.FromSeconds(snapshot.PartySeconds));
        // Rows are rebuilt only when the counts, a weapon, a choice, the decimals or the open player changed, or the spell names arrived.
        var key = (version, tracker?.Meter.WeaponVersion ?? 0, Metric, Range, rangeLabel, target, expandedActorId, tracker?.Spells.IsLoaded ?? false,
            UiFormat.CompactDecimals);
        if (Equals(key, shownKey)) return;
        shownKey = key;
        ApplyTargets(snapshot.Targets, target);

        var players = snapshot.Players.Select(x => (Player: x, Amount: Amount(x)))
            .Where(x => x.Amount > 0)
            .Select(x => (x.Player, x.Amount, Rate: x.Player.FightSeconds > 0 ? x.Amount / x.Player.FightSeconds : 0))
            .OrderByDescending(x => x.Rate).ThenByDescending(x => x.Amount).ToArray();
        var total = players.Sum(x => x.Amount);
        var topAmount = players.Length == 0 ? 0 : players.Max(x => x.Amount);
        var topRate = players.Length == 0 ? 0 : players.Max(x => x.Rate);
        var rows = players.Select((x, index) => new ActivityMeterRow(index + 1, x.Player, tracker?.Meter.Weapon(x.Player.ActorId),
            x.Amount, total, topAmount, x.Rate, topRate, x.Player.ActorId == expandedActorId)).ToArray();
        // The table drops its selection when the rows refill; that is not the player closing the breakdown.
        applyingSelection = true;
        try
        {
            Rows.ReplaceAll(rows);
            SelectedRow = rows.FirstOrDefault(x => x.IsExpanded);
        }
        finally { applyingSelection = false; }
        // A period's spells arrive a moment after its rows; until then the breakdown already open stays.
        if (SelectedRow is not { } open) Detail = null;
        else
        {
            var numbers = detailOf(open.ActorId);
            if (numbers is not null || Detail?.ActorId != open.ActorId || Detail.Metric != Metric)
                Detail = ActivitySpellBreakdown.From(open.ActorId, open.Name, Metric, numbers, tracker?.Spells);
        }
        var you = rows.FirstOrDefault(x => x.IsYou);
        TopRows.ReplaceAll(you is null || you.Rank <= CompactPlayers ? rows.Take(CompactPlayers)
            : rows.Take(CompactPlayers - 1).Append(you));
        HasRows = rows.Length > 0;
        var partyRate = snapshot.PartySeconds > 0 ? total / snapshot.PartySeconds : 0;
        TotalsText = rows.Length == 0 ? "" : Totals(UiFormat.Compact(total), UiFormat.Whole(partyRate), AppText.Get("activity.counts.players", ("count", rows.Length)));
        YouText = you is null ? "" : AppText.Get("meter.youRank", ("rank", you.Rank), ("share", you.ShareText));
        TitleText = target is null ? rangeLabel : $"{rangeLabel} · {GameNames.Current.Mob(target)}";
        EmptyText = Range switch
        {
            ActivityMeterRange.Fight => AppText.Get("meter.empty.fight"),
            ActivityMeterRange.SinceReset when tracker?.Meter.ResetAtUtc is { } reset => AppText.Get("meter.empty.reset", ("time", UiFormat.LocalShortTime(reset))),
            _ => target is null ? AppText.Get("meter.empty.none") : AppText.Get("meter.empty.target", ("target", GameNames.Current.Mob(target)))
        };
    }

    private string Totals(string amount, string rate, string players) => Metric switch
    {
        ActivityMeterMetric.Healing => AppText.Get("meter.totals.healing", ("amount", amount), ("rate", rate), ("players", players)),
        ActivityMeterMetric.DamageTaken => AppText.Get("meter.totals.damageTaken", ("amount", amount), ("rate", rate), ("players", players)),
        _ => AppText.Get("meter.totals.damage", ("amount", amount), ("rate", rate), ("players", players))
    };

    private double Amount(ActivityMeterPlayer player) => Metric switch
    {
        ActivityMeterMetric.Healing => player.Healing,
        ActivityMeterMetric.DamageTaken => player.DamageTaken,
        _ => player.Damage
    };

    // Targets are the mobs the party hit most; a chosen target stays listed until another is chosen.
    private void ApplyTargets(IReadOnlyList<ActivityCombatTarget> targets, string? selected)
    {
        var names = targets.Select(x => x.Name).ToList();
        if (selected is not null && !names.Contains(selected)) names.Add(selected);
        if (Targets.Skip(1).Select(x => x.Value).SequenceEqual(names)) return;
        var current = SelectedTarget;
        applyingTargets = true;
        try
        {
            Targets.ReplaceAll([ActivityMeterPresentation.AllTargets, .. names.Select(ActivityMeterPresentation.TargetOption)]);
            SelectedTarget = Targets.FirstOrDefault(x => x.Value == current?.Value) ?? ActivityMeterPresentation.AllTargets;
        }
        finally { applyingTargets = false; }
    }

    partial void OnSelectedMetricChanged(Option<ActivityMeterMetric> value)
    {
        OnPropertyChanged(nameof(Metric));
        OnPropertyChanged(nameof(AmountHeader));
        OnPropertyChanged(nameof(RateHeader));
        OnPropertyChanged(nameof(RateName));
        OnPropertyChanged(nameof(IsHealing));
        OnPropertyChanged(nameof(IsTaken));
        OnPropertyChanged(nameof(CanChooseTarget));
        Refresh();
    }

    partial void OnSelectedRangeChanged(Option<ActivityMeterRange>? value)
    {
        // The list refilling clears the selector's choice for a moment; that is not the player's choice.
        if (value is null || applyingRanges) return;
        OnPropertyChanged(nameof(Range));
        Refresh();
    }

    partial void OnSelectedTargetChanged(Option<string?>? value)
    {
        if (value is null || applyingTargets) return;
        Refresh();
    }

    private void Refresh()
    {
        shownKey = null;
        if (tracker is not null && !isDisposed) Tick(DateTime.UtcNow);
    }

    partial void OnSelectedRowChanged(ActivityMeterRow? value)
    {
        if (applyingSelection || value?.ActorId == expandedActorId) return;
        expandedActorId = value?.ActorId;
        // After the table has finished changing its selection.
        Dispatcher.UIThread.Post(Refresh);
    }

    // The meter window's rows open and close on a click; the table opens the row it selects.
    [RelayCommand]
    private void ToggleDetail(ActivityMeterRow? row)
    {
        if (row is null) return;
        expandedActorId = expandedActorId == row.ActorId ? null : row.ActorId;
        Refresh();
    }

    [RelayCommand]
    private void CloseDetail()
    {
        expandedActorId = null;
        Refresh();
    }

    private void OnSpellsLoaded(object? sender, EventArgs args)
    {
        if (UiDispatch.Repost(() => OnSpellsLoaded(sender, args))) return;
        Refresh();
    }

    private void OnMeterReset(object? sender, EventArgs args)
    {
        if (UiDispatch.Repost(() => OnMeterReset(sender, args))) return;
        Refresh();
    }

    private void OnPauseChanged(object? sender, EventArgs args)
    {
        if (UiDispatch.Repost(() => OnPauseChanged(sender, args))) return;
        if (isDisposed) return;
        OnPropertyChanged(nameof(IsPaused));
        OnPropertyChanged(nameof(PauseButtonText));
        Tick(DateTime.UtcNow);
    }

    [RelayCommand] private void TogglePause() => tracker?.Meter.TogglePause();

    // Reset starts a new count from now for the meter here and in the window; nothing is deleted.
    [RelayCommand]
    private void ResetMeter()
    {
        if (tracker is null) return;
        tracker.Meter.Reset(DateTime.UtcNow);
        SelectedRange = RangeOptions.First(x => x.Value == ActivityMeterRange.SinceReset);
    }

    [RelayCommand] private void ToggleSize() => IsCompact = !IsCompact;

    // The top five as shown (damage, healing or damage taken), ranked by rate, for the game chat.
    [RelayCommand]
    private Task CopyForChat() => ChatCopy.CopyAsync(() => Task.FromResult(ActivityChatCopy.Line(AmountHeader, RateName, TitleText,
        shownSeconds, Rows.Select(x => (x.Name, x.Amount, x.Rate)).ToArray())));

    private void OnSettingsChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(UserSettings.MeterWindowCompact)) return;
        if (UiDispatch.Repost(() => OnSettingsChanged(sender, args))) return;
        if (isDisposed) return;
        OnPropertyChanged(nameof(IsCompact));
        OnPropertyChanged(nameof(IsLarge));
        OnPropertyChanged(nameof(SizeButtonText));
    }

    public void Dispose()
    {
        if (isDisposed) return;
        isDisposed = true;
        timer?.Stop();
        cancellation.Cancel();
        cancellation.Dispose();
        if (tracker is not null)
        {
            tracker.Meter.WasReset -= OnMeterReset;
            tracker.Meter.PauseChanged -= OnPauseChanged;
            tracker.Spells.Loaded -= OnSpellsLoaded;
        }
        if (Settings is not null) Settings.PropertyChanged -= OnSettingsChanged;
    }
}
