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
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AlbionDataAvalonia.Tests;

// A looted silver bag is already loot at its full value, so opening it must not add the same silver again.
public sealed class SilverBagTests : IAsyncLifetime
{
    private const long Self = 57;
    private const string OpenWorld = "1213"; // Wyre Forest
    private const string Town = "3005"; // Caerleon
    private readonly string databasePath = Path.Combine(Path.GetTempPath(), $"afm-test-{Guid.NewGuid():N}.db");
    private ActivityPersistence persistence = null!;
    private ActivityTrackerService tracker = null!;

    public async Task InitializeAsync()
    {
        await using (var context = new TestContext(databasePath)) await context.Database.EnsureCreatedAsync();
        persistence = new ActivityPersistence(() => new TestContext(databasePath));
        var values = new ItemEstimatedMarketValueService();
        var items = new ItemsIdsService();
        // Silver has no item to value, so nothing here asks the price loader.
        tracker = new ActivityTrackerService(new PlayerState(), new PartyTrackerService(), new MobsService(), values, items,
            new SettingsManager(new WindowsStartupService()), persistence, new AchievementsService(),
            new ActivityItemValuationService(values, null!, persistence, items), new PlayerIdentityService());
    }

    public async Task DisposeAsync()
    {
        tracker.Dispose();
        await persistence.DisposeAsync();
        File.Delete(databasePath);
    }

    [Fact]
    public async Task OnlySilverPickedUpCounts()
    {
        Join(OpenWorld);
        TakeSilver(target: 500, silver: 330);
        TakeSilver(target: Self, silver: 10_000);

        var (silver, _) = await SavedAsync();
        Assert.Equal([330 * 10_000L], silver);
    }

    [Fact]
    public async Task BagOpenedInTownAddsNothingToTheRunningSession()
    {
        Join(OpenWorld);
        Join(Town);
        TakeSilver(target: Self, silver: 10_000);

        var (silver, maps) = await SavedAsync();
        Assert.NotNull(tracker.CurrentPlaySessionId);
        Assert.Empty(silver);
        Assert.Equal([OpenWorld], maps);
    }

    private void Join(string location) => tracker.Observe(new JoinResponse(new()
    {
        [0] = Self,
        [1] = new Guid("0f8fad5b-d9cb-469f-a165-70867728950e").ToByteArray(),
        [2] = "Player",
        [8] = location
    }));

    // The game sends an opened bag as silver taken from yourself.
    private void TakeSilver(long target, long silver) => tracker.Observe(new TakeSilverEvent(new()
    {
        [0] = Self,
        [1] = 1000L,
        [2] = target,
        [3] = silver * 10_000,
        [8] = 10_000L
    }));

    private async Task<(long[] Silver, string[] RunMaps)> SavedAsync()
    {
        await persistence.FlushAsync();
        await using var context = new TestContext(databasePath);
        return (await context.ActivityEvents.Where(x => x.Kind == ActivityEventKind.Silver).Select(x => x.SilverRaw).ToArrayAsync(),
            await context.ActivitySessions.Select(x => x.RootMapId).ToArrayAsync());
    }

    private sealed class TestContext(string path) : LocalContext
    {
        protected override void OnConfiguring(DbContextOptionsBuilder options) => options.UseSqlite($"Data Source={path};Pooling=False");
    }
}
