using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Customization;

/// <summary>One sensor of a device that is gone.</summary>
/// <param name="Name">The name the hardware gave it, never the user's.</param>
public sealed record GoneSensor(string Id, string Name, SensorKind Kind);

/// <summary>
/// Finds, for all sensors of a graphics card (or board, processor, drive) that is gone, the same ones of its successor: the
/// same kind of reading with the same name, or with another maker's name for it. Nothing that only looks alike.
/// </summary>
public static class SensorCounterparts
{
    /// <summary>Names of one reading of a graphics card, best first: the names the app itself looks for.</summary>
    private static readonly (SensorKind Kind, IReadOnlyList<string> Names)[] GpuNames =
    [
        (SensorKind.Temperature, CoolerScreenLayout.GpuTemperatureNames),
        (SensorKind.Temperature, ["GPU Memory Junction", "GPU Memory"]), // NVIDIA's and AMD's name
        (SensorKind.Load, ["GPU Core", "D3D 3D"]),
        (SensorKind.Power, ["GPU Package", "GPU Power", "GPU Core"]),
        (SensorKind.SmallData, ["GPU Memory Used", "D3D Dedicated Memory Used"]), // the driver's own reading or Windows'
        (SensorKind.SmallData, ["GPU Memory Total", "D3D Dedicated Memory Total"]),
        (SensorKind.Fan, ["GPU Fan", "GPU Fan 1"]), // numbered where there are several
        (SensorKind.Control, ["GPU Fan", "GPU Fan 1"]),
    ];

    /// <summary>Old id → the new device's sensor. One without a counterpart is left out.</summary>
    /// <param name="gone">All known sensors of the old device, used or not: each keeps its exact counterpart from the others.</param>
    /// <param name="there">The new device's sensors.</param>
    /// <param name="chosen">Old id → new id, picked by the user (<see cref="SensorCustomizations.Chosen"/>): no other old name gets those.</param>
    public static IReadOnlyDictionary<string, SensorCandidate> Match(
        IReadOnlyCollection<GoneSensor> gone, IReadOnlyCollection<SensorCandidate> there, IReadOnlyDictionary<string, string>? chosen = null)
    {
        ArgumentNullException.ThrowIfNull(gone);
        ArgumentNullException.ThrowIfNull(there);
        gone = [.. gone.Select(g => g with { Name = Model.GpuNames.ReadingName(g.Id, g.Kind, g.Name) })];
        there = [.. there.Select(c => c with { Name = Model.GpuNames.ReadingName(c.Id, c.Kind, c.Name) })];
        var result = new Dictionary<string, SensorCandidate>(StringComparer.Ordinal);
        var taken = new HashSet<string>(StringComparer.Ordinal);
        foreach (var old in gone)
        {
            if (chosen?.GetValueOrDefault(old.Id) is { } id && there.FirstOrDefault(c => c.Id == id && c.Kind == old.Kind) is { } picked)
            {
                result[old.Id] = picked;
                if (Is(picked.Name, old.Name))
                {
                    taken.Add(id);
                }
            }
        }

        // The ones with the same number first, or of several with one name another would take their place.
        foreach (var sameNumber in new[] { true, false })
        {
            foreach (var old in gone.Where(g => !result.ContainsKey(g.Id)))
            {
                if (there.FirstOrDefault(c => c.Kind == old.Kind && Is(c.Name, old.Name) && !taken.Contains(c.Id)
                        && (!sameNumber || SensorMatcher.Tail(c.Id) == SensorMatcher.Tail(old.Id))) is { } found)
                {
                    result[old.Id] = found;
                    taken.Add(found.Id);
                }
            }
        }

        // A sensor picked for another reading (there is no hot spot, so the core) goes to its own old one too, but to no lookalike.
        taken.UnionWith(result.Values.Select(c => c.Id));

        // The old names in the order of the list too: of "GPU Power" and "GPU Core" the first gets the only "GPU Package".
        foreach (var (kind, names) in GpuNames)
        {
            foreach (var old in names.SelectMany(n => gone.Where(g => g.Kind == kind && Is(g.Name, n) && !result.ContainsKey(g.Id))).ToList())
            {
                if (names.SelectMany(n => there.Where(c => c.HardwareKind == HardwareKind.Gpu && c.Kind == kind && Is(c.Name, n)))
                    .FirstOrDefault(c => !taken.Contains(c.Id)) is { } found)
                {
                    result[old.Id] = found;
                    taken.Add(found.Id);
                }
            }
        }

        return result;
    }

    /// <summary>"lhm:/gpu-nvidia/0/temperature/0" → "lhm:/gpu-nvidia/0"; null for an id that isn't made like that.</summary>
    public static string? HardwareIdOf(string sensorId)
    {
        ArgumentNullException.ThrowIfNull(sensorId);
        if (SensorMatcher.KindFromId(sensorId) is null)
        {
            return null;
        }

        var end = sensorId.LastIndexOf('/', sensorId.LastIndexOf('/') - 1);
        return end > 0 && !sensorId[..end].EndsWith('/') && !sensorId[..end].EndsWith(':') ? sensorId[..end] : null;
    }

    private static bool Is(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);
}
