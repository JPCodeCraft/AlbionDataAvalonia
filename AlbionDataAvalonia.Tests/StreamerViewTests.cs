using AlbionDataAvalonia.Activity;
using AlbionDataAvalonia.Activity.Models;
using AlbionDataAvalonia.Settings;
using Xunit;

namespace AlbionDataAvalonia.Tests;

public sealed class StreamerViewTests
{
    private static readonly DateTime Midnight = new(2026, 12, 21, 3, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(60, 120, 0, 60)] // Inside the period.
    [InlineData(60, 120, 10, 50)] // Time away doesn't count.
    [InlineData(-60, 30, 0, 30)] // Began the day before: only the part after midnight.
    [InlineData(-60, 30, 80, 10)] // Away for longer than it ran before midnight.
    [InlineData(-120, -60, 0, 0)] // Over before the period.
    public void SavedSessionCountsItsTimeInThePeriod(int from, int to, int away, int expected)
    {
        var seconds = ActivityPlaySessionProjection.SecondsInPeriod([Session(from, to, away)], null, Midnight, Minute(300));

        Assert.Equal(expected * 60, seconds, 1d);
    }

    [Fact]
    public void RunningSessionCountsOnceAndUntilNow()
    {
        var running = Session(200, null, 0);
        // Its saved copy is older than what the tracker has.
        var saved = new[] { Session(60, 120, 0), running with { LastActivityAtUtc = Minute(210) } };

        Assert.Equal((60 + 100) * 60, ActivityPlaySessionProjection.SecondsInPeriod(saved, running, Midnight, Minute(300)), 1d);
    }

    [Fact]
    public void SettingsFromTheSingleWindowBecomeTheFirstView()
    {
        var view = StreamerViewSettings.FromSingleWindow("""
            { "StreamerShowSilver": false, "StreamerShowGathering": true, "StreamerPartyTotals": true, "StreamerChromaKey": true,
              "StreamerSizeIndex": 3, "StreamerWindowOpen": true, "PrivateMode": true }
            """);

        Assert.Equal((1, StreamerPeriod.Session, 3), (view.Id, view.Period, view.SizeIndex));
        Assert.Equal((false, true, true, false), (view.ShowSilver, view.ShowCombat, view.ShowGathering, view.ShowChart));
        Assert.True(view.PartyTotals && view.ChromaKey && view.WindowOpen);
    }

    [Fact]
    public void SavedViewsKeepTheirNumbersAndTheFirstIsAlwaysThere()
    {
        var third = new StreamerViewSettings { Id = 3, Period = StreamerPeriod.Today };

        var views = StreamerViewSettings.Normalize([third, null, new() { Id = 3 }, new() { Id = 7 }]);

        Assert.Equal([1, 3], views.Select(x => x.Id));
        Assert.Same(third, views[1]);
    }

    private static ActivityPlaySession Session(int from, int? to, int away) => new()
    {
        Id = Guid.NewGuid(),
        StartedAtUtc = Minute(from),
        LastActivityAtUtc = Minute(to ?? from),
        EndedAtUtc = to is { } minute ? Minute(minute) : null,
        State = to is null ? ActivityState.Open : ActivityState.Closed,
        AwaySeconds = away * 60
    };

    private static DateTime Minute(int minute) => Midnight.AddMinutes(minute);
}
