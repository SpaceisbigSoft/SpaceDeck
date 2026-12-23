using System.Text.RegularExpressions;
using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Readings;

/// <summary>
/// One load for a processor core with several threads: that of its busiest thread. The average would call a core "50 %"
/// that has no time left for the program it runs, and the first thread alone "0 %" while the second one works.
/// </summary>
public static partial class CoreLoads
{
    [GeneratedRegex(@"^(?<core>(CPU )?([PE]-)?Core #[0-9]{1,5}) Thread #[0-9]{1,5}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ThreadName();

    /// <summary>The cores with two or more thread loads: the core's name and its threads' places in the list.</summary>
    public static IReadOnlyList<(string Name, IReadOnlyList<int> Threads)> Group(IReadOnlyList<SensorInfo> sensors)
    {
        ArgumentNullException.ThrowIfNull(sensors);
        return [.. Enumerable.Range(0, sensors.Count)
            .Where(i => sensors[i].Kind == SensorKind.Load)
            .Select(i => (Index: i, Match: ThreadName().Match(sensors[i].Name)))
            .Where(x => x.Match.Success)
            .GroupBy(x => (sensors[x.Index].HardwareId, Core: x.Match.Groups["core"].Value))
            .Where(g => g.Count() > 1)
            .Select(g => (g.Key.Core, (IReadOnlyList<int>)[.. g.Select(x => x.Index)]))];
    }

    /// <summary>The highest of the threads' loads; null when none has a reading.</summary>
    public static float? Busiest(IEnumerable<float?> loads)
    {
        ArgumentNullException.ThrowIfNull(loads);
        return loads.Where(l => l is { } v && float.IsFinite(v)).Max();
    }
}
