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

    /// <summary>"and 4 more"; empty when all are shown.</summary>
    public static string More(int count, int shown) =>
        count > shown ? string.Create(CultureInfo.InvariantCulture, $"and {count - shown} more") : "";

    /// <summary>The one sentence when there is no row: the status line's own, unless that is about something the user started.</summary>
    public static StatusLine Calm(StatusLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return line.Severity == StatusSeverity.Info || line.Text.Length == 0 ? new(StatusSeverity.Calm, Nothing) : line with { Action = null };
    }
}
