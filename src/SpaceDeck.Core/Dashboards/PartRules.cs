using System.Text.RegularExpressions;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Dashboards;

/// <summary>
/// Which rows of a section stand where, and what each shows: the order (<see cref="TileSpec.RowOrder"/>), the big numbers
/// (<see cref="TileSpec.BigRows"/>), the peaks and the bars of a dashboard group (<see cref="SectionLayouts.Part"/>). Rows
/// go by their automatic names; in a group a list that is null means the defaults here, an empty one means none.
/// </summary>
public static partial class PartRules
{
    // The keys of a processor's cores as a whole; a single core has its own ("P-Core 1", "Core 3").
    public const string PCores = "P-cores";
    public const string ECores = "E-cores";
    public const string Cores = "Cores";

    /// <summary>The CMOS battery's row, whatever the board calls it.</summary>
    public const string CmosBattery = "CMOS battery";

    /// <summary>Clocks this close to the highest one (1 %) count as the same.</summary>
    private const double SameClock = 0.99;

    [GeneratedRegex("^(?<type>[PE]-)?Core (?<number>[0-9]+)$", RegexOptions.CultureInvariant)]
    private static partial Regex CoreRow();

    /// <summary>The rows shown as a big number when the section says nothing about it.</summary>
    public static IReadOnlyList<string> DefaultBig(string? section) => section switch
    {
        "cpu" => ["Temperature", "Load", "Power"],
        "gpu" => ["Temperature", "Hot spot", "Load"],
        _ => [],
    };

    /// <summary>A group's own order, where it isn't the list's: the rows at the start and those at the end.</summary>
    private static (string[] First, string[] Last) DefaultOrder(string? section) => section switch
    {
        "cpu" => (["Temperature", "Load", "Power", "Coolant"], ["Vcore"]),
        "gpu" => (["Temperature", "Hot spot", "Load", "VRAM used", "Power", "Fan", "Core clock", "Memory clock"], []),
        "memory" => ([], ["Available"]),
        _ => ([], []),
    };

    /// <summary>"P-cores" for "P-Core 1", "Cores" for "Core 3"; null for a row that isn't a core.</summary>
    public static string? CoreGroupOf(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return CoreRow().Match(key) is not { Success: true } core ? null : core.Groups["type"].Value switch
        {
            "P-" => PCores,
            "E-" => ECores,
            _ => Cores,
        };
    }

    /// <summary>"16" for "E-Core 16"; empty for a row that isn't a core.</summary>
    public static string CoreNumberOf(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return CoreRow().Match(key).Groups["number"].Value;
    }

    /// <summary>
    /// A group's rows in the order they are shown; a list stays as it is (the new look orders that one itself). Rows the
    /// user's order doesn't name follow in their automatic order. Headings (drives, network adapters) stay where they are and
    /// keep their own rows under them.
    /// </summary>
    /// <param name="rows">In the automatic order of the list.</param>
    /// <param name="keyOf">A row's automatic name.</param>
    public static IReadOnlyList<T> Sort<T>(IReadOnlyList<T> rows, Func<T, string> keyOf, Func<T, bool> isHeading, TileSpec spec)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(keyOf);
        ArgumentNullException.ThrowIfNull(isHeading);
        ArgumentNullException.ThrowIfNull(spec);
        if (!SectionLayouts.IsPart(spec.Layout))
        {
            return rows;
        }

        var (first, last) = DefaultOrder(spec.Section);
        IReadOnlyList<string> chosen = spec.RowOrder ?? [];
        var block = 0;

        // OrderBy keeps equal ones as they were.
        return
        [
            .. rows.Select(r => (Row: r, Key: keyOf(r), IsHeading: isHeading(r), Block: isHeading(r) ? ++block : block)).ToList()
                .OrderBy(r => r.Block)
                .ThenBy(r => r.IsHeading ? 0 : 1)
                .ThenBy(r => Rank(chosen, r.Key))
                .ThenBy(r => IndexOf(last, r.Key))
                .ThenBy(r => Rank(first, r.Key))
                .Select(r => r.Row),
        ];

