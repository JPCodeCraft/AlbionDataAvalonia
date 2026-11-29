using System;

namespace AlbionDataAvalonia.Activity;

/// <summary>
/// One player's fight time: every stretch in which they hit, heal or are hit, where pauses of up to seven seconds
/// (the pause that ends a fight) join one stretch. Each stretch counts from its first second to its last, and at
/// least one second. Times are whole seconds, so the live meter and History count the same hits the same way.
/// </summary>
public sealed class ActivityFightClock
{
    public const int GapSeconds = 7;
    private bool started;
    private long first;
    private long last;
    private long closedSeconds;

    public double Seconds => started ? closedSeconds + Math.Max(1, last - first) : 0;

    public static long SecondOf(DateTime utc) => utc.Ticks / TimeSpan.TicksPerSecond;

    public void Add(DateTime utc) => Add(SecondOf(utc));

    // Seconds arrive in order; one a little late still belongs to the stretch it falls in.
    public void Add(long second)
    {
        if (!started)
        {
            started = true;
            first = last = second;
            return;
        }
        if (second <= last)
        {
            if (second < first && first - second <= GapSeconds) first = second;
            return;
        }
        if (second - last > GapSeconds)
        {
            closedSeconds += Math.Max(1, last - first);
            first = second;
        }
        last = second;
    }
}
