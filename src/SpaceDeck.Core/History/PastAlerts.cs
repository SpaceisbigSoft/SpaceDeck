using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.History;

/// <summary>One change of a sensor's alert level, as kept for a year.</summary>
/// <param name="SensorId">Null when read from the text log, which has only names.</param>
/// <param name="From">Null when unknown (the text log says it only for "Down to Warning" and "Back to normal").</param>
/// <param name="Message">What the alert said: "97.0 °C (limit 95.0 °C)".</param>
/// <param name="Value">With <paramref name="Limit"/> and <paramref name="Kind"/>, in base units, when a limit was crossed.</param>
/// <param name="IsBelow">The value fell to the limit, rather than rose to it.</param>
public sealed record PastAlertEvent(
    long AtUnixMs,
    string? SensorId,
    string Name,
    string Group,
    AlertLevel? From,
    AlertLevel To,
    string Message,
    SensorKind? Kind = null,
    double? Value = null,
    double? Limit = null,
    bool IsBelow = false)
{
    /// <summary>How far the PC's clock was ahead of UTC then: with it the line in the text log is found. Null from older builds.</summary>
    public int? OffsetMinutes { get; init; }

    internal long? ClockMs => OffsetMinutes is { } minutes ? AtUnixMs + (minutes * 60_000L) : null;
}

/// <summary>One alert from its first limit until it was back to normal.</summary>
/// <param name="Worst">The event that reached its highest level, with the value and limit.</param>
/// <param name="ToUnixMs">Null when the end isn't known: SpaceDeck closed, or the PC stopped, before it cleared.</param>
public sealed record PastAlert(PastAlertEvent Worst, long FromUnixMs, long? ToUnixMs);

/// <summary>Reads and writes the kept alert events, and puts them together to alerts.</summary>
public static partial class PastAlerts
{
    private static readonly JsonSerializerOptions Options = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>One line of JSON, without the line's end.</summary>
    public static string ToLine(PastAlertEvent entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        static double? Finite(double? value) => value is { } v && double.IsFinite(v) ? v : null; // JSON has no NaN
        return JsonSerializer.Serialize(entry with { Value = Finite(entry.Value), Limit = Finite(entry.Limit) }, Options);
    }

