using AlbionDataAvalonia.Locations;
using System.Reflection;
using System.Text.Json;
using AlbionDataAvalonia;
using AlbionDataAvalonia.Activity;
using AlbionDataAvalonia.Activity.Models;
using AlbionDataAvalonia.DB;
using AlbionDataAvalonia.Legendary.Models;
using AlbionDataAvalonia.Network.Events;
using AlbionDataAvalonia.Network.Models;
using AlbionDataAvalonia.Network.Responses;
using AlbionDataAvalonia.State;

// Made-up sessions, trades and awakened items, so every screen has something to show.
static class Seed
{
    const string Server = "1", CharacterId = "0f8fad5b-d9cb-469f-a165-70867728950e", Me = "Thalindra";
    static readonly (string Id, string Name)[] Party = [("c1", "Brumwick"), ("c2", "Oskarion"), ("c3", "Velmira")];
    static readonly (string Unique, string Name, int Id, long Value)[] Loot =
        [("T6_RUNE", "Master's Rune", 1500, 420), ("T7_2H_BOW", "Grandmaster's Bow", 5200, 184_000), ("T8_POTION_HEAL", "Major Healing Potion", 900, 5_400), ("T5_HEAD_LEATHER_SET1", "Expert's Mercenary Hood", 3300, 21_800), ("T4_SOUL", "Adept's Soul", 1501, 260)];
    static readonly (string Unique, string Name)[] Mobs = [("T6_MOB_KEEPER_BEAR", "Bear Shaman"), ("T6_MOB_UNDEAD_ARCHER", "Undead Archer"), ("T7_MOB_HERETIC_THIEF", "Heretic Thief")];
    static long order = 1_000_000;

