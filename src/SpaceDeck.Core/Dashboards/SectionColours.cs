namespace SpaceDeck.Core.Dashboards;

/// <summary>
/// A section tile's colours beyond its Color (<see cref="TileSpec.Accent"/>, which colours the bars): how a bar shows
/// that it is near its 100 % (<see cref="TileSpec.NearMax"/>, from <see cref="TileSpec.NearMaxWarn"/> and
/// <see cref="TileSpec.NearMaxCritical"/>) and the colour of the section's numbers (<see cref="TileSpec.TextColor"/>,
/// <see cref="TileSpec.TextAccent"/>). Alert limits (warning/critical) colour a row in every mode, as before.
/// </summary>
/// <param name="NearMax"><see cref="Whole"/>, <see cref="Top"/> or <see cref="Off"/>.</param>
/// <param name="TextColor"><see cref="Ink"/>, <see cref="SameAsBar"/> or <see cref="Own"/>.</param>
/// <param name="TextAccent">With <see cref="Own"/>: the skin's series colour (0–5) for the numbers.</param>
/// <param name="NearMaxWarn">Percent of a bar's 100 % from which it is near its maximum (warning colour).</param>
/// <param name="NearMaxCritical">Percent of a bar's 100 % from which it is at its maximum (critical colour); above <see cref="NearMaxWarn"/>.</param>
public sealed record SectionColours(string NearMax, string TextColor, int TextAccent, int NearMaxWarn, int NearMaxCritical)
{
    // Near-maximum modes, stored by these keys (rename = breaking).

    /// <summary>The whole bar turns to the warning colour from <see cref="NearMaxWarn"/> %, the critical one from <see cref="NearMaxCritical"/> %.</summary>
    public const string Whole = "whole";

    /// <summary>Only the bar's top end: what lies past <see cref="NearMaxWarn"/> % is the warning colour, past <see cref="NearMaxCritical"/> % critical.</summary>
    public const string Top = "top";

    /// <summary>Bars keep the section's colour (alert limits still apply).</summary>
    public const string Off = "off";

    // Number colours, stored by these keys (rename = breaking).

    /// <summary>The skin's text colour.</summary>
    public const string Ink = "ink";

    /// <summary>The colour the row's bar has now (for a row without a bar: the section's Color).</summary>
    public const string SameAsBar = "bar";

    /// <summary>A series colour of its own (<see cref="TextAccent"/>).</summary>
    public const string Own = "own";

    /// <summary>
    /// Percent of a bar's 100 % from which it counts as near its maximum (warning colour) when the section doesn't set
    /// its own. Not stored: a section left at the default follows it if it changes (it was 85 % before 2026-12-05).
    /// </summary>
    public const int DefaultWarnPercent = 80;

    /// <summary>Percent from which a bar counts as at its maximum (critical colour) by default (it was 95 % before 2026-12-05).</summary>
    public const int DefaultCriticalPercent = 90;

    public static IReadOnlyList<string> NearMaxModes { get; } = [Whole, Top, Off];

    public static IReadOnlyList<string> TextColors { get; } = [Ink, SameAsBar, Own];

    /// <summary>Whole bar near the maximum (80 % / 90 %), numbers in ink, own colour 1 until one is picked.</summary>
    public static SectionColours Default { get; } = new(Whole, Ink, 0, DefaultWarnPercent, DefaultCriticalPercent);

    /// <summary>A known mode; anything else (null, a typo, a newer version's mode) is <see cref="Whole"/>.</summary>
    public static string NormalizeNearMax(string? mode) => mode is not null && NearMaxModes.Contains(mode) ? mode : Whole;

    /// <summary>A known number colour; anything else is <see cref="Ink"/>.</summary>
    public static string NormalizeTextColor(string? color) => color is not null && TextColors.Contains(color) ? color : Ink;

    /// <summary>A series index folded into 0–5 (as the skin's Skin.Series.N brushes are numbered); null is 0.</summary>
    public static int NormalizeAccent(int? accent) => accent is { } a ? ((a % 6) + 6) % 6 : 0;