    /// <summary>Null for a line that is cut off, damaged, or from a version with levels this one doesn't know.</summary>
    public static PastAlertEvent? FromLine(string line)
    {
        try
        {
            var entry = string.IsNullOrWhiteSpace(line) ? null : JsonSerializer.Deserialize<PastAlertEvent>(line, Options);
            return entry is { AtUnixMs: > 0, Name: not null } && Enum.IsDefined(entry.To)
                ? entry with { Group = entry.Group ?? "", Message = entry.Message ?? "" }
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// The events in alerts.log ("2026-12-20 21:14:03  Critical        CPU Package (Intel Core i9)  97.0 °C (limit 95.0 °C)"),
    /// oldest first as written. Lines that don't look like that are left out.
    /// </summary>
    /// <param name="zone">Whose clock wrote the log.</param>
    public static IReadOnlyList<PastAlertEvent> FromLog(IEnumerable<string> lines, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var result = new List<PastAlertEvent>();
        var previous = long.MinValue;
        foreach (var line in lines)
        {
            if (LogLine().Match(line) is not { Success: true } match
                || !DateTime.TryParseExact(match.Groups[1].Value, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var local))
            {
                continue;
            }

            // "name (group)  message": the message has no ")" with two spaces behind it.
            var rest = match.Groups[3].Value;
            var end = rest.LastIndexOf(")  ", StringComparison.Ordinal);
            var open = end < 0 ? -1 : OpeningOf(rest, end);
            if (open < 1)
            {
                continue;
            }

            var (from, to) = match.Groups[2].Value switch
            {
                "Critical" => ((AlertLevel?)null, AlertLevel.Critical),
                "Warning" => (AlertLevel.Normal, AlertLevel.Warning),
                "Down to Warning" => (AlertLevel.Critical, AlertLevel.Warning),
                _ => (null, AlertLevel.Normal),
            };
            previous = LocalTimes.ToUnixMs(local, zone, previous);
            result.Add(new PastAlertEvent(previous, null, rest[..open].TrimEnd(), rest[(open + 1)..end], from, to, rest[(end + 3)..].Trim())
            {
                OffsetMinutes = (int)((new DateTimeOffset(local, TimeSpan.Zero).ToUnixTimeMilliseconds() - previous) / 60_000),
            });
        }

        return result;
    }

    /// <summary>
    /// The events of the log that came after <paramref name="last"/>, which is in the log too. Found by what it says
    /// and what the PC's clock showed: the log doesn't know the time zone, which may be another one now.
    /// </summary>
    /// <param name="last">Null = none was kept: all of them.</param>
    public static IEnumerable<PastAlertEvent> After(PastAlertEvent? last, IReadOnlyList<PastAlertEvent> log)
    {
        ArgumentNullException.ThrowIfNull(log);
        if (last is null)
        {
            return log;
        }

        // The log's line is written right after the event, in whole seconds.
        long Apart(PastAlertEvent line) => last.ClockMs is { } clock ? line.ClockMs!.Value - clock : line.AtUnixMs - last.AtUnixMs;
        var found = -1;
        var nearest = last.ClockMs is null ? MostZonesApartMs : 5_000;
        for (var i = 0; i < log.Count; i++)
        {
            var apart = Math.Abs(Apart(log[i]));
            if (apart <= nearest && log[i].To == last.To && log[i].Name == last.Name.TrimEnd() && log[i].Group == last.Group && log[i].Message == last.Message.Trim())
            {
                (found, nearest) = (i, apart);
            }
        }

        return found >= 0 ? log.Skip(found + 1) : log.Where(e => Apart(e) > 0); // not in the log any more, or never
    }

    /// <summary>From UTC−12 to UTC+14.</summary>
    private const long MostZonesApartMs = 26 * 3_600_000;

    /// <summary>
    /// The alerts these events make up, by their start. <paramref name="events"/> in the order they were written: a clock that
    /// was set back in between must not swap an alert's start and end.
    /// </summary>
    /// <param name="activeIds">Sensors whose alert is still on: theirs last until now.</param>
    public static IReadOnlyList<PastAlert> Combine(IEnumerable<PastAlertEvent> events, IReadOnlySet<string> activeIds, long nowUnixMs)
    {
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(activeIds);
        var result = new List<PastAlert>();
        var open = new Dictionary<string, (PastAlertEvent Worst, long From, AlertLevel Level)>(StringComparer.Ordinal);
        foreach (var e in events)
        {
            var key = e.SensorId ?? $"{e.Name}\n{e.Group}";
            var isOpen = open.Remove(key, out var alert);
            if (e.To == AlertLevel.Normal)
            {
                if (isOpen)
                {
                    result.Add(new PastAlert(alert.Worst, alert.From, e.AtUnixMs >= alert.From ? e.AtUnixMs : null));
                }

                continue;
            }

            // The same alert goes on from the level it was at. Anything else is a new one, and nobody saw the last one's end.
            if (isOpen && (e.From is { } from ? from == alert.Level : e.To != alert.Level))
            {
                open[key] = (e.To > alert.Worst.To ? e : alert.Worst, alert.From, e.To);
                continue;
            }

            if (isOpen)
            {
                result.Add(new PastAlert(alert.Worst, alert.From, null));
            }

            open[key] = (e, e.AtUnixMs, e.To);
        }

        result.AddRange(open.Values.Select(a =>
            new PastAlert(a.Worst, a.From, a.Worst.SensorId is { } id && activeIds.Contains(id) && nowUnixMs >= a.From ? nowUnixMs : null)));
        return [.. result.OrderBy(a => a.FromUnixMs)];
    }

    /// <summary>The "(" that belongs to the ")" at <paramref name="close"/>; names and groups can have pairs of their own.</summary>
    private static int OpeningOf(string text, int close)
    {
        var depth = 0;
        for (var i = close; i >= 0; i--)
        {
            depth += text[i] switch { ')' => 1, '(' => -1, _ => 0 };
            if (depth == 0)
            {
                return i;
            }
        }

        return -1;
    }

    [GeneratedRegex(@"^\uFEFF?(\d{4}-\d\d-\d\d \d\d:\d\d:\d\d)  (Critical|Warning|Down to Warning|Back to normal) {2,}(.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex LogLine();
}
