using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Model;

namespace SpaceDeck.App.Services;

/// <summary>
/// What "100 %" means for a section bar without a fixed top (a clock, a voltage, memory without a known total, a
/// rate…): the highest reading SpaceDeck has seen for that sensor (remembered across restarts in settings.json,
/// <see cref="AppSettings.BarPeaks"/>). A voltage's bar also starts at the lowest one (<see cref="RangeFor"/>).
/// </summary>
public static class BarPeakScale
{
    private static readonly HighestSeenScale Seen = new(settings => settings.BarPeaks, MaxPlausible);

    /// <summary>Voltages below this are inputs that are switched off or not connected, never a new lowest.</summary>
    internal const float LeastVolts = 0.1f;

    private static readonly HighestSeenScale Lows = new(settings => settings.BarLows, MaxPlausible, isLowest: true);

    /// <summary>Call once at startup.</summary>
    public static void Initialize(AppSettings settings)
    {
        Seen.Initialize(settings);
        Lows.Initialize(settings);
    }

    /// <summary>The reading shown as 100 % for this sensor; null when nothing is known yet.</summary>
    public static float? MaxFor(SensorItem sensor) => Seen.LevelFor(sensor);

    /// <summary>The lowest and highest reading seen of a voltage, and where its bar starts and ends; null for other kinds and when nothing is known yet.</summary>
    public static SeenRange? RangeFor(SensorItem sensor)
    {
        ArgumentNullException.ThrowIfNull(sensor);
        return sensor.Kind == SensorKind.Voltage ? SeenRange.Of(Lows.LevelFor(sensor), Seen.LevelFor(sensor)) : null;
    }

    /// <summary>Learns from a reading, changed or not (saved now and then; <see cref="BarLearning"/>).</summary>
    public static void Observe(SensorItem sensor)
    {
        Seen.Observe(sensor);
        if (sensor.Kind == SensorKind.Voltage)
        {
            Lows.Observe(sensor, sensor.ValueNow >= LeastVolts ? sensor.ValueNow : null);

            // The collector's own too: they hold what came while the app was closed, and "Peak" beside the bar shows them.
            Seen.Observe(sensor, sensor.Max);
            Lows.Observe(sensor, sensor.Min >= LeastVolts ? sensor.Min : null);
        }
    }

    /// <summary>Forgets the learned highest and lowest of these sensors.</summary>
    public static void Reset(IReadOnlyCollection<string> sensorIds)
    {
        Seen.Reset(sensorIds);
        Lows.Reset(sensorIds);
    }

    /// <summary>Readings above these are sensor glitches (a misread register), never a new highest.</summary>
    internal static float MaxPlausible(SensorKind kind) => kind switch
    {
        SensorKind.Clock => 20_000, // MHz
        SensorKind.Voltage => 100, // V
        SensorKind.Current => 1_000, // A
        SensorKind.Data or SensorKind.SmallData => 1e7f, // GB or MB
        SensorKind.Throughput => 1e11f, // bytes a second (800 Gbit/s)
        SensorKind.Temperature or SensorKind.TemperatureDifference => 1_000, // °C
        _ => 1e9f,
    };
}
