using AFMDataClient.Core.Localization;
using AlbionDataAvalonia.Activity.Models;
using AlbionDataAvalonia.DB;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.Sqlite;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;

namespace AlbionDataAvalonia.Activity;

public sealed partial class ActivityPersistence
{
    private async Task<ActivityLiveTimelineSnapshot> GetLiveTimelineCoreAsync(ActivityQuery query,
        DateTime endUtc, ActivitySession? liveSession, ActivityEncounter? liveEncounter, CancellationToken cancellationToken,
        double windowSeconds = ActivityLiveTimeline.WindowSeconds)
    {
        if (query.ToUtc is { } selectedTo && selectedTo < endUtc) endUtc = selectedTo;
        endUtc = ActivityLiveTimeline.WindowEnd(endUtc);
        var id = query.SessionId;
        var scope = query.Scope;
        var categories = query.ShowCategories;
        if (!HasQueryContext(query)) return ActivityLiveTimeline.Empty(id, scope, endUtc) with { Categories = categories };
        if (!string.IsNullOrWhiteSpace(query.CharacterId)) query = query with { CharacterName = null };
        var pendingRead = CapturePendingRead();
        var accepted = pendingRead.Accepted;
        var deleted = pendingRead.Deleted;
        if (id is { } deletedId && deleted.Contains(deletedId)) return ActivityLiveTimeline.Empty(id, scope, endUtc) with { Categories = categories };
        windowSeconds = Math.Max(1, windowSeconds);
        var fromUtc = new DateTime(Math.Max(DateTime.MinValue.Ticks,
            endUtc.Ticks - (long)(windowSeconds * TimeSpan.TicksPerSecond)), DateTimeKind.Utc);
        windowSeconds = Math.Max(1, (endUtc - fromUtc).TotalSeconds);
        var sampleSeconds = Math.Max(1, Math.Ceiling(windowSeconds / 600));
        // Buckets sit on a fixed clock grid. Anchoring them to the moving window start would
        // regroup the same hits on every refresh and reshape longer windows each second.
        var sampleTicks = (long)sampleSeconds * TimeSpan.TicksPerSecond;
        var gridFromUtc = new DateTime(fromUtc.Ticks - fromUtc.Ticks % sampleTicks, DateTimeKind.Utc);
        var sampleCount = Math.Min(601, (int)Math.Ceiling((endUtc - gridFromUtc).TotalSeconds / sampleSeconds));
        var selectedFromUtc = query.FromUtc is { } selectedFrom && selectedFrom > fromUtc ? selectedFrom : fromUtc;
        // The first bucket starts before the window and still holds all of its events.
        var sampleFromUtc = selectedFromUtc > fromUtc ? selectedFromUtc : gridFromUtc;
        query = query with { FromUtc = selectedFromUtc, ToUtc = endUtc };
        await using var context = contextFactory();
        var connection = (SqliteConnection)context.Database.GetDbConnection();
        await connection.OpenAsync(cancellationToken);
        // Deferred read transactions keep all aggregates and replacement baselines on the same
        // WAL snapshot without reserving the writer lock.
        await using var transaction = connection.BeginTransaction(deferred: true);
        await context.Database.UseTransactionAsync(transaction, cancellationToken);
        var headers = (await FilterSessionOwners(context, query).Where(x => !deleted.Contains(x.Id) &&
                x.StartedAtUtc < endUtc && (x.ClosedAtUtc == null || x.ClosedAtUtc >= selectedFromUtc) &&
                !context.ActivityEvents.Any(e => e.SessionId == x.Id && e.Kind == ActivityEventKind.LegacyGatheringAggregate))
            .ToArrayAsync(cancellationToken)).ToDictionary(x => x.Id);
        foreach (var pendingHeader in accepted.OfType<SessionCommand>().Select(x => x.Value).Where(x => MatchesOwner(x, query) && !deleted.Contains(x.Id) &&
                     x.StartedAtUtc < endUtc && (x.ClosedAtUtc is null || x.ClosedAtUtc >= selectedFromUtc)))
            if (!headers.TryGetValue(pendingHeader.Id, out var previousHeader) || pendingHeader.Revision > previousHeader.Revision) headers[pendingHeader.Id] = pendingHeader;
        if (liveSession is not null && MatchesOwner(liveSession, query) && !deleted.Contains(liveSession.Id) &&
            (!headers.TryGetValue(liveSession.Id, out var savedHeader) || liveSession.Revision >= savedHeader.Revision)) headers[liveSession.Id] = liveSession;
        var headerIds = headers.Keys.ToArray();
        var playRuns = await PlayRunsAsync(context, query, pendingRead, liveSession, cancellationToken);

        // Read only the identities touched by the bounded pending queue. In particular, health
        // history stays aggregated in SQL rather than materializing every party hit.
        var (before, canonical) = await CanonicalPendingAsync(context, pendingRead, cancellationToken);

        // Category evidence is read before filtered aggregates, then adjusted by accepted mutations.
        // A pending first hit or retraction changes the category of every event in that encounter.
        var recentEncounterIds = await FilterEventOwners(context, query).Where(x =>
                x.EncounterId != null && !x.IsRetracted && x.CapturedAtUtc >= selectedFromUtc && x.CapturedAtUtc < endUtc &&
                (x.SessionId == null || !deleted.Contains(x.SessionId.Value)))
            .Select(x => x.EncounterId!.Value).Distinct().ToArrayAsync(cancellationToken);
        var proofIds = recentEncounterIds.Concat(canonical.Values.Where(InWindow).Where(x => x.EncounterId != null)
            .Select(x => x.EncounterId!.Value)).Distinct().ToArray();
        var pveContribution = ActivityProjection.CountExpression(scope, nameof(ActivitySummary.PveEvents));
        var pvpContribution = ActivityProjection.CountExpression(scope, nameof(ActivitySummary.PvpEvents));
        var combatExpression = ActivityClassification.CombatExpression(scope);
        var proofs = await FilterEventOwners(context, query).Where(x => x.EncounterId != null && proofIds.Contains(x.EncounterId.Value))
            .GroupBy(x => x.EncounterId!.Value).Select(g => new
            {
                Id = g.Key,
                Pve = g.AsQueryable().Select(pveContribution).Sum(),
                Pvp = g.AsQueryable().Select(pvpContribution).Sum(),
                Combat = g.AsQueryable().Where(combatExpression).LongCount()
            }).ToArrayAsync(cancellationToken);
        var proofCounts = proofs.ToDictionary(x => x.Id, x => (x.Pve, x.Pvp, x.Combat));
        foreach (var value in canonical.Values)
        {
            if (before.TryGetValue(value.Id, out var old)) AddProof(old, -1);
            AddProof(value, 1);
        }
        var pveIds = proofCounts.Where(x => x.Value.Pve > 0).Select(x => x.Key).ToArray();
        var pvpIds = proofCounts.Where(x => x.Value.Pvp > 0).Select(x => x.Key).ToArray();
        var visibleEncounterIds = proofCounts.Where(x => x.Value.Combat > 0 &&
            (categories == ActivityCategories.All || (categories & ActivityCategories.Combat) != 0 ||
                (categories & ActivityCategories.Pve) != 0 && x.Value.Pve > 0 ||
                (categories & ActivityCategories.Pvp) != 0 && x.Value.Pvp > 0 ||
                (categories & ActivityCategories.Other) != 0 && x.Value.Pve == 0 && x.Value.Pvp == 0))
            .Select(x => x.Key).ToArray();
        var categoryExpression = ActivityClassification.CategoryExpression(categories, pveIds, pvpIds);
        var matchesCategory = ActivityClassification.CategoryMatcher(categories, pveIds, pvpIds);
        var filtered = FilterEvents(context, query with { ShowCategories = ActivityCategories.All }).Where(categoryExpression)
            .Where(x => x.SessionId == null || !deleted.Contains(x.SessionId.Value));
        var sampleEvents = FilterEvents(context, query with { FromUtc = sampleFromUtc, ShowCategories = ActivityCategories.All }).Where(categoryExpression)
            .Where(x => x.SessionId == null || !deleted.Contains(x.SessionId.Value))
            .Where(x => x.Kind == ActivityEventKind.Damage || x.Kind == ActivityEventKind.Healing ||
                x.Kind == ActivityEventKind.Gathered || x.Kind == ActivityEventKind.FishingReward || x.Kind == ActivityEventKind.Fame);
        var dealt = ActivityProjection.ChartExpression(scope, query.ActorKey, ActivityChartMetric.DamageDealt);
        var received = ActivityProjection.ChartExpression(scope, query.ActorKey, ActivityChartMetric.DamageReceived);
        var healed = ActivityProjection.ChartExpression(scope, query.ActorKey, ActivityChartMetric.HealingDone);
        var healingReceived = ActivityProjection.ChartExpression(scope, query.ActorKey, ActivityChartMetric.HealingReceived);
        var gathering = ActivityProjection.ChartExpression(scope, query.ActorKey, ActivityChartMetric.GatheringItems);
        var fishing = ActivityProjection.ChartExpression(scope, query.ActorKey, ActivityChartMetric.FishingItems);
        var pveFame = ActivityProjection.ChartExpression(scope, query.ActorKey, ActivityChartMetric.PveFame);
        var pvpFame = ActivityProjection.ChartExpression(scope, query.ActorKey, ActivityChartMetric.PvpFame);
        var gatheringFame = ActivityProjection.ChartExpression(scope, query.ActorKey, ActivityChartMetric.GatheringFame);
        var fishingFame = ActivityProjection.ChartExpression(scope, query.ActorKey, ActivityChartMetric.FishingFame);
        var unknownFame = ActivityProjection.ChartExpression(scope, query.ActorKey, ActivityChartMetric.UnclassifiedFame);
        var pendingContribution = ActivityProjection.ContributionFor(scope, query.ActorKey);
        var firstSecond = gridFromUtc.Hour * 3600 + gridFromUtc.Minute * 60 + gridFromUtc.Second;
        var firstDate = gridFromUtc.Date;
        // Only whole calendar days use julianday, where midnight differences are exact. Calendar
        // second fields preserve bucket boundaries, including multi-day history and UTC midnight.
        var sampleRows = await sampleEvents.GroupBy(x =>
                (int)(((ActivityDatabaseFunctions.JulianDay(x.CapturedAtUtc.Date) - ActivityDatabaseFunctions.JulianDay(firstDate)) * 86400 +
                    x.CapturedAtUtc.Hour * 3600 + x.CapturedAtUtc.Minute * 60 + x.CapturedAtUtc.Second - firstSecond) / sampleSeconds))
            .Select(g => new
            {
                Bucket = g.Key,
                DamageDealt = g.AsQueryable().Select(dealt).Sum(),
                DamageReceived = g.AsQueryable().Select(received).Sum(),
                HealingDone = g.AsQueryable().Select(healed).Sum(),
                HealingReceived = g.AsQueryable().Select(healingReceived).Sum(),
                Gathering = g.AsQueryable().Select(gathering).Sum(),
                Fishing = g.AsQueryable().Select(fishing).Sum(),
                PveFame = g.AsQueryable().Select(pveFame).Sum(),
                PvpFame = g.AsQueryable().Select(pvpFame).Sum(),
                GatheringFame = g.AsQueryable().Select(gatheringFame).Sum(),
                FishingFame = g.AsQueryable().Select(fishingFame).Sum(),
                UnknownFame = g.AsQueryable().Select(unknownFame).Sum()
            }).Take(sampleCount).ToArrayAsync(cancellationToken);
        var samples = Enumerable.Range(0, sampleCount).Select(i =>
            new ActivityLiveTimelineSample(gridFromUtc.AddSeconds(i * sampleSeconds), 0, 0, 0, 0)).ToArray();
        foreach (var row in sampleRows)
            if (row.Bucket >= 0 && row.Bucket < sampleCount)
            {
                var seconds = sampleSeconds;
                samples[row.Bucket] = new(gridFromUtc.AddSeconds(row.Bucket * sampleSeconds), row.DamageDealt / seconds,
                    row.DamageReceived / seconds, row.HealingDone / seconds, row.HealingReceived / seconds, row.Gathering / seconds, row.Fishing / seconds,
                    row.PveFame / seconds, row.PvpFame / seconds, row.GatheringFame / seconds, row.FishingFame / seconds, row.UnknownFame / seconds);
            }

        var markerQuery = filtered.Where(x =>
                x.Kind == ActivityEventKind.MobKilled || x.Kind == ActivityEventKind.PlayerKilled ||
                x.Kind == ActivityEventKind.Death || x.Kind == ActivityEventKind.Knockdown ||
                x.Kind == ActivityEventKind.Loot || x.Kind == ActivityEventKind.Fame || x.Kind == ActivityEventKind.Silver ||
                x.Kind == ActivityEventKind.Gathered || x.Kind == ActivityEventKind.FishingReward ||
                x.Kind == ActivityEventKind.PartyJoined || x.Kind == ActivityEventKind.PartyLeft || x.Kind == ActivityEventKind.Trashed)
            .OrderByDescending(x => x.Kind == ActivityEventKind.Death || x.Kind == ActivityEventKind.PlayerKilled || x.Kind == ActivityEventKind.Knockdown)
            .ThenByDescending(x => x.CapturedAtUtc).ThenByDescending(x => x.CaptureOrder).ThenBy(x => x.Id);
        // The result is already bounded. Offset pages would repeat the same sort for each 250 rows.
        var markerRows = await markerQuery.Take(ActivityLiveTimeline.MaximumMarkerRows + 1).ToArrayAsync(cancellationToken);
        var truncated = markerRows.Length > ActivityLiveTimeline.MaximumMarkerRows;
        var markerEvents = markerRows.Take(ActivityLiveTimeline.MaximumMarkerRows).ToDictionary(x => x.Id);
        var gapRows = await FilterEventOwners(context, query).Where(x =>
                x.Kind == ActivityEventKind.CaptureGap && !x.IsRetracted && x.CapturedAtUtc < endUtc)
            .OrderByDescending(x => x.CapturedAtUtc).Take(301).ToArrayAsync(cancellationToken);
        var gapEvents = gapRows.ToDictionary(x => x.Id);

        foreach (var value in canonical.Values)
        {
            if (before.TryGetValue(value.Id, out var old)) AddSample(old, -1);
            AddSample(value, 1);
            markerEvents.Remove(value.Id);
            if (InWindow(value) && !value.IsRetracted && ActivityClassification.IsTemporal(value.Kind) &&
                matchesCategory(value) && !ActivityLiveTimeline.IsCombat(value)) markerEvents[value.Id] = value;
            gapEvents.Remove(value.Id);
            if (MatchesOwner(value, query, playRuns) && value.Kind == ActivityEventKind.CaptureGap && !value.IsRetracted && value.CapturedAtUtc < endUtc)
                gapEvents[value.Id] = value;
        }

        var encounterQuery = context.ActivityEncounters.AsNoTracking().Where(x => headerIds.Contains(x.SessionId) && visibleEncounterIds.Contains(x.Id) &&
                x.StartedAtUtc < endUtc && x.LastCombatAtUtc >= fromUtc)
            .OrderBy(x => x.StartedAtUtc).ThenBy(x => x.Number);
        var encounterRows = await encounterQuery.Take(301).ToArrayAsync(cancellationToken);
        truncated |= encounterRows.Length > 300;
        var encounters = encounterRows.Take(300).ToDictionary(x => x.Id);
        // Headers from the tracker carry boundaries only; saved rows carry the journal's totals.
        var savedEncounters = new Dictionary<Guid, ActivityEncounter>(encounters);
        foreach (var pendingHeader in accepted.OfType<EncounterCommand>().Where(x => headerIds.Contains(x.Value.SessionId)))
            if (!encounters.TryGetValue(pendingHeader.Value.Id, out var old) || pendingHeader.Value.Revision > old.Revision)
                encounters[pendingHeader.Value.Id] = pendingHeader.Value;
        if (liveEncounter is not null && headerIds.Contains(liveEncounter.SessionId) && (!encounters.TryGetValue(liveEncounter.Id, out var saved) || liveEncounter.Revision >= saved.Revision))
            encounters[liveEncounter.Id] = liveEncounter;
        var markers = ActivityLiveTimeline.Markers(markerEvents.Values, scope, out var markersTruncated, windowSeconds, query.ActorKey);
        var observed = ActivityPeriodProjection.MergeIntervals(ActivityPeriodProjection.ObservationIntervals(headers.Values, liveSession), selectedFromUtc, endUtc);
        var gaps = new List<ActivityLiveTimelineGap>();
        var cursor = fromUtc;
        foreach (var interval in observed)
        {
            if (interval.StartedAtUtc > cursor) gaps.Add(new(cursor, interval.StartedAtUtc,
                cursor < selectedFromUtc ? "Before selected period" : gapEvents.Values.Any(x => Math.Abs((x.CapturedAtUtc - cursor).TotalSeconds) < 0.001) ? "Capture paused" : "No tracked activity"));
            cursor = interval.EndedAtUtc!.Value;
        }
        if (cursor < endUtc) gaps.Add(new(cursor, endUtc, "No tracked activity"));
        return new ActivityLiveTimelineSnapshot(id, scope, fromUtc, endUtc, samples, markers,
            encounters.Values.Where(x => visibleEncounterIds.Contains(x.Id) && x.StartedAtUtc < endUtc && x.LastCombatAtUtc >= selectedFromUtc)
                .OrderBy(x => x.StartedAtUtc).ThenBy(x => x.Number)
                .Select(x => new ActivityLiveTimelineEncounter(x.Id, x.Number, x.StartedAtUtc, x.LastCombatAtUtc, x.Kind, x.State, x.LocationName,
                    query.ActorKey is null ? ActivityProjection.GetSummary(savedEncounters.GetValueOrDefault(x.Id) ?? x, scope) : null)).ToArray(),
            gaps, headers.Values.Any(x => x.IsPartial), truncated || markersTruncated, categories)
        {
            HasContext = true,
            ContextKey = $"{query.PlaySessionId}{query.PlaySessionIds}:{id}:{query.EncounterId}:{scope}:{query.ActorKey}:{query.Server}:{query.CharacterId}:{query.CharacterName}:{categories}:{windowSeconds}",
            SampleSeconds = sampleSeconds
        };

        bool InWindow(ActivityEvent value) => MatchesOwner(value, query, playRuns) && value.CapturedAtUtc >= selectedFromUtc && value.CapturedAtUtc < endUtc &&
            (value.SessionId is null || !deleted.Contains(value.SessionId.Value));
        void AddSample(ActivityEvent value, int sign)
        {
            // Pending adjustments use the same span as the sample query, including the leading bucket.
            if (!MatchesOwner(value, query, playRuns) || value.CapturedAtUtc < sampleFromUtc || value.CapturedAtUtc >= endUtc ||
                value.SessionId is { } sessionId && deleted.Contains(sessionId) ||
                !matchesCategory(value) || !ActivityClassification.IsTemporal(value.Kind)) return;
            var index = (int)((value.CapturedAtUtc.Ticks - gridFromUtc.Ticks) / TimeSpan.TicksPerSecond / sampleSeconds);
            if (index < 0 || index >= samples.Length) return;
            var contribution = pendingContribution(value);
            // An in-progress trailing bucket keeps the full divisor, so it rises smoothly instead of spiking.
            var seconds = sampleSeconds;
            var sample = samples[index];
            samples[index] = sample with
            {
                DamageDealt = sample.DamageDealt + sign * contribution.DamageDealt / seconds,
                DamageReceived = sample.DamageReceived + sign * contribution.DamageReceived / seconds,
                HealingDone = sample.HealingDone + sign * contribution.HealingDone / seconds,
                HealingReceived = sample.HealingReceived + sign * contribution.HealingReceived / seconds,
                GatheringQuantity = sample.GatheringQuantity + sign * contribution.GatheringItems / seconds,
                FishingQuantity = sample.FishingQuantity + sign * contribution.FishingItems / seconds,
                PveFame = sample.PveFame + sign * contribution.PveFame / seconds,
                PvpFame = sample.PvpFame + sign * contribution.PvpFame / seconds,
                GatheringFame = sample.GatheringFame + sign * contribution.GatheringFame / seconds,
                FishingFame = sample.FishingFame + sign * contribution.FishingFame / seconds,
                UnknownFame = sample.UnknownFame + sign * (contribution.UnknownFameAmount ?? 0) / seconds
            };
        }
        void AddProof(ActivityEvent value, int sign)
        {
            if (!MatchesOwner(value, query, playRuns) || value.EncounterId is not { } encounterId || !proofIds.Contains(encounterId)) return;
            var contribution = ActivityProjection.Contribution(value, scope);
            var previous = proofCounts.GetValueOrDefault(encounterId);
            proofCounts[encounterId] = (previous.Pve + sign * contribution.PveEvents, previous.Pvp + sign * contribution.PvpEvents,
                previous.Combat + (ActivityClassification.IsCombat(value, scope) ? sign : 0));
        }
    }

