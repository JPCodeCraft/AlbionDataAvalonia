using AFMDataClient.Core.Localization;
using AlbionDataAvalonia.Activity.Models;
using AlbionDataAvalonia.Localization;
using AlbionDataAvalonia.Ui;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

namespace AlbionDataAvalonia.Activity;

public enum ActivityLiveTimelineMarkerKind { MobKill, PlayerKill, Death, Knockdown, Loot, Fame, Silver, Gathering, Fishing, Party, Trashed, Overflow }
public enum ActivityTimelineChartMode { Combat, Gathering, Fame }

/// <summary>Per-second rates over the snapshot's sample interval, including each fame category once.</summary>
public sealed record ActivityLiveTimelineSample(DateTime CapturedAtUtc, double DamageDealt,
    double DamageReceived, double HealingDone, double HealingReceived, double GatheringQuantity = 0, double FishingQuantity = 0,
    double PveFame = 0, double PvpFame = 0, double GatheringFame = 0, double FishingFame = 0, double UnknownFame = 0);
public sealed record ActivityLiveTimelineMarker(string Id, ActivityLiveTimelineMarkerKind Kind,
    DateTime CapturedAtUtc, string Label, string Detail, IReadOnlyList<Guid> EventIds, Guid? EncounterId,
    double Amount = 0, bool HasUnknownAmount = false, string ValueText = "", ActivityLiveTimelineTooltip? Tooltip = null,
    DateTime? EndedAtUtc = null, double SecondaryAmount = 0);
// Entries are the items or mobs behind a marker, most valuable or most common first, shown with their icons above Lines.
public sealed record ActivityLiveTimelineTooltip(string Title, string TimeText, string ContextText, IReadOnlyList<string> Lines,
    IReadOnlyList<ActivityTooltipEntry>? Entries = null);
public enum ActivityTooltipIcon { Item, Mob }
/// <summary>An item or a mob in a tooltip: how many, and for items their total EMV and how many have no price.</summary>
public sealed record ActivityTooltipEntry(ActivityTooltipIcon Icon, string UniqueName, int Quality, string Name, long Count,
    long Value = 0, long Unpriced = 0);
// Summary holds the encounter's saved totals for the snapshot scope; null when the chart follows one player.
public sealed record ActivityLiveTimelineEncounter(Guid Id, int Number, DateTime StartedAtUtc,
    DateTime LastCombatAtUtc, ActivityEncounterKind Kind, ActivityState State, string LocationName = "", ActivitySummary? Summary = null);
public sealed record ActivityLiveTimelineGap(DateTime StartedAtUtc, DateTime EndedAtUtc, string Reason);
public sealed record ActivityLiveTimelineSnapshot(Guid? SessionId, ActivityScope Scope, DateTime WindowStartUtc,
    DateTime WindowEndUtc, IReadOnlyList<ActivityLiveTimelineSample> Samples,
    IReadOnlyList<ActivityLiveTimelineMarker> Markers, IReadOnlyList<ActivityLiveTimelineEncounter> Encounters,
    IReadOnlyList<ActivityLiveTimelineGap> Gaps, bool IsPartial = false, bool IsTruncated = false,
    ActivityCategories Categories = ActivityCategories.All, string ContextKey = "", bool HasContext = true,
    double SampleSeconds = 1);

/// <summary>Presentation-independent, bounded projection of the current five-minute journal window.</summary>
internal static class ActivityLiveTimeline
{
    internal const int WindowSeconds = 300;
    internal const int MaximumMarkerRows = 10000;
    internal const int MaximumMarkers = 600;
    internal static DateTime WindowEnd(DateTime value) => new(value.ToUniversalTime().Ticks / TimeSpan.TicksPerSecond * TimeSpan.TicksPerSecond, DateTimeKind.Utc);
    internal static bool IsCombat(ActivityEvent value) => value.Kind is ActivityEventKind.Damage or ActivityEventKind.Healing;

    internal static ActivityLiveTimelineSnapshot Empty(Guid? sessionId, ActivityScope scope, DateTime endUtc) =>
        new(sessionId, scope, endUtc.AddSeconds(-WindowSeconds), endUtc, [], [], [], [], HasContext: sessionId.HasValue);

