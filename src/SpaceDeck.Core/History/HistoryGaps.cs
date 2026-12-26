using System.Buffers;

namespace SpaceDeck.Core.History;

/// <summary>Where a chart's line breaks because there are no samples (the PC was off or asleep, or the collector stopped).</summary>
public static class HistoryGaps
{
    /// <summary>Two samples further apart than this many usual steps have a gap between them.</summary>
    public const int Steps = 3;

    /// <summary>Never a gap: a short hiccup with a very fast update rate.</summary>
    private const long MinGapMs = 2000;

    /// <summary>No late read takes longer, also at the slowest update rate: more than this is always a gap.</summary>
    private const long LongestJoinMs = 30_000;

    /// <summary>
    /// Readings this close together are joined although the rows between them have no value for the sensor: a read that came
    /// late, not a gap.
    /// </summary>
    /// <param name="usualStep"><see cref="UsualStep"/> of the times with a reading: a sensor read slowly all the time has a line too.</param>
    public static long LongestJoin(long usualStep) => Math.Clamp(Steps * usualStep, MinGapMs, LongestJoinMs);

    /// <summary>The samples without the missing ones that are no gap (<see cref="LongestJoin"/>).</summary>
    public static (long[] Times, float?[] Values) WithoutShortMisses(long[] times, float?[] values)
    {
        ArgumentNullException.ThrowIfNull(times);
        ArgumentNullException.ThrowIfNull(values);
        var count = Math.Min(times.Length, values.Length);
        var read = Enumerable.Range(0, count).Where(i => values[i] is { } v && !float.IsNaN(v)).ToArray();
        if (read.Length == count || read.Length < 2)
        {
            return (times, values);
        }

        var longest = LongestJoin(UsualStep([.. read.Select(i => times[i])]));
        var keep = Enumerable.Repeat(true, count).ToArray();
        for (var r = 1; r < read.Length; r++)
        {
            if (times[read[r]] - times[read[r - 1]] <= longest)
            {
                Array.Fill(keep, false, read[r - 1] + 1, read[r] - read[r - 1] - 1);
            }
        }

        return ([.. times.Take(count).Where((_, i) => keep[i])], [.. values.Take(count).Where((_, i) => keep[i])]);
    }

    /// <summary>The usual time between two samples (the median step); 0 with fewer than two samples.</summary>
    /// <param name="times">Sample times, oldest first.</param>
    public static long UsualStep(IReadOnlyList<long> times)
    {
        ArgumentNullException.ThrowIfNull(times);
        if (times.Count < 2)
        {
            return 0;
        }

        // Rented: the graphs ask with every reading.
        var count = times.Count - 1;
        var steps = ArrayPool<long>.Shared.Rent(count);
        try
        {
            for (var i = 0; i < count; i++)
            {
                steps[i] = times[i + 1] - times[i];
            }

            Array.Sort(steps, 0, count);
            return steps[(count - 1) / 2];
        }
        finally
        {
            ArrayPool<long>.Shared.Return(steps);
        }
    }

    /// <summary>True when the line must not run from sample <paramref name="index"/> − 1 to <paramref name="index"/>.</summary>
    /// <param name="usualStep"><see cref="UsualStep"/> of the same times.</param>
    public static bool IsBefore(IReadOnlyList<long> times, int index, long usualStep)
    {
        ArgumentNullException.ThrowIfNull(times);
        if (index < 1 || index >= times.Count)
        {
            return false;
        }

        var step = times[index] - times[index - 1];
        if (step <= MinGapMs || step <= usualStep * Steps)
        {
            return false;
        }

        // After the update rate was made slower, the steps on both sides are just as long: that is the new usual step,
        // not a row of gaps (each sample would stand alone and draw nothing).
        var before = index >= 2 ? times[index - 1] - times[index - 2] : long.MaxValue;
        var after = index + 1 < times.Count ? times[index + 1] - times[index] : long.MaxValue;
        var beside = Math.Min(before, after);
        return beside == long.MaxValue || step / Steps > beside; // only two samples: nothing speaks against the gap
    }
}