    public static object? Field(object target, string name)
    {
        for (var type = target.GetType(); type is not null; type = type.BaseType)
            if (type.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public) is { } field) return field.GetValue(target);
        throw new MissingFieldException(target.GetType().Name, name);
    }

    public static async Task StoredAsync()
    {
        await using var db = new LocalContext();
        if (db.Trades.Any()) return;
        var now = DateTime.UtcNow; var random = new Random(4);
        (string Item, int Location, double Price)[] goods = [("T7_2H_BOW", 3005, 184_000), ("T6_RUNE", 4002, 415), ("T8_POTION_HEAL", 1002, 5_380), ("T4_HIDE", 2004, 96), ("T5_BAG", 3003, 23_400), ("T6_CAPE", 3008, 41_000)];
        for (var i = 0; i < 26; i++)
        {
            var g = goods[i % goods.Length]; var order = i % 3 == 0;
            db.Trades.Add(new Trade { Id = Guid.NewGuid(), Type = order ? TradeType.Order : TradeType.Instant, LocationId = g.Location, RawLocationId = g.Location.ToString(), PlayerName = Me,
                Operation = i % 2 == 0 ? TradeOperation.Buy : TradeOperation.Sell, DateTime = now.AddMinutes(-37 * i), AlbionServerId = 1 + i % 3, Amount = 1 + random.Next(40), OrderAmount = order ? 60 : null,
                ItemId = g.Item, QualityLevel = (byte)(i % 6), UnitSilver = g.Price * (0.95 + random.NextDouble() * .1), HasPremium = i % 4 == 0 ? null : i % 4 != 1, SalesTaxesPercent = i % 2 == 0 ? 0 : 0.04 });
        }
        (string Unique, string Name)[] weapons = [("T8_2H_BOW", "Elder's Bow"), ("T7_MAIN_SPEAR", "Grandmaster's Spear"), ("T8_2H_ICEGAUNTLETS_HELL", "Elder's Icicle Staff")];
        for (var i = 0; i < 6; i++)
        {
            var w = weapons[i % 3];
            db.LegendaryItems.Add(new LegendaryItem { Id = Guid.NewGuid(), AlbionServerId = 1, ObjectId = 900 + i, SoulId = Guid.NewGuid(), SoulName = "Soul " + i, Era = 1, PvPFameGained = 1_200_000 * i, AttunementSpent = 340_000 + 9_000 * i,
                ItemIndex = 5200 + i, ItemUniqueName = w.Unique, ItemName = w.Name, CrafterName = i % 2 == 0 ? "Brumwick" : null, Quantity = 1, Quality = 1 + i % 5, HasItemDetails = true, HasLegendaryDetails = true,
                AttunedToPlayerName = i % 2 == 0 ? Me : "Oskarion", Attunement = 120_000, Strain = 12.4 + i, SeenByPlayerName = Me, FirstSeenAtUtc = now.AddDays(-9), LastSeenAtUtc = now.AddHours(-i * 5), LocationKind = LegendaryItemLocationKind.Bank,
                RawLocationId = "3005", LocationName = "Caerleon", Traits = [new() { Id = Guid.NewGuid(), Position = 0, TraitId = "TRAIT_ITEM_POWER", Value = .6 }, new() { Id = Guid.NewGuid(), Position = 1, TraitId = "TRAIT_ABILITY_DAMAGE", Value = .35 }] });
        }
        await db.SaveChangesAsync();
    }

    public static async Task ActivityAsync(object app, object mainViewModel)
    {
        var tracker = (ActivityTrackerService)Field(app, "_activityTracker")!; var store = (ActivityPersistence)Field(app, "_activityPersistence")!;
        var now = DateTime.UtcNow;
        var player = (PlayerState)Field(mainViewModel, "_playerState")!;
        player.AlbionServer = AlbionServers.Get(1); player.PlayerName = Me; player.LastPacketTime = now.AddMinutes(20);
        player.Location = AlbionLocations.Get("1213") ?? player.Location;

        var first = !new LocalContext().ActivityPlaySessions.Any();
        if (first)
        {
            History(store, now.AddHours(-5), "Wyre Forest", "1213", ActivitySessionKind.Roaming, 70, true);
            History(store, now.AddDays(-1).AddHours(-3), "Longmarch Hill", "2210", ActivitySessionKind.Dungeon, 45, false);
            await store.FlushAsync();
        }
        tracker.Observe(new JoinResponse(new() { [0] = 57L, [1] = new Guid(CharacterId).ToByteArray(), [2] = Me, [8] = "1213" }));
        if (tracker.CanStartSession) tracker.StartSession();
        tracker.Observe(new TakeSilverEvent(new() { [0] = 57L, [1] = 1000L, [2] = 500L, [3] = 330L * 10_000, [8] = 10_000L }));
        await Task.Delay(300);
        if (tracker.CurrentSessionId is { } run && tracker.CurrentPlaySessionId is { } play)
            await Live(store, tracker, run, play, now.AddMinutes(-28), now);
        await store.FlushAsync();
    }

    static ActivityEvent Base(Guid run, Guid? fight, DateTime at, ActivityEventKind kind, string map, string place, double x) => new()
    { Id = Guid.NewGuid(), SessionId = run, EncounterId = fight, Server = Server, CharacterId = CharacterId, CharacterName = Me, CapturedAtUtc = at, CaptureOrder = order++, Kind = kind, RawMapId = map, LocationName = place, MapKind = "OpenWorld",
      ParticipatedSelf = true, ParticipatedParty = true, PositionX = x, PositionY = 40 + x / 3, SourceActorId = CharacterId, SourceName = Me, SourceGuild = "Moonwake", SourceKind = ActivityActorKind.Player, SourceRelationship = ActorRelationship.Self };

    static List<ActivityEvent> Fill(Guid run, Guid[] fights, DateTime from, double minutes, string map, string place, int seed)
    {
        var random = new Random(seed); var list = new List<ActivityEvent>(); var step = minutes * 60 / (fights.Length * 40.0);
        for (var f = 0; f < fights.Length; f++)
            for (var i = 0; i < 40; i++)
            {
                var at = from.AddSeconds((f * 40 + i) * step); var fight = fights[f]; var mob = Mobs[(f + i / 14) % Mobs.Length]; var x = -60 + f * 30 + i;
                var target = new Func<ActivityEvent, ActivityEvent>(e => e with { TargetActorId = "mob:" + mob.Unique, TargetName = mob.Name, TargetKind = ActivityActorKind.Mob, TargetRelationship = ActorRelationship.Unknown, MobUniqueName = mob.Unique });
                if (i < 14)
                {
                    var hit = at.AddMilliseconds(i * 10);
                    var spell = new { SpellIndex = 1200 + i % 3 };
                    list.Add(target(Base(run, fight, hit, ActivityEventKind.Damage, map, place, x)) with { Amount = 640 + random.Next(1200), DetailsJson = JsonSerializer.Serialize(spell) });
                    var p = Party[i % 3];
                    list.Add(target(Base(run, fight, hit, ActivityEventKind.Damage, map, place, x)) with { SourceActorId = p.Id, SourceName = p.Name, SourceRelationship = ActorRelationship.Party, ParticipatedSelf = false, Amount = 400 + random.Next(1900), DetailsJson = JsonSerializer.Serialize(spell) });
                    if (i % 4 == 0)
                    {
                        var me = Base(run, fight, hit, ActivityEventKind.Damage, map, place, x);
                        list.Add(me with { SourceActorId = "mob:" + mob.Unique, SourceName = mob.Name, SourceKind = ActivityActorKind.Mob, SourceRelationship = ActorRelationship.Unknown, TargetActorId = CharacterId, TargetName = Me, TargetKind = ActivityActorKind.Player, TargetRelationship = ActorRelationship.Self, Amount = 300 + random.Next(300) });
                        list.Add(me with { Id = Guid.NewGuid(), CaptureOrder = order++, Kind = ActivityEventKind.Healing, SourceActorId = "c3", SourceName = "Velmira", SourceRelationship = ActorRelationship.Party, TargetActorId = CharacterId, TargetName = Me, TargetKind = ActivityActorKind.Player, TargetRelationship = ActorRelationship.Self, Amount = 420 });
                    }
                }
                else if (i % 5 == 0) list.Add(target(Base(run, fight, at, ActivityEventKind.MobKilled, map, place, x)));
                else if (i % 5 == 1) list.Add(Base(run, null, at, ActivityEventKind.Fame, map, place, x) with { Amount = 2400 + random.Next(900), DetailsJson = JsonSerializer.Serialize(new { FameCategory = i % 10 == 1 ? ActivityFameCategory.Gathering : ActivityFameCategory.Pve }) });
                else if (i % 5 == 2) list.Add(Base(run, null, at, ActivityEventKind.Silver, map, place, x) with { SilverRaw = (1800 + random.Next(2600)) * 10_000L, HasKnownNetSilver = true });
                else if (i % 5 == 3)
                {
                    var item = Loot[(f + i) % Loot.Length]; var chest = i > 30;
                    list.Add(Base(run, null, at, ActivityEventKind.Loot, map, place, x) with { ItemUniqueName = item.Unique, ItemName = item.Name, ItemId = item.Id, Quality = 1 + i % 3, Quantity = item.Value < 1000 ? 12 : 1, EstimatedUnitValue = i % 2 == 0 ? item.Value : null, LootSourceName = chest ? "Chest" : mob.Name, LootSourceKind = chest ? "Chest" : "Mob" });
                }
                else list.Add(Base(run, null, at, ActivityEventKind.Gathered, map, place, x) with { ItemUniqueName = "T6_HIDE", ItemName = "Robust Hide", ItemId = 710, Quality = 1, Quantity = 9, EstimatedUnitValue = 610, DetailsJson = JsonSerializer.Serialize(new ActivityResourceDetails { Method = ActivityResourceMethod.Gathering, ResourceFamily = "HIDE", Tier = 6 }) });
            }
        var end = from.AddMinutes(minutes);
        list.Add(Base(run, fights[0], from.AddMinutes(minutes * .4), ActivityEventKind.PlayerKilled, map, place, 5) with { TargetActorId = "enemy", TargetName = "Gravemaw", TargetGuild = "Ashen Pact", TargetKind = ActivityActorKind.Player, TargetRelationship = ActorRelationship.Other, DetailsJson = "{\"Lethal\":1}" });
        list.Add(Base(run, fights[^1], from.AddMinutes(minutes * .8), ActivityEventKind.Death, map, place, 25) with { SourceActorId = "enemy", SourceName = "Gravemaw", SourceRelationship = ActorRelationship.Other, TargetActorId = CharacterId, TargetName = Me, TargetKind = ActivityActorKind.Player, TargetRelationship = ActorRelationship.Self, DetailsJson = "{\"Lethal\":0}" });
        for (var i = 0; i < Party.Length; i++)
            list.Add(Base(run, null, from.AddMinutes(i), ActivityEventKind.PartyJoined, map, place, 0) with { SourceActorId = Party[i].Id, SourceName = Party[i].Name, SourceRelationship = ActorRelationship.Party, DetailsJson = JsonSerializer.Serialize(new ActivityPartyDetails(Guid.NewGuid(), i == 0, i + 2)) });
        list.Add(Base(run, null, end.AddMinutes(-2), ActivityEventKind.PartyLeft, map, place, 0) with { SourceActorId = "c1", SourceName = "Brumwick", SourceRelationship = ActorRelationship.Party, DetailsJson = JsonSerializer.Serialize(new ActivityPartyDetails(Guid.NewGuid(), false, 3)) });
        return list;
    }

    static string Sum(IEnumerable<ActivityEvent> events, ActivityScope scope) => ActivityProjection.Serialize(events.Aggregate(new ActivitySummary(), (a, e) => ActivityProjection.Add(a, ActivityProjection.Contribution(e, scope))));

    static void Save(ActivityPersistence store, Guid run, Guid[] fights, List<ActivityEvent> events, string map, string place)
    {
        for (var f = 0; f < fights.Length; f++)
        {
            var mine = events.Where(e => e.EncounterId == fights[f]).ToList();
            store.EnqueueEncounter(new ActivityEncounter { Id = fights[f], SessionId = run, Number = f + 1, RawMapId = map, LocationName = place, StartedAtUtc = mine.Min(e => e.CapturedAtUtc), LastCombatAtUtc = mine.Max(e => e.CapturedAtUtc), LastObservedAtUtc = mine.Max(e => e.CapturedAtUtc), ClosedAtUtc = mine.Max(e => e.CapturedAtUtc),
                State = ActivityState.Closed, EndReason = ActivityEndReason.Inactivity, Kind = f % 2 == 0 ? ActivityEncounterKind.Pve : ActivityEncounterKind.Mixed, PersonalSummaryJson = Sum(mine, ActivityScope.Personal), PartySummaryJson = Sum(mine, ActivityScope.Party), ObservedSummaryJson = Sum(mine, ActivityScope.AllObserved) });
        }
        foreach (var e in events) store.Create(e);
        store.EnqueuePath(ActivityPathSegment.Create(run, map, Enumerable.Range(0, 100).Select(i => new ActivityPathPoint(events[0].CapturedAtUtc.AddSeconds(i * 5), -60 + i, 20 + Math.Sin(i / 9.0) * 30)).ToList()));
    }

    static void History(ActivityPersistence store, DateTime from, string place, string map, ActivitySessionKind kind, int minutes, bool two)
    {
        var play = Guid.NewGuid(); var end = from.AddMinutes(two ? minutes * 2 + 4 : minutes);
        store.EnqueuePlaySession(new ActivityPlaySession { Id = play, Server = Server, CharacterId = CharacterId, CharacterName = Me, StartedAtUtc = from, LastActivityAtUtc = end, EndedAtUtc = end, State = ActivityState.Closed, EndReason = ActivityEndReason.Finished });
        for (var r = 0; r < (two ? 2 : 1); r++)
        {
            var run = Guid.NewGuid(); Guid[] fights = [Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()]; var start = from.AddMinutes(r * (minutes + 4)); var stop = start.AddMinutes(minutes);
            var (m, p, k) = r == 0 ? (map, place, kind) : ("MISTS_TEST", "Mists", ActivitySessionKind.Mists);
            var events = Fill(run, fights, start, minutes, m, p, minutes + r);
            store.EnqueueSession(new ActivitySession { Id = run, PlaySessionId = play, Server = Server, CharacterId = CharacterId, CharacterName = Me, Kind = k, Title = p, RootMapId = m, LocationName = p, StartedAtUtc = start, LastRelevantAtUtc = stop, LastObservedAtUtc = stop, ClosedAtUtc = stop, ObservedDurationSeconds = minutes * 60,
                State = ActivityState.Closed, EndReason = ActivityEndReason.MapTransition, HasLocalDeath = true, VisitsJson = JsonSerializer.Serialize(new[] { new ActivityVisit(m, p, start, stop, null, new(Tier: 6, ZoneType: "RED", Faction: "KEEPER")) }),
                PersonalSummaryJson = Sum(events, ActivityScope.Personal), PartySummaryJson = Sum(events, ActivityScope.Party), ObservedSummaryJson = Sum(events, ActivityScope.AllObserved) });
            Save(store, run, fights, events, m, p);
        }
    }

    static async Task Live(ActivityPersistence store, ActivityTrackerService tracker, Guid run, Guid play, DateTime from, DateTime now)
    {
        await store.FlushAsync();
        Guid[] fights = [Guid.NewGuid(), Guid.NewGuid()];
        var events = Fill(run, fights, from, 27, "1213", "Wyre Forest", 9);
        Save(store, run, fights, events, "1213", "Wyre Forest");
        var observe = typeof(ActivityDamageMeter).GetMethod("Observe", BindingFlags.Instance | BindingFlags.NonPublic)!;
        foreach (var e in events.Where(e => e.Kind is ActivityEventKind.Damage or ActivityEventKind.Healing))
            observe.Invoke(tracker.Meter, [e, e.Kind == ActivityEventKind.Healing ? 1303 : 1200 + (int)(e.Amount % 3), 0d]);
        await using (var db = new LocalContext())
        {
            db.ActivityPlaySessions.Where(x => x.Id == play).ToList().ForEach(x => db.Entry(x).Property(nameof(x.StartedAtUtc)).CurrentValue = from);
            db.ActivitySessions.Where(x => x.Id == run).ToList().ForEach(x => db.Entry(x).Property(nameof(x.StartedAtUtc)).CurrentValue = from);
            db.ActivitySessions.Where(x => x.Id == run).ToList().ForEach(x => db.Entry(x).Property(nameof(x.ObservedDurationSeconds)).CurrentValue = 28 * 60d);
            await db.SaveChangesAsync();
        }
        // The running session lives in the tracker: move its start back too.
        foreach (var name in new[] { "playSession", "session" })
        {
            var field = typeof(ActivityTrackerService).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!;
            var value = field.GetValue(tracker)!;
            value.GetType().GetProperty("StartedAtUtc")!.SetValue(value, from);
            value.GetType().GetProperty("ObservedDurationSeconds")?.SetValue(value, 28 * 60d);
        }
    }
}
