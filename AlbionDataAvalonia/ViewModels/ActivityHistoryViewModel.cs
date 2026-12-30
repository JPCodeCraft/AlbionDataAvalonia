using AFMDataClient.Core.Localization;
using AlbionDataAvalonia.Activity;
using AlbionDataAvalonia.Activity.Models;
using AlbionDataAvalonia.Localization;
using AlbionDataAvalonia.Ui;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using static AlbionDataAvalonia.ViewModels.ActivityReads;

namespace AlbionDataAvalonia.ViewModels;

/// <summary>
/// What the History details header shows for the selected session, run, encounter, map and player. It is
/// rebuilt as one value whenever the selection or the totals change, so the view gets one notification, and
/// none when nothing it shows changed.
/// </summary>
public sealed record ActivityDetailHeader
{
    public static readonly ActivityDetailHeader Empty = new();

    public string Title { get; init; } = AppText.Get("activity.history.select");
    public string MapMetadataText { get; init; } = "";
    // Several combined sessions name the span they cover.
    public string SelectionText { get; init; } = "";
    // "Session 56m 43s · Combat 13m 35s": the label is dim, the value bright.
    public string TimeLabel { get; init; } = AppText.Get("activity.period.session");
    public string TimeValue { get; init; } = "";
    public string CombatTimeValue { get; init; } = "";
    public string RunsText { get; init; } = "";
    public string ScopeText { get; init; } = "";
    public string TagsText { get; init; } = "";
    public string PartyText { get; init; } = "";
    public string PartyDetailsText { get; init; } = "";
    public bool HasCharts { get; init; }
    public string? ChartsTip { get; init; }
    public bool IsImported { get; init; }
    public string ImportedTooltipText { get; init; } = "";
    public bool HasRun { get; init; }
    public bool HasMultipleRuns { get; init; }
    public bool HasEncounterOrMap { get; init; }
    public bool HasPlayer { get; init; }
    public string ClearSelectionText { get; init; } = AppText.Get("activity.history.allEncounters");
    public bool CanShowOnMap { get; init; }
    public bool CanDelete { get; init; }
    public string DeleteButtonText { get; init; } = AppText.Get("activity.history.deleteSession");
    public bool CanExportLoot { get; init; }

    public bool HasMapMetadata => MapMetadataText.Length > 0;
    public bool HasSelectionText => SelectionText.Length > 0;
    public bool HasParty => PartyText.Length > 0;
    public bool HasCombatTime => CombatTimeValue.Length > 0;
    public bool HasScopeText => ScopeText.Length > 0;
    public bool HasTags => TagsText.Length > 0;
    public bool HasDetailedHistory => !IsImported;
    public string ImportedText => IsImported ? AppText.Get("activity.history.importedText") : "";
}

/// <summary>
/// The Activity page's History tab. It lists play sessions; choosing one shows its totals and the detail
/// tabs, and a run chip (<see cref="SelectedSession"/>) narrows them to that run. Choosing several with
/// Ctrl or Shift shows their combined totals.
/// </summary>
public partial class ActivityHistoryViewModel : ObservableObject, IDisposable
{
    private readonly ActivityViewModel page;
    private bool applyingSelection;
    private int encounterPage;
    private int timelinePage;
    private int sessionLootPage;
    private long detailVersion;
    private long detailChangeVersion = 1;
    private long detailReadVersion;
    private long detailDataVersion;
    private ActivityQuery? cachedDetailQuery;
    private long cachedDetailDataVersion = -1;
    private ActivityEncounter? cachedDetailEncounter;
    private ActivitySummary? cachedDetailSummary;
    private double cachedDetailCombatSeconds;
    private ActivityLegacyImportInfo? cachedDetailLegacyInfo;
    private CancellationTokenSource detailQueryCancellation = new();

