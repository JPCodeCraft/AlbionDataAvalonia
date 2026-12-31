using AlbionDataAvalonia.Activity;
using AlbionDataAvalonia.Activity.Models;
using AlbionDataAvalonia.DB;
using AlbionDataAvalonia.Items.Services;
using AlbionDataAvalonia.Network.Events;
using AlbionDataAvalonia.Network.Responses;
using AlbionDataAvalonia.Party;
using AlbionDataAvalonia.Players;
using AlbionDataAvalonia.Settings;
using AlbionDataAvalonia.State;
using AlbionDataAvalonia.ViewModels;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AlbionDataAvalonia.Tests;

public sealed class ActivityMeterTests
{
    [Fact]
    public void RollingRangeRefreshesWhenHitsExpireWithoutNewCombat()
    {
        var start = new DateTime(2026, 12, 30, 10, 1, 0, DateTimeKind.Utc);
        var interval = TimeSpan.FromSeconds(5);
        Assert.False(ActivityMeterViewModel.PeriodRefreshDue(TimeSpan.FromSeconds(1), false, start, start.AddSeconds(1)));
        Assert.True(ActivityMeterViewModel.PeriodRefreshDue(interval, false, start, start + interval));
        Assert.False(ActivityMeterViewModel.PeriodRefreshDue(interval, false, start, start));
        Assert.True(ActivityMeterViewModel.PeriodRefreshDue(interval, true, start, start));
    }

