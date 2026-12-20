using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Alerts;

/// <summary>How an alert that stays critical is repeated.</summary>
public enum ReminderPace
{
    /// <summary>Less and less often.</summary>
    Slowing,

    /// <summary>At the user's interval, as long as it lasts.</summary>
    Steady,

    /// <summary>Not at all: told once.</summary>
    Once,
}

/// <summary>
/// Which critical alerts need another notification: one that lasts is repeated, less and less often, and one that nobody
/// was told about (it began in quiet hours) is told once those end.
/// </summary>
public sealed class AlertReminders
{
    /// <summary>The gap between repeats grows up to this (or to the user's interval, when that is longer).</summary>
    public static readonly TimeSpan LongestGap = TimeSpan.FromHours(4);

    /// <summary>A phone message about a lasting alert that didn't go out is tried again after this.</summary>
    public static readonly TimeSpan PhoneRetryGap = TimeSpan.FromMinutes(15);

    private const int Growth = 4;

    private readonly Dictionary<string, Entry> _critical = new(StringComparer.Ordinal);
    private readonly HashSet<string> _silenced = new(StringComparer.Ordinal);

    /// <summary>
    /// A flat CMOS battery, an off voltage or a low laptop battery charge lasts for hours or days and isn't an emergency:
    /// told once. Other battery sensors (its temperature) are repeated as usual.
    /// </summary>
    public static ReminderPace PaceFor(SensorKind kind, HardwareKind hardware = HardwareKind.Other) =>
        kind == SensorKind.Voltage || (hardware == HardwareKind.Battery && kind == SensorKind.Level) ? ReminderPace.Once : ReminderPace.Slowing;

    /// <summary>An alert became critical. <paramref name="notified"/>: false when quiet hours held the notification back.</summary>
    public void Raised(string id, DateTimeOffset now, bool notified, ReminderPace pace = ReminderPace.Slowing) =>
        _critical[id] = new Entry(notified ? now : null, 0, pace, null);

    /// <summary>It went down to a warning: no reminders now, but the alert isn't over, so it stays silenced if it was.</summary>
    public void Eased(string id) => _critical.Remove(id);

    /// <summary>The alert is over.</summary>
    public void Cleared(string id)
    {
        _critical.Remove(id);
        _silenced.Remove(id);
    }

    /// <summary>No more notifications for this alert until it has cleared.</summary>
    public void Silence(string id) => _silenced.Add(id);

    public bool IsSilenced(string id) => _silenced.Contains(id);

    /// <summary>
    /// The phone message about this alert didn't go out, even after its retries: send it again later. Without this an
    /// alert that is told once (a voltage) would never reach the phone. <paramref name="wasRepeat"/>: it was a reminder.
    /// </summary>
    public void PhoneMissed(string id, DateTimeOffset now, bool wasRepeat)
    {
        if (_critical.TryGetValue(id, out var entry))
        {
            _critical[id] = entry with { PhoneRetry = (now + PhoneRetryGap, wasRepeat || entry.PhoneRetry is { Repeat: true }) };
        }
    }

    /// <summary>
    /// The alerts whose phone message is due again now (see <see cref="PhoneMissed"/>), for the phone only. Repeat: the
    /// missed message was a reminder. Don't call during quiet hours.
    /// </summary>
    public IReadOnlyList<(string Id, bool Repeat)> PhoneDue(DateTimeOffset now, Func<string, bool> stillCritical)
    {
        ArgumentNullException.ThrowIfNull(stillCritical);
        var due = _critical
            .Where(a => a.Value.PhoneRetry is { } retry && now >= retry.At && !_silenced.Contains(a.Key) && stillCritical(a.Key))
            .ToList();
        foreach (var (id, entry) in due)
        {
            _critical[id] = entry with { PhoneRetry = null }; // the caller reports a new miss
        }

        return due.Select(a => (a.Key, a.Value.PhoneRetry!.Value.Repeat)).ToList();
    }

    /// <summary>
    /// The alerts to notify again now, marked as notified. Don't call during quiet hours. When one is told, those that are
    /// due within <paramref name="repeatEvery"/> come along, so several lasting alerts don't take turns. Others keep their
    /// own schedule: a new alert doesn't make an old one insistent again, and an old one doesn't delay a new one.
    /// </summary>
    /// <param name="repeatEvery">The first gap. Zero = never repeat (held-back alerts are still told once).</param>
    /// <param name="stillCritical">False for an alert whose reading isn't critical or known right now: it waits.</param>
    /// <returns>Repeat: false for an alert nobody was told about yet (quiet hours), and for one whose first phone message
    /// didn't go out: those are told as new.</returns>
    public IReadOnlyList<(string Id, bool Repeat)> Due(DateTimeOffset now, TimeSpan repeatEvery, Func<string, bool> stillCritical)
    {
        ArgumentNullException.ThrowIfNull(stillCritical);
        if (_critical.Count == 0)
        {
            return [];
        }

        var lasting = _critical.Where(a => !_silenced.Contains(a.Key) && stillCritical(a.Key)).ToList();
        if (!lasting.Any(a => IsDue(a.Value, now)))
        {
            return [];
        }

        // Never sooner than one interval after its last notification, also when it comes along.
        var due = lasting
            .Where(a => IsDue(a.Value, now) || (IsDue(a.Value, now + repeatEvery) && now - a.Value.ToldAt >= repeatEvery))
            .ToList();
        foreach (var (id, entry) in due)
        {
            // A reminder goes to the phone too: no separate try for a missed one.
            _critical[id] = entry with { ToldAt = now, Repeats = entry.ToldAt is null ? 0 : entry.Repeats + 1, PhoneRetry = null };
        }

        // A first message the phone missed rides along as what it was: urgent, not a reminder.
        return due.Select(a => (a.Key, a.Value.ToldAt is not null && a.Value.PhoneRetry is not { Repeat: false })).ToList();

        bool IsDue(Entry entry, DateTimeOffset at) =>
            entry.ToldAt is not { } told
            || (repeatEvery > TimeSpan.Zero && entry.Pace != ReminderPace.Once && at - told >= Gap(entry, repeatEvery));
    }

    /// <summary>15 min, 1 h, 4 h, 4 h…: four times longer each time, never under the user's interval.</summary>
    private static TimeSpan Gap(Entry entry, TimeSpan repeatEvery)
    {
        var gap = repeatEvery;
        for (var i = 0; entry.Pace == ReminderPace.Slowing && i < entry.Repeats && gap < LongestGap; i++)
        {
            gap = gap * Growth < LongestGap ? gap * Growth : LongestGap;
        }

        return gap;
    }

    /// <param name="ToldAt">Last notified; null = not yet.</param>
    /// <param name="Repeats">Reminders so far.</param>
    /// <param name="PhoneRetry">When to try the phone again after a missed message, and whether that was a reminder.</param>
    private sealed record Entry(DateTimeOffset? ToldAt, int Repeats, ReminderPace Pace, (DateTimeOffset At, bool Repeat)? PhoneRetry);
}
