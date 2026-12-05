namespace SpaceDeck.Core.Dashboards;

/// <summary>
/// A section tile's colours beyond its Color (<see cref="TileSpec.Accent"/>, which colours the bars): how a bar shows
/// that it is near its 100 % (<see cref="TileSpec.NearMax"/>) and the colour of the section's numbers
/// (<see cref="TileSpec.TextColor"/>, <see cref="TileSpec.TextAccent"/>). Alert limits (warning/critical) colour a row
/// in every mode, as before.
/// </summary>
/// <param name="NearMax"><see cref="Whole"/>, <see cref="Top"/> or <see cref="Off"/>.</param>
/// <param name="TextColor"><see cref="Ink"/>, <see cref="SameAsBar"/> or <see cref="Own"/>.</param>
/// <param name="TextAccent">With <see cref="Own"/>: the skin's series colour (0–5) for the numbers.</param>
public sealed record SectionColours(string NearMax, string TextColor, int TextAccent)
{
    // Near-maximum modes, stored by these keys (rename = breaking).

    /// <summary>The whole bar turns to the warning colour from <see cref="WarningAt"/>, the critical one from <see cref="CriticalAt"/>.</summary>
    public const string Whole = "whole";

    /// <summary>Only the bar's top end: what lies past <see cref="WarningAt"/> is the warning colour, past <see cref="CriticalAt"/> critical.</summary>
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

    /// <summary>Share of a bar's 100 % from which it counts as near its maximum (warning colour).</summary>
    public const double WarningAt = 0.85;

    /// <summary>Share of a bar's 100 % from which it counts as at its maximum (critical colour).</summary>
    public const double CriticalAt = 0.95;

    public static IReadOnlyList<string> NearMaxModes { get; } = [Whole, Top, Off];

    public static IReadOnlyList<string> TextColors { get; } = [Ink, SameAsBar, Own];

    /// <summary>Whole bar near the maximum, numbers in ink, own colour 1 until one is picked.</summary>
    public static SectionColours Default { get; } = new(Whole, Ink, 0);

    /// <summary>A known mode; anything else (null, a typo, a newer version's mode) is <see cref="Whole"/>.</summary>
    public static string NormalizeNearMax(string? mode) => mode is not null && NearMaxModes.Contains(mode) ? mode : Whole;

    /// <summary>A known number colour; anything else is <see cref="Ink"/>.</summary>
    public static string NormalizeTextColor(string? color) => color is not null && TextColors.Contains(color) ? color : Ink;

    /// <summary>A series index folded into 0–5 (as the skin's Skin.Series.N brushes are numbered); null is 0.</summary>
    public static int NormalizeAccent(int? accent) => accent is { } a ? ((a % 6) + 6) % 6 : 0;

    /// <summary>A section's colour settings (defaults for what it doesn't set).</summary>
    public static SectionColours Of(TileSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        return new SectionColours(NormalizeNearMax(spec.NearMax), NormalizeTextColor(spec.TextColor), NormalizeAccent(spec.TextAccent));
    }

    /// <summary>
    /// Writes these settings into a section tile. Defaults are stored as null, so a file stays as it was until a choice
    /// differs; <see cref="TileSpec.TextAccent"/> is kept only with <see cref="Own"/>.
    /// </summary>
    public void ApplyTo(TileSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        var nearMax = NormalizeNearMax(NearMax);
        var text = NormalizeTextColor(TextColor);
        spec.NearMax = nearMax == Whole ? null : nearMax;
        spec.TextColor = text == Ink ? null : text;
        spec.TextAccent = text == Own ? NormalizeAccent(TextAccent) : null;
    }

    /// <summary>
    /// Whether a bar of this kind (<see cref="SectionBars.KindOf"/>) changes colour near its maximum: only bars with a
    /// real 100 % (fans, load, percentages, memory used against its total, temperatures out of 100 °C). Power, clocks,
    /// voltages and the rest measure against the highest reading seen, so they would sit at "maximum" at every peak.
    /// The app also leaves out fan speeds without a FanControl calibration, for the same reason.
    /// </summary>
    public static bool AppliesTo(string? barKind) => barKind is SectionBars.FansKey or SectionBars.LoadKey or SectionBars.PercentKey
        or SectionBars.MemoryKey or SectionBars.TemperatureKey;

    /// <summary>0 below <see cref="WarningAt"/>, 1 from it, 2 from <see cref="CriticalAt"/> (NaN counts as 0).</summary>
    public static int LevelOf(double fraction) => fraction >= CriticalAt ? 2 : fraction >= WarningAt ? 1 : 0;

    /// <summary>
    /// The level of segment <paramref name="index"/> (0-based) of a bar of <paramref name="count"/> segments in
    /// <see cref="Top"/> mode, by the share of the bar at its top edge: a segment ending past 95 % is 2, past 85 % 1.
    /// Worked in whole numbers so 20 segments split evenly: 18–19 (90 %, 95 %) are 1 and 20 (100 %) is 2.
    /// </summary>
    public static int SegmentLevel(int index, int count)
    {
        if (count <= 0 || index < 0)
        {
            return 0;
        }

        var edge = (index + 1) * 100; // the segment's top edge, as a share of count × 100
        return edge > count * 95 ? 2 : edge > count * 85 ? 1 : 0;
    }
}