    [Fact]
    public async Task SavedFightSecondsAndPeaksMatchLiveAtWholeSecondBoundaries()
    {
        var path = Path.Combine(Path.GetTempPath(), $"afm-test-{Guid.NewGuid():N}.db");
        try
        {
            // The Julian day for this exact minute rounds down when converted to seconds.
            // Rounding the last hit up to the next millisecond would also split the five-second peak.
            var start = new DateTime(2026, 12, 30, 10, 1, 0, DateTimeKind.Utc);
            var session = new ActivitySession { Id = Guid.NewGuid(), StartedAtUtc = start };
            var fight = new ActivityEncounter { Id = Guid.NewGuid(), SessionId = session.Id, StartedAtUtc = start };
            var hit = new ActivityEvent
            {
                SessionId = session.Id,
                EncounterId = fight.Id,
                Kind = ActivityEventKind.Damage,
                Amount = 100,
                SourceActorId = "player",
                SourceName = "Archer",
                SourceKind = ActivityActorKind.Player,
                SourceRelationship = ActorRelationship.Party,
                TargetActorId = "mob",
                TargetKind = ActivityActorKind.Mob
            };
            var live = new ActivityDamageMeter();
            await using (var context = new TestContext(path))
            {
                await context.Database.EnsureCreatedAsync();
                context.ActivitySessions.Add(session);
                context.ActivityEncounters.Add(fight);
                foreach (var at in new[] { start, start.AddSeconds(7), start.AddSeconds(12).AddTicks(-1) })
                {
                    var value = hit with { Id = Guid.NewGuid(), CapturedAtUtc = at };
                    live.Observe(value);
                    context.ActivityEvents.Add(value);
                }
                await context.SaveChangesAsync();
            }
            await using var persistence = new ActivityPersistence(() => new TestContext(path));
            var query = new ActivityQuery { SessionId = session.Id };
            var (saved, detail) = await persistence.GetMeterAsync(query, "player");
            var snapshot = live.Snapshot(ActivityMeterSpan.SinceReset);
            Assert.Equal(11, saved.PartySeconds);
            Assert.Equal(snapshot.PartySeconds, saved.PartySeconds);
            Assert.Equal(Assert.Single(snapshot.Players), Assert.Single(saved.Players));
            Assert.Equal(40, detail!.Damage.Peak5);
            Assert.Equal(live.Detail(ActivityMeterSpan.SinceReset, "player")!.Damage.Peak5, detail.Damage.Peak5);
            Assert.Equal(11, Assert.Single(await persistence.GetPlayersAsync(query)).FightSeconds);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void EvenAShortPauseBreaksFightTimeAndPeakWindows()
    {
        var meter = new ActivityDamageMeter();
        var hit = new ActivityEvent
        {
            EncounterId = Guid.NewGuid(),
            Kind = ActivityEventKind.Damage,
            CapturedAtUtc = DateTime.UtcNow,
            Amount = 100,
            SourceActorId = "player",
            SourceName = "Archer",
            SourceKind = ActivityActorKind.Player,
            SourceRelationship = ActorRelationship.Party,
            TargetActorId = "mob",
            TargetKind = ActivityActorKind.Mob,
            TargetName = "Boss"
        };
        meter.Observe(hit, spell: 2);
        meter.TogglePause();
        meter.Observe(hit with { EncounterId = Guid.NewGuid(), TargetName = "Skip", Amount = 10000 });
        Assert.Equal("Boss", Assert.Single(meter.Snapshot(ActivityMeterSpan.Fight).Targets).Name);

        meter.TogglePause();
        meter.Observe(hit with { CapturedAtUtc = hit.CapturedAtUtc.AddSeconds(4), Amount = 50 }, spell: 2);
        foreach (var span in new[] { ActivityMeterSpan.Fight, ActivityMeterSpan.SinceReset })
        {
            var snapshot = meter.Snapshot(span, "Boss");
            var player = Assert.Single(snapshot.Players);
            Assert.Equal(150, player.Damage);
            Assert.Equal(2, player.FightSeconds);
            Assert.Equal(2, snapshot.PartySeconds);
            Assert.Equal(150, Assert.Single(snapshot.Targets).Damage);
            var damage = meter.Detail(span, player.ActorId, "Boss")!.Damage;
            Assert.Equal(20, damage.Peak5);
            Assert.Equal(10, damage.Peak10);
            Assert.Equal(2, Assert.Single(damage.Spells).Hits);
        }

        meter.TogglePause();
        meter.Reset(DateTime.UtcNow);
        meter.Observe(hit);
        Assert.True(meter.IsPaused);
        Assert.Empty(meter.Snapshot(ActivityMeterSpan.SinceReset).Players);
    }

    [Fact]
    public async Task SkippedCombatStaysInHistoryAndOutOfEveryMeterRange()
    {
        const long self = 57;
        const long mob = 80;
        var path = Path.Combine(Path.GetTempPath(), $"afm-test-{Guid.NewGuid():N}.db");
        try
        {
            await using (var context = new TestContext(path)) await context.Database.EnsureCreatedAsync();
            await using var persistence = new ActivityPersistence(() => new TestContext(path));
            var items = new ItemsIdsService();
            var values = new ItemEstimatedMarketValueService();
            using var tracker = new ActivityTrackerService(new PlayerState(), new PartyTrackerService(), new MobsService(),
                values, items, new SettingsManager(new WindowsStartupService()), persistence, new AchievementsService(),
                new ActivityItemValuationService(values, null!, persistence, items), new PlayerIdentityService());
            tracker.Spells.Use([new("ATTACK", "Attack", "ATTACK")]);
            tracker.Observe(new JoinResponse(new() { [0] = self, [1] = Guid.NewGuid().ToByteArray(), [2] = "Player", [8] = "1213" }));

            void Hit(long source, long target, int delta, int spell) =>
                tracker.Observe(new HealthUpdateEvent(new() { [0] = target, [2] = delta, [3] = 1000, [6] = source, [7] = spell }));

            Hit(self, mob, -100, 1);
            tracker.Meter.TogglePause();
            Hit(self, mob, -10000, 2);
            Hit(mob, self, -200, 2);
            Hit(self, self, 300, 2);
            tracker.Observe(new TakeSilverEvent(new() { [0] = self, [1] = 1000L, [2] = mob, [3] = 50000L, [8] = 10000L }));
            tracker.Meter.TogglePause();
            Hit(self, mob, -50, 1);
            await persistence.FlushAsync();

            var live = Assert.Single(tracker.Meter.Snapshot(ActivityMeterSpan.SinceReset).Players);
            Assert.Equal(150, live.Damage);
            Assert.Equal(0, live.DamageTaken);
            Assert.Equal(0, live.Healing);
            var query = new ActivityQuery { PlaySessionId = tracker.CurrentPlaySessionId };
            var (saved, detail) = await persistence.GetMeterAsync(query, live.ActorId);
            Assert.Equal(live, Assert.Single(saved.Players));
            Assert.Equal(2, saved.PartySeconds);
            Assert.Equal(1, Assert.Single(detail!.Damage.Spells).Spell);
            Assert.Equal(20, detail.Damage.Peak5);
            Assert.Empty(detail.Healing.Spells);
            Assert.Empty(detail.Taken.Spells);

            var history = Assert.Single(await persistence.GetPlayersAsync(query));
            Assert.Equal(10150, history.DamageDealt);
            Assert.Equal(200, history.DamageReceived);
            Assert.Equal(300, history.HealingDone);
            Assert.Equal(50000, history.SilverRaw);
            Assert.Equal(10000, (await persistence.GetPlayerDetailAsync(query, live.ActorId)).Damage.Biggest);
        }
        finally { File.Delete(path); }
    }

    private sealed class TestContext(string path) : LocalContext
    {
        protected override void OnConfiguring(DbContextOptionsBuilder options) => options.UseSqlite($"Data Source={path};Pooling=False");
    }
}
