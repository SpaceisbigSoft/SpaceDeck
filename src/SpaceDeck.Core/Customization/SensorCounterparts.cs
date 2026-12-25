using System.Globalization;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Customization;

/// <summary>One sensor of a device that is gone.</summary>
/// <param name="Name">The name the hardware gave it, never the user's.</param>
public sealed record GoneSensor(string Id, string Name, SensorKind Kind);

/// <summary>What uses one sensor, counted.</summary>
/// <param name="HasOwnLimits">The new sensor has alert limits of its own already: those stay, the old sensor's go.</param>
public sealed record SensorUses(int Tiles = 0, bool Limits = false, bool HasOwnLimits = false, int Rules = 0, int Calculated = 0, bool History = false)
{
    public bool IsEmpty => Tiles == 0 && !Limits && Rules == 0 && Calculated == 0 && !History;

    /// <summary>"2 tiles, alert limits, 1 switching rule".</summary>
    public string Text => string.Join(", ", new[]
    {
        Count(Tiles, "tile"),
        !Limits ? null : HasOwnLimits ? "alert limits (the new sensor keeps its own)" : "alert limits",
        Count(Rules, "switching rule"),
        Count(Calculated, "calculated sensor"),
        History ? "History" : null,
    }.OfType<string>());

    private static string? Count(int n, string one) => n == 0 ? null : string.Create(CultureInfo.InvariantCulture, $"{n} {one}{(n == 1 ? "" : "s")}");
}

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
        (SensorKind.Fan, ["GPU Fan", "GPU Fan 1"]), // numbered where there are several
        (SensorKind.Control, ["GPU Fan", "GPU Fan 1"]),
    ];

    /// <summary>Old id → the new device's sensor. One without a counterpart is left out.</summary>
    /// <param name="gone">All known sensors of the old device, used or not: each keeps its exact counterpart from the others.</param>
    /// <param name="there">The new device's sensors.</param>
    public static IReadOnlyDictionary<string, SensorCandidate> Match(IReadOnlyCollection<GoneSensor> gone, IReadOnlyCollection<SensorCandidate> there)
    {
        ArgumentNullException.ThrowIfNull(gone);
        ArgumentNullException.ThrowIfNull(there);
        var result = new Dictionary<string, SensorCandidate>(StringComparer.Ordinal);
        var taken = new HashSet<string>(StringComparer.Ordinal);
        foreach (var old in gone)
        {
            var same = there.Where(c => c.Kind == old.Kind && Is(c.Name, old.Name) && !taken.Contains(c.Id)).ToList();
            if ((same.Find(c => SensorMatcher.Tail(c.Id) == SensorMatcher.Tail(old.Id)) ?? same.FirstOrDefault()) is { } found)
            {
                result[old.Id] = found;
                taken.Add(found.Id);
            }
        }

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