        static int Rank(IReadOnlyList<string> names, string key) => IndexOf(names, key) is >= 0 and var place ? place : int.MaxValue;
    }

    /// <summary>
    /// Which of the rows (by index) are a big number: those named, at most <see cref="SectionLayouts.MaxBigRows"/>, in the
    /// rows' order. A name that isn't there counts for nothing.
    /// </summary>
    /// <param name="keys">The rows' names in the order shown, without the cores.</param>
    public static IReadOnlyList<int> Big(IReadOnlyList<string> keys, TileSpec spec)
    {
        ArgumentNullException.ThrowIfNull(keys);
        ArgumentNullException.ThrowIfNull(spec);
        var names = (spec.BigRows ?? DefaultBig(spec.Section)).Where(n => keys.Contains(n)).Distinct(StringComparer.Ordinal).Take(SectionLayouts.MaxBigRows).ToList();
        return [.. Enumerable.Range(0, keys.Count).Where(i => names.Contains(keys[i])).Take(SectionLayouts.MaxBigRows)];
    }

    /// <summary>
    /// A bar can say something about this kind of reading. Not about a clock or a Vcore, which have no full scale, nor about
    /// the CMOS battery, which only has a minimum.
    /// </summary>
    /// <param name="nominal">A voltage rail's nominal value.</param>
    public static bool CanHaveBar(SensorKind kind, double? nominal) => kind switch
    {
        SensorKind.Clock or SensorKind.TimeSpan => false,
        SensorKind.Voltage => nominal is { } n && n != 0 && !VoltageRails.IsBattery(n),
        _ => true,
    };

    /// <summary>Whether a row of a group has its bar.</summary>
    /// <param name="hasTotal">Memory whose total is known.</param>
    public static bool ShowsBar(TileSpec spec, string key, SensorKind kind, double? nominal, bool hasTotal)
    {
        ArgumentNullException.ThrowIfNull(spec);
        return CanHaveBar(kind, nominal) && (spec.BarRows is { } rows ? rows.Contains(key)
            : key != "Available" && (kind == SensorKind.Voltage || SectionBars.KindOf(kind, hasTotal) != SectionBars.HighestKey));
    }

    /// <summary>Whether a row of a group has its number: always without a bar.</summary>
    public static bool ShowsNumber(TileSpec spec, string key, bool showsBar)
    {
        ArgumentNullException.ThrowIfNull(spec);
        return !showsBar || spec.BarNumberRows is not { } rows || rows.Contains(key);
    }

    /// <summary>Whether a row (or a group of cores) of a group has its peak. A rail shows how far off it is there instead.</summary>
    public static bool ShowsPeak(TileSpec spec, string key, double? nominal = null)
    {
        ArgumentNullException.ThrowIfNull(spec);
        return spec.PeakRows is { } rows ? rows.Contains(key) : nominal is null && key is not ("Memory clock" or "Available");
    }

    /// <summary>"5,677 MHz" when all run alike, else "up to 4,382 MHz"; a dash while none has a reading, empty without cores.</summary>
    public static string ClockText(IReadOnlyList<float?> megahertz, IFormatProvider? culture = null)
    {
        ArgumentNullException.ThrowIfNull(megahertz);
        if (megahertz.Count == 0)
        {
            return "";
        }

        var known = megahertz.OfType<float>().Where(float.IsFinite).ToList();
        if (known.Count == 0)
        {
            return SectionText.Dash;
        }

        var highest = known.Max();
        var text = SectionText.Of(SensorKind.Clock, highest, null, null, TemperatureUnit.Celsius, culture);
        return known.Min() >= highest * SameClock ? text : "up to " + text;
    }

    /// <summary>Which cores stand out as the hottest: those that show the highest number. None when all of them show the same.</summary>
    public static IReadOnlyList<bool> Hottest(IReadOnlyList<float?> celsius, TemperatureUnit unit)
    {
        ArgumentNullException.ThrowIfNull(celsius);
        var shown = celsius.Select(c => c is { } v && float.IsFinite(v)
            ? MathF.Round(unit == TemperatureUnit.Fahrenheit ? UnitFormatter.CelsiusToFahrenheit(v) : v)
            : (float?)null).ToList();
        var highest = shown.Max();
        var differ = shown.Any(s => s < highest);
        return [.. shown.Select(s => differ && s == highest)];
    }

    /// <summary>Height of a group in pixels, with the cores in lines of <paramref name="coresPerLine"/>: what a new one is sized by.</summary>
    /// <param name="coreGroups">The number of cores of each kind.</param>
    public static double Height(int bigRows, IReadOnlyList<int> coreGroups, int rows, int coresPerLine = 8)
    {
        ArgumentNullException.ThrowIfNull(coreGroups);
        return 34 // the line above and the heading
            + (bigRows > 0 ? 134 : 0)
            + coreGroups.Sum(cores => 21 + (21 * Math.Ceiling(cores / (double)coresPerLine)))
            + (rows * 26)
            + 8;
    }

    private static int IndexOf(IReadOnlyList<string> names, string key)
    {
        for (var i = 0; i < names.Count; i++)
        {
            if (names[i] == key)
            {
                return i;
            }
        }

        return -1;
    }
}