    private async Task<ActivitySession?> GetSessionCoreAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var context = contextFactory();
        return await context.ActivitySessions.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
    }
    private async Task<ActivityEncounter?> GetEncounterCoreAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var context = contextFactory();
        return await context.ActivityEncounters.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
    }
    private async Task<double> GetCombatDurationSecondsCoreAsync(ActivityQuery filter, CancellationToken cancellationToken = default)
    {
        await using var context = contextFactory();
        var combatEvents = FilterEvents(context, filter).Where(x => x.EncounterId != null &&
            (x.Kind == ActivityEventKind.Damage || x.Kind == ActivityEventKind.Healing));
        var participatingIds = combatEvents.Select(x => x.EncounterId!.Value).Distinct();
        var encounters = InPlaySessions(context, context.ActivityEncounters.AsNoTracking(), filter);
        if (filter.SessionId is { } sessionId) encounters = encounters.Where(x => x.SessionId == sessionId);
        if (filter.EncounterId is { } encounterId) encounters = encounters.Where(x => x.Id == encounterId);
        // Encounter boundaries are shared, but an encounter contributes time only when this scope participated.
        // First-to-last combat spans omit travel, downtime, and the seven-second closing delay.
        // Build participation once instead of rescanning a session's events for each encounter.
        return await encounters.Where(x => participatingIds.Contains(x.Id))
            .SumAsync(x => Math.Max(1, (ActivityDatabaseFunctions.JulianDay(x.LastCombatAtUtc) -
                ActivityDatabaseFunctions.JulianDay(x.StartedAtUtc)) * 86400), cancellationToken);
    }
    private async Task<ActivityPage<ActivityEncounter>> GetEncountersCoreAsync(Guid sessionId, int page = 0, CancellationToken cancellationToken = default)
    {
        await using var context = contextFactory();
        var rows = await context.ActivityEncounters.AsNoTracking().Where(x => x.SessionId == sessionId)
            .OrderBy(x => x.Number).Skip(Math.Max(0, page) * 100).Take(101).ToListAsync(cancellationToken);
        return new(rows.Take(100).ToArray(), rows.Count > 100);
    }

    // A play session, or several, lists the encounters of all their runs in the order they happened.
    private async Task<ActivityPage<ActivityEncounter>> GetPlaySessionEncountersCoreAsync(ActivityQuery owner, int page, CancellationToken cancellationToken)
    {
        await using var context = contextFactory();
        var rows = await InPlaySessions(context, context.ActivityEncounters.AsNoTracking(), owner)
            .OrderBy(x => x.StartedAtUtc).ThenBy(x => x.Number).Skip(Math.Max(0, page) * 100).Take(101).ToListAsync(cancellationToken);
        return new(rows.Take(100).ToArray(), rows.Count > 100);
    }
    private async Task<ActivityPage<ActivityEvent>> GetEventsCoreAsync(ActivityQuery filter, int page = 0, CancellationToken cancellationToken = default, int pageCount = 1)
    {
        await using var context = contextFactory();
        // Refresh the already-loaded prefix in one query. Repeating every OFFSET page
        // makes active history progressively more expensive as the user loads older rows.
        var count = (int)Math.Min(int.MaxValue - 1L, Math.Max(1L, pageCount) * 250);
        var offset = (int)Math.Min(int.MaxValue, Math.Max(0L, page) * 250);
        var rows = await FilterEvents(context, filter).OrderByDescending(x => x.CapturedAtUtc).ThenByDescending(x => x.CaptureOrder)
            .ThenBy(x => x.Id).Skip(offset).Take(count + 1).ToListAsync(cancellationToken);
        return new(rows.Take(count).ToArray(), rows.Count > count);
    }

    private static IQueryable<ActivityEvent> FilterEvents(LocalContext context, ActivityQuery filter)
    {
        var query = context.ActivityEvents.AsNoTracking().Where(x => !x.IsRetracted && x.Kind != ActivityEventKind.LegacyImportMarker);
        query = InPlaySessions(context, query, filter);
        if (filter.SessionId is { } session) query = query.Where(x => x.SessionId == session);
        if (filter.EncounterId is { } encounter) query = query.Where(x => x.EncounterId == encounter);
        if (filter.FromUtc is { } from) query = query.Where(x => x.CapturedAtUtc >= from);
        if (filter.ToUtc is { } to) query = query.Where(x => x.CapturedAtUtc < to);
        if (!string.IsNullOrWhiteSpace(filter.Server)) query = query.Where(x => x.Server == filter.Server);
        if (!string.IsNullOrWhiteSpace(filter.CharacterId)) query = query.Where(x => x.CharacterId == filter.CharacterId);
        if (!string.IsNullOrWhiteSpace(filter.CharacterName)) query = filter.MatchCharacterNameExactly
            ? query.Where(x => x.CharacterName == filter.CharacterName)
            : query.Where(x => x.CharacterName.Contains(filter.CharacterName));
        if (!string.IsNullOrWhiteSpace(filter.ActorKey))
            query = query.Where(x => x.SourceActorId == filter.ActorKey || x.TargetActorId == filter.ActorKey ||
                (x.Kind == ActivityEventKind.MobKilled && x.TargetActorId != null && context.ActivityEvents.Any(d =>
                    !d.IsRetracted && d.Kind == ActivityEventKind.Damage && d.SourceActorId == filter.ActorKey &&
                    d.TargetActorId == x.TargetActorId && d.SessionId == x.SessionId && d.CapturedAtUtc <= x.CapturedAtUtc)));
        if (!string.IsNullOrWhiteSpace(filter.Location)) query = query.Where(x => x.LocationName.Contains(filter.Location) || x.RawMapId.Contains(filter.Location));
        if (filter.Kind is { } kind) query = query.Where(x => x.Kind == kind);
        if (filter.MeterOnly)
            query = query.Where(x => x.EncounterId != null &&
                (x.Kind == ActivityEventKind.Damage || x.Kind == ActivityEventKind.Healing) &&
                (ActivityDatabaseFunctions.JsonLong(x.DetailsJson, "$.MeterSegment") ?? 0) >= 0);
        // Item lists show trashed items beside the pickups they came from; Kind = Loot leaves them out (the loot export).
        if (filter.LootOnly) query = query.Where(x => x.Kind == ActivityEventKind.Loot || x.Kind == ActivityEventKind.Trashed && x.LootSourceKind == "Loot");
        if (filter.ItemsOnly) query = query.Where(x => x.Kind == ActivityEventKind.Loot || x.Kind == ActivityEventKind.Gathered ||
            x.Kind == ActivityEventKind.FishingReward || x.Kind == ActivityEventKind.LegacyGatheringAggregate || x.Kind == ActivityEventKind.Trashed);
        if (filter.ItemsOnly && filter.ItemSources != ActivityItemSources.All)
        {
            var sources = filter.ItemSources;
            var loot = (sources & ActivityItemSources.Loot) != 0;
            var gathering = (sources & ActivityItemSources.Gathering) != 0;
            var fishing = (sources & ActivityItemSources.Fishing) != 0;
            var mixed = (sources & ActivityItemSources.LegacyMixed) != 0;
            query = query.Where(x => loot && (x.Kind == ActivityEventKind.Loot || x.Kind == ActivityEventKind.Trashed && x.LootSourceKind == "Loot") ||
                gathering && (x.Kind == ActivityEventKind.Gathered || x.Kind == ActivityEventKind.Trashed && x.LootSourceKind == "Gathered" ||
                    x.Kind == ActivityEventKind.LegacyGatheringAggregate &&
                    ActivityDatabaseFunctions.JsonLong(x.DetailsJson, "$.Method") == (long)ActivityResourceMethod.Gathering) ||
                fishing && (x.Kind == ActivityEventKind.FishingReward || x.Kind == ActivityEventKind.Trashed && x.LootSourceKind == "FishingReward" ||
                    x.Kind == ActivityEventKind.LegacyGatheringAggregate &&
                    ActivityDatabaseFunctions.JsonLong(x.DetailsJson, "$.Method") == (long)ActivityResourceMethod.Fishing) ||
                mixed && x.Kind == ActivityEventKind.LegacyGatheringAggregate &&
                    (ActivityDatabaseFunctions.JsonLong(x.DetailsJson, "$.Method") == 0 || ActivityDatabaseFunctions.JsonLong(x.DetailsJson, "$.Method") == (long)ActivityResourceMethod.Mixed));
        }
        if (filter.SessionKind is { } sessionKind)
            query = query.Where(x => x.SessionId != null && context.ActivitySessions.Any(s => s.Id == x.SessionId && s.Kind == sessionKind));
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            // Names are saved in English, so a search in the player's language also looks for the items and mobs it names.
            var items = GameNames.Current.FindItems(filter.Search);
            var mobs = GameNames.Current.FindMobs(filter.Search);
            query = query.Where(x => x.SourceName.Contains(filter.Search) || x.TargetName.Contains(filter.Search) ||
                x.ItemName.Contains(filter.Search) || (x.ItemUniqueName != null && x.ItemUniqueName.Contains(filter.Search)) ||
                x.ItemUniqueName != null && EF.Parameter(items).Contains(x.ItemUniqueName) ||
                x.TargetKind == ActivityActorKind.Mob && EF.Parameter(mobs).Contains(x.TargetName) ||
                x.SourceKind == ActivityActorKind.Mob && EF.Parameter(mobs).Contains(x.SourceName) ||
                x.LootSourceKind == "Mob" && EF.Parameter(mobs).Contains(x.LootSourceName) ||
                x.LootSourceName.Contains(filter.Search) || x.SourceGuild.Contains(filter.Search) || x.SourceAlliance.Contains(filter.Search) ||
                x.TargetGuild.Contains(filter.Search) || x.TargetAlliance.Contains(filter.Search));
        }
        // Location, gaps and party changes are context for every scope.
        if (filter.Scope == ActivityScope.Personal)
            query = query.Where(x => x.SourceRelationship == ActorRelationship.Self || x.TargetRelationship == ActorRelationship.Self ||
                (x.Kind == ActivityEventKind.MobKilled && x.ParticipatedSelf) || x.Kind == ActivityEventKind.Location || x.Kind == ActivityEventKind.CaptureGap ||
                x.Kind == ActivityEventKind.PartyJoined || x.Kind == ActivityEventKind.PartyLeft);
        else if (filter.Scope == ActivityScope.Party)
            query = query.Where(x => x.SourceRelationship == ActorRelationship.Self || x.SourceRelationship == ActorRelationship.Party ||
                x.TargetRelationship == ActorRelationship.Self || x.TargetRelationship == ActorRelationship.Party ||
                (x.Kind == ActivityEventKind.MobKilled && (x.ParticipatedSelf || x.ParticipatedParty)) ||
                x.Kind == ActivityEventKind.Location || x.Kind == ActivityEventKind.CaptureGap);
        return ActivityClassification.FilterCategories(query, context.ActivityEvents.AsNoTracking(), filter);
    }

    private async Task<ActivitySummary> GetSummaryCoreAsync(ActivityQuery filter, CancellationToken cancellationToken = default)
    {
        await using var context = contextFactory();
        return await FilterEvents(context, filter).Select(ActivityProjection.ContributionExpression(filter.Scope, filter.ActorKey))
            .GroupBy(_ => 1).Select(g => new ActivitySummary
            {
                TagVersion = ActivityClassification.TagVersion,
                GatheringEvents = g.Sum(x => x.GatheringEvents),
                PveEvents = g.Sum(x => x.PveEvents),
                PvpEvents = g.Sum(x => x.PvpEvents),
                GatheringItems = g.Sum(x => x.GatheringItems),
                FishingItems = g.Sum(x => x.FishingItems),
                UnclassifiedResourceItems = g.Sum(x => x.UnclassifiedResourceItems),
                GatheringValue = g.Sum(x => x.GatheringValue),
                FishingValue = g.Sum(x => x.FishingValue),
                UnclassifiedResourceValue = g.Sum(x => x.UnclassifiedResourceValue),
                MissingResourcePriceItems = g.Sum(x => x.MissingResourcePriceItems),
                LegacyAggregateEvents = g.Sum(x => x.LegacyAggregateEvents),
                DamageDealt = g.Sum(x => x.DamageDealt),
                DamageReceived = g.Sum(x => x.DamageReceived),
                HealingDone = g.Sum(x => x.HealingDone),
                HealingReceived = g.Sum(x => x.HealingReceived),
                Fame = g.Sum(x => x.Fame),
                PveFame = g.Sum(x => x.PveFame),
                GatheringFame = g.Sum(x => x.GatheringFame),
                FishingFame = g.Sum(x => x.FishingFame),
                PvpFame = g.Sum(x => x.PvpFame),
                UnknownFameAmount = g.Sum(x => x.UnknownFameAmount) ?? 0,
                SilverRaw = g.Sum(x => x.SilverRaw),
                UnknownSilverEvents = g.Sum(x => x.UnknownSilverEvents),
                LootValue = g.Sum(x => x.LootValue),
                LootItems = g.Sum(x => x.LootItems),
                MissingPriceItems = g.Sum(x => x.MissingPriceItems),
                TrashedLootItems = g.Sum(x => x.TrashedLootItems),
                TrashedLootValue = g.Sum(x => x.TrashedLootValue),
                TrashedResourceItems = g.Sum(x => x.TrashedResourceItems),
                TrashedResourceValue = g.Sum(x => x.TrashedResourceValue),
                MobKills = g.Sum(x => x.MobKills),
                PlayerKills = g.Sum(x => x.PlayerKills),
                Deaths = g.Sum(x => x.Deaths),
                Knockdowns = g.Sum(x => x.Knockdowns),
                NonLethalPlayerKills = g.Sum(x => x.NonLethalPlayerKills),
                NonLethalDeaths = g.Sum(x => x.NonLethalDeaths)
            }).SingleOrDefaultAsync(cancellationToken) ?? new();
    }

    private async Task<IReadOnlyList<ActivityActorTotal>> GetPlayersCoreAsync(ActivityQuery filter, CancellationToken cancellationToken,
        ActivityFightClock? partyClock = null)
    {
        // Rows are already per player, so the personal view still lists each party member's own totals.
        if (filter.Scope == ActivityScope.Personal) filter = filter with { Scope = ActivityScope.Party };
        await using var context = contextFactory();
        var query = FilterEvents(context, filter).Where(x => x.Kind == ActivityEventKind.Damage || x.Kind == ActivityEventKind.Healing);
        var party = filter.Scope != ActivityScope.Personal;
        var all = filter.Scope == ActivityScope.AllObserved;
        // A target (mobs of one name) keeps the damage dealt to it and taken from it; healing has no target to keep.
        var target = string.IsNullOrWhiteSpace(filter.CombatTarget) ? null : filter.CombatTarget;
        var dealt = target is null ? query : query.Where(x => x.Kind == ActivityEventKind.Damage &&
            x.TargetKind == ActivityActorKind.Mob && x.TargetName == target);
        var taken = target is null ? query : query.Where(x => x.Kind == ActivityEventKind.Damage &&
            x.SourceKind == ActivityActorKind.Mob && x.SourceName == target);
        var source = await dealt.Where(x => x.SourceActorId != null && x.SourceKind == ActivityActorKind.Player &&
                (all || x.SourceRelationship == ActorRelationship.Self || (party && x.SourceRelationship == ActorRelationship.Party)))
            .GroupBy(x => new { x.SourceActorId, x.SourceName, x.SourceRelationship })
            .Select(g => new
            {
                ActorId = g.Key.SourceActorId!,
                Name = g.Key.SourceName,
                Relationship = g.Key.SourceRelationship,
                // Damage a player does to themselves (health-cost spells) is not damage dealt.
                DamageDealt = g.Sum(x => x.Kind == ActivityEventKind.Damage && x.SourceActorId != x.TargetActorId ? x.Amount : 0),
                DamageReceived = 0d,
                HealingDone = g.Sum(x => x.Kind == ActivityEventKind.Healing ? x.Amount : 0),
                HealingReceived = 0d,
                // Saved on a heal only when part of it had no room (see ActivityTrackerService.Overheal).
                Overheal = g.Sum(x => x.Kind == ActivityEventKind.Healing ? ActivityDatabaseFunctions.JsonLong(x.DetailsJson, "$.Overhealed") ?? 0 : 0)
            })
            .OrderByDescending(x => x.DamageDealt + x.HealingDone).Take(250).ToListAsync(cancellationToken);
        var targets = await taken.Where(x => x.TargetActorId != null && x.TargetKind == ActivityActorKind.Player &&
                (all || x.TargetRelationship == ActorRelationship.Self || (party && x.TargetRelationship == ActorRelationship.Party)))
            .GroupBy(x => new { x.TargetActorId, x.TargetName, x.TargetRelationship })
            .Select(g => new
            {
                ActorId = g.Key.TargetActorId!,
                Name = g.Key.TargetName,
                Relationship = g.Key.TargetRelationship,
                DamageDealt = 0d,
                DamageReceived = g.Sum(x => x.Kind == ActivityEventKind.Damage ? x.Amount : 0),
                HealingDone = 0d,
                HealingReceived = g.Sum(x => x.Kind == ActivityEventKind.Healing ? x.Amount : 0),
                Overheal = 0L
            })
            .OrderByDescending(x => x.DamageReceived + x.HealingReceived).Take(250).ToListAsync(cancellationToken);
        var totals = source.Concat(targets).GroupBy(x => new { x.ActorId, x.Name, x.Relationship })
            .Select(g => new ActivityActorTotal(g.Key.ActorId, g.Key.Name, g.Key.Relationship,
                g.Sum(x => x.DamageDealt), g.Sum(x => x.DamageReceived), g.Sum(x => x.HealingDone), g.Sum(x => x.HealingReceived),
                Overheal: g.Sum(x => x.Overheal)))
            .OrderByDescending(x => x.DamageDealt + x.HealingDone).Take(250).ToList();
        var fightSeconds = await GetFightSecondsCoreAsync(dealt, taken, all, partyClock, cancellationToken);
        for (var i = 0; i < totals.Count; i++)
            if (fightSeconds.TryGetValue(totals[i].ActorId, out var seconds)) totals[i] = totals[i] with { FightSeconds = seconds };
        if (target is not null || filter.MeterOnly) return totals;
        // Earnings use the same evidence rules as the session totals.
        var earnings = await FilterEvents(context, filter).Where(x => x.SourceActorId != null && x.SourceKind == ActivityActorKind.Player &&
                (all || x.SourceRelationship == ActorRelationship.Self || (party && x.SourceRelationship == ActorRelationship.Party)) &&
                (x.Kind == ActivityEventKind.Fame || x.Kind == ActivityEventKind.Silver || x.Kind == ActivityEventKind.Loot ||
                    x.Kind == ActivityEventKind.Gathered || x.Kind == ActivityEventKind.FishingReward || x.Kind == ActivityEventKind.Trashed))
            .GroupBy(x => new { x.SourceActorId, x.SourceName, x.SourceRelationship })
            .Select(g => new
            {
                ActorId = g.Key.SourceActorId!,
                Name = g.Key.SourceName,
                Relationship = g.Key.SourceRelationship,
                // Shown fame leaves out Quick Learn's bonus, as in ActivityProjection.
                Fame = g.Sum(x => x.Kind == ActivityEventKind.Fame && x.Evidence != ActivityEvidence.Supplemental
                    ? x.Amount - (ActivityDatabaseFunctions.JsonLong(x.DetailsJson, "$.UsesEnhancedAward") == 1
                        ? (ActivityDatabaseFunctions.JsonLong(x.DetailsJson, "$.RawFixedPointComponents.12") ?? 0) / 10000d : 0) : 0),
                SilverRaw = g.Sum(x => x.Kind == ActivityEventKind.Silver && x.Evidence == ActivityEvidence.Confirmed && x.HasKnownNetSilver ? x.SilverRaw : 0),
                LootItems = g.Sum(x => x.Kind == ActivityEventKind.Loot && x.Evidence == ActivityEvidence.Confirmed ? x.Quantity : 0),
                // Trashed items come off the values they were counted in, as in the session totals.
                LootValue = g.Sum(x => x.Kind == ActivityEventKind.Loot && x.Evidence == ActivityEvidence.Confirmed && x.EstimatedUnitValue != null
                    ? x.EstimatedUnitValue.Value * x.Quantity
                    : x.Kind == ActivityEventKind.Trashed && x.LootSourceKind == "Loot" && x.EstimatedUnitValue != null ? -(x.EstimatedUnitValue.Value * x.Quantity) : 0),
                GatheredItems = g.Sum(x => (x.Kind == ActivityEventKind.Gathered || x.Kind == ActivityEventKind.FishingReward) &&
                    x.Evidence == ActivityEvidence.Confirmed ? x.Quantity : 0),
                GatheredValue = g.Sum(x => (x.Kind == ActivityEventKind.Gathered || x.Kind == ActivityEventKind.FishingReward) &&
                    x.Evidence == ActivityEvidence.Confirmed && x.EstimatedUnitValue != null ? x.EstimatedUnitValue.Value * x.Quantity
                    : x.Kind == ActivityEventKind.Trashed && (x.LootSourceKind == "Gathered" || x.LootSourceKind == "FishingReward") && x.EstimatedUnitValue != null
                        ? -(x.EstimatedUnitValue.Value * x.Quantity) : 0)
            }).Take(250).ToListAsync(cancellationToken);
        var deaths = await FilterEvents(context, filter).Where(x => x.Kind == ActivityEventKind.Death && x.Evidence == ActivityEvidence.Confirmed &&
                x.TargetActorId != null && x.TargetKind == ActivityActorKind.Player &&
                (all || x.TargetRelationship == ActorRelationship.Self || (party && x.TargetRelationship == ActorRelationship.Party)))
            .GroupBy(x => new { x.TargetActorId, x.TargetName, x.TargetRelationship })
            .Select(g => new
            {
                ActorId = g.Key.TargetActorId!,
                Name = g.Key.TargetName,
                Relationship = g.Key.TargetRelationship,
                Count = g.LongCount(),
                NonLethal = g.LongCount(x => ActivityDatabaseFunctions.JsonLong(x.DetailsJson, "$.Lethal") == 0)
            })
            .Take(250).ToListAsync(cancellationToken);
        foreach (var value in earnings)
            Merge(value.ActorId, value.Name, value.Relationship, total => total with
            {
                Fame = total.Fame + value.Fame,
                SilverRaw = total.SilverRaw + value.SilverRaw,
                LootItems = total.LootItems + value.LootItems,
                LootValue = total.LootValue + value.LootValue,
                GatheredItems = total.GatheredItems + value.GatheredItems,
                GatheredValue = total.GatheredValue + value.GatheredValue
            });
        foreach (var value in deaths)
            Merge(value.ActorId, value.Name, value.Relationship, total => total with
            { Deaths = total.Deaths + value.Count, NonLethalDeaths = total.NonLethalDeaths + value.NonLethal });
        // You and party members stay listed without combat, e.g. a member who only looted or
        // joined. Membership comes from any recorded event, independent of the totals scope.
        var membershipFilter = filter with { Scope = ActivityScope.AllObserved, ShowCategories = ActivityCategories.All, ActorKey = null };
        var memberEvents = FilterEvents(context, membershipFilter);
        var memberSources = memberEvents.Where(x => x.SourceActorId != null && x.SourceKind == ActivityActorKind.Player &&
                (x.SourceRelationship == ActorRelationship.Self || x.SourceRelationship == ActorRelationship.Party))
            .Select(x => new { ActorId = x.SourceActorId!, Name = x.SourceName, Relationship = x.SourceRelationship });
        var memberTargets = memberEvents.Where(x => x.TargetActorId != null && x.TargetKind == ActivityActorKind.Player &&
                (x.TargetRelationship == ActorRelationship.Self || x.TargetRelationship == ActorRelationship.Party))
            .Select(x => new { ActorId = x.TargetActorId!, Name = x.TargetName, Relationship = x.TargetRelationship });
        var members = await memberSources.Union(memberTargets).Take(250).ToListAsync(cancellationToken);
        // Pickups resolved by name may use another actor key; one row per name is enough.
        var listed = totals.Select(x => x.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var member in members.Where(x => !string.IsNullOrWhiteSpace(x.Name) && x.Name != "Unknown" && !Guid.TryParse(x.Name, out _))
                     .OrderBy(x => x.Relationship).ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase))
            if (listed.Add(member.Name) && totals.Count < 250)
                totals.Add(new ActivityActorTotal(member.ActorId, member.Name, member.Relationship, 0, 0, 0, 0));
        return totals;

        // A pickup resolved by name may use another actor key than the same player's combat rows.
        void Merge(string actorId, string name, ActorRelationship relationship, Func<ActivityActorTotal, ActivityActorTotal> add)
        {
            var index = totals.FindIndex(x => x.ActorId == actorId);
            if (index < 0) index = totals.FindIndex(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
            if (index >= 0) totals[index] = add(totals[index]);
            else if (totals.Count < 250) totals.Add(add(new ActivityActorTotal(actorId, name, relationship, 0, 0, 0, 0)));
        }
    }

    // Each player's fight time (see ActivityFightClock) from the seconds they hit, healed or were hit in a fight.
    // One row per player and second keeps the read small even for a long boss fight.
    private static async Task<Dictionary<string, double>> GetFightSecondsCoreAsync(IQueryable<ActivityEvent> dealt,
        IQueryable<ActivityEvent> taken, bool all, ActivityFightClock? partyClock, CancellationToken cancellationToken)
    {
        var meter = partyClock is not null;
        var acted = dealt.Where(x => x.EncounterId != null && x.SourceActorId != null && x.SourceKind == ActivityActorKind.Player &&
                (all || x.SourceRelationship == ActorRelationship.Self || x.SourceRelationship == ActorRelationship.Party))
            .Select(x => new
            {
                ActorId = x.SourceActorId!,
                Second = ActivityDatabaseFunctions.UnixSecond(x.CapturedAtUtc.ToString().Substring(0, 19)),
                Segment = meter ? ActivityDatabaseFunctions.JsonLong(x.DetailsJson, "$.MeterSegment") ?? 0 : 0
            });
        var hit = taken.Where(x => x.EncounterId != null && x.Kind == ActivityEventKind.Damage && x.TargetActorId != null &&
                x.TargetKind == ActivityActorKind.Player &&
                (all || x.TargetRelationship == ActorRelationship.Self || x.TargetRelationship == ActorRelationship.Party))
            .Select(x => new
            {
                ActorId = x.TargetActorId!,
                Second = ActivityDatabaseFunctions.UnixSecond(x.CapturedAtUtc.ToString().Substring(0, 19)),
                Segment = meter ? ActivityDatabaseFunctions.JsonLong(x.DetailsJson, "$.MeterSegment") ?? 0 : 0
            });
        var rows = await acted.Union(hit).ToListAsync(cancellationToken);
        var clocks = new Dictionary<string, ActivityFightClock>();
        foreach (var row in rows.OrderBy(x => x.Second).ThenBy(x => x.Segment))
        {
            if (!clocks.TryGetValue(row.ActorId, out var clock)) clocks[row.ActorId] = clock = new ActivityFightClock();
            clock.Add(row.Second, row.Segment);
            partyClock?.Add(row.Second, row.Segment);
        }
        return clocks.ToDictionary(x => x.Key, x => x.Value.Seconds);
    }

    // One player's damage dealt, healing done and damage taken by spell, with the biggest hit and the best 5 and
    // 10 seconds of each. It counts the same hits as that player's row in GetPlayersCoreAsync and is read only when
    // a player's breakdown is opened.
    private async Task<ActivityPlayerDetail> GetPlayerDetailCoreAsync(ActivityQuery filter, string actorId, CancellationToken cancellationToken = default)
    {
        // As in the players table: a party member's row holds all their hits, also in the personal view.
        if (filter.Scope == ActivityScope.Personal) filter = filter with { Scope = ActivityScope.Party };
        await using var context = contextFactory();
        var query = FilterEvents(context, filter with { ActorKey = null });
        var target = string.IsNullOrWhiteSpace(filter.CombatTarget) ? null : filter.CombatTarget;
        var dealt = query.Where(x => x.Kind == ActivityEventKind.Damage && x.SourceActorId == actorId && x.SourceActorId != x.TargetActorId);
        var taken = query.Where(x => x.Kind == ActivityEventKind.Damage && x.TargetActorId == actorId);
        if (target is not null)
        {
            dealt = dealt.Where(x => x.TargetKind == ActivityActorKind.Mob && x.TargetName == target);
            taken = taken.Where(x => x.SourceKind == ActivityActorKind.Mob && x.SourceName == target);
        }
        // Healing has no target to keep, as in the players table.
        var healed = query.Where(x => x.Kind == ActivityEventKind.Healing && x.SourceActorId == actorId);
        var healing = target is null ? await Side(healed, true) : ActivityCombatDetail.Empty;
        if (healing.Spells.Count > 0)
            healing = healing with { Overheal = await healed.SumAsync(x => ActivityDatabaseFunctions.JsonLong(x.DetailsJson, "$.Overhealed") ?? 0, cancellationToken) };
        return new ActivityPlayerDetail(await Side(dealt, true), healing, await Side(taken, false));

        // otherIsTarget: the biggest hit names who it hit (damage dealt, healing) or who it came from (damage taken).
        async Task<ActivityCombatDetail> Side(IQueryable<ActivityEvent> events, bool otherIsTarget)
        {
            var spells = await events.GroupBy(x => ActivityDatabaseFunctions.JsonLong(x.DetailsJson, "$.SpellIndex"))
                .Select(g => new { Spell = g.Key, Amount = g.Sum(x => x.Amount), Hits = g.LongCount(), Biggest = g.Max(x => x.Amount) })
                .ToListAsync(cancellationToken);
            if (spells.Count == 0) return ActivityCombatDetail.Empty;
            var biggest = await events.OrderByDescending(x => x.Amount).Select(x => new
            {
                x.Amount,
                Spell = ActivityDatabaseFunctions.JsonLong(x.DetailsJson, "$.SpellIndex"),
                Other = otherIsTarget ? x.TargetName : x.SourceName,
                OtherKind = otherIsTarget ? x.TargetKind : x.SourceKind
            }).FirstAsync(cancellationToken);
            // One row per second keeps the read small; the peaks follow the live meter's rule.
            var seconds = await events.GroupBy(x => new
            {
                Second = ActivityDatabaseFunctions.UnixSecond(x.CapturedAtUtc.ToString().Substring(0, 19)),
                Segment = filter.MeterOnly ? ActivityDatabaseFunctions.JsonLong(x.DetailsJson, "$.MeterSegment") ?? 0 : 0
            }).Select(g => new { g.Key.Second, g.Key.Segment, Amount = g.Sum(x => x.Amount) }).ToListAsync(cancellationToken);
            var peak = new ActivityPeakWindow();
            foreach (var second in seconds.OrderBy(x => x.Second).ThenBy(x => x.Segment))
                peak.Add(second.Second, second.Amount, second.Segment);
            // Hits without a spell number, or with none above zero, are auto attacks.
            return new ActivityCombatDetail(
                spells.GroupBy(x => SpellNumber(x.Spell)).Select(g => new ActivitySpellTotal(g.Key, g.Sum(x => x.Amount), g.Sum(x => x.Hits), g.Max(x => x.Biggest))).ToArray(),
                biggest.Amount, SpellNumber(biggest.Spell), biggest.Other, peak.Peak5, peak.Peak10,
                BiggestOtherIsMob: biggest.OtherKind == ActivityActorKind.Mob);
        }

        static int SpellNumber(long? spell) => spell is > 0 and <= int.MaxValue ? (int)spell.Value : 0;
    }

    // The mobs your party hit most, for the damage meter's target choice.
    private async Task<IReadOnlyList<ActivityCombatTarget>> GetCombatTargetsCoreAsync(ActivityQuery filter, CancellationToken cancellationToken = default)
    {
        await using var context = contextFactory();
        var rows = await FilterEvents(context, filter with { Scope = ActivityScope.Party, CombatTarget = null })
            .Where(x => x.Kind == ActivityEventKind.Damage && x.TargetKind == ActivityActorKind.Mob && x.TargetName != "" &&
                (x.SourceRelationship == ActorRelationship.Self || x.SourceRelationship == ActorRelationship.Party))
            .GroupBy(x => x.TargetName)
            .Select(g => new { Name = g.Key, Damage = g.Sum(x => x.Amount) })
            .OrderByDescending(x => x.Damage).Take(20).ToListAsync(cancellationToken);
        return rows.Select(x => new ActivityCombatTarget(x.Name, x.Damage)).ToArray();
    }

    private async Task<IReadOnlyList<ActivityEvent>> GetPartyEventsCoreAsync(ActivityQuery filter, CancellationToken cancellationToken = default)
    {
        await using var context = contextFactory();
        var events = context.ActivityEvents.AsNoTracking().Where(x => !x.IsRetracted &&
            (x.Kind == ActivityEventKind.PartyJoined || x.Kind == ActivityEventKind.PartyLeft));
        events = InPlaySessions(context, events, filter);
        if (filter.SessionId is { } sessionId) events = events.Where(x => x.SessionId == sessionId);
        return await events.OrderBy(x => x.CapturedAtUtc).ThenBy(x => x.CaptureOrder).Take(5000).ToArrayAsync(cancellationToken);
    }

    private async Task<IReadOnlyDictionary<Guid, IReadOnlyList<string>>> GetSessionPartyMembersCoreAsync(Guid?[] sessionIds, CancellationToken cancellationToken = default)
    {
        await using var context = contextFactory();
        var events = context.ActivityEvents.AsNoTracking().Where(x => !x.IsRetracted && sessionIds.Contains(x.SessionId));
        var sources = events.Where(x => x.SourceKind == ActivityActorKind.Player && x.SourceRelationship == ActorRelationship.Party && x.SourceName != "")
            .Select(x => new { x.SessionId, Name = x.SourceName });
        var targets = events.Where(x => x.TargetKind == ActivityActorKind.Player && x.TargetRelationship == ActorRelationship.Party && x.TargetName != "")
            .Select(x => new { x.SessionId, Name = x.TargetName });
        var rows = await sources.Union(targets).ToListAsync(cancellationToken);
        // Unresolved actors are stored as "Unknown" or their GUID; neither identifies a member.
        return rows.Where(x => x.SessionId is not null && !string.IsNullOrWhiteSpace(x.Name) && x.Name != "Unknown" && !Guid.TryParse(x.Name, out _))
            .GroupBy(x => x.SessionId!.Value)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<string>)g.Select(x => x.Name.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToArray());
    }

    private async Task<IReadOnlyList<ActivityResourceTotal>> GetResourceTotalsCoreAsync(ActivityQuery filter, CancellationToken cancellationToken = default)
    {
        await using var context = contextFactory();
        var connection = (SqliteConnection)context.Database.GetDbConnection();
        await connection.OpenAsync(cancellationToken);
        await using var transaction = connection.BeginTransaction(deferred: true);
        await context.Database.UseTransactionAsync(transaction, cancellationToken);
        var query = FilterEvents(context, filter).Where(ActivityClassification.GatheringExpression(filter.Scope, filter.ActorKey));
        var contribution = ActivityProjection.CountExpression(filter.Scope, nameof(ActivitySummary.ResourceValue), filter.ActorKey);
        // Names group only items without an id: imported history can save one resource as both "Pine Logs" and
        // "Pine Logs [4.0]", and both belong on one row.
        var grouped = query.GroupBy(x => new
        {
            x.ItemId,
            x.Quality,
            x.ItemUniqueName,
            FallbackName = x.ItemId == null && (x.ItemUniqueName == null || x.ItemUniqueName == "") ? x.ItemName : "",
            Source = x.Kind == ActivityEventKind.Gathered ? ActivityResourceMethod.Gathering : x.Kind == ActivityEventKind.FishingReward ? ActivityResourceMethod.Fishing :
                    (ActivityResourceMethod)(ActivityDatabaseFunctions.JsonLong(x.DetailsJson, "$.Method") ?? 0)
        })
            .Select(g => new
            {
                g.Key.ItemId,
                g.Key.Quality,
                g.Key.ItemUniqueName,
                ItemName = g.Max(x => x.ItemName),
                g.Key.Source,
                Quantity = g.Sum(x => x.Quantity),
                KnownValue = g.AsQueryable().Select(contribution).Sum(),
                Missing = g.Sum(x => (x.Kind == ActivityEventKind.LegacyGatheringAggregate ? ActivityDatabaseFunctions.JsonLong(x.DetailsJson, "$.Legacy.RecordedTotalValue") == null : x.EstimatedUnitValue == null) ? x.Quantity : 0),
                FullJournalValue = g.Sum(x => x.EstimatedUnitValue != null && x.ItemUniqueName != null && x.ItemUniqueName.EndsWith("_FULL")
                    ? x.Quantity * (ActivityDatabaseFunctions.JsonLong(x.DetailsJson, "$.FullJournalUnitValue") ?? 0) : 0),
                EmptyJournalValue = g.Sum(x => x.EstimatedUnitValue != null && x.ItemUniqueName != null && x.ItemUniqueName.EndsWith("_FULL")
                    ? x.Quantity * (ActivityDatabaseFunctions.JsonLong(x.DetailsJson, "$.EmptyJournalUnitValue") ?? 0) : 0)
            })
            .OrderByDescending(x => x.KnownValue).ThenBy(x => x.ItemName).ThenBy(x => x.ItemId).ThenBy(x => x.Quality).ThenBy(x => x.Source);
        // Only one row per resource variant is materialized, not individual pickups.
        var rows = await grouped.ToArrayAsync(cancellationToken);
        var totals = rows.Select(x => new ActivityResourceTotal(x.ItemId, x.Quality, x.ItemUniqueName, x.ItemName,
            x.Source, x.Quantity, x.KnownValue, x.Missing, x.FullJournalValue, x.EmptyJournalValue)).ToArray();
        var trashed = await TrashedResourcesAsync(FilterEvents(context, filter), filter.Scope, filter.ActorKey, cancellationToken);
        return trashed.Length == 0 ? totals : MergeTrashedResources(totals, trashed).OrderByDescending(x => x.KnownValue)
            .ThenBy(x => x.Name).ThenBy(x => x.ItemId).ThenBy(x => x.Quality).ThenBy(x => x.Source).ToArray();
    }

    // Trashed resources by item and method, as negative values to merge into the resource totals.
    private static async Task<ActivityResourceTotal[]> TrashedResourcesAsync(IQueryable<ActivityEvent> events, ActivityScope scope, string? actorKey,
        CancellationToken cancellationToken)
    {
        var counted = ActivityProjection.CountExpression(scope, nameof(ActivitySummary.TrashedResourceItems), actorKey);
        var isCounted = Expression.Lambda<Func<ActivityEvent, bool>>(Expression.GreaterThan(counted.Body, Expression.Constant(0L)), counted.Parameters);
        var rows = await events.Where(isCounted)
            .GroupBy(x => new { x.ItemId, x.Quality, x.ItemUniqueName, x.LootSourceKind })
            .Select(g => new
            {
                g.Key.ItemId,
                g.Key.Quality,
                g.Key.ItemUniqueName,
                g.Key.LootSourceKind,
                Name = g.Max(x => x.ItemName),
                Quantity = g.Sum(x => x.Quantity),
                Value = g.Sum(x => x.EstimatedUnitValue == null ? 0 : x.Quantity * x.EstimatedUnitValue.Value)
            }).ToArrayAsync(cancellationToken);
        return rows.Select(x => new ActivityResourceTotal(x.ItemId, x.Quality, x.ItemUniqueName, x.Name ?? "",
            x.LootSourceKind == nameof(ActivityEventKind.FishingReward) ? ActivityResourceMethod.Fishing : ActivityResourceMethod.Gathering,
            0, -x.Value, 0, TrashedQuantity: x.Quantity)).ToArray();
    }

    // A resource's trashed amount joins its gathered row; one trashed without a row in view keeps its own.
    // Rows without an item id can share a key, so the trashed amount joins the first of them.
    internal static IEnumerable<ActivityResourceTotal> MergeTrashedResources(IEnumerable<ActivityResourceTotal> totals,
        IEnumerable<ActivityResourceTotal> trashed)
    {
        var merged = totals.ToList();
        var rowIndex = new Dictionary<(int? ItemId, int? Quality, string? UniqueName, ActivityResourceMethod Source), int>();
        for (var index = 0; index < merged.Count; index++) rowIndex.TryAdd(ResourceTotalKey(merged[index]), index);
        foreach (var value in trashed)
        {
            var key = ResourceTotalKey(value);
            if (rowIndex.TryGetValue(key, out var index))
            {
                var row = merged[index];
                merged[index] = row with { KnownValue = row.KnownValue + value.KnownValue, TrashedQuantity = row.TrashedQuantity + value.TrashedQuantity };
            }
            else
            {
                rowIndex[key] = merged.Count;
                merged.Add(value);
            }
        }
        return merged;
    }

    internal static (int? ItemId, int? Quality, string? UniqueName, ActivityResourceMethod Source) ResourceTotalKey(ActivityResourceTotal value) =>
        (value.ItemId, value.Quality, value.UniqueName, value.Source);

    // Each item's loot with the scope's own pickups only, as the loot totals count them: items taken from you and
    // pickups still waiting for their quantity are left out, so the rows add up to the session's Loot EMV.
    private async Task<IReadOnlyList<ActivityLootTotal>> GetLootTotalsCoreAsync(ActivityQuery filter, CancellationToken cancellationToken = default)
    {
        await using var context = contextFactory();
        var counted = ActivityProjection.CountExpression(filter.Scope, nameof(ActivitySummary.LootItems), filter.ActorKey);
        var isCounted = Expression.Lambda<Func<ActivityEvent, bool>>(Expression.GreaterThan(counted.Body, Expression.Constant(0L)), counted.Parameters);
        var rows = await FilterEvents(context, filter with { LootOnly = true }).Where(isCounted)
            .GroupBy(x => new { x.ItemId, x.Quality, x.ItemUniqueName, x.ItemName })
            .Select(g => new
            {
                g.Key.ItemId,
                g.Key.Quality,
                g.Key.ItemUniqueName,
                g.Key.ItemName,
                Quantity = g.Sum(x => x.Quantity),
                KnownValue = g.Sum(x => x.EstimatedUnitValue != null ? x.EstimatedUnitValue.Value * x.Quantity : 0),
                Missing = g.Sum(x => x.EstimatedUnitValue == null ? x.Quantity : 0),
                Pickups = g.LongCount(),
                Priced = g.Sum(x => x.EstimatedUnitValue != null ? 1L : 0L),
                BlackMarket = g.Sum(x => x.EstimatedUnitValue != null && ActivityDatabaseFunctions.JsonLong(x.DetailsJson, "$.BlackMarketEmv") == 1 ? 1L : 0L),
                LastUtc = g.Max(x => x.CapturedAtUtc)
            })
            .OrderByDescending(x => x.KnownValue).ThenByDescending(x => x.Quantity).ThenBy(x => x.ItemName).ThenBy(x => x.Quality)
            .ToArrayAsync(cancellationToken);
        var totals = rows.Select(x => new ActivityLootTotal(x.ItemId, x.Quality, x.ItemUniqueName, x.ItemName, x.Quantity, x.KnownValue, x.Missing,
            x.Pickups, x.Priced, x.BlackMarket, x.LastUtc)).ToList();
        // Trashed loot stays on its item's row, taken off its EMV, so the rows still add up to Loot EMV.
        var trashedCount = ActivityProjection.CountExpression(filter.Scope, nameof(ActivitySummary.TrashedLootItems), filter.ActorKey);
        var isTrashed = Expression.Lambda<Func<ActivityEvent, bool>>(Expression.GreaterThan(trashedCount.Body, Expression.Constant(0L)), trashedCount.Parameters);
        var trashed = await FilterEvents(context, filter with { LootOnly = true }).Where(isTrashed)
            .GroupBy(x => new { x.ItemId, x.Quality, x.ItemUniqueName, x.ItemName })
            .Select(g => new
            {
                g.Key.ItemId,
                g.Key.Quality,
                g.Key.ItemUniqueName,
                g.Key.ItemName,
                Quantity = g.Sum(x => x.Quantity),
                Value = g.Sum(x => x.EstimatedUnitValue != null ? x.EstimatedUnitValue.Value * x.Quantity : 0),
                LastUtc = g.Max(x => x.CapturedAtUtc)
            }).ToArrayAsync(cancellationToken);
        if (trashed.Length == 0) return totals;
        foreach (var value in trashed)
        {
            var index = totals.FindIndex(x => x.ItemId == value.ItemId && x.Quality == value.Quality && x.UniqueName == value.ItemUniqueName);
            if (index < 0)
                totals.Add(new ActivityLootTotal(value.ItemId, value.Quality, value.ItemUniqueName, value.ItemName, 0, -value.Value, 0, 0, 1, 0,
                    value.LastUtc, value.Quantity, value.Value));
            else totals[index] = totals[index] with
            {
                KnownValue = totals[index].KnownValue - value.Value,
                TrashedQuantity = totals[index].TrashedQuantity + value.Quantity,
                TrashedValue = totals[index].TrashedValue + value.Value
            };
        }
        return totals.OrderByDescending(x => x.KnownValue).ThenByDescending(x => x.Quantity).ThenBy(x => x.Name).ThenBy(x => x.Quality).ToArray();
    }

    private async Task<ActivityLegacyImportInfo?> GetLegacyImportInfoCoreAsync(Guid sessionId, CancellationToken cancellationToken = default)
    {
        await using var context = contextFactory();
        var details = await context.ActivityEvents.AsNoTracking().Where(x => x.SessionId == sessionId && x.Kind == ActivityEventKind.LegacyGatheringAggregate)
            .OrderBy(x => x.CaptureOrder).Select(x => x.DetailsJson).FirstOrDefaultAsync(cancellationToken);
        try { return details is null ? null : System.Text.Json.JsonSerializer.Deserialize<ActivityResourceDetails>(details)?.Legacy; }
        catch (System.Text.Json.JsonException) { return null; }
    }

    private async Task<IReadOnlyList<ActivityMobTotal>> GetMobsCoreAsync(ActivityQuery filter, CancellationToken cancellationToken = default)
    {
        await using var context = contextFactory();
        var rows = await FilterEvents(context, filter).Where(x => x.Kind == ActivityEventKind.MobKilled)
            .GroupBy(x => new { Id = x.MobUniqueName ?? "Unknown", Name = x.TargetName })
            .Select(g => new { g.Key.Id, g.Key.Name, Kills = g.LongCount(), InferredKills = g.LongCount(x => x.Evidence == ActivityEvidence.Inferred) })
            .OrderByDescending(x => x.Kills).Take(250).ToListAsync(cancellationToken);
        return rows.Select(x => new ActivityMobTotal(x.Id, x.Name, x.Kills, x.InferredKills)).ToArray();
    }
}

