namespace SpaceDeck.Core.Alerts;

/// <summary>
/// Which critical alerts need another notification: one that lasts is repeated every so often, and one that nobody was
/// told about (it began in quiet hours) is told once those end.
/// </summary>
public sealed class AlertReminders
{
    /// <summary>When each critical alert was last notified; null = not yet.</summary>
    private readonly Dictionary<string, DateTimeOffset?> _critical = new(StringComparer.Ordinal);

    /// <summary>An alert became critical. <paramref name="notified"/>: false when quiet hours held the notification back.</summary>
    public void Raised(string id, DateTimeOffset now, bool notified) => _critical[id] = notified ? now : null;

    /// <summary>It is no longer critical.</summary>
    public void Cleared(string id) => _critical.Remove(id);

    /// <summary>
    /// The alerts to notify again now, marked as notified. When one is due the others come along, so several lasting
    /// alerts give one notification, not one each. Don't call during quiet hours.
    /// </summary>
    /// <param name="repeatEvery">Zero = never repeat (held-back alerts are still told once).</param>
    /// <param name="stillCritical">False for an alert whose reading isn't critical or known right now: it waits.</param>
    public IReadOnlyList<string> Due(DateTimeOffset now, TimeSpan repeatEvery, Func<string, bool> stillCritical)
    {
        ArgumentNullException.ThrowIfNull(stillCritical);
        if (_critical.Count == 0)
        {
            return [];
        }

        var lasting = _critical.Where(a => stillCritical(a.Key)).ToList();
        var repeat = repeatEvery > TimeSpan.Zero && lasting.Any(a => a.Value is { } at && now - at >= repeatEvery);
        var due = lasting.Where(a => repeat || a.Value is null).Select(a => a.Key).ToList();
        foreach (var id in due)
        {
            _critical[id] = now;
        }

        return due;
    }
}
