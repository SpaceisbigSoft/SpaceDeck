namespace SpaceDeck.Core.Dashboards;

/// <summary>
/// The scale of a voltage without a full scale (a Vcore): from the lowest to the highest reading seen. From 0 its bar would
/// hardly move, as a processor idles at half its highest voltage.
/// </summary>
/// <param name="Lowest">The lowest reading seen.</param>
/// <param name="Highest">The highest reading seen.</param>
/// <param name="Start">Where the bar starts.</param>
/// <param name="End">Where the bar ends: always at the highest reading (owner, 2026-12-24).</param>
public readonly record struct SeenRange(double Lowest, double Highest, double Start, double End)
{
    /// <summary>
    /// The bar covers at least this share of the highest reading (65 mV for a Vcore of 1.3 V, 0.6 V for 12 V): a rail that
    /// only jitters, or one seen for a few seconds, stays nearly full instead of jumping from end to end. Only the start
    /// moves for it.
    /// </summary>
    public const double LeastSpan = 0.05;

    /// <summary>The bar's fill at the lowest reading: one step stays lit, so the bar doesn't look missing.</summary>
    public const double LeastShare = SectionBars.SolidStep;

    /// <summary>The bar is longer than what was seen (<see cref="LeastSpan"/>).</summary>
    public bool IsWidened => Start < Lowest;

    /// <summary>
    /// The range between the two; one alone counts as both. Null when neither is known. Settings from before 2026-12-24 can
    /// hold a "highest" below the "lowest" (levels that had to last were learned then), so the two are put in order.
    /// </summary>
    public static SeenRange? Of(double? lowest, double? highest)
    {
        if (Usable(lowest ?? highest) is not { } a || Usable(highest ?? lowest) is not { } b)
        {
            return null;
        }

        var (low, high) = a <= b ? (a, b) : (b, a);
        return new(low, high, Math.Min(low, high * (1 - LeastSpan)), high);
    }

    /// <summary>A reading's share of the bar, from <see cref="LeastShare"/> to 1; 0 at 0 V (switched off), NaN without a reading.</summary>
    public double ShareOf(double? value) =>
        value is not { } v || !double.IsFinite(v) ? double.NaN
        : v <= 0 ? 0
        : Math.Clamp((v - Start) / (End - Start), LeastShare, 1);

    private static double? Usable(double? value) => value is { } v && double.IsFinite(v) && v > 0 ? v : null;
}