    internal static IReadOnlyList<ActivityLiveTimelineMarker> Markers(IEnumerable<ActivityEvent> events,
        ActivityScope scope, out bool truncated, double windowSeconds = WindowSeconds, string? actorKey = null)
    {
        var groupingSeconds = Math.Clamp(windowSeconds / 30, 3, 60);
        var contribution = ActivityProjection.ContributionFor(scope, actorKey);
        var candidates = new List<(ActivityEvent Event, ActivityLiveTimelineMarkerKind Kind)>();
        foreach (var observation in events.OrderBy(x => x.CapturedAtUtc).ThenBy(x => x.CaptureOrder))
        {
            if (!ActivityClassification.IsTemporal(observation.Kind)) continue;
            if (ActivityClassification.IsParty(observation.Kind))
            {
                // The roster journaled when a session opens is context, not a change.
                if (ActivityPartyDetails.Parse(observation.DetailsJson) is not { Roster: true })
                    candidates.Add((observation, ActivityLiveTimelineMarkerKind.Party));
                continue;
            }
            var amount = contribution(observation);
            if (amount.MobKills > 0) candidates.Add((observation, ActivityLiveTimelineMarkerKind.MobKill));
            if (amount.PlayerKills > 0) candidates.Add((observation, ActivityLiveTimelineMarkerKind.PlayerKill));
            if (amount.Deaths > 0) candidates.Add((observation, ActivityLiveTimelineMarkerKind.Death));
            if (amount.Knockdowns > 0) candidates.Add((observation, ActivityLiveTimelineMarkerKind.Knockdown));
            if (amount.LootItems > 0) candidates.Add((observation, ActivityLiveTimelineMarkerKind.Loot));
            if (amount.Fame > 0) candidates.Add((observation, ActivityLiveTimelineMarkerKind.Fame));
            if (amount.SilverRaw > 0 || amount.UnknownSilverEvents > 0) candidates.Add((observation, ActivityLiveTimelineMarkerKind.Silver));
            if (amount.GatheringItems > 0) candidates.Add((observation, ActivityLiveTimelineMarkerKind.Gathering));
            if (amount.FishingItems > 0) candidates.Add((observation, ActivityLiveTimelineMarkerKind.Fishing));
            if (Trashed(amount) > 0) candidates.Add((observation, ActivityLiveTimelineMarkerKind.Trashed));
        }
        // Nearby awards share a marker only when their recipient, fame category and originating encounter agree.
        // A chest burst also requires the same loot source. Critical outcomes remain individually visible.
        var groups = new List<List<(ActivityEvent Event, ActivityLiveTimelineMarkerKind Kind)>>();
        var recent = new Dictionary<(ActivityLiveTimelineMarkerKind Kind, Guid? SessionId, Guid? EncounterId, long CaptureGeneration, long MapEpoch, string Recipient, string Source, ActivityFameCategory FameCategory), int>();
        foreach (var candidate in candidates)
        {
            var value = candidate.Event;
            var critical = candidate.Kind is ActivityLiveTimelineMarkerKind.PlayerKill or ActivityLiveTimelineMarkerKind.Death or ActivityLiveTimelineMarkerKind.Knockdown;
            // A large party joining at once shares one marker, like a burst of mob kills.
            var key = (candidate.Kind, value.SessionId, value.EncounterId, value.CaptureGeneration, value.MapEpoch,
                candidate.Kind is ActivityLiveTimelineMarkerKind.MobKill or ActivityLiveTimelineMarkerKind.Party ? "" : value.SourceActorId ?? value.SourceName,
                candidate.Kind == ActivityLiveTimelineMarkerKind.Loot ? LootSourceKey(value) : "",
                candidate.Kind == ActivityLiveTimelineMarkerKind.Fame ? ActivityClassification.GetFameCategory(value) : ActivityFameCategory.Unknown);
            if (!critical && recent.TryGetValue(key, out var index) &&
                value.CapturedAtUtc - groups[index][0].Event.CapturedAtUtc <= TimeSpan.FromSeconds(groupingSeconds))
                groups[index].Add(candidate);
            else
            {
                if (!critical) recent[key] = groups.Count;
                groups.Add([candidate]);
            }
        }
        var result = groups.Select(group => MakeMarker(group, contribution)).ToArray();
        truncated = result.Length > MaximumMarkers;
        // If an extreme burst exceeds the display bound, outcomes take priority over earnings.
        return result.OrderByDescending(x => x.Kind is ActivityLiveTimelineMarkerKind.Death or ActivityLiveTimelineMarkerKind.PlayerKill or ActivityLiveTimelineMarkerKind.Knockdown)
            .ThenByDescending(x => x.CapturedAtUtc).Take(MaximumMarkers).OrderBy(x => x.CapturedAtUtc).ThenBy(x => x.Id).ToArray();
    }

