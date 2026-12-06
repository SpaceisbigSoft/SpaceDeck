namespace SpaceDeck.Core.Replay;

/// <summary>Picks the sensors a recording's one-line "Peaks" summary names.</summary>
public static class RecordingPeaks
{
    /// <summary>
    /// The <paramref name="count"/> sensors with the highest maximum, highest first, among those whose value changed
    /// during the recording. A sensor that read the same value the whole time (a limit such as "Thermal Sensor Critical
    /// High Limit 85 °C", a fixed setting) isn't a peak, so it is left out, as is a sensor without readings.
    /// </summary>
    /// <param name="sensors">Candidates (e.g. the recording's temperature sensors).</param>
    /// <param name="min">A sensor's lowest reading (null = no readings).</param>
    /// <param name="max">A sensor's highest reading (null = no readings).</param>
    /// <param name="count">How many to return at most.</param>
    public static IReadOnlyList<T> Highest<T>(IEnumerable<T> sensors, Func<T, double?> min, Func<T, double?> max, int count)
    {
        ArgumentNullException.ThrowIfNull(sensors);
        ArgumentNullException.ThrowIfNull(min);
        ArgumentNullException.ThrowIfNull(max);
        if (count <= 0)
        {
            return [];
        }

        return
        [
            .. sensors
                .Where(s => Changed(min(s), max(s)))
                .OrderByDescending(s => max(s))
                .Take(count),
        ];
    }

    /// <summary>True when a sensor has readings and they weren't all the same value.</summary>
    public static bool Changed(double? min, double? max) =>
        min is { } low && max is { } high && !double.IsNaN(low) && !double.IsNaN(high) && high > low;
}
