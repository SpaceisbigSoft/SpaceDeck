using System.Globalization;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Protocol;

namespace SpaceDeck.Core.History;

/// <summary>Alerts, crashes and recordings as marks for the charts.</summary>
public static class HistoryMarkList
{
    /// <summary>A crash report and the logbook's last unexpected stop this close together are the same one.</summary>
    private const long SameStopMs = 10 * HistoryPlan.MinuteMs;

    public static HistoryMark Alert(PastAlert alert, TemperatureUnit unit, IFormatProvider? culture = null)
    {
        ArgumentNullException.ThrowIfNull(alert);
        var worst = alert.Worst;
        var isCritical = worst.To == AlertLevel.Critical;
        var text = worst is { Kind: { } kind, Value: { } value, Limit: { } limit }
            ? $"{worst.Name} {Format(value)}, {(isCritical ? "critical" : "warns")} {(worst.IsBelow ? "at or below" : isCritical ? "from" : "at")} {Format(limit)}"
            : $"{worst.Name}: {worst.Message}";
        return new HistoryMark(isCritical ? HistoryMarkKind.Critical : HistoryMarkKind.Warning, alert.FromUnixMs, alert.ToUnixMs, text, worst.SensorId);

        string Format(double number) => UnitFormatter.Format(worst.Kind!.Value, (float)number, unit, culture ?? CultureInfo.CurrentCulture);
    }

    /// <summary>
    /// The crashes and unexpected stops the collector knows, at the last reading before each. Without readings from before,
    /// only the next start is known: the mark is there and says so.
    /// </summary>
    public static IReadOnlyList<HistoryMark> Crashes(StabilityMessage? stability)
    {
        if (stability is null)
        {
            return [];
        }

        const string Logged = ", noticed at the next start";
        var reports = stability.CrashReports ?? [];
        var marks = reports.Select(r => new HistoryMark(
            HistoryMarkKind.Crash, r.LastReadingUnixMs ?? r.LoggedUnixMs, null, r.LastReadingUnixMs is null ? r.Cause.TrimEnd('.') + Logged : r.Cause)).ToList();
        if (stability.LastUnexpectedShutdownUnixMs is { } last && !Array.Exists(reports, r => Math.Abs(r.LoggedUnixMs - last) <= SameStopMs))
        {
            marks.Add(new HistoryMark(HistoryMarkKind.Crash, last, null, "The PC stopped without shutting down" + Logged));
        }

        return marks;
    }

    /// <summary>The marks that touch the range, oldest first.</summary>
    public static IReadOnlyList<HistoryMark> Within(IEnumerable<HistoryMark> marks, long fromUnixMs, long toUnixMs) =>
        [.. marks.Where(m => m.FromUnixMs <= toUnixMs && (m.ToUnixMs ?? m.FromUnixMs) >= fromUnixMs).OrderBy(m => m.FromUnixMs)];
}