    private static ActivityLiveTimelineMarker MakeMarker(List<(ActivityEvent Event, ActivityLiveTimelineMarkerKind Kind)> group, Func<ActivityEvent, ActivitySummary> contribution)
    {
        var first = group[0].Event;
        var kind = group[0].Kind;
        var events = group.Select(x => x.Event).ToArray();
        if (kind == ActivityLiveTimelineMarkerKind.Party) return PartyMarker(events);
        var summary = events.Aggregate(new ActivitySummary(), (sum, value) => ActivityProjection.Add(sum, contribution(value)));
        // Kills and deaths stay individual markers, so one event decides the label.
        var nonLethal = kind is ActivityLiveTimelineMarkerKind.PlayerKill or ActivityLiveTimelineMarkerKind.Death
            && ActivityDatabaseFunctions.JsonLong(first.DetailsJson, "$.Lethal") == 0;
        var label = kind switch
        {
            ActivityLiveTimelineMarkerKind.MobKill => AppText.Get("chart.marker.mobs"),
            ActivityLiveTimelineMarkerKind.PlayerKill => nonLethal ? AppText.Get("chart.marker.pvpKillNonLethal") : AppText.Get("chart.marker.pvpKill"),
            ActivityLiveTimelineMarkerKind.Death => nonLethal ? AppText.Get("chart.marker.deathNonLethal") : AppText.Get("chart.marker.death"),
            ActivityLiveTimelineMarkerKind.Knockdown => AppText.Get("chart.marker.knockdown"),
            ActivityLiveTimelineMarkerKind.Loot => AppText.Get("chart.marker.loot"),
            ActivityLiveTimelineMarkerKind.Fame => FameLabel(ActivityClassification.GetFameCategory(first)),
            ActivityLiveTimelineMarkerKind.Gathering => AppText.Get("chart.marker.harvested"),
            ActivityLiveTimelineMarkerKind.Fishing => AppText.Get("chart.marker.caught"),
            ActivityLiveTimelineMarkerKind.Trashed => AppText.Get("chart.marker.trashed"),
            _ => AppText.Get("chart.marker.silver")
        };
        var amount = kind switch
        {
            ActivityLiveTimelineMarkerKind.MobKill => summary.MobKills,
            ActivityLiveTimelineMarkerKind.PlayerKill => summary.PlayerKills,
            ActivityLiveTimelineMarkerKind.Death => summary.Deaths,
            ActivityLiveTimelineMarkerKind.Knockdown => summary.Knockdowns,
            ActivityLiveTimelineMarkerKind.Loot => summary.LootItems,
            ActivityLiveTimelineMarkerKind.Fame => summary.Fame,
            ActivityLiveTimelineMarkerKind.Gathering => summary.GatheringItems,
            ActivityLiveTimelineMarkerKind.Fishing => summary.FishingItems,
            ActivityLiveTimelineMarkerKind.Trashed => Trashed(summary),
            _ => summary.Silver
        };
        var unknown = kind == ActivityLiveTimelineMarkerKind.Silver && summary.UnknownSilverEvents > 0;
        var valueText = MarkerValue(amount, unknown);
        var lines = new List<string>();
        IReadOnlyList<ActivityTooltipEntry>? entries = null;
        var context = AppText.Texts.Place(first.LocationName);
        if (kind is ActivityLiveTimelineMarkerKind.Loot or ActivityLiveTimelineMarkerKind.Gathering or ActivityLiveTimelineMarkerKind.Fishing
            or ActivityLiveTimelineMarkerKind.Trashed)
        {
            entries = ItemEntries(events, kind, contribution);
            context = WithPlayer(context, first.SourceName);
            lines.Add(ItemTotal(entries));
        }
        else if (kind == ActivityLiveTimelineMarkerKind.MobKill)
            entries = MobEntries(events, contribution);
        else if (kind == ActivityLiveTimelineMarkerKind.Fame)
        {
            lines.Add(AppText.Get("chart.marker.fameAmount", ("amount", UiFormat.Whole(summary.Fame))));
            context = WithPlayer(context, first.SourceName);
        }
        else if (kind == ActivityLiveTimelineMarkerKind.Silver)
        {
            if (summary.SilverRaw > 0 || !unknown) lines.Add(AppText.Get("chart.marker.silverAmount", ("amount", UiFormat.Whole(summary.Silver))));
            if (unknown) lines.Add(AppText.Get("chart.marker.silverUnknown", ("count", summary.UnknownSilverEvents)));
            context = WithPlayer(context, first.SourceName);
        }
        else lines.Add($"{Actor(first.SourceName, first.SourceKind)} → {Actor(first.TargetName, first.TargetKind)}");
        var time = UiFormat.LocalTime(first.CapturedAtUtc);
        if (events.Length > 1 && events[^1].CapturedAtUtc > first.CapturedAtUtc)
            time += " – " + UiFormat.LocalTime(events[^1].CapturedAtUtc);
        var tooltipTitle = kind is ActivityLiveTimelineMarkerKind.Fame or ActivityLiveTimelineMarkerKind.Silver or ActivityLiveTimelineMarkerKind.PlayerKill ? label : $"{label} · {amount:N0}";
        var tooltip = new ActivityLiveTimelineTooltip(tooltipTitle, time, context, lines, entries);
        var detail = time + "\n" + context + "\n" + string.Join("\n", EntryLines(entries).Concat(lines));
        return new($"{kind}:{first.Id:N}", kind, first.CapturedAtUtc, label, detail,
            events.Select(x => x.Id).Distinct().Take(250).ToArray(), first.EncounterId, amount, unknown, valueText, tooltip, events[^1].CapturedAtUtc);
    }

