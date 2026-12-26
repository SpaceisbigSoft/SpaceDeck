using System.Globalization;
using System.Text.RegularExpressions;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Formatting;

/// <summary>What a list says when its search or filter leaves nothing, and the button that brings the rows back.</summary>
/// <param name="Button">Null when clearing wouldn't help.</param>
public sealed record EmptyList(string Text, string? Button = null);

/// <summary>Words of the sensor tables and pickers in the new look.</summary>
public static partial class SensorWords
{
    /// <summary>A sensor's type in plain words ("SmallData" is no word).</summary>
    public static string For(SensorKind kind) => kind switch
    {
        SensorKind.Control => "Fan duty",
        SensorKind.Data or SensorKind.SmallData => "Data",
        SensorKind.TemperatureDifference => "Temperature difference",
        SensorKind.TimeSpan => "Time",
        SensorKind.Timing => "Memory timing",
        _ => kind.ToString(),
    };

    /// <summary>One item of a filter in a sentence: "No temperature matches…".</summary>
    public static string OneOf(string category) => category switch
    {
        "Temperatures" => "temperature",
        "Voltages" => "voltage",
        "Fans" => "fan",
        "Power" => "power reading",
        "Clocks" => "clock",
        "Load" => "load",
        "Data" => "data reading",
        _ => "sensor",
    };

    /// <summary>Names what was searched and in which filter; the button clears exactly what is set.</summary>
    /// <param name="one">What the list holds under the chosen filter: "sensor", "temperature", "spinning fan".</param>
    /// <param name="isFiltered">Something other than the search hides rows.</param>
    public static EmptyList Empty(string one, string? search, bool isFiltered)
    {
        var words = search?.Trim() ?? "";
        return (words.Length > 0, isFiltered) switch
        {
            (true, true) => new($"No {one} matches “{words}”.", "Clear search and filter"),
            (true, false) => new($"No {one} matches “{words}”.", "Clear search"),
            (false, true) => new($"No {one} here.", "Clear filter"),
            _ => new($"No {one} yet."),
        };
    }

    /// <summary>
    /// The lowest or highest reading beside the current one: without the unit the current one has. Speeds change
    /// their unit with the size of the number, and so do times, so they keep it.
    /// </summary>
    public static string WithoutUnit(SensorKind kind, string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var space = text.IndexOf(' ', StringComparison.Ordinal);
        return kind is SensorKind.Throughput or SensorKind.TimeSpan || space < 0 ? text : text[..space];
    }

    /// <summary>
    /// A limit as a column of its own says it: "warns below 11.4 or above 12.6 V", "warns if it stops". The unit once, at the
    /// end; percentages of memory and speeds have theirs already.
    /// </summary>
    /// <param name="unit">The unit of the reading, "°C"; empty = none.</param>
    public static string LimitInFull(string limit, string unit)
    {
        ArgumentNullException.ThrowIfNull(limit);
        limit = WithVerb(limit);
        return string.IsNullOrEmpty(unit) || limit.Length == 0 ? limit
            : limit.EndsWith(OrLess, StringComparison.Ordinal) ? $"{limit[..^OrLess.Length]} {unit}{OrLess}"
            : char.IsAsciiDigit(limit[^1]) ? $"{limit} {unit}"
            : limit;
    }

    /// <summary>The end of "if it stops (200 or less)".</summary>
    private const string OrLess = " or less)";

    /// <summary>
    /// "Sensors shown: 156, and 1 calculated". The status line counts no calculated ones, so the first number is the one it says.
    /// </summary>
    /// <param name="shown">All that are shown, calculated ones too.</param>
    public static string Shown(int shown, int calculated) =>
        string.Create(CultureInfo.InvariantCulture, $"Sensors shown: {shown - calculated}{(calculated > 0 ? $", and {calculated} calculated" : "")}");

    /// <summary>
    /// A limit for the line under a name, where the numbers must not be cut off: "warns outside 11.4–12.6" for "warns below
    /// 11.4 or above 12.6". Of two such ranges the critical one: it is said only once it is passed.
    /// </summary>
    public static string ShortLimit(string limit)
    {
        ArgumentNullException.ThrowIfNull(limit);
        limit = WithVerb(limit);
        var text = BelowOrAbove().Replace(limit, "outside $1–");
        var critical = text.LastIndexOf("critical outside ", StringComparison.Ordinal);
        return critical > 0 ? text[critical..]
            : text.Replace("warns at ", "warns ", StringComparison.Ordinal).Replace("critical from ", "critical ", StringComparison.Ordinal);
    }

    /// <summary>"if it stops" says enough beside a bar only.</summary>
    private static string WithVerb(string limit) => limit.StartsWith("if ", StringComparison.Ordinal) ? "warns " + limit : limit;

    /// <summary>
    /// The small line under a name. It is cut off at its end, so what no other column says comes first: what is wrong, the
    /// type, the limit, since when there is no reading (the top of the window says that too when all stopped).
    /// </summary>
    /// <param name="problem">What is wrong, in full; null or empty = nothing.</param>
    /// <param name="kind">Null = not said, where the page's heading says it and the room is needed.</param>
    /// <param name="limit">The limit in full while it has no column; else null.</param>
    /// <param name="rest">Whatever else there is to say.</param>
    /// <param name="inFull">For the tooltip: nothing shortened.</param>
    public static string Detail(string? problem, SensorKind? kind, string? limit, IEnumerable<string?> rest, bool inFull = false)
    {
        const string NoReading = "No reading since "; // the column beside it says "No reading" already
        var since = !inFull && problem?.StartsWith(NoReading, StringComparison.Ordinal) == true ? "since " + problem[NoReading.Length..] : null;
        return string.Join(" · ", new[] { since is null ? problem : null, kind is { } type ? For(type) : null, limit is null ? null : inFull ? WithVerb(limit) : ShortLimit(limit), since }
            .Concat(rest).Where(p => !string.IsNullOrEmpty(p)));
    }

    /// <summary>"below 11.4 or above ", also with a unit after the number.</summary>
    [GeneratedRegex(@"below (\S+(?: [^\s,]+)?) or above ", RegexOptions.CultureInvariant)]
    private static partial Regex BelowOrAbove();

    /// <summary>
    /// A fan that is driven but doesn't turn, or null. In words, because the row looks calm otherwise.
    /// </summary>
    /// <param name="dutyText">The duty as shown, "45.0 %".</param>
    public static string? Stalled(double? rpm, double? duty, string dutyText) =>
        SensorAdvisories.IsStalled(rpm, duty) ? $"Not turning at {dutyText} duty: stalled or unplugged?" : null;

    /// <summary>"Dec 22, 9:40 to 10:05 PM"; with both dates when it ran past midnight.</summary>
    /// <param name="time">The clock format the user chose.</param>
    public static string Period(DateTime start, DateTime end, DateTime now, Func<DateTime, string> time, CultureInfo? culture = null)
    {
        ArgumentNullException.ThrowIfNull(time);
        culture ??= CultureInfo.CurrentCulture;
        string Day(DateTime day) => DateWords.Short(day, now, culture);
        var (from, to) = (time(start), time(end));
        if (start.Date != end.Date)
        {
            return $"{Day(start)}, {from} to {Day(end)}, {to}";
        }

        // The same half of the day is said once. Windows writes the space before it in two ways.
        var half = from.LastIndexOfAny([' ', '\u202F', '\u00A0']);
        if (half > 0 && to.EndsWith(from[half..], StringComparison.Ordinal))
        {
            from = from[..half];
        }

        return $"{Day(start)}, {from} to {to}";
    }
}
