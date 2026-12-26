using SpaceDeck.Core.Readings;

namespace SpaceDeck.App.Services;

/// <summary>
/// What "100 %" means for a power bar in a section (CPU package, GPU power): the highest watts SpaceDeck has seen for
/// that sensor (remembered across restarts in settings.json, <see cref="AppSettings.PowerMaxWatts"/>).
/// </summary>
public static class PowerScale
{
    /// <summary>Readings above this are sensor glitches, not a real CPU or GPU.</summary>
    internal const float MaxPlausibleWatts = 5_000;

    private static readonly HighestSeenScale Seen = new(settings => settings.PowerMaxWatts, MaxPlausibleWatts);

    /// <summary>The highest watts held while the same processor or graphics card was busy.</summary>
    private static readonly HighestSeenScale SeenBusy = new(settings => settings.PowerBusyWatts, MaxPlausibleWatts);

    /// <summary>Call once at startup.</summary>
    public static void Initialize(AppSettings settings)
    {
        Seen.Initialize(settings);
        SeenBusy.Initialize(settings);
    }

    /// <summary>The watts shown as 100 % for this sensor; null when nothing is known yet.</summary>
    public static float? MaxFor(SensorItem power) => Seen.LevelFor(power);

    /// <summary>
    /// The device has been busy (<see cref="ReadingRules.BusyLoad"/>) for a few seconds at some time, so <see cref="MaxFor"/>
    /// means something. Before that it is only the highest an idle card happened to reach.
    /// </summary>
    public static bool IsReal(SensorItem power) => SeenBusy.LevelFor(power) is not null;

    /// <summary>Learns from a reading, changed or not (saved now and then; <see cref="BarLearning"/>).</summary>
    public static void Observe(SensorItem power)
    {
        Seen.Observe(power);
        SeenBusy.Observe(power, ReadingStates.LoadOf(power)?.Value >= ReadingRules.BusyLoad ? power.ValueNow : null);
    }

    /// <summary>Forgets the learned highest of these sensors.</summary>
    public static void Reset(IEnumerable<string> sensorIds)
    {
        string[] ids = [.. sensorIds];
        Seen.Reset(ids);
        SeenBusy.Reset(ids);
    }
}
