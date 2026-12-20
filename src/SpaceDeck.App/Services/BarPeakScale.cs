using SpaceDeck.Core.Model;

namespace SpaceDeck.App.Services;

/// <summary>
/// What "100 %" means for a section bar without a fixed top (a clock, a voltage, memory without a known total, a
/// rate…): the highest reading SpaceDeck has seen for that sensor (remembered across restarts in settings.json,
/// <see cref="AppSettings.BarPeaks"/>).
/// </summary>
public static class BarPeakScale
{
    private static readonly HighestSeenScale Seen = new(settings => settings.BarPeaks, MaxPlausible);

    /// <summary>Call once at startup.</summary>
    public static void Initialize(AppSettings settings) => Seen.Initialize(settings);

    /// <summary>The reading shown as 100 % for this sensor; null when nothing is known yet.</summary>
    public static float? MaxFor(SensorItem sensor) => Seen.MaxFor(sensor);

    /// <summary>Learns from a reading, changed or not (saved now and then; <see cref="BarLearning"/>).</summary>
    public static void Observe(SensorItem sensor) => Seen.Observe(sensor);

    /// <summary>Forgets the learned highest of these sensors.</summary>
    public static void Reset(IEnumerable<string> sensorIds) => Seen.Reset(sensorIds);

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
