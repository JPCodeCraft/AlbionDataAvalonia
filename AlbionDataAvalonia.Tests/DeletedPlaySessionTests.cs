using AlbionDataAvalonia.Activity;
using AlbionDataAvalonia.Activity.Models;
using AlbionDataAvalonia.DB;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AlbionDataAvalonia.Tests;

// A session the game closing paused continues when the character is back within 30 minutes. What was deleted
// in between must not come back with it.
public sealed class DeletedPlaySessionTests : IAsyncLifetime
{
    private static readonly ActivityOwner Owner = new("1", "character", "Player");
    private readonly string databasePath = Path.Combine(Path.GetTempPath(), $"afm-test-{Guid.NewGuid():N}.db");
    private readonly DateTime start = DateTime.UtcNow.AddHours(-1);
    private ActivityPersistence persistence = null!;

    public async Task InitializeAsync()
    {
        await using (var context = new TestContext(databasePath)) await context.Database.EnsureCreatedAsync();
        persistence = new ActivityPersistence(() => new TestContext(databasePath));
    }

    public async Task DisposeAsync()
    {
        await persistence.DisposeAsync();
        File.Delete(databasePath);
    }

    [Fact]
    public async Task DeletedSessionDoesNotContinue()
    {
        var (playSession, _) = await PauseSessionAsync(away: 0, (0, 40));

        await persistence.DeletePlaySessionAsync(playSession.Id);

        Assert.Null(persistence.TakeRecentPlaySession(Owner, Minute(50)));
    }

    [Fact]
    public async Task SessionWithEveryRunDeletedDoesNotContinue()
    {
        var (_, runs) = await PauseSessionAsync(away: 0, (0, 20), (20, 40));

        foreach (var run in runs) await persistence.DeleteSessionAsync(run);

        Assert.Null(persistence.TakeRecentPlaySession(Owner, Minute(50)));
    }

    [Theory]
    [InlineData(0, 0, 30)] // First run: the session starts at the next one.
    [InlineData(1, 0, 30)] // Middle run: the span stays, its 10 minutes don't count.
    [InlineData(0, 10, 20)] // Minutes 20 to 30 were already away and still don't count.
    [InlineData(2, 10, 20)] // The time away now lies past the runs left, so it doesn't come off them.
    public async Task DeletedRunTakesItsTimeOffAPausedSession(int deleted, int awayMinutes, int minutesLeft)
    {
        var (_, runs) = await PauseSessionAsync(awayMinutes, (0, 10), (10, 20), (30, 40));

        await persistence.DeleteSessionAsync(runs[deleted]);

        var left = persistence.TakeRecentPlaySession(Owner, Minute(50));
        Assert.NotNull(left);
        Assert.Equal(minutesLeft * 60, ActivityPlaySessionProjection.Seconds(left, [], Minute(50)), 1d);
    }

    [Fact]
    public async Task TrackerHearsTheTimeOfARunDeletedFromTheRunningSession()
    {
        var playSession = PlaySession(ActivityState.Open, 0, null);
        persistence.EnqueuePlaySession(playSession);
        var run = SaveRun(playSession.Id, 0, 20);
        DeletedRun? heard = null;
        persistence.SessionDeleted += value => heard = value;

        await persistence.DeleteSessionAsync(run);

        Assert.Equal(new DeletedRun(run, playSession.Id, 20 * 60), heard);
    }

    private async Task<(ActivityPlaySession, Guid[] Runs)> PauseSessionAsync(int away, params (int From, int To)[] runs)
    {
        var playSession = PlaySession(ActivityState.Interrupted, away, runs[^1].To);
        persistence.EnqueuePlaySession(playSession);
        persistence.RememberRecentPlaySession(playSession);
        var ids = runs.Select(x => SaveRun(playSession.Id, x.From, x.To)).ToArray();
        await persistence.FlushAsync();
        return (playSession, ids);
    }

    private ActivityPlaySession PlaySession(ActivityState state, int away, int? end) => new()
    {
        Id = Guid.NewGuid(),
        Server = Owner.Server,
        CharacterId = Owner.CharacterId,
        CharacterName = Owner.CharacterName,
        StartedAtUtc = start,
        LastActivityAtUtc = Minute(end ?? 0),
        EndedAtUtc = end is { } minute ? Minute(minute) : null,
        State = state,
        AwaySeconds = away * 60
    };

    private Guid SaveRun(Guid playSessionId, int from, int to)
    {
        var id = Guid.NewGuid();
        persistence.EnqueueSession(new ActivitySession
        {
            Id = id,
            PlaySessionId = playSessionId,
            Server = Owner.Server,
            CharacterId = Owner.CharacterId,
            CharacterName = Owner.CharacterName,
            StartedAtUtc = Minute(from),
            LastRelevantAtUtc = Minute(to),
            LastObservedAtUtc = Minute(to),
            ClosedAtUtc = Minute(to),
            ObservedDurationSeconds = (to - from) * 60,
            State = ActivityState.Closed
        });
        return id;
    }

    private DateTime Minute(int minute) => start.AddMinutes(minute);

    private sealed class TestContext(string path) : LocalContext
    {
        protected override void OnConfiguring(DbContextOptionsBuilder options) => options.UseSqlite($"Data Source={path};Pooling=False");
    }
}
