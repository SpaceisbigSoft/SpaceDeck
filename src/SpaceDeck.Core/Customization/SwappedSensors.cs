using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Customization;

/// <summary>
/// What a sensor id was before another device took it over: ids count from 0 per maker, so a new card of the same maker gets
/// the old one's, often for other readings.
/// </summary>
public sealed class SwappedSensor
{
    public string Name { get; set; } = "";

    public SensorKind Kind { get; set; }

    /// <summary>The device that is gone.</summary>
    public string Hardware { get; set; } = "";

    /// <summary>What was set for this id when the devices changed (<see cref="SensorSettings.KeysOf"/>): meant for the old device's sensor.</summary>
    public List<string> Settings { get; set; } = [];

    /// <summary>The user decided about these settings, or they need no decision. The entry then only says what the id was.</summary>
    public bool Settled { get; set; }
}

/// <summary>One sensor of the list that has just arrived.</summary>
public sealed record SensorNow(string Id, string Name, SensorKind Kind, string Hardware);

/// <summary>Notices ids that belong to another device now (<see cref="SensorCustomizations.Swapped"/>).</summary>
public static class SwappedSensors
{
    /// <summary>Takes in a sensor list, before <see cref="SensorCustomizations.Known"/> is overwritten with it. True when something changed.</summary>
    /// <param name="settingsOf">What is set for an id now.</param>
    public static bool Track(SensorCustomizations data, IEnumerable<SensorNow> sensors, Func<string, IReadOnlyList<string>> settingsOf)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(sensors);
        ArgumentNullException.ThrowIfNull(settingsOf);
        var changed = false;
        foreach (var now in sensors)
        {
            var entry = data.Swapped.GetValueOrDefault(now.Id);
            if (entry is { Settled: false })
            {
                if (IsSameDevice(entry.Hardware, now.Hardware))
                {
                    data.Swapped.Remove(now.Id); // the old one is back, and its settings fit again
                    changed = true;
                }

                continue; // still another one: the settings are the first one's
            }

            if (data.Known.GetValueOrDefault(now.Id) is { } known && !IsSameDevice(known.Hardware, now.Hardware))
            {
                List<string> settings = [.. settingsOf(now.Id)];
                data.Swapped[now.Id] = new SwappedSensor
                {
                    Name = known.Name, Kind = known.Kind, Hardware = known.Hardware,
                    Settings = settings,
                    Settled = settings.Count == 0 || (known.Kind == now.Kind && known.Name.Equals(now.Name, StringComparison.OrdinalIgnoreCase)), // nothing set, or the same reading
                };
                changed = true;
            }
        }

        return changed;
    }

    private static bool IsSameDevice(string a, string b) => TiedHardware.IsSame(a, b); // also when a name says no model
}

/// <summary>What is said while settings go by another reading than the one they were made for.</summary>
/// <param name="NewDevice">Short names, as in "RTX 4070".</param>
/// <param name="Limits">How many sensors' alert limits.</param>
/// <param name="Rules">Switching rules.</param>
/// <param name="Others">Calculated sensors, History's sensors, names and corrections.</param>
public sealed record SwapNotice(string OldDevice, string NewDevice, int Limits, int Rules, int Others)
{
    /// <summary>"RTX 4070 numbers its sensors differently than RTX 3060 Ti: 1 alert limit and 1 switching rule now go by another reading."</summary>
    public string Text
    {
        get
        {
            var parts = new[] { SensorUses.Count(Limits, "alert limit"), SensorUses.Count(Rules, "switching rule"), SensorUses.Count(Others, "other setting") }.OfType<string>().ToList();
            var list = parts.Count == 1 ? parts[0] : $"{string.Join(", ", parts.SkipLast(1))} and {parts[^1]}";
            return $"{NewDevice} numbers its sensors differently than {OldDevice}: {list} now {(Limits + Rules + Others == 1 ? "goes" : "go")} by another reading.";
        }
    }
}