    /// <summary>
    /// Near-maximum thresholds that make sense (a hand-edited file may hold anything): null is the default
    /// (<see cref="DefaultWarnPercent"/>, <see cref="DefaultCriticalPercent"/>), both are kept within 1–100 and critical
    /// above warning, so warning is at most 99 and a critical at or below it moves to just above it.
    /// </summary>
    public static (int Warn, int Critical) NormalizeThresholds(int? warn, int? critical)
    {
        var w = Math.Clamp(warn ?? DefaultWarnPercent, 1, 99);
        var c = Math.Clamp(critical ?? DefaultCriticalPercent, 2, 100);
        return (w, Math.Max(c, w + 1));
    }

    /// <summary>A section's colour settings (defaults for what it doesn't set).</summary>
    public static SectionColours Of(TileSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        var (warn, critical) = NormalizeThresholds(spec.NearMaxWarn, spec.NearMaxCritical);
        return new SectionColours(NormalizeNearMax(spec.NearMax), NormalizeTextColor(spec.TextColor), NormalizeAccent(spec.TextAccent), warn, critical);
    }

    /// <summary>
    /// Writes these settings into a section tile. Defaults are stored as null, so a file stays as it was until a choice
    /// differs; <see cref="TileSpec.TextAccent"/> is kept only with <see cref="Own"/>. The thresholds are kept in every
    /// mode, so switching near-maximum off and on again doesn't lose them.
    /// </summary>
    public void ApplyTo(TileSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        var nearMax = NormalizeNearMax(NearMax);
        var text = NormalizeTextColor(TextColor);
        var (warn, critical) = NormalizeThresholds(NearMaxWarn, NearMaxCritical);
        spec.NearMax = nearMax == Whole ? null : nearMax;
        spec.TextColor = text == Ink ? null : text;
        spec.TextAccent = text == Own ? NormalizeAccent(TextAccent) : null;
        spec.NearMaxWarn = warn == DefaultWarnPercent ? null : warn;
        spec.NearMaxCritical = critical == DefaultCriticalPercent ? null : critical;
    }

    /// <summary>
    /// Whether a bar of this kind (<see cref="SectionBars.KindOf"/>) changes colour near its maximum: bars with a real
    /// 100 % (fans, load, percentages, memory used against its total, temperatures out of 100 °C) and power against its
    /// highest held level (owner, 2026-12-05: power should go amber and red near its recorded peak like load does).
    /// Clocks, voltages and the rest stay out: they sit near their highest most of the time. The app also leaves out fan
    /// speeds without a FanControl calibration: a fan at full duty would show red all the time.
    /// </summary>
    public static bool AppliesTo(string? barKind) => barKind is SectionBars.FansKey or SectionBars.LoadKey or SectionBars.PercentKey
        or SectionBars.MemoryKey or SectionBars.TemperatureKey or SectionBars.PowerKey;

    /// <summary>
    /// 0 below <paramref name="warnPercent"/> % of the bar, 1 from it, 2 from <paramref name="criticalPercent"/> %
    /// (NaN counts as 0). The thresholds are normalised (<see cref="NormalizeThresholds"/>) first.
    /// </summary>
    public static int LevelOf(double fraction, int warnPercent, int criticalPercent)
    {
        var (warn, critical) = NormalizeThresholds(warnPercent, criticalPercent);
        return fraction >= critical / 100.0 ? 2 : fraction >= warn / 100.0 ? 1 : 0;
    }

    /// <summary>
    /// The level of segment <paramref name="index"/> (0-based) of a bar of <paramref name="count"/> segments in
    /// <see cref="Top"/> mode, by the share of the bar at its top edge: a segment ending past
    /// <paramref name="criticalPercent"/> % is 2, past <paramref name="warnPercent"/> % 1. Worked in whole numbers so
    /// 20 segments split evenly: at 80 % / 90 %, 17–18 (85 %, 90 %) are 1 and 19–20 (95 %, 100 %) are 2.
    /// </summary>
    public static int SegmentLevel(int index, int count, int warnPercent, int criticalPercent)
    {
        if (count <= 0 || index < 0)
        {
            return 0;
        }

        var (warn, critical) = NormalizeThresholds(warnPercent, criticalPercent);
        var edge = (index + 1) * 100; // the segment's top edge, as a share of count × 100
        return edge > count * critical ? 2 : edge > count * warn ? 1 : 0;
    }
}