    private static ActivityLiveTimelineMarker PartyMarker(ActivityEvent[] events)
    {
        var first = events[0];
        var joined = events.Where(x => x.Kind == ActivityEventKind.PartyJoined).Select(x => Actor(x.SourceName)).ToArray();
        var left = events.Where(x => x.Kind == ActivityEventKind.PartyLeft).Select(x => Actor(x.SourceName)).ToArray();
        var lines = new List<string>();
        if (joined.Length > 0) lines.Add(AppText.Get("chart.marker.joined", ("names", Names(joined))));
        if (left.Length > 0) lines.Add(AppText.Get("chart.marker.left", ("names", Names(left))));
        if (ActivityPartyDetails.Parse(events[^1].DetailsJson) is { PartySize: > 0 } details)
            lines.Add(details.PartySize == 1 ? AppText.Get("chart.marker.nowSolo") : AppText.Get("chart.marker.partySize", ("count", details.PartySize)));
        var title = joined.Length > 0 && left.Length > 0 ? AppText.Get("chart.marker.partyChanged")
            : joined.Length > 0 ? AppText.Get("chart.marker.playersJoined", ("count", joined.Length))
            : AppText.Get("chart.marker.playersLeft", ("count", left.Length));
        var place = AppText.Texts.Place(first.LocationName);
        var time = UiFormat.LocalTime(first.CapturedAtUtc);
        if (events[^1].CapturedAtUtc > first.CapturedAtUtc)
            time += " – " + UiFormat.LocalTime(events[^1].CapturedAtUtc);
        var tooltip = new ActivityLiveTimelineTooltip(title, time, place, lines);
        return new($"{ActivityLiveTimelineMarkerKind.Party}:{first.Id:N}", ActivityLiveTimelineMarkerKind.Party, first.CapturedAtUtc,
            AppText.Get("chart.marker.partyChanged"), time + "\n" + place + "\n" + string.Join("\n", lines),
            events.Select(x => x.Id).Distinct().Take(250).ToArray(), null, joined.Length, false, PartyValue(joined.Length, left.Length),
            tooltip, events[^1].CapturedAtUtc, left.Length);

        static string Names(string[] names) => names.Length <= 5 ? AppText.Texts.List(names)
            : AppText.Get("chart.marker.moreNames", ("names", AppText.Texts.List(names.Take(5))), ("count", names.Length - 5));
    }

    private static string PartyValue(double joined, double left) => string.Join(" ", new[]
    {
        joined > 0 ? "+" + joined.ToString("N0", CultureInfo.CurrentCulture) : null,
        left > 0 ? "−" + left.ToString("N0", CultureInfo.CurrentCulture) : null
    }.Where(x => x is not null));