public static class ActivityDatabaseFunctions
{
    public static double JulianDay(DateTime value) => throw new InvalidOperationException("This function is translated to SQLite julianday().");
    // SQLite stores UTC dates as yyyy-MM-dd HH:mm:ss[.fffffff]. Pass just the first 19 characters so
    // sub-millisecond fractions never round up, and use integer seconds to avoid floating-point drift at a 7s gap.
    public static long UnixSecond(string timestamp) => throw new InvalidOperationException("This function is translated to SQLite unixepoch().");
    public static long? JsonLong(string json, string path)
    {
        try
        {
            using var document = System.Text.Json.JsonDocument.Parse(json);
            var value = document.RootElement;
            foreach (var part in path.TrimStart('$', '.').Split('.'))
                if (value.ValueKind != System.Text.Json.JsonValueKind.Object || !value.TryGetProperty(part, out value)) return null;
            // Matches SQLite's json_extract, which returns 1 and 0 for true and false.
            return value.ValueKind switch
            {
                System.Text.Json.JsonValueKind.Number when value.TryGetInt64(out var number) => number,
                System.Text.Json.JsonValueKind.True => 1,
                System.Text.Json.JsonValueKind.False => 0,
                _ => null
            };
        }
        catch (System.Text.Json.JsonException) { return null; }
    }
}
