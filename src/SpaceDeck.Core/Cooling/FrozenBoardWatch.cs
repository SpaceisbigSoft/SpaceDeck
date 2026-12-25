using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Cooling;

/// <summary>
/// Notices a motherboard chip that hands out the same old values again and again. It does that without an error when another
/// program holds the chip (measured on 2026-12-24: 7 to 23 seconds), so a pump speed that looks fine can be an old one. The
/// speed alone can't show it, as a steady pump repeats itself too; that all voltages, temperatures and speeds of a chip stay
/// the same to the last bit does. Not thread-safe.
/// </summary>
public sealed class FrozenBoardWatch
{
    /// <summary>Unchanged for this long, and in this many readings in a row, isn't chance.</summary>
    public static readonly TimeSpan FrozenAfter = TimeSpan.FromSeconds(5);

    public const int FrozenReadings = 3;

    /// <summary>With fewer values than this (zero doesn't count: an empty header stays at zero), nobody can tell.</summary>
    public const int MinValues = 8;

    public const int MinVoltages = 3;

    private Chip[] _chips = [];

    private sealed class Chip(int[] sensors, int[] voltages, int[] pumps)
    {
        public int[] Sensors { get; } = sensors;

        public int[] Voltages { get; } = voltages;

        public int[] Pumps { get; } = pumps;

        /// <summary>The values that are repeated; null before the first ones that can be judged.</summary>
        public float?[]? Repeated { get; set; }

        public TimeSpan Since { get; set; }

        public int Readings { get; set; }
    }

    /// <summary>Takes a new catalog and starts over.</summary>
    /// <param name="pumpHeaders">The pump headers, as indexes into the catalog's sensors: only their chips are looked at.</param>
    public void SetSensors(SensorCatalog catalog, int[] pumpHeaders)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(pumpHeaders);
        _chips = [.. pumpHeaders.GroupBy(p => catalog.Sensors[p].HardwareId, StringComparer.Ordinal).Select(pumps =>
        {
            var sensors = catalog.Sensors.Index().Where(s => s.Item.HardwareId == pumps.Key).ToList();
            return new Chip([.. sensors.Select(s => s.Index)], [.. sensors.Where(s => s.Item.Kind == SensorKind.Voltage).Select(s => s.Index)], [.. pumps]);
        })];
    }

    /// <summary>Takes a poll's values. True when a pump header's chip only repeats itself, so that they say nothing about now.</summary>
    public bool Look(IReadOnlyList<float?> values, TimeSpan now)
    {
        ArgumentNullException.ThrowIfNull(values);
        var frozen = false;
        foreach (var chip in _chips)
        {
            if (!CanTell(chip))
            {
                chip.Repeated = null;
                continue;
            }

            float?[] current = [.. chip.Sensors.Select(Value)];
            if (chip.Repeated is { } repeated && current.AsSpan().SequenceEqual(repeated))
            {
                chip.Readings++;
            }
            else
            {
                (chip.Repeated, chip.Since, chip.Readings) = (current, now, 1);
            }

            frozen |= chip.Readings >= FrozenReadings && now - chip.Since >= FrozenAfter;
        }

        return frozen;

        float? Value(int i) => i < values.Count ? values[i] : null;
        bool IsThere(int i) => Value(i) is { } v && float.IsFinite(v) && v != 0;
        bool CanTell(Chip chip) => chip.Pumps.All(p => Value(p) is not null) && chip.Pumps.Any(IsThere)
            && chip.Sensors.Count(IsThere) >= MinValues && chip.Voltages.Count(IsThere) >= MinVoltages;
    }
}