    // Display grouping adapts to the chart's width, independently of event/encounter accounting.
    // Anchor each group at its first marker so a continuous stream cannot chain into one large badge.
    internal static IReadOnlyList<ActivityLiveTimelineMarker> GroupMarkers(IReadOnlyList<ActivityLiveTimelineMarker> markers,
        IReadOnlyList<ActivityLiveTimelineGap> gaps, double groupingSeconds)
    {
        var groups = new List<List<ActivityLiveTimelineMarker>>();
        var recent = new Dictionary<(ActivityLiveTimelineMarkerKind Kind, string Label, string Context), int>();
        foreach (var marker in markers.OrderBy(value => value.CapturedAtUtc).ThenBy(value => value.Id))
        {
            var critical = marker.Kind is ActivityLiveTimelineMarkerKind.PlayerKill or ActivityLiveTimelineMarkerKind.Death or ActivityLiveTimelineMarkerKind.Knockdown;
            var key = (marker.Kind, marker.Label, marker.Tooltip?.ContextText ?? "");
            if (!critical && recent.TryGetValue(key, out var index) &&
                (marker.CapturedAtUtc - groups[index][0].CapturedAtUtc).TotalSeconds <= groupingSeconds &&
                !gaps.Any(gap => gap.StartedAtUtc < (marker.EndedAtUtc ?? marker.CapturedAtUtc) &&
                    gap.EndedAtUtc > groups[index][0].CapturedAtUtc))
                groups[index].Add(marker);
            else
            {
                if (!critical) recent[key] = groups.Count;
                groups.Add([marker]);
            }
        }
        return groups.Select(group => group.Count == 1 ? group[0] : CombineMarkers(group)).ToArray();
    }

    private static ActivityLiveTimelineMarker CombineMarkers(IReadOnlyList<ActivityLiveTimelineMarker> group)
    {
        var first = group[0];
        var party = first.Kind == ActivityLiveTimelineMarkerKind.Party;
        var end = group.Max(marker => marker.EndedAtUtc ?? marker.CapturedAtUtc);
        var amount = group.Sum(marker => marker.Amount);
        var secondary = group.Sum(marker => marker.SecondaryAmount);
        var unknown = group.Any(marker => marker.HasUnknownAmount);
        var time = UiFormat.LocalTime(first.CapturedAtUtc);
        if (end > first.CapturedAtUtc) time += " – " + UiFormat.LocalTime(end);
        var title = first.Label + " · " + (party ? PartyValue(amount, secondary) : amount.ToString("N0", CultureInfo.CurrentCulture) + (unknown ? " + ?" : ""));
        // Items and mobs add up across the markers; other kinds list each marker's range and total.
        var entries = group.All(marker => marker.Tooltip?.Entries is not null)
            ? MergeEntries(group.SelectMany(marker => marker.Tooltip!.Entries!)) : null;
        List<string> lines;
        if (entries is not null)
            lines = first.Kind == ActivityLiveTimelineMarkerKind.MobKill ? [] : [ItemTotal(entries)];
        else
        {
            lines = group.Take(4).Select(marker =>
                (marker.Tooltip?.TimeText ?? UiFormat.LocalTime(marker.CapturedAtUtc)) +
                " · " + (party ? marker.ValueText : marker.Amount.ToString("N0", CultureInfo.CurrentCulture) + (marker.HasUnknownAmount ? " + ?" : ""))).ToList();
            if (group.Count > 4) lines.Add(AppText.Get("chart.moreGroups", ("count", group.Count - 4)));
        }
        var tooltip = new ActivityLiveTimelineTooltip(title, time, first.Tooltip?.ContextText ?? "", lines, entries);
        return first with
        {
            Amount = amount,
            SecondaryAmount = secondary,
            HasUnknownAmount = unknown,
            ValueText = party ? PartyValue(amount, secondary) : MarkerValue(amount, unknown),
            EndedAtUtc = end,
            EventIds = group.SelectMany(marker => marker.EventIds).Distinct().ToArray(),
            EncounterId = group.All(marker => marker.EncounterId == first.EncounterId) ? first.EncounterId : null,
            Detail = time + "\n" + tooltip.ContextText + "\n" + string.Join("\n", EntryLines(entries).Concat(lines)),
            Tooltip = tooltip
        };
    }

