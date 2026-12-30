using System;

namespace AlbionDataAvalonia.Activity;

/// <summary>
/// A player's best 5 and 10 seconds: the most damage (or healing) inside any window of that length, as a rate.
/// It keeps ten one-second sums, so it costs the same however long the fight runs. Times are whole seconds, as in
/// <see cref="ActivityFightClock"/>, so the live meter and History find the same peaks.
/// </summary>
public sealed class ActivityPeakWindow
{
    private const int Long = 10;
    private const int Short = 5;
    private readonly long[] seconds = new long[Long];
    private readonly double[] sums = new double[Long];
    private long newest = long.MinValue;
    private long segment;
    private double bestShort;
    private double bestLong;

    public double Peak5 => bestShort / Short;
    public double Peak10 => bestLong / Long;

    // Seconds arrive in order; one a little late still counts in the windows it falls in.
    public void Add(long second, double amount, long meterSegment = 0)
    {
        if (segment != meterSegment)
        {
            // Keep the best rates so far, but never combine hits on opposite sides of Pause.
            Array.Clear(sums);
            newest = long.MinValue;
            segment = meterSegment;
        }
        if (second > newest) newest = second;
        else if (newest - second >= Long) return;
        var slot = (int)((second % Long + Long) % Long);
        if (seconds[slot] != second)
        {
            seconds[slot] = second;
            sums[slot] = 0;
        }
        sums[slot] += amount;
        double five = 0, ten = 0;
        for (var index = 0; index < Long; index++)
        {
            var age = newest - seconds[index];
            if (age is < 0 or >= Long) continue;
            ten += sums[index];
            if (age < Short) five += sums[index];
        }
        bestShort = Math.Max(bestShort, five);
        bestLong = Math.Max(bestLong, ten);
    }
}
