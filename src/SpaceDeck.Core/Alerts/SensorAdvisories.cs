namespace SpaceDeck.Core.Alerts;

/// <summary>
/// Advisories: states worth a glance but not an alert (no notification, no warning colour), shown with an advisory
/// glyph instead of being dimmed away: a fan reading 0 rpm while it is being driven, a sensor that stopped reporting.
/// </summary>
public static class SensorAdvisories
{
    /// <summary>
    /// Duty (%) from which a fan at 0 rpm counts as stalled or unplugged rather than parked: below it many fans and
    /// headers stop on purpose (zero-rpm modes, start-up thresholds).
    /// </summary>
    public const double StallDutyPercent = 30;

    /// <summary>Missed readings in a row (one per poll interval) after which a sensor counts as stale.</summary>
    public const int StaleAfterMissedReadings = 3;

    /// <summary>True when a fan reads 0 rpm while driven at <see cref="StallDutyPercent"/> or more.</summary>
    public static bool IsStalled(double? rpm, double? dutyPercent) =>
        rpm is { } r && !double.IsNaN(r) && r < 1
        && dutyPercent is { } d && !double.IsNaN(d) && d >= StallDutyPercent;

    /// <summary>
    /// True when a fan at 0 rpm stopped on purpose: it is known to be driven below <see cref="StallDutyPercent"/>. Without a
    /// duty nobody can tell (an empty header reads 0 too).
    /// </summary>
    public static bool IsStoppedOnPurpose(double? rpm, double? dutyPercent) =>
        rpm is { } r && !double.IsNaN(r) && r < 1
        && dutyPercent is { } d && !double.IsNaN(d) && d < StallDutyPercent;

    /// <summary>The missed-readings count after one more update: reset by a reading, else one more (saturating).</summary>
    public static int CountMissed(int missed, bool hasReading) =>
        hasReading ? 0 : missed == int.MaxValue ? missed : missed + 1;

    /// <summary>
    /// True when a sensor that had readings has missed <see cref="StaleAfterMissedReadings"/> in a row. A sensor that
    /// never reported (an unused header, a feature this PC lacks) isn't stale: it has nothing to go stale.
    /// </summary>
    public static bool IsStale(bool hadReading, int missed) => hadReading && missed >= StaleAfterMissedReadings;
}
