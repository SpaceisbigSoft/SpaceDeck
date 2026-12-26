using System.Globalization;

namespace SpaceDeck.Core.Status;

/// <summary>What the Warnings tile adds to the rows of <see cref="StatusReport.Alerts"/>: its buttons, "and 4 more", the calm sentence.</summary>
public static class WarningTexts
{
    public const string Nothing = "Nothing needs attention.";

    /// <summary>A row's buttons: the one that repairs first, then the graph, the limit, and silencing.</summary>
    /// <param name="graphOf">The row's sensor when it is there to show; null = none (another kind of problem).</param>
    /// <param name="limitOf">The sensor whose alert rule sets the limit; null when it is set elsewhere (memory and drives).</param>
    public static IReadOnlyList<StatusAction> ActionsOf(StatusAlertRow row, string? graphOf, string? limitOf)
    {
        ArgumentNullException.ThrowIfNull(row);
        var actions = new List<StatusAction>();
        if (row.Action is { Kind: not (StatusActionKind.ShowGraph or StatusActionKind.Silence) } own)
        {
            actions.Add(own);
        }

        if (graphOf is not null)
        {
            actions.Add(new(StatusActionKind.ShowGraph, "Show graph", graphOf));
        }

        if (limitOf is not null)
        {
            actions.Add(new(StatusActionKind.EditLimit, "Edit limit", limitOf));
        }

        if (row.Action is { Kind: StatusActionKind.Silence } silence)
        {
            actions.Add(silence with { Text = "Silence" }); // the row's small line says what it does
        }

        return actions;
    }

    /// <summary>
    /// What a row's height goes by, for <see cref="Layout.SteadyCount"/>: which row, about how long its sentence is, and whether something
    /// stands beside it. A sentence that got short makes room for more rows. Only letters count, or every new reading
    /// ("9 °C", "10 °C") would be another row.
    /// </summary>
    public static string LayoutKey(StatusAlertRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return string.Create(CultureInfo.InvariantCulture, $"{row.SensorId} {row.Text.Count(char.IsLetter) / 8} {row.Action?.Kind} {row.State is not null}");
    }

    /// <summary>"and 4 more"; empty when all are shown.</summary>
    public static string More(int count, int shown) =>
        count > shown ? string.Create(CultureInfo.InvariantCulture, $"and {count - shown} more") : "";

    /// <summary>For limits whose sensor isn't in the list, so they can't warn: "Not found: GPU Core. Its limits don’t work."; null = none.</summary>
    /// <param name="missing">The sensor's name, and whether it is only switched off.</param>
    public static string? LimitsWithoutSensor(IReadOnlyList<(string Name, bool IsSwitchedOff)> missing)
    {
        ArgumentNullException.ThrowIfNull(missing);
        var sentences = new[] { Say("Not found", false), Say("Switched off", true) }.OfType<string>().ToList();
        return sentences.Count == 0 ? null : string.Join(' ', sentences);

        string? Say(string what, bool isOff) => missing.Where(m => m.IsSwitchedOff == isOff).Select(m => m.Name).ToList() switch
        {
            [] => null,
            [var only] => $"{what}: {only}. Its limits don’t work.",
            var several => string.Create(CultureInfo.InvariantCulture, $"{what}: {several.Count} sensors with limits. Those limits don’t work."),
        };
    }

    /// <summary>The one sentence when there is no row: the status line's own, unless that is about something the user started.</summary>
    public static StatusLine Calm(StatusLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return line.Severity == StatusSeverity.Info || line.Text.Length == 0 ? new(StatusSeverity.Calm, Nothing) : line with { Action = null };
    }
}
