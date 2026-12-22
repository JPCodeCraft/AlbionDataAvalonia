using AlbionDataAvalonia.Activity.Models;
using System;
using System.Collections.Generic;
using System.Linq;

namespace AlbionDataAvalonia.Activity;

/// <summary>Rules shared by the tracker, persistence and presentation for play sessions.</summary>
public static class ActivityPlaySessionProjection
{
    // A session ends after this long without moving or acting. One the game or app interrupted
    // continues when the character is back within it.
    public static readonly TimeSpan IdleLimit = TimeSpan.FromMinutes(30);
    // After this long without game traffic the game was closed or lost, which interrupts the session.
    public static readonly TimeSpan GameLeftAfter = TimeSpan.FromSeconds(30);

    /// <summary>A session's time is clock time from its start to its end, less the time it was away.</summary>
    public static double Seconds(DateTime startUtc, DateTime endUtc, double awaySeconds = 0) =>
        Math.Max(0, (endUtc - startUtc).TotalSeconds - awaySeconds);

    /// <summary>Time of a saved session, open or closed.</summary>
    public static double Seconds(ActivityPlaySession playSession, IEnumerable<ActivitySession> runs, DateTime nowUtc) =>
        Seconds(Start(playSession, runs), End(playSession, nowUtc), playSession.AwaySeconds);

    /// <summary>
    /// Time played in a period: the part of each session inside it. Only the running session goes on to the period's end;
    /// any other stops where it was saved. Only the total of a session's time away is known, so one that began before the
    /// period counts that time as before it when it fits there.
    /// </summary>
    public static double SecondsInPeriod(IEnumerable<ActivityPlaySession> saved, ActivityPlaySession? running, DateTime fromUtc, DateTime toUtc)
    {
        var total = saved.Where(x => x.Id != running?.Id).Sum(x => Inside(x, x.EndedAtUtc ?? x.LastActivityAtUtc));
        return running is null ? total : total + Inside(running, toUtc);

        double Inside(ActivityPlaySession value, DateTime endUtc)
        {
            var end = endUtc < toUtc ? endUtc : toUtc;
            var start = value.StartedAtUtc > fromUtc ? value.StartedAtUtc : fromUtc;
            return Math.Min(Seconds(start, end), Seconds(value.StartedAtUtc, end, value.AwaySeconds));
        }
    }

    /// <summary>A session starts at its saved start, or at a run that began before it.</summary>
    public static DateTime Start(ActivityPlaySession playSession, IEnumerable<ActivitySession> runs) =>
        runs.Select(x => x.StartedAtUtc).Append(playSession.StartedAtUtc).Min();

    /// <summary>An open session runs to now; a closed one ends at its saved end.</summary>
    public static DateTime End(ActivityPlaySession playSession, DateTime nowUtc) =>
        playSession.State == ActivityState.Open ? nowUtc : playSession.EndedAtUtc ?? playSession.LastActivityAtUtc;

    /// <summary>
    /// A closed session after some of its runs were deleted: it spans the runs left, and the time of the deleted
    /// ones no longer counts. Time already away may lie outside that span, so it is worked out again.
    /// </summary>
    public static ActivityPlaySession WithoutRuns(ActivityPlaySession playSession, IReadOnlyCollection<ActivitySession> left, double deletedSeconds)
    {
        var start = left.Min(x => x.StartedAtUtc);
        var end = left.Max(x => x.ClosedAtUtc ?? x.LastObservedAtUtc);
        var counted = Seconds(playSession.StartedAtUtc, End(playSession, end), playSession.AwaySeconds) - deletedSeconds;
        return playSession with
        {
            Revision = playSession.Revision + 1,
            StartedAtUtc = start,
            EndedAtUtc = end,
            LastActivityAtUtc = left.Max(x => x.LastRelevantAtUtc),
            AwaySeconds = Math.Max(0, (end - start).TotalSeconds - counted)
        };
    }

    /// <summary>Totals of all runs in one scope.</summary>
    public static ActivitySummary Summary(IEnumerable<ActivitySession> runs, ActivityScope scope) =>
        runs.Aggregate(new ActivitySummary { TagVersion = ActivityClassification.TagVersion },
            (total, run) => ActivityProjection.Add(total, ActivityProjection.GetSummary(run, scope), 1));
}