    // The tab control binds the index; code reads the tab by name.
    [ObservableProperty] private int selectedDetailTabIndex;
    [ObservableProperty] private ActivityDetailHeader detail = ActivityDetailHeader.Empty;
    [ObservableProperty] private ActivitySummaryPresentation detailSummary = ActivitySummaryPresentation.Empty;
    // Whose loot and gathering the Loot and Gathering tabs show.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EmptyLootHint))]
    private Option<ActivityScope> selectedSessionLootScope = null!;
    [ObservableProperty] private ObservableCollection<ActivitySessionRow> sessions = new();
    [ObservableProperty] private ObservableCollection<ActivityEncounterRow> encounters = new();
    // The Players, Mobs, grouped Loot and Party tables reload on every refresh while a session records. Each keeps
    // one list that is refilled, so the grid keeps the column the player sorted by (a new list resets the sort).
    public ReplaceableCollection<ActivityPlayerRow> Players { get; } = new();
    [ObservableProperty] private ActivityPlayerColumns playerColumns = ActivityPlayerColumns.None;
    // The Players tab can keep only the damage on, and from, one mob (such as a world boss).
    public ReplaceableCollection<Option<string?>> PlayerTargets { get; } = new() { ActivityMeterPresentation.AllTargets };
    [ObservableProperty] private Option<string?>? selectedPlayerTarget = ActivityMeterPresentation.AllTargets;
    public ReplaceableCollection<ActivityMobRow> Mobs { get; } = new();
    [ObservableProperty] private ObservableCollection<ActivityLootRow> sessionLoot = new();
    // History › Loot lists each pickup, or one row per item when grouped.
    public ReplaceableCollection<ActivityLootTotalRow> SessionLootTotals { get; } = new();
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowSessionLootList), nameof(ShowSessionLootTotals))]
    private bool groupSessionLoot;
    [ObservableProperty] private ObservableCollection<ActivityEventRow> timeline = new();
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSessionResources))]
    private ObservableCollection<ActivityResourceRow> sessionResources = new();
    [ObservableProperty] private string sessionResourcesText = "";
    // Set when a read finds nothing, so an empty list doesn't flash its empty state while it loads.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowSessionLootList), nameof(ShowSessionLootTotals))]
    private bool hasNoSessionLoot;
    [ObservableProperty] private bool hasNoSessionResources;
    [ObservableProperty] private ActivitySessionRow? selectedSession;
    [ObservableProperty] private ActivityEncounterRow? selectedEncounter;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EmptyLootHint))]
    private ActivityPlayerRow? selectedPlayer;
    // The chosen player's numbers by spell, under the Players table, for the kind picked there.
    [ObservableProperty] private ActivitySpellBreakdown? playerBreakdown;
    [ObservableProperty] private Option<ActivityMeterMetric> selectedBreakdownMetric = BreakdownMetrics[0];
    [ObservableProperty] private bool hasMoreEncounters;
    [ObservableProperty] private bool hasMoreTimeline;
    [ObservableProperty] private bool hasMoreSessionLoot;
    [ObservableProperty] private ActivityLegacyImportInfo? legacyImportInfo;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPartyHistory), nameof(HasPartyChanges))]
    private ActivityPartyHistory partyHistory = ActivityPartyHistory.Empty;
    // Refilled from each new party history.
    public ReplaceableCollection<ActivityPartyMemberRow> PartyMembers { get; } = new();
    public ReplaceableCollection<ActivityPartyChangeRow> PartyChanges { get; } = new();

    internal ActivityHistoryViewModel(ActivityViewModel page)
    {
        this.page = page;
        selectedSessionLootScope = Filters.LootScopeFor(Filters.SelectedScope);
        ChatCopy = new ActivityChatCopy(page.Clipboard);
        page.Export.PropertyChanged += OnExportChanged;
        if (page.Tracker is { } tracker) tracker.Spells.Loaded += OnSpellsLoaded;
    }

    public ActivityChatCopy ChatCopy { get; }
    private static readonly Option<ActivityMeterMetric>[] BreakdownMetrics =
        [new(ActivityMeterMetric.Damage, AppText.Get("meter.metric.damage")), new(ActivityMeterMetric.Healing, AppText.Get("meter.metric.healing")), new(ActivityMeterMetric.DamageTaken, AppText.Get("meter.metric.damageTaken"))];
    public IReadOnlyList<Option<ActivityMeterMetric>> BreakdownMetricOptions => BreakdownMetrics;
    private (string ActorId, ActivityPlayerDetail Detail)? playerDetail;

    public ActivityFilterState Filters => page.Filters;
    public ActivityLootExport Export => page.Export;

    public ActivityDetailTab SelectedDetailTab
    {
        get => (ActivityDetailTab)SelectedDetailTabIndex;
        set => SelectedDetailTabIndex = (int)value;
    }

    public bool HasSessionResources => SessionResources.Count > 0;
    public bool ShowSessionLootList => !GroupSessionLoot && !HasNoSessionLoot;
    public bool ShowSessionLootTotals => GroupSessionLoot && !HasNoSessionLoot;
    public string? EmptyLootHint => SelectedSessionLootScope.Value != ActivityScope.AllObserved && SelectedPlayer is null
        ? AppText.Get("activity.loot.unknownHint") : null;
    public bool HasPartyHistory => PartyHistory.Members.Count > 0;
    public bool HasPartyChanges => PartyHistory.Changes.Count > 0;

    // Imported gathering summaries form their own single-run sessions.
    private ActivitySession? ImportedRun => !IsCombined && (SelectedSession?.Source ?? (SelectedPlaySession?.Runs is { Count: 1 } runs ? runs[0] : null)) is { } run &&
        ActivityProjection.GetSummary(run, Filters.Scope).IsLegacyAggregate ? run : null;
    private bool IsImportedDetail => IsCombined ? selectedPlaySessions.All(row => row.IsImported) : ImportedRun is not null;
    private bool IsShowingMap => SelectedDetailTab == ActivityDetailTab.Maps && SelectedMap is not null;
    private bool CanExportSessionLoot => Export.CanStart && SelectedPlaySession is not null && !IsImportedDetail;
    private bool CanDeleteSelection => !IsCombined && (SelectedSession is { } run
        ? run.Source.State != ActivityState.Open && run.Id != page.Tracker?.CurrentSessionId
        : SelectedPlaySession is { IsOpen: false } playSession && playSession.Id != page.Tracker?.CurrentPlaySessionId);

    // Called after any change to the selection or the totals; an unchanged header raises nothing.
    internal void UpdateDetail() => Detail = BuildDetail();

    private ActivityDetailHeader BuildDetail()
    {
        var map = IsShowingMap ? SelectedMap : null;
        var imported = IsImportedDetail;
        var rates = DetailSummary.Rates;
        var combined = IsCombined ? selectedPlaySessions : null;
        var isPartial = (SelectedSession?.Source.IsPartial ?? (combined?.Any(row => row.IsPartial) ?? SelectedPlaySession?.IsPartial)) == true;
        var partyMembers = combined is null ? SelectedPlaySession?.PartyMembers ?? []
            : combined.SelectMany(row => row.PartyMembers).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToArray();
        return new()
        {
            Title = map is not null ? map.Name : SelectedEncounter is { } encounter ? AppText.Get("activity.history.encounter", ("number", encounter.Number), ("kind", encounter.Classification))
                : combined is not null ? AppText.Get("activity.counts.sessions", ("count", combined.Count)) : SelectedSession?.Title ?? SelectedPlaySession?.Title ?? AppText.Get("activity.history.select"),
            MapMetadataText = map?.DetailsText ?? "",
            SelectionText = combined is null ? "" : CombinedText(combined, imported),
            TimeLabel = map is not null ? AppText.Get("activity.history.recorded") : imported ? AppText.Get("activity.history.duration") : SelectedEncounter is not null ? AppText.Get("activity.current.combat")
                : SelectedSession is not null ? AppText.Get("activity.period.run") : AppText.Get("activity.period.session"),
            TimeValue = map is not null ? map.DurationText : SelectedEncounter is { } selected ? selected.DurationText
                : SelectedSession is { } run ? run.DurationText : UiFormat.Duration(rates.DurationSeconds),
            CombatTimeValue = imported || SelectedEncounter is not null ? "" : UiFormat.Duration(rates.CombatDurationSeconds),
            RunsText = AppText.Get("activity.counts.runs", ("count", Sessions.Count)),
            ScopeText = string.Join(UiText.Separator, new[] { SelectedPlayer?.Name, isPartial ? AppText.Get("activity.history.incomplete") : null }.Where(text => text is not null)),
            TagsText = map is not null ? ActivityDisplay.Tags(DetailSummary.Summary.Tags)
                : SelectedSession is { } row ? ActivityDisplay.Tags(ActivityProjection.GetSummary(row.Source, Filters.Scope).Tags)
                : combined is not null ? ActivityDisplay.Tags(combined.Aggregate(ActivityTags.None, (tags, row) => tags | row.Summary.Tags))
                : SelectedPlaySession?.TagsText ?? "",
            PartyText = ActivityPartyText.With(partyMembers),
            PartyDetailsText = partyMembers.Count == 0 ? ""
                : (combined is null ? AppText.Get("activity.party.inSession", ("count", partyMembers.Count)) : AppText.Get("activity.party.inSessions", ("count", partyMembers.Count))) + "\n" + ActivityPartyText.Members(partyMembers),
            IsImported = imported,
            ImportedTooltipText = !imported ? ""
                : LegacyImportInfo?.HasMismatch != true ? AppText.Get("activity.history.importedTip")
                : AppText.Texts.Sentences(AppText.Get("activity.history.importedTip"), AppText.Get("activity.history.importedMismatch",
                    ("items", UiFormat.Whole(LegacyImportInfo.OriginalTotalAmount)), ("value", UiFormat.Whole(LegacyImportInfo.OriginalTotalValue)))),
            HasRun = SelectedSession is not null,
            HasMultipleRuns = Sessions.Count > 1,
            HasEncounterOrMap = SelectedEncounter is not null || map is not null,
            HasPlayer = SelectedPlayer is not null,
            ClearSelectionText = map is not null ? AppText.Get("activity.history.allMaps") : AppText.Get("activity.history.allEncounters"),
            CanShowOnMap = page.MapWindow is not null && MapRunId is not null,
            CanDelete = CanDeleteSelection,
            DeleteButtonText = SelectedSession is not null ? AppText.Get("activity.history.deleteRun") : AppText.Get("activity.history.deleteSession"),
            CanExportLoot = CanExportSessionLoot,
            // One time axis can't show sessions days apart.
            HasCharts = !imported && combined is null,
            ChartsTip = combined is null ? null : AppText.Get("activity.history.chartsTip")
        };
    }

    // The span the combined sessions cover, and what imported ones among them add.
    private static string CombinedText(IReadOnlyList<ActivityPlaySessionRow> rows, bool allImported)
    {
        var from = UiFormat.LocalDateTime(rows.Min(row => ActivityPlaySessionRow.StartOf(row.Header)));
        var text = rows.Any(row => row.IsOpen) ? AppText.Get("activity.history.rangeNow", ("from", from))
            : AppText.Get("activity.history.range", ("from", from), ("to", UiFormat.LocalDateTime(rows.Max(row => ActivityPlaySessionRow.EndOf(row.Header)))));
        var imported = rows.Count(row => row.IsImported);
        return allImported || imported == 0 ? text
            : text + UiText.Separator + AppText.Get("activity.history.importedAdded", ("count", imported));
    }

    private void OnExportChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(ActivityLootExport.CanStart)) UpdateDetail();
    }

    internal async Task RefreshAsync()
    {
        if (historyReadVersion != historyChangeVersion) await LoadPlaySessionsAsync(false, true);
        if (SelectedPlaySession is not null && detailReadVersion != detailChangeVersion) await RefreshDetailsAsync();
    }

    // Open sessions, runs and maps keep counting. Returns whether saved data changed since the last read.
    internal bool Tick()
    {
        foreach (var row in PlaySessions.Where(x => x.IsOpen)) row.RefreshDuration();
        // "25 min ago" moves on once a minute.
        var minute = DateTime.UtcNow.Ticks / TimeSpan.TicksPerMinute;
        if (minute != whenMinute)
        {
            whenMinute = minute;
            foreach (var row in PlaySessions) row.RefreshWhen();
        }
        foreach (var row in Sessions.Where(x => x.Source.State == ActivityState.Open)) row.RefreshDuration();
        foreach (var row in Maps.Where(x => x.Source.ObservationStartedAtUtc is not null)) row.RefreshDuration();
        if (IsShowingMap)
            DetailSummary = new(DetailSummary.Summary, ActivityProjection.GetRates(DetailSummary.Summary,
                SelectedMap!.DurationSeconds, DetailSummary.Rates.CombatDurationSeconds), true, SelectedMap.Source.Visits > 0);
        else if (SelectedEncounter is null && cachedDetailHeaders is { } headers && ShowsHeaders(headers) &&
            (SelectedSession is { } run ? run.Source.State == ActivityState.Open : headers.Any(header => header.PlaySession.State == ActivityState.Open)))
            DetailSummary = DetailPresentation(DetailSummary.Summary, headers, SelectedSession?.Source, null, DetailSummary.Rates.CombatDurationSeconds);
        return historyReadVersion != historyChangeVersion || SelectedPlaySession is not null && detailReadVersion != detailChangeVersion;
    }

    internal void OnDataChanged(ActivityDataChange change, HashSet<Guid> changedIds)
    {
        if (change.HistoryChanged) ++historyChangeVersion;
        if (SelectedRows.Any(selected => change.PlaySessionIds?.Contains(selected.Id) == true ||
            selected.Runs.Any(run => changedIds.Contains(run.Id))))
        { ++detailChangeVersion; ++detailDataVersion; }
    }

    internal void OnScopeChanged(Option<ActivityScope> scope)
    {
        ++historyChangeVersion; ++detailChangeVersion;
        ++sessionListVersion; ++detailVersion;
        ResetEventPages();
        if (SelectedSessionLootScope.Value != ActivityScope.AllObserved) SelectedSessionLootScope = Filters.LootScopeFor(scope);
        UpdateDetail();
    }

    // Rows keep their texts while their data stays the same, so the lists are read again for the new decimals.
    internal void OnNumberDecimalsChanged()
    {
        foreach (var row in PlaySessions) row.RefreshNumbers();
        foreach (var row in Sessions) row.RefreshNumbers();
        foreach (var row in Encounters) row.RefreshNumbers();
        ResetEventPages();
        ++detailChangeVersion; ++detailDataVersion;
    }

    internal void OnCategoriesChanged()
    {
        ++detailChangeVersion; ++detailVersion;
        if (page.IsShowing(ActivityTab.History) && SelectedDetailTab is ActivityDetailTab.Charts or ActivityDetailTab.Timeline)
            _ = page.RunSafelyAsync(RefreshDetailsAsync);
    }

    // Reads that page through results without starting their own read reuse these tokens.
    internal void ResumeReads()
    {
        if (historyQueryCancellation.IsCancellationRequested) BeginRead(ref historyQueryCancellation);
        if (detailQueryCancellation.IsCancellationRequested) BeginRead(ref detailQueryCancellation);
    }

    internal void CancelReads()
    {
        CancelHistoryReplayRead();
        historyQueryCancellation.Cancel();
        detailQueryCancellation.Cancel();
    }

    // The Loot and Gathering tabs read items with their own scope.
    private ActivityQuery DetailQuery(bool itemsOnly = false) => new()
    {
        PlaySessionId = IsCombined ? null : SelectedPlaySession?.Id,
        PlaySessionIds = combinedIds,
        SessionId = SelectedSession?.Id,
        EncounterId = SelectedEncounter?.Id,
        ActorKey = SelectedPlayer?.ActorId,
        Scope = itemsOnly ? SelectedSessionLootScope.Value : Filters.Scope,
        ItemsOnly = itemsOnly
    };

    private async Task RefreshDetailsAsync()
    {
        if (page.Persistence is not { } persistence || SelectedPlaySession is null) return;
        var version = ++detailVersion;
        var dataVersion = detailChangeVersion;
        var cancellationToken = BeginRead(ref detailQueryCancellation);
        var playSessionId = SelectedPlaySession.Id;
        var combined = IsCombined ? selectedPlaySessions : null;
        var runId = SelectedSession?.Id;
        var encounterId = SelectedEncounter?.Id;
        var scope = Filters.Scope;
        var query = DetailQuery();
        var detailTab = SelectedDetailTab;
        var cacheVersion = detailDataVersion;
        var useCache = cachedDetailQuery == query && cachedDetailDataVersion == cacheVersion && cachedDetailSummary is not null && cachedDetailHeaders is not null;
        var headerTask = useCache ? Task.FromResult(cachedDetailHeaders)
            : ReadHeadersAsync(persistence, combined?.Select(row => row.Id).ToArray() ?? [playSessionId], cancellationToken);
        var encounterTask = useCache ? Task.FromResult(cachedDetailEncounter) : encounterId is { } id
            ? persistence.GetEncounterAsync(id, cancellationToken) : Task.FromResult<ActivityEncounter?>(null);
        await Task.WhenAll(headerTask, encounterTask);
        if (!IsCurrentDetail(version, playSessionId) || DetailQuery() != query || SelectedDetailTab != detailTab) return;
        if (headerTask.Result is not { } headers)
        {
            // A session was deleted, or its runs were merged into another one.
            SelectedPlaySession = null;
            await LoadPlaySessionsAsync(false);
            return;
        }
        var encounter = encounterTask.Result;
        applyingSelection = true;
        try
        {
            if (combined is null)
            {
                SelectedPlaySession.Update(headers[0], scope);
                ApplyRunRows(headers[0]);
            }
            else
            {
                // Runs from several sessions don't get chips; each session opens on its own for that.
                foreach (var header in headers) combined.FirstOrDefault(row => row.Id == header.PlaySession.Id)?.Update(header, scope);
                Sessions.Clear();
                UpdateDetail();
            }
            SelectedSession = runId is { } selectedRun ? Sessions.FirstOrDefault(row => row.Id == selectedRun) : null;
            if (encounter is not null)
            {
                var encounterRow = Encounters.FirstOrDefault(row => row.Id == encounter.Id) ?? SelectedEncounter ?? new ActivityEncounterRow(encounter, scope);
                encounterRow.Update(encounter, scope);
                if (!Encounters.Contains(encounterRow)) Encounters.Add(encounterRow);
                SelectedEncounter = encounterRow;
            }
            else SelectedEncounter = null;
        }
        finally { applyingSelection = false; }
        // A run that was merged or deleted leaves the whole session on view.
        if (runId is not null && SelectedSession is null) { ++detailChangeVersion; UpdateDetail(); return; }
        var run = SelectedSession?.Source;
        cachedDetailHeaders = headers;
        if (detailTab == ActivityDetailTab.Maps)
        {
            await RefreshMapsAsync(version, playSessionId, headers, run, cancellationToken);
            if (IsCurrentDetail(version, playSessionId) && SelectedDetailTab == detailTab)
                detailReadVersion = dataVersion;
            return;
        }
        // Saved scope totals describe all events of the session or run. Actor, time, item,
        // and category filters must still use the event projection.
        var wholeHeader = query == SelectionOwner(runId) with { EncounterId = encounterId, Scope = scope };
        var summaryTask = useCache ? Task.FromResult(cachedDetailSummary!) : wholeHeader
            ? Task.FromResult(encounter is not null ? ActivityProjection.GetSummary(encounter, scope)
                : run is not null ? ActivityProjection.GetSummary(run, scope) : ActivityPlaySessionProjection.Summary(headers.SelectMany(header => header.Runs), scope))
            : persistence.GetSummaryAsync(query, cancellationToken);
        var combatTask = useCache ? Task.FromResult(cachedDetailCombatSeconds) : encounter is null
            ? persistence.GetCombatDurationSecondsAsync(query, cancellationToken) : Task.FromResult(encounter.CombatDurationSeconds);
        var importedRun = ImportedRun;
        var legacyTask = useCache ? Task.FromResult(cachedDetailLegacyInfo) : importedRun is not null
            ? persistence.GetLegacyImportInfoAsync(importedRun.Id, cancellationToken) : Task.FromResult<ActivityLegacyImportInfo?>(null);
        await Task.WhenAll(summaryTask, combatTask, legacyTask);
        if (!IsCurrentDetail(version, playSessionId) || DetailQuery() != query || SelectedDetailTab != detailTab) return;
        var summary = WithImportedTotals(summaryTask.Result);
        cachedDetailQuery = query;
        cachedDetailDataVersion = cacheVersion;
        cachedDetailEncounter = encounter;
        cachedDetailSummary = summary;
        cachedDetailCombatSeconds = combatTask.Result;
        cachedDetailLegacyInfo = legacyTask.Result;
        LegacyImportInfo = legacyTask.Result;
        DetailSummary = DetailPresentation(summary, headers, run, encounter, combatTask.Result);
        UpdateDetail();
        if (detailTab == ActivityDetailTab.Encounters) await LoadEncountersAsync(false, true);
        else if (detailTab == ActivityDetailTab.Charts && combined is null) await LoadChartAsync(version, query);
        else if (detailTab == ActivityDetailTab.Players)
        {
            var target = SelectedPlayerTarget?.Value;
            var targets = await persistence.GetCombatTargetsAsync(query with { ActorKey = null }, cancellationToken);
            var totals = await persistence.GetPlayersAsync(query with { ActorKey = null, CombatTarget = target }, cancellationToken);
            // The chosen player's spells count the same hits as their row.
            var opened = query.ActorKey is { } chosen
                ? (chosen, await persistence.GetPlayerDetailAsync(query with { ActorKey = null, CombatTarget = target }, chosen, cancellationToken))
                : ((string, ActivityPlayerDetail)?)null;
            if (!IsCurrentDetail(version, playSessionId) || DetailQuery() != query || SelectedDetailTab != detailTab ||
                SelectedPlayerTarget?.Value != target) return;
            var actorId = SelectedPlayer?.ActorId;
            applyingSelection = true;
            try
            {
                ApplyPlayerTargets(targets, target);
                PlayerColumns = ActivityPlayerColumns.From(totals);
                Players.ReplaceAll(ActivityPlayerColumns.Rows(totals));
                SelectedPlayer = actorId is null ? null : Players.FirstOrDefault(player => player.ActorId == actorId);
            }
            finally { applyingSelection = false; }
            playerDetail = opened;
            UpdatePlayerBreakdown();
        }
        else if (detailTab == ActivityDetailTab.Mobs)
        {
            var totals = await persistence.GetMobsAsync(query, cancellationToken);
            if (IsCurrentDetail(version, playSessionId) && DetailQuery() == query && SelectedDetailTab == detailTab) Mobs.ReplaceAll(totals.Select(total => new ActivityMobRow(total)));
        }
        else if (detailTab == ActivityDetailTab.Loot) await LoadSessionLootAsync(false, version, true);
        else if (detailTab == ActivityDetailTab.Gathering) await RefreshSessionResourcesAsync(version);
        else if (detailTab == ActivityDetailTab.Timeline) await LoadTimelineAsync(false, version, true);
        else if (detailTab == ActivityDetailTab.Party) await LoadPartyHistoryAsync(version, playSessionId, headers, run, cancellationToken);
        if (IsCurrentDetail(version, playSessionId) && DetailQuery() == query && SelectedDetailTab == detailTab)
            detailReadVersion = dataVersion;
    }

    // A whole play session counts its clock time; one run counts only itself.
    // Rates of combined sessions divide their added totals by their added time.
    private ActivitySummaryPresentation DetailPresentation(ActivitySummary summary, IReadOnlyList<ActivityPlaySessionHeader> headers,
        ActivitySession? run, ActivityEncounter? encounter, double combatSeconds)
    {
        var nowUtc = DateTime.UtcNow;
        if (encounter is not null) return new(summary, ActivityProjection.GetRates(summary, encounter));
        // An imported session is its one run and keeps that run's recorded time.
        run ??= summary.IsLegacyAggregate && headers is [{ Runs: [var imported] }] ? imported : null;
        var live = page.Tracker?.GetCurrentContext().Session;
        if (run is not null)
            return new(summary, ActivityProjection.GetRates(summary, live?.Id == run.Id ? live : run, combatSeconds, nowUtc), true);
        return new(summary, ActivityProjection.GetRates(summary, PlaySeconds(headers, nowUtc), combatSeconds), true);
    }

    // Each session counts its own time, so the days between combined sessions count for nothing.
    // The running session comes from the tracker, which knows the time it was away.
    private double PlaySeconds(IEnumerable<ActivityPlaySessionHeader> headers, DateTime nowUtc)
    {
        var current = page.Tracker?.GetCurrentContext().PlaySession;
        return headers.Sum(header => ActivityPlaySessionProjection.Seconds(
            current?.Id == header.PlaySession.Id ? current : header.PlaySession, header.Runs, nowUtc));
    }

    // Imported sessions only add gathering totals; mixed with recorded ones, the recorded view stays.
    private ActivitySummary WithImportedTotals(ActivitySummary summary) =>
        IsCombined && summary.IsLegacyAggregate && !IsImportedDetail ? summary with { LegacyAggregateEvents = 0 } : summary;

    // Every session is read again together; one that is gone sends the list to be read again.
    private static async Task<IReadOnlyList<ActivityPlaySessionHeader>?> ReadHeadersAsync(ActivityPersistence persistence, Guid[] ids,
        CancellationToken cancellationToken)
    {
        var headers = await Task.WhenAll(ids.Select(id => persistence.GetPlaySessionAsync(id, cancellationToken)));
        return headers.Any(header => header is null) ? null : headers.Select(header => header!).ToArray();
    }

    private bool IsCurrentDetail(long version, Guid playSessionId) => !page.IsDisposed && detailVersion == version && SelectedPlaySession?.Id == playSessionId;

    private async Task LoadEncountersAsync(bool append, bool refresh = false)
    {
        if (page.Persistence is not { } persistence || SelectedPlaySession is null) return;
        var playSessionId = SelectedPlaySession.Id;
        var runId = SelectedSession?.Id;
        var version = detailVersion;
        var scope = Filters.Scope;
        var cancellationToken = detailQueryCancellation.Token;
        var pageIndex = append ? encounterPage + 1 : refresh ? encounterPage : 0;
        var combined = combinedIds;
        var result = await ReadPagesAsync(index => runId is { } run ? persistence.GetEncountersAsync(run, index, cancellationToken)
            : combined is not null ? persistence.GetPlaySessionEncountersAsync(combined, index, cancellationToken)
            : persistence.GetPlaySessionEncountersAsync(playSessionId, index, cancellationToken), pageIndex, append);
        if (!IsCurrentDetail(version, playSessionId) || SelectedSession?.Id != runId || Filters.Scope != scope || !Equals(combinedIds, combined)) return;
        var selectedEncounter = SelectedEncounter;
        var selectedId = selectedEncounter?.Id;
        applyingSelection = true;
        try
        {
            var headers = selectedEncounter is not null && !result.Items.Any(source => source.Id == selectedId)
                ? result.Items.Append(selectedEncounter.Source).ToArray() : result.Items;
            ApplyHeaderRows(Encounters, headers, row => row.Id, source => source.Id,
                source => new ActivityEncounterRow(source, scope), (row, source) => row.Update(source, scope), append);
            SelectedEncounter = selectedId is { } id ? Encounters.FirstOrDefault(row => row.Id == id) : null;
            encounterPage = pageIndex;
            HasMoreEncounters = result.HasMore;
        }
        finally { applyingSelection = false; }
    }

    private async Task LoadSessionLootAsync(bool append, long? version = null, bool refresh = false)
    {
        if (page.Persistence is not { } persistence || SelectedPlaySession is null) return;
        // Grouped by item, the list reads every item at once, so there is no more to load.
        if (GroupSessionLoot)
        {
            if (!append) await LoadSessionLootTotalsAsync(persistence, version);
            return;
        }

        var query = DetailQuery(true);
        var cancellationToken = detailQueryCancellation.Token;
        var playSessionId = SelectedPlaySession.Id;
        var pageIndex = append ? sessionLootPage + 1 : refresh ? sessionLootPage : 0;
        var result = await ReadEventRowsAsync(persistence, query with { LootOnly = true }, pageIndex, append, cancellationToken);
        if (page.IsDisposed || SelectedPlaySession?.Id != playSessionId || DetailQuery(true) != query || version is { } expected && detailVersion != expected) return;
        ApplyEventRows(SessionLoot, result.Items.Select(observation => new ActivityLootRow(observation)).ToArray(), row => row.SourceEvent, append);
        page.Valuations?.RequestMissing(result.Items);
        sessionLootPage = pageIndex;
        HasMoreSessionLoot = result.HasMore;
        HasNoSessionLoot = SessionLoot.Count == 0;
    }

    private async Task LoadSessionLootTotalsAsync(ActivityPersistence persistence, long? version)
    {
        var query = DetailQuery(true);
        var playSessionId = SelectedPlaySession?.Id;
        var rows = await persistence.GetLootTotalsAsync(query, detailQueryCancellation.Token);
        if (page.IsDisposed || !GroupSessionLoot || SelectedPlaySession?.Id != playSessionId || DetailQuery(true) != query ||
            version is { } expected && detailVersion != expected) return;
        SessionLootTotals.ReplaceAll(rows.Select(row => new ActivityLootTotalRow(row)));
        HasMoreSessionLoot = false;
        HasNoSessionLoot = rows.Count == 0;
    }

    private async Task RefreshSessionResourcesAsync(long version)
    {
        if (page.Persistence is not { } persistence || SelectedPlaySession is not { } playSession) return;
        var query = DetailQuery(true);
        var rows = await persistence.GetResourceTotalsAsync(query, detailQueryCancellation.Token);
        if (!IsCurrentDetail(version, playSession.Id) || DetailQuery(true) != query) return;
        SessionResources = new(rows.Select(row => new ActivityResourceRow(row)));
        SessionResourcesText = GatheredText(rows);
        HasNoSessionResources = rows.Count == 0;
    }

    // "Gathered 1.2k (13 fished) · EMV 345k", like the totals on the Items tab. Fishing counts as gathering.
    // Like the tiles and the EMV, it counts what's left after trashing.
    private static string GatheredText(IReadOnlyList<ActivityResourceTotal> rows)
    {
        var fished = rows.Where(row => row.Source == ActivityResourceMethod.Fishing).Sum(row => row.Quantity - row.TrashedQuantity);
        var value = rows.Sum(row => row.KnownValue);
        var amount = UiFormat.Compact(rows.Sum(row => row.Quantity - row.TrashedQuantity));
        var emv = value == 0 && rows.Any(row => row.MissingPriceItems > 0) ? UiText.Unavailable : UiFormat.Compact(value);
        return fished > 0 ? AppText.Get("activity.gathered.totalFished", ("amount", amount), ("fished", UiFormat.Compact(fished)), ("value", emv))
            : AppText.Get("activity.gathered.total", ("amount", amount), ("value", emv));
    }

    private async Task LoadTimelineAsync(bool append, long? version = null, bool refresh = false)
    {
        if (page.Persistence is not { } persistence || SelectedPlaySession is null) return;
        var playSessionId = SelectedPlaySession.Id;
        var pageIndex = append ? timelinePage + 1 : refresh ? timelinePage : 0;
        var query = DetailQuery() with { ShowCategories = Filters.VisibleCategories };
        var cancellationToken = detailQueryCancellation.Token;
        var result = await ReadEventRowsAsync(persistence, query, pageIndex, append, cancellationToken);
        if (page.IsDisposed || SelectedPlaySession?.Id != playSessionId || (DetailQuery() with { ShowCategories = Filters.VisibleCategories }) != query || version is { } expected && detailVersion != expected) return;
        ApplyEventRows(Timeline, result.Items.Where(observation => observation.Kind is not (ActivityEventKind.OutcomeEvidence or ActivityEventKind.LegacyImportMarker))
            .Select(observation => new ActivityEventRow(observation)).ToArray(), row => row.SourceEvent, append);
        timelinePage = pageIndex;
        HasMoreTimeline = result.HasMore;
    }

    // Party members are derived from the recorded events, so they stay accurate for history
    // without storing a roster. A whole play session spans all of its runs; combined sessions
    // each build their own memberships, which are then added up.
    private async Task LoadPartyHistoryAsync(long version, Guid playSessionId, IReadOnlyList<ActivityPlaySessionHeader> headers,
        ActivitySession? run, CancellationToken cancellationToken)
    {
        if (page.Persistence is not { } persistence) return;
        var runs = run is null ? headers.SelectMany(header => header.Runs).ToArray() : [run];
        var events = await persistence.GetPartyEventsAsync(SelectionOwner(run?.Id), cancellationToken);
        var members = await persistence.GetSessionPartyMembersAsync(runs.Select(x => x.Id), cancellationToken);
        if (!IsCurrentDetail(version, playSessionId) || SelectedDetailTab != ActivityDetailTab.Party) return;
        var nowUtc = DateTime.UtcNow;
        if (run is not null || headers.Count == 1)
        {
            PartyHistory = ActivityPartyHistory.Build(events, run ?? PartySpan(headers[0]), Names(runs), nowUtc);
            return;
        }
        PartyHistory = ActivityPartyHistory.Combine(headers.Select(header =>
        {
            var ids = header.Runs.Select(x => (Guid?)x.Id).ToHashSet();
            return ActivityPartyHistory.Build(events.Where(x => ids.Contains(x.SessionId)).ToArray(), PartySpan(header), Names(header.Runs), nowUtc);
        }).ToArray());

        string[] Names(IEnumerable<ActivitySession> values) => values.SelectMany(x => members.TryGetValue(x.Id, out var found) ? found : [])
            .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static ActivitySession PartySpan(ActivityPlaySessionHeader header) => new()
    {
        StartedAtUtc = ActivityPlaySessionRow.StartOf(header),
        ClosedAtUtc = header.PlaySession.State == ActivityState.Open ? null : ActivityPlaySessionRow.EndOf(header),
        LastObservedAtUtc = ActivityPlaySessionRow.EndOf(header),
        State = header.PlaySession.State
    };

    partial void OnSelectedSessionLootScopeChanged(Option<ActivityScope> value)
    {
        ++detailChangeVersion; ++detailVersion;
        sessionLootPage = 0;
        SessionLoot.Clear();
        SessionLootTotals.Clear();
        if (page.IsShowing(ActivityTab.History) && SelectedDetailTab is ActivityDetailTab.Loot or ActivityDetailTab.Gathering)
            _ = page.RunSafelyAsync(RefreshDetailsAsync);
    }

    partial void OnGroupSessionLootChanged(bool value)
    {
        ++detailChangeVersion; ++detailVersion;
        sessionLootPage = 0;
        SessionLoot.Clear();
        SessionLootTotals.Clear();
        HasMoreSessionLoot = false;
        if (page.IsShowing(ActivityTab.History) && SelectedDetailTab == ActivityDetailTab.Loot)
            _ = page.RunSafelyAsync(RefreshDetailsAsync);
    }

    partial void OnSelectedDetailTabIndexChanged(int oldValue, int newValue)
    {
        var (previous, tab) = ((ActivityDetailTab)oldValue, (ActivityDetailTab)newValue);
        OnPropertyChanged(nameof(SelectedDetailTab));
        if (tab != ActivityDetailTab.Charts) CancelHistoryReplayRead();
        if (previous == ActivityDetailTab.Maps || tab == ActivityDetailTab.Maps)
            DetailSummary = ActivitySummaryPresentation.Empty;
        if (tab == ActivityDetailTab.Maps && !applyingSelection)
        {
            applyingSelection = true;
            try { SelectedEncounter = null; SelectedPlayer = null; }
            finally { applyingSelection = false; }
        }
        UpdateDetail();
        ++detailChangeVersion; ++detailVersion;
        if (page.IsActive && !applyingSelection) _ = page.RunSafelyAsync(RefreshDetailsAsync);
    }

    partial void OnDetailSummaryChanged(ActivitySummaryPresentation value) => UpdateDetail();
    partial void OnLegacyImportInfoChanged(ActivityLegacyImportInfo? value) => UpdateDetail();

    partial void OnPartyHistoryChanged(ActivityPartyHistory value)
    {
        PartyMembers.ReplaceAll(value.Members);
        PartyChanges.ReplaceAll(value.Changes);
    }

    partial void OnSelectedSessionChanged(ActivitySessionRow? value)
    {
        UpdateDetail();
        if (applyingSelection) return;
        ++detailChangeVersion;
        applyingSelection = true;
        try
        {
            SelectedEncounter = null;
            SelectedPlayer = null;
            ResetMaps();
            if (IsImportedDetail) SelectedDetailTab = ActivityDetailTab.Gathering;
        }
        finally { applyingSelection = false; }
        Encounters.Clear(); Players.Clear(); Mobs.Clear(); SessionLoot.Clear(); Timeline.Clear(); HistoryLiveTimeline = null;
        SessionLootTotals.Clear();
        encounterPage = timelinePage = sessionLootPage = 0;
        HasMoreEncounters = HasMoreSessionLoot = HasMoreTimeline = false;
        DetailSummary = ActivitySummaryPresentation.Empty;
        SessionResources = new();
        LegacyImportInfo = null;
        cachedDetailQuery = null;
        ++detailVersion;
        if (SelectedPlaySession is not null) _ = page.RunSafelyAsync(RefreshDetailsAsync);
    }

    partial void OnSelectedEncounterChanged(ActivityEncounterRow? value) => OnFilterSelectionChanged();
    partial void OnSelectedPlayerChanged(ActivityPlayerRow? value)
    {
        // Another player's spells are read with the rows; until then none show.
        if (!applyingSelection) UpdatePlayerBreakdown();
        OnFilterSelectionChanged();
    }

    partial void OnSelectedBreakdownMetricChanged(Option<ActivityMeterMetric> value) => UpdatePlayerBreakdown();

    private void UpdatePlayerBreakdown()
    {
        var spells = page.Tracker?.Spells;
        PlayerBreakdown = SelectedPlayer is { } player && playerDetail is { } read && read.ActorId == player.ActorId
            ? ActivitySpellBreakdown.From(player.ActorId, player.Name, SelectedBreakdownMetric.Value, read.Detail, spells) : null;
        // Sessions can be opened without a fight since the app started; the names load when first needed.
        if (PlayerBreakdown is not null) spells?.EnsureLoading();
    }

    private void OnSpellsLoaded(object? sender, EventArgs args)
    {
        if (UiDispatch.Repost(() => OnSpellsLoaded(sender, args))) return;
        UpdatePlayerBreakdown();
    }

    // A target that is no longer listed (another session) stays chosen, so its table doesn't jump back to all targets.
    private void ApplyPlayerTargets(IReadOnlyList<ActivityCombatTarget> targets, string? selected)
    {
        var names = targets.Select(x => x.Name).ToList();
        if (selected is not null && !names.Contains(selected)) names.Add(selected);
        if (PlayerTargets.Skip(1).Select(x => x.Value).SequenceEqual(names)) return;
        PlayerTargets.ReplaceAll([ActivityMeterPresentation.AllTargets, .. names.Select(ActivityMeterPresentation.TargetOption)]);
        SelectedPlayerTarget = PlayerTargets.FirstOrDefault(x => x.Value == selected) ?? ActivityMeterPresentation.AllTargets;
    }

    partial void OnSelectedPlayerTargetChanged(Option<string?>? value)
    {
        // The list refilling clears the box's choice for a moment; that is not the player's choice.
        if (value is null || applyingSelection) return;
        ++detailChangeVersion; ++detailVersion;
        if (page.IsShowing(ActivityTab.History) && SelectedDetailTab == ActivityDetailTab.Players)
            _ = page.RunSafelyAsync(RefreshDetailsAsync);
    }

    // An encounter or player narrows the details already on view.
    private void OnFilterSelectionChanged()
    {
        UpdateDetail();
        if (applyingSelection) return;
        ++detailChangeVersion; ++detailVersion;
        ResetEventPages();
        _ = page.RunSafelyAsync(RefreshDetailsAsync);
    }

    private void ResetEventPages()
    {
        timelinePage = sessionLootPage = 0;
        SessionLoot.Clear(); Timeline.Clear(); HistoryLiveTimeline = null;
        SessionLootTotals.Clear();
        HasMoreSessionLoot = HasMoreTimeline = false;
    }

    // A run opens inside its play session. From a chart, an encounter keeps showing the whole session.
    private async Task OpenSessionDetailsAsync(Guid id, Guid? encounterId = null)
    {
        if (page.Persistence is not { } persistence) return;
        var run = await persistence.GetSessionAsync(id);
        if (page.IsDisposed || run?.PlaySessionId is not { } playSessionId) return;
        var keepWholeSession = encounterId is not null && SelectedPlaySession?.Id == playSessionId && SelectedSession is null;
        await OpenPlaySessionDetailsAsync(playSessionId, keepWholeSession ? null : id, encounterId);
    }

    /// <summary>Opens a run in History, inside its play session.</summary>
    internal void OpenRun(Guid runId) => _ = page.RunSafelyAsync(() => OpenSessionDetailsAsync(runId));

    /// <summary>Opens a chart's encounter in History, inside its play session.</summary>
    internal Task OpenEncounterAsync(Guid encounterId) => page.RunSafelyAsync(async () =>
    {
        if (page.Persistence is { } persistence && await persistence.GetEncounterAsync(encounterId) is { } encounter)
            await OpenSessionDetailsAsync(encounter.SessionId, encounter.Id);
    });

    [RelayCommand] private Task OpenTimelineEncounterAsync(Guid encounterId) => OpenEncounterAsync(encounterId);
    [RelayCommand] private Task LoadMoreEncountersAsync() => page.RunSafelyAsync(() => LoadEncountersAsync(true));
    [RelayCommand] private Task LoadMoreTimelineAsync() => page.RunSafelyAsync(() => LoadTimelineAsync(true));
    [RelayCommand] private Task LoadMoreSessionLootAsync() => page.RunSafelyAsync(() => LoadSessionLootAsync(true));

    [RelayCommand]
    private void ClearEncounter()
    {
        if (IsShowingMap) SelectedMap = null;
        else SelectedEncounter = null;
    }

    [RelayCommand] private void ClearPlayer() => SelectedPlayer = null;
    [RelayCommand] private void ClearRun() => SelectedSession = null;

    // Your party's damage or healing in what is selected (sessions, a run or a fight), as one line for the game chat.
    [RelayCommand]
    private Task CopyForChat(ActivityChatMetric metric) => ChatCopy.CopyAsync(async () =>
    {
        if (page.Persistence is not { } persistence || SelectedPlaySession is null) return null;
        var target = SelectedPlayerTarget?.Value;
        var query = DetailQuery() with { ActorKey = null, Scope = ActivityScope.Party, CombatTarget = target };
        var title = SelectedEncounter is { } fight
            ? string.IsNullOrWhiteSpace(fight.Source.LocationName) ? AppText.Get("activity.chat.fight", ("number", fight.Source.Number))
                : AppText.Get("activity.chat.fightIn", ("number", fight.Source.Number), ("place", fight.Location))
            : SelectedSession?.Title ?? (IsCombined ? AppText.Get("activity.counts.sessions", ("count", selectedPlaySessions.Count)) : SelectedPlaySession.Title);
        if (target is not null) title += $" · {GameNames.Current.Mob(target)}";
        var totals = persistence.GetPlayersAsync(query);
        var seconds = persistence.GetCombatDurationSecondsAsync(query);
        await Task.WhenAll(totals, seconds);
        return ActivityChatCopy.Build(metric, title, seconds.Result, totals.Result);
    });

    // Each export uses the exact query of the loot list it is opened from, across all pages.
    [RelayCommand]
    private Task ExportSessionLoot(LootExportFormat format) =>
        Export.ExportToFileAsync(CanExportSessionLoot ? DetailQuery(true) with { LootOnly = true } : null, format);

    // With a run chosen only that run is deleted; otherwise the whole play session.
    [RelayCommand]
    private async Task DeleteSession()
    {
        if (page.Dialogs is not { } dialogs || page.Persistence is not { } persistence || !CanDeleteSelection) return;
        var runId = SelectedSession?.Id;
        var playSessionId = SelectedPlaySession?.Id;
        var confirmed = SelectedSession is { } run
            ? dialogs.ConfirmAsync(AppText.Get("activity.history.deleteRunTitle"), AppText.Get("activity.history.deleteRunText", ("title", run.Title)),
                AppText.Get("activity.history.deleteRunConfirm"))
            : dialogs.ConfirmAsync(AppText.Get("activity.history.deleteSessionTitle"), AppText.Get("activity.history.deleteSessionText", ("title", SelectedPlaySession?.Title)),
                AppText.Get("activity.history.deleteSessionConfirm"));
        if (!await confirmed
            || (SelectedPlaySession?.Id, SelectedSession?.Id) != (playSessionId, runId) || !CanDeleteSelection) return;
        await page.RunSafelyAsync(async () =>
        {
            if (runId is { } selectedRun)
            {
                await persistence.DeleteSessionAsync(selectedRun);
                SelectedSession = null;
            }
            else if (playSessionId is { } playSession)
            {
                await persistence.DeletePlaySessionAsync(playSession);
                SelectedPlaySession = null;
            }
            await LoadPlaySessionsAsync(false);
        });
    }

    public void Dispose()
    {
        page.Export.PropertyChanged -= OnExportChanged;
        if (page.Tracker is { } tracker) tracker.Spells.Loaded -= OnSpellsLoaded;
        DisposeHistoryReplay();
        ++detailVersion;
        historyQueryCancellation.Cancel(); detailQueryCancellation.Cancel();
        historyQueryCancellation.Dispose(); detailQueryCancellation.Dispose();
    }
}