    // Each item and quality once, with the amount and EMV this marker's scope counts.
    private static ActivityTooltipEntry[] ItemEntries(IEnumerable<ActivityEvent> events, ActivityLiveTimelineMarkerKind kind,
        Func<ActivityEvent, ActivitySummary> contribution) => Sorted(events
        .GroupBy(x => (Item: x.ItemUniqueName ?? x.ItemName, x.Quality))
        .Select(group =>
        {
            var first = group.First();
            var amounts = group.Select(x => (Event: x, Amount: contribution(x))).ToArray();
            return new ActivityTooltipEntry(ActivityTooltipIcon.Item, first.ItemUniqueName ?? "",
                first.Quality is >= 1 and <= 5 ? first.Quality.Value : 1, GameNames.Current.Item(first.ItemUniqueName, DisplayName(first.ItemName, first.ItemUniqueName, AppText.Get("activity.names.unknownItem"))),
                amounts.Sum(x => kind switch
                {
                    ActivityLiveTimelineMarkerKind.Loot => x.Amount.LootItems,
                    ActivityLiveTimelineMarkerKind.Gathering => x.Amount.GatheringItems,
                    ActivityLiveTimelineMarkerKind.Trashed => Trashed(x.Amount),
                    _ => x.Amount.FishingItems
                }),
                amounts.Sum(x => kind switch
                {
                    ActivityLiveTimelineMarkerKind.Loot => x.Amount.LootValue,
                    ActivityLiveTimelineMarkerKind.Gathering => x.Amount.GatheringValue,
                    ActivityLiveTimelineMarkerKind.Trashed => x.Amount.TrashedLootValue + x.Amount.TrashedResourceValue,
                    _ => x.Amount.FishingValue
                }),
                amounts.Sum(x => kind switch
                {
                    ActivityLiveTimelineMarkerKind.Loot => x.Amount.MissingPriceItems,
                    ActivityLiveTimelineMarkerKind.Trashed => x.Event.EstimatedUnitValue is null ? Trashed(x.Amount) : 0,
                    _ => x.Amount.MissingResourcePriceItems
                }));
        }));

    // Items the character trashed, taken off the loot and gathering EMVs.
    private static long Trashed(ActivitySummary value) => value.TrashedLootItems + value.TrashedResourceItems;

    // Mobs that share a name (the tiers of one mob) share a row, with the most common one's portrait.
    private static ActivityTooltipEntry[] MobEntries(IEnumerable<ActivityEvent> events, Func<ActivityEvent, ActivitySummary> contribution) =>
        Sorted(events.GroupBy(x => DisplayName(x.TargetName, x.MobUniqueName, AppText.Get("activity.names.unknownMob")))
            .Select(group => new ActivityTooltipEntry(ActivityTooltipIcon.Mob,
                group.GroupBy(x => string.IsNullOrWhiteSpace(x.MobUniqueName) ? x.TargetName : x.MobUniqueName)
                    .OrderByDescending(x => x.Count()).First().Key, 1, GameNames.Current.Mob(group.Key),
                group.Sum(x => (long)contribution(x).MobKills))));

    private static ActivityTooltipEntry[] MergeEntries(IEnumerable<ActivityTooltipEntry> entries) => Sorted(entries
        .GroupBy(x => x.Icon == ActivityTooltipIcon.Mob ? (x.Icon, "", 1, x.Name) : (x.Icon, x.UniqueName, x.Quality, x.Name))
        .Select(group => group.First() with
        {
            Count = group.Sum(x => x.Count),
            Value = group.Sum(x => x.Value),
            Unpriced = group.Sum(x => x.Unpriced)
        }));

    // Most valuable first, then most common: items by EMV, mobs by kills.
    private static ActivityTooltipEntry[] Sorted(IEnumerable<ActivityTooltipEntry> entries) => entries.Where(x => x.Count > 0)
        .OrderByDescending(x => x.Value).ThenByDescending(x => x.Count).ThenBy(x => x.Name, StringComparer.CurrentCulture).ToArray();

    private static string ItemTotal(IReadOnlyCollection<ActivityTooltipEntry> entries)
    {
        var count = entries.Sum(x => x.Count);
        var unpriced = entries.Sum(x => x.Unpriced);
        var value = entries.Sum(x => x.Value);
        if (unpriced >= count && value == 0) return AppText.Get("chart.marker.emvUnavailable");
        return unpriced > 0 ? AppText.Get("chart.marker.emvUnpriced", ("value", UiFormat.Compact(value)), ("count", unpriced))
            : AppText.Get("chart.marker.emv", ("value", UiFormat.Compact(value)));
    }

