using AlbionDataAvalonia.Activity;
using AlbionDataAvalonia.Activity.Models;
using AlbionDataAvalonia.DB;
using AlbionDataAvalonia.Items.Services;
using AlbionDataAvalonia.Network.Events;
using AlbionDataAvalonia.Network.Responses;
using AlbionDataAvalonia.Network.Services;
using AlbionDataAvalonia.Party;
using AlbionDataAvalonia.Players;
using AlbionDataAvalonia.Settings;
using AlbionDataAvalonia.State;
using Microsoft.EntityFrameworkCore;
using System.Text;
using Xunit;

namespace AlbionDataAvalonia.Tests;

public sealed class ChestLootTests : IAsyncLifetime
{
    private const long Chest = 80;
    private const int Item = 123;
    private readonly Guid player = Guid.NewGuid();
    private readonly Guid member = Guid.NewGuid();
    private readonly Guid container = Guid.NewGuid();
    private readonly string path = Path.Combine(Path.GetTempPath(), $"afm-test-{Guid.NewGuid():N}.db");
    private readonly PartyTrackerService party = new();
    private readonly ItemsIdsService items = new();
    private readonly ActivityQuery everyone = new() { Scope = ActivityScope.AllObserved, LootOnly = true };
    private ActivityPersistence persistence = null!;
    private ActivityTrackerService tracker = null!;

    public async Task InitializeAsync()
    {
        await using (var context = new TestContext(path)) await context.Database.EnsureCreatedAsync();
        persistence = new ActivityPersistence(() => new TestContext(path));
        var values = new ItemEstimatedMarketValueService();
        // No reference data is loaded, so these test items never request a price.
        tracker = new ActivityTrackerService(new PlayerState(), party, new MobsService(), values, items,
            new SettingsManager(new WindowsStartupService()), persistence, new AchievementsService(),
            new ActivityItemValuationService(values, null!, persistence, items), new PlayerIdentityService());
        tracker.Observe(new JoinResponse(new() { [0] = 57L, [1] = player.ToByteArray(), [2] = "Player", [8] = "1213" }));
        party.AddPartyMember(member, "Healer");
    }

    public async Task DisposeAsync()
    {
        tracker.Dispose();
        await persistence.DisposeAsync();
        File.Delete(path);
    }

    [Fact]
    public async Task MissingPublicStackCountsOnceInEveryoneAndExportsWithoutAName()
    {
        Update([], []);
        tracker.Observe(new NewSimpleItemEvent(new() { [0] = 70L, [1] = Item, [2] = 2, [4] = 500_000L }));
        Open(70L);
        tracker.Observe(new DetachItemContainerEvent(new() { [0] = container.ToByteArray() }));
        Assert.Empty(await persistence.GetLootExportSnapshotAsync(everyone));

        Open();
        Update([], [], state: 8);
        var records = await persistence.GetLootExportSnapshotAsync(everyone);
        var item = Assert.Single(records);
        Assert.Equal(ActivityEvidence.Inferred, item.Evidence);
        Assert.Equal(ActorRelationship.Unknown, item.SourceRelationship);
        Assert.Equal(2, item.Quantity);
        Assert.Equal(100, (await persistence.GetSummaryAsync(everyone)).LootValue);
        Assert.Equal(2, Assert.Single(await persistence.GetLootTotalsAsync(everyone)).Quantity);
        Assert.Empty(await persistence.GetLootExportSnapshotAsync(everyone with { Scope = ActivityScope.Party }));

        using var output = new MemoryStream();
        await new CsvExportService(items).ExportLootToCsvAsync(output, records, new CsvExportOptions(",", "."));
        var fields = Encoding.UTF8.GetString(output.ToArray()).Split('\n')[1].Split(',');
        Assert.Empty(fields[2]);
        Assert.Equal("Chest", fields[6]);
        Assert.Equal("2", fields[15]);
    }

