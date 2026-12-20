using SpaceDeck.Core.Model;

namespace SpaceDeck.App.Services;

/// <summary>
/// Feeds every reading to the scales that learn a bar's 100 % (<see cref="FanScale"/>, <see cref="PowerScale"/>,
/// <see cref="BarPeakScale"/>). It runs on the store's readings, not on changed values on screen: a fan that repeats the
/// same speed every second, or one no section shows, must be learned too.
/// </summary>
public static class BarLearning
{
    /// <summary>Sensors shown (since the app started) as a bar without a fixed top; only these need <see cref="BarPeakScale"/>.</summary>
    private static readonly HashSet<string> Watched = new(StringComparer.Ordinal);

    /// <summary>Call once at startup, after the scales are initialized.</summary>
    public static void Attach(SensorStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        store.ValuesApplied += _ => Observe(store);
    }

    /// <summary>A section shows this sensor as a bar without a fixed top: learn its highest reading. UI thread.</summary>
    public static void Watch(string sensorId) => Watched.Add(sensorId);

    private static void Observe(SensorStore store)
    {
        foreach (var sensor in store.Sensors)
        {
            switch (sensor.Kind)
            {
                case SensorKind.Fan:
                    FanScale.Observe(sensor);
                    break;
                case SensorKind.Power:
                    PowerScale.Observe(sensor);
                    break;
            }
        }

        foreach (var id in Watched)
        {
            if (store.SensorsById.TryGetValue(id, out var sensor))
            {
                BarPeakScale.Observe(sensor);
            }
        }
    }
}