    private static IEnumerable<string> EntryLines(IReadOnlyList<ActivityTooltipEntry>? entries) =>
        (entries ?? []).Take(4).Select(x => $"{x.Name} × {x.Count:N0}");

    private static string MarkerValue(double amount, bool unknown) =>
        unknown && amount == 0 ? "?" : UiFormat.Compact(amount) + (unknown ? " ?" : "");

    private static string FameLabel(ActivityFameCategory category) => category switch
    {
        ActivityFameCategory.Pve => AppText.Get("chart.marker.combatFame"),
        ActivityFameCategory.Pvp => AppText.Get("chart.marker.pvpFame"),
        ActivityFameCategory.Gathering => AppText.Get("chart.marker.gatheringFame"),
        ActivityFameCategory.Fishing => AppText.Get("chart.marker.fishingFame"),
        _ => AppText.Get("chart.marker.fame")
    };

    internal static IReadOnlyList<ActivityLiveTimelineGap> Gaps(ActivitySession session, DateTime fromUtc, DateTime toUtc,
        IReadOnlyCollection<ActivityEvent> captureGaps)
    {
        ActivityVisit[] visits;
        try { visits = JsonSerializer.Deserialize<ActivityVisit[]>(session.VisitsJson) ?? []; }
        catch (JsonException) { return []; }
        var ordered = visits.OrderBy(x => x.StartedAtUtc).ToArray();
        var gaps = new List<ActivityLiveTimelineGap>();
        if (session.StartedAtUtc > fromUtc)
            gaps.Add(new(fromUtc, session.StartedAtUtc < toUtc ? session.StartedAtUtc : toUtc, "Before session"));
        for (var i = 0; i < ordered.Length; i++)
        {
            if (ordered[i].EndedAtUtc is not { } ended) continue;
            var resumed = i + 1 < ordered.Length ? ordered[i + 1].StartedAtUtc :
                session.State == ActivityState.Open && session.ObservationStartedAtUtc is null ? toUtc : ended;
            if (resumed > ended && resumed > fromUtc && ended < toUtc)
            {
                var capturePaused = captureGaps.Any(x => !x.IsRetracted && Math.Abs((x.CapturedAtUtc - ended).TotalSeconds) < 0.001);
                gaps.Add(new(ended < fromUtc ? fromUtc : ended, resumed > toUtc ? toUtc : resumed,
                    capturePaused ? "Capture paused" : "Outside the session"));
            }
        }
        return gaps;
    }

    private static string Actor(string name, ActivityActorKind kind = ActivityActorKind.Player) =>
        string.IsNullOrWhiteSpace(name) || IsTechnicalName(name) || name == "Unknown" ? UiText.Unknown
            : kind == ActivityActorKind.Mob ? GameNames.Current.Mob(name) : name;

    private static string DisplayName(string name, string? uniqueName, string fallback) =>
        string.IsNullOrWhiteSpace(name) || IsTechnicalName(name) || string.Equals(name, uniqueName, StringComparison.Ordinal) ? fallback : name;

    private static bool IsTechnicalName(string name) => Guid.TryParse(name, out _) || name.StartsWith('@') ||
        name.StartsWith("MOB_", StringComparison.OrdinalIgnoreCase) ||
        (name.Length > 2 && name[0] == 'T' && char.IsDigit(name[1]) && name[2] == '_') ||
        (name.Contains('_') && name.All(character => !char.IsLetter(character) || char.IsUpper(character)));

    private static string WithPlayer(string location, string player) => string.IsNullOrWhiteSpace(player) || IsTechnicalName(player) ? location :
        string.IsNullOrWhiteSpace(location) ? player : location + " · " + player;

    private static string LootSourceKey(ActivityEvent value)
    {
        try
        {
            using var detail = JsonDocument.Parse(value.DetailsJson);
            if ((detail.RootElement.TryGetProperty("SourceObjectId", out var source) ||
                detail.RootElement.TryGetProperty("ObjectId", out source)) && source.TryGetInt64(out var objectId) && objectId > 0)
                return $"{value.CaptureGeneration}:{value.MapEpoch}:{objectId}";
        }
        catch (JsonException) { }
        // Without a source identity, preserve individual observations instead of grouping separate chests.
        return value.Id.ToString("N");
    }
}
