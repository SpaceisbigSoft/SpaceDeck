namespace SpaceDeck.Core.Dashboards;

/// <summary>
/// A scale whose 100 % is the highest reading seen for each sensor (fans FanControl hasn't calibrated, power in a
/// section's bars). Zero, negative, NaN and implausibly high readings never count.
/// </summary>
public static class HighestSeen
{
    /// <summary>A reading that can be a new highest: finite, above zero and not above <paramref name="limit"/>.</summary>
    public static bool IsUsable(float? value, float limit) => value is { } v && float.IsFinite(v) && v > 0 && v <= limit;

    /// <summary>Stores <paramref name="value"/> as the sensor's highest when it is usable and above the known one.</summary>
    /// <returns>True when the map changed (and wants saving).</returns>
    public static bool Raise(IDictionary<string, float> highest, string id, float? value, float limit)
    {
        ArgumentNullException.ThrowIfNull(highest);
        ArgumentNullException.ThrowIfNull(id);
        if (value is not { } v || !IsUsable(v, limit) || (highest.TryGetValue(id, out var known) && v <= known))
        {
            return false;
        }

        highest[id] = v;
        return true;
    }

    /// <summary>The same for the lowest: stores <paramref name="value"/> when it is usable and below the known one.</summary>
    /// <returns>True when the map changed (and wants saving).</returns>
    public static bool Lower(IDictionary<string, float> lowest, string id, float? value, float limit)
    {
        ArgumentNullException.ThrowIfNull(lowest);
        ArgumentNullException.ThrowIfNull(id);
        if (value is not { } v || !IsUsable(v, limit) || (lowest.TryGetValue(id, out var known) && IsUsable(known, limit) && v >= known))
        {
            return false;
        }

        lowest[id] = v;
        return true;
    }

    /// <summary>
    /// The reading shown as 100 %: the larger of the remembered highest and this session's maximum (each only when
    /// usable, so one glitched reading can't squash the bar); null when nothing is known yet.
    /// </summary>
    public static float? Max(float learned, float? sessionMax, float limit)
    {
        var session = sessionMax is { } s && IsUsable(s, limit) ? s : 0;
        var seen = Math.Max(IsUsable(learned, limit) ? learned : 0, session);
        return seen > 0 ? seen : null;
    }

    /// <summary>A reading as a 0–1 share of <paramref name="max"/>; 0 without a reading or a maximum.</summary>
    public static double Fraction(double? value, double? max) =>
        value is { } v && double.IsFinite(v) && max is { } m && double.IsFinite(m) && m > 0 ? Math.Clamp(v / m, 0, 1) : 0;
}
