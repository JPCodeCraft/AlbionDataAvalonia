using AFMDataClient.Core.Localization;
using AlbionDataAvalonia.Activity;
using AlbionDataAvalonia.Activity.Models;
using AlbionDataAvalonia.DB;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AlbionDataAvalonia.Tests;

// Loot is saved under its English names. A player who reads the names in another language can search in both.
public sealed class ItemNameTests : IAsyncLifetime
{
    private readonly string databasePath = Path.Combine(Path.GetTempPath(), $"afm-test-{Guid.NewGuid():N}.db");
    private ActivityPersistence persistence = null!;

    public async Task InitializeAsync()
    {
        await using (var context = new TestContext(databasePath))
        {
            await context.Database.EnsureCreatedAsync();
            context.ActivityEvents.AddRange(Loot("T4_POTION_HEAL", "Minor Healing Potion", "Bear"), Loot("T4_2H_BOW", "Adept's Bow [4.0]", "Boar"));
            await context.SaveChangesAsync();
        }

        persistence = new ActivityPersistence(() => new TestContext(databasePath));
        var names = GameNames.Use("pt-br", AppLanguages.English);
        names.SetItems(new Dictionary<string, string> { ["T4_POTION_HEAL"] = "Poção de Cura Menor" });
        names.SetMobs(new Dictionary<string, string> { ["Bear"] = "Urso", ["Boar"] = "Javali" });
    }

    public async Task DisposeAsync()
    {
        GameNames.Use("", AppLanguages.English);
        await persistence.DisposeAsync();
        File.Delete(databasePath);
    }

    [Theory]
    [InlineData("pocao", "T4_POTION_HEAL")]
    [InlineData("Healing", "T4_POTION_HEAL")]
    [InlineData("urso", "T4_POTION_HEAL")]
    [InlineData("Boar", "T4_2H_BOW")]
    public async Task LootIsFoundByItsNameInBothLanguages(string search, string expected)
    {
        var found = await persistence.GetEventsAsync(new() { Scope = ActivityScope.AllObserved, ItemsOnly = true, Search = search });

        Assert.Equal([expected], found.Items.Select(x => x.ItemUniqueName));
    }

    private static ActivityEvent Loot(string item, string name, string mob) => new()
    {
        Id = Guid.NewGuid(),
        Kind = ActivityEventKind.Loot,
        CapturedAtUtc = DateTime.UtcNow,
        ItemUniqueName = item,
        ItemName = name,
        Quantity = 1,
        LootSourceName = mob,
        LootSourceKind = "Mob"
    };

    private sealed class TestContext(string path) : LocalContext
    {
        protected override void OnConfiguring(DbContextOptionsBuilder options) => options.UseSqlite($"Data Source={path};Pooling=False");
    }
}
