using System.Globalization;

namespace SpaceDeck.Core.Model;

/// <summary>What the user is told about misread fan and pump speeds (<see cref="SpeedGlitchFilter"/>): a line in Diagnostics.</summary>
public static class FanMisreads
{
    /// <summary>Source name of the status entry (always <see cref="SourceStatus.Ok"/>: the readings shown are fine).</summary>
    public const string StatusSource = "fans";

    /// <summary>From this share on it is more than the odd misread: the signal comes and goes.</summary>
    public const double ManyShare = 0.10;

    /// <summary>Fans named at most; the rest are counted.</summary>
    private const int MaxNamed = 4;

    /// <summary>The line for one hour of <paramref name="readings"/> readings, most misreads first; null when there were none.</summary>
    public static string? Describe(IReadOnlyList<(string Name, int Count)> dropped, int readings)
    {
        ArgumentNullException.ThrowIfNull(dropped);
        if (dropped.Count == 0 || readings <= 0)
        {
            return null;
        }

        var sorted = dropped.OrderByDescending(d => d.Count).ToList();
        var parts = sorted.Take(MaxNamed).Select(d => string.Create(CultureInfo.InvariantCulture, $"{d.Name} {d.Count}")).ToList();
        if (sorted.Count > MaxNamed)
        {
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"{sorted.Count - MaxNamed} more"));
        }

        var line = $"Odd fan speed readings left out in the last hour: {string.Join(", ", parts)}.";
        var many = sorted.Where(d => d.Count >= readings * ManyShare).Take(MaxNamed).Select(d => d.Name).ToList();
        return many.Count == 0
            ? line
            : $"{line} The signal of {string.Join(", ", many)} comes and goes: check that its plug sits firmly and that the fan or pump runs.";
    }
}