    [Fact]
    public async Task UnresolvedOrExpiredReservationsDoNotCreditTheKnownMember()
    {
        var other = Guid.NewGuid();
        Update([member, other], [member, other]);
        RemoveType();
        party.EnsurePartyMember(other);
        Update([other], [other]);
        RemoveType();
        Update([member], [member]);
        Update([member], []);
        RemoveType();
        Update([member], [member]);
        Update([], []);
        RemoveType();

        var loot = await persistence.GetLootExportSnapshotAsync(everyone);
        Assert.Equal(4, loot.Count);
        Assert.All(loot, x => Assert.Equal(ActivityEvidence.Inferred, x.Evidence));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task TwoIdenticalReservedStacksAreTwoPickupsEvenWithOneBroadcast(int removedBeforeBroadcast)
    {
        Update([member], [member]);
        RemovePairWithBroadcast(removedBeforeBroadcast);

        var loot = await persistence.GetLootExportSnapshotAsync(everyone);
        Assert.Equal(2, loot.Count);
        Assert.All(loot, x => Assert.Equal("Healer", x.SourceName));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NearbyMobDropCannotNameOrHideAChestPickup(bool broadcastFirst)
    {
        Update([], []);
        void MobDrop() => tracker.Observe(new OtherGrabbedLootEvent(new() { [1] = "@MOB_KEEPER", [2] = "Healer", [4] = Item, [5] = 1 }));
        if (broadcastFirst) MobDrop();
        RemoveType();
        if (!broadcastFirst) MobDrop();

        var loot = await persistence.GetLootExportSnapshotAsync(everyone);
        Assert.Equal(2, loot.Count);
        Assert.Equal(ActivityEvidence.Inferred, Assert.Single(loot, x => x.LootSourceKind == "Chest").Evidence);
        Assert.Equal("Healer", Assert.Single(loot, x => x.LootSourceKind == "Mob").SourceName);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task BroadcastNamesOnlyOneOfTwoIdenticalPublicPickups(int removedBeforeBroadcast)
    {
        Update([], []);
        foreach (var id in new long[] { 70, 71 })
            tracker.Observe(new NewSimpleItemEvent(new() { [0] = id, [1] = Item, [2] = 1, [7] = 3 }));
        Open(70, 71);
        RemovePairWithBroadcast(removedBeforeBroadcast);
        tracker.Observe(new DetachItemContainerEvent(new() { [0] = container.ToByteArray() }));
        Update([], [], state: 8);

        var loot = await persistence.GetLootExportSnapshotAsync(everyone);
        Assert.Equal(2, loot.Count);
        Assert.Single(loot, x => x.Evidence == ActivityEvidence.Inferred);
        Assert.Equal(3, Assert.Single(loot, x => x.SourceName == "Healer").Quality);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BroadcastDoesNotChooseBetweenDifferentChestsOrQualities(bool otherChest)
    {
        Update([], []);
        tracker.Observe(new NewSimpleItemEvent(new() { [0] = 70L, [1] = Item, [2] = 1, [7] = 3 }));
        tracker.Observe(new NewSimpleItemEvent(new() { [0] = 71L, [1] = Item, [2] = 1, [7] = otherChest ? 3 : 4 }));
        if (otherChest)
        {
            Open(70);
            tracker.Observe(new AttachItemContainerEvent(new() { [0] = Chest + 1, [1] = Guid.NewGuid().ToByteArray(), [3] = new long[] { 71 } }));
        }
        else Open(70, 71);
        RemoveType();
        RemoveType(otherChest ? Chest + 1 : Chest);
        Broadcast();

        var loot = await persistence.GetLootExportSnapshotAsync(everyone);
        Assert.Equal(2, loot.Count(x => x.Evidence == ActivityEvidence.Inferred));
        Assert.Null(Assert.Single(loot, x => x.SourceName == "Healer").Quality);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task BroadcastWithoutSourceKeepsTheChestNameAndStack(bool broadcastFirst, bool missingSource)
    {
        tracker.Observe(new NewLootChestEvent(new() { [0] = Chest, [3] = "Raid Chest" }));
        tracker.Observe(new NewSimpleItemEvent(new() { [0] = 70L, [1] = Item, [2] = 4, [7] = 3 }));
        Open(70);
        var fields = new Dictionary<byte, object> { [2] = "Healer", [4] = Item, [5] = 4 };
        if (!missingSource) fields[1] = "";
        if (broadcastFirst) tracker.Observe(new OtherGrabbedLootEvent(fields));
        tracker.Observe(new PartyLootItemTypesRemovedEvent(new() { [0] = Chest, [1] = new[] { Item }, [4] = new[] { 4 } }));
        if (!broadcastFirst) tracker.Observe(new OtherGrabbedLootEvent(fields));
        tracker.Observe(new DetachItemContainerEvent(new() { [0] = container.ToByteArray() }));
        Open();

        var pickup = Assert.Single(await persistence.GetLootExportSnapshotAsync(everyone));
        Assert.Equal("Healer", pickup.SourceName);
        Assert.Equal("Chest", pickup.LootSourceKind);
        Assert.Equal("Raid Chest", pickup.LootSourceName);
        Assert.Equal(4, pickup.Quantity);
        Assert.Equal(3, pickup.Quality);
    }

    [Fact]
    public async Task IdenticalAllocationsWithDifferentObjectIdsBothCount()
    {
        Update([member], [member]);
        Open(70, 71);
        tracker.Observe(new PartyLootItemsEvent(new()
        {
            [0] = Chest,
            [1] = new long[] { 70, 71 },
            [2] = new[] { Item, Item },
            [9] = new[] { 1, 1 },
            [10] = new[] { "Healer", "Healer" }
        }));
        tracker.Observe(new PartyLootItemsRemovedEvent(new() { [0] = Chest, [1] = new long[] { 70, 71 } }));
        tracker.Observe(new DetachItemContainerEvent(new() { [0] = container.ToByteArray() }));
        Update([member], [], state: 8);

        var loot = await persistence.GetLootExportSnapshotAsync(everyone);
        Assert.Equal(2, loot.Count);
        Assert.All(loot, x => Assert.Equal("Healer", x.SourceName));
    }

    private void Open(params long[] slots) =>
        tracker.Observe(new AttachItemContainerEvent(new() { [0] = Chest, [1] = container.ToByteArray(), [3] = slots }));

    private void Update(Guid[] eligible, Guid[] remaining, int state = 1) =>
        tracker.Observe(new UpdateLootChestEvent(new() { [0] = Chest, [1] = state, [3] = eligible, [5] = remaining }));

    private void RemovePairWithBroadcast(int removedBeforeBroadcast)
    {
        for (var i = 0; i < removedBeforeBroadcast; i++) RemoveType();
        Broadcast();
        for (var i = removedBeforeBroadcast; i < 2; i++) RemoveType();
    }

    private void Broadcast() =>
        tracker.Observe(new OtherGrabbedLootEvent(new() { [1] = "Chest", [2] = "Healer", [4] = Item, [5] = 1 }));

    private void RemoveType(long chest = Chest) =>
        tracker.Observe(new PartyLootItemTypesRemovedEvent(new() { [0] = chest, [1] = new[] { Item } }));

    private sealed class TestContext(string path) : LocalContext
    {
        protected override void OnConfiguring(DbContextOptionsBuilder options) => options.UseSqlite($"Data Source={path};Pooling=False");
    }
}
