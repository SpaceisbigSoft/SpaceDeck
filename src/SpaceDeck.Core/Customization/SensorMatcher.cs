using System.Globalization;
using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Customization;

/// <summary>A sensor that could replace a missing one.</summary>
/// <param name="HardwareKind">What it belongs to; null = judged by its id alone.</param>
public sealed record SensorCandidate(string Id, string Name, SensorKind Kind, string Hardware, HardwareKind? HardwareKind = null);

/// <summary>
/// Suggests replacements for a sensor that disappeared (GPU/drive swapped, BIOS update renumbered a chip), so tiles and
/// alerts can be re-linked in one click. Only sensors of the same kind on the same kind of hardware qualify: a processor's
/// temperature is no match for a graphics card's.
/// </summary>
public static class SensorMatcher
{
    /// <summary>"E-Core #2" before "E-Core #10".</summary>
    private static readonly StringComparer ByName = StringComparer.Create(CultureInfo.InvariantCulture, CompareOptions.IgnoreCase | CompareOptions.NumericOrdering);

    public static IReadOnlyList<SensorCandidate> Suggest(string missingId, KnownSensor? known, IEnumerable<SensorCandidate> candidates, int max = 6) =>
        Rank(missingId, known, candidates, isSameHardware: true, max);

    /// <summary>The same kind of reading on other hardware: to choose from, never to be called a match.</summary>
    public static IReadOnlyList<SensorCandidate> OnOtherHardware(string missingId, KnownSensor? known, IEnumerable<SensorCandidate> candidates, int max = 12) =>
        Rank(missingId, known, candidates, isSameHardware: false, max);

    /// <summary>
    /// Whether what was set for the missing sensor itself (alert limits, name, correction) still makes sense on this one: the
    /// same kind of reading on the same kind of hardware.
    /// </summary>
    public static bool IsAlike(string missingId, KnownSensor? known, SensorCandidate candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        return (known?.Kind ?? KindFromId(missingId)) == candidate.Kind && IsSameHardware(missingId, candidate);
    }

    /// <summary>The same kind of hardware: a graphics card for a graphics card, whoever made it.</summary>
    /// <param name="missingId">The id of a sensor, or of the hardware itself.</param>
    public static bool IsSameHardware(string missingId, SensorCandidate candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        var family = Family(missingId);
        return family == Family(candidate.Id) || family == FamilyOf(candidate.HardwareKind);
    }

    private static IReadOnlyList<SensorCandidate> Rank(string missingId, KnownSensor? known, IEnumerable<SensorCandidate> candidates, bool isSameHardware, int max)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        var kind = known?.Kind ?? KindFromId(missingId);
        if (kind is null)
        {
            return [];
        }

        var tail = Tail(missingId);
        var name = known?.Name ?? "";

        return
        [
            .. candidates
                .Where(c => c.Kind == kind && c.Id != missingId && IsSameHardware(missingId, c) == isSameHardware)
                .Select(c => (Candidate: c, Score: Score(c, name, tail)))
                .OrderByDescending(x => x.Score)
                .ThenBy(x => x.Candidate.Name, ByName)
                .Take(max)
                .Select(x => x.Candidate),
        ];
    }

    private static double Score(SensorCandidate c, string name, string tail)
    {
        var score = 0.0;
        if (name.Length > 0)
        {
            if (string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                score += 5;
            }
            else
            {
                score += 3 * Similarity(c.Name, name);
            }
        }

        if (Tail(c.Id) == tail)
        {
            score += 0.5;
        }

        return score;
    }

    /// <summary>Shared words / all words, case-insensitive (0–1).</summary>
    internal static double Similarity(string a, string b)
    {
        static HashSet<string> Words(string s) =>
            s.Split(new[] { ' ', '#', '-', '_', '(', ')' }, StringSplitOptions.RemoveEmptyEntries)
             .Select(w => w.ToUpperInvariant())
             .ToHashSet();

        var wa = Words(a);
        var wb = Words(b);
        if (wa.Count == 0 || wb.Count == 0)
        {
            return 0;
        }

        var shared = wa.Count(wb.Contains);
        return shared / (double)wa.Union(wb).Count();
    }

    /// <summary>The word <see cref="Family"/> has for hardware of this kind; null when there is none.</summary>
    private static string? FamilyOf(HardwareKind? kind) => kind switch
    {
        HardwareKind.Gpu => "gpu",
        HardwareKind.Cpu => "cpu",
        HardwareKind.Storage => "storage",
        HardwareKind.Motherboard or HardwareKind.SuperIo or HardwareKind.EmbeddedController => "board",
        HardwareKind.Memory => "memory",
        HardwareKind.Cooler => "cooler",
        HardwareKind.Network => "network",
        HardwareKind.Battery => "battery",
        HardwareKind.Psu => "psu",
        _ => null,
    };

    /// <summary>"gpu", "cpu", "storage", "board" or the first id segment: "/gpu-nvidia/0/…" → "gpu".</summary>
    internal static string Family(string id)
    {
        // Ids are prefixed by their source ("lhm:/gpu-nvidia/0/…"); the family is the first path segment after it.
        var path = id[(id.IndexOf(':', StringComparison.Ordinal) + 1)..];
        var first = path.TrimStart('/').Split('/', 2)[0].ToUpperInvariant();
        return first switch
        {
            _ when first.Contains("GPU", StringComparison.Ordinal) => "gpu",
            _ when first.Contains("CPU", StringComparison.Ordinal) => "cpu",
            "NVME" or "HDD" or "SSD" or "ATA" or "SCSI" => "storage",
            "LPC" or "MAINBOARD" or "MOTHERBOARD" => "board",
            "RAM" or "VRAM" or "MEMORY" => "memory", // LibreHardwareMonitor's virtual memory, not a card's
            "NIC" => "network",
            "LIANLI" => "cooler",
            _ => first.ToLowerInvariant(),
        };
    }

    /// <summary>The last two id segments, e.g. "temperature/0".</summary>
    internal static string Tail(string id)
    {
        var parts = id.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 2 ? $"{parts[^2]}/{parts[^1]}".ToUpperInvariant() : id.ToUpperInvariant();
    }

    /// <summary>Kind from an LHM id's type segment ("/…/temperature/0"), when the sensor was never seen.</summary>
    public static SensorKind? KindFromId(string id)
    {
        var parts = id.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2)
        {
            return null;
        }

        return parts[^2].ToUpperInvariant() switch
        {
            "TEMPERATURE" => SensorKind.Temperature,
            "VOLTAGE" => SensorKind.Voltage,
            "FAN" => SensorKind.Fan,
            "CONTROL" => SensorKind.Control,
            "POWER" => SensorKind.Power,
            "LOAD" => SensorKind.Load,
            "CLOCK" => SensorKind.Clock,
            "CURRENT" => SensorKind.Current,
            "DATA" => SensorKind.Data,
            "SMALLDATA" => SensorKind.SmallData,
            "THROUGHPUT" => SensorKind.Throughput,
            "LEVEL" => SensorKind.Level,
            "FLOW" => SensorKind.Flow,
            "FREQUENCY" => SensorKind.Frequency,
            "FACTOR" => SensorKind.Factor,
            "TIMESPAN" => SensorKind.TimeSpan,
            "ENERGY" => SensorKind.Energy,
            "NOISE" => SensorKind.Noise,
            "HUMIDITY" => SensorKind.Humidity,
            _ => null,
        };
    }
}
