namespace SpaceDeck.Core.Dashboards;

/// <summary>
/// How a section tile (<see cref="WidgetType.Section"/>) shows its fan, load and power rows: which of them are a wide
/// bar, the bars' style, which bars have their number after them, and whether fan numbers are RPM or a percentage of the
/// fan's maximum. Saved in <see cref="TileSpec.Bars"/>, <see cref="TileSpec.BarStyle"/>, <see cref="TileSpec.BarNumbers"/>
/// and <see cref="TileSpec.FanNumbers"/>; sections saved before those existed kept one choice in
/// <see cref="TileSpec.Metric"/> (read by <see cref="FromLegacy"/>), and a few days' builds kept one number switch for
/// every bar in <see cref="TileSpec.BarNumber"/>.
/// </summary>
/// <param name="Fans">Fan rows (and fan duty) as bars.</param>
/// <param name="Load">Load rows (0–100 %) as bars.</param>
/// <param name="Power">Power rows as bars (100 % = the highest watts seen for that sensor).</param>
/// <param name="Style">One of <see cref="Styles"/>, for every bar in the section.</param>
/// <param name="FanNumbers"><see cref="Rpm"/> or <see cref="Percent"/>: fan numbers, with or without bars.</param>
/// <param name="FansNumber">A fan bar has its number after it.</param>
/// <param name="LoadNumber">A load bar has its number after it.</param>
/// <param name="PowerNumber">A power bar has its number after it.</param>
public sealed record SectionBars(
    bool Fans, bool Load, bool Power, string Style, string FanNumbers, bool FansNumber, bool LoadNumber, bool PowerNumber)
{
    // Keys of TileSpec.Bars: the rows that show as bars.
    public const string FansKey = "fans";
    public const string LoadKey = "load";
    public const string PowerKey = "power";

    // Bar styles, stored by these keys (rename = breaking).
    public const string Steps10 = "steps10";
    public const string Steps5 = "steps5";
    public const string Steps2 = "steps2";
    public const string Solid = "solid";
    public const string Accent = "accent";

    // Fan numbers.
    public const string Rpm = "rpm";
    public const string Percent = "percent";

    /// <summary>The solid and accent bars move in steps of this share (2 %), like a 50-step meter without the gaps.</summary>
    public const double SolidStep = 0.02;

    public static IReadOnlyList<string> Styles { get; } = [Steps10, Steps5, Steps2, Solid, Accent];

    /// <summary>No bars, 5 % segments when bars are switched on, no number after a bar, fans in RPM.</summary>
    public static SectionBars Default { get; } = new(false, false, false, Steps5, Rpm, false, false, false);

    /// <summary>True when fan numbers show as a percentage of the fan's maximum.</summary>
    public bool FanPercent => FanNumbers == Percent;

    /// <summary>A known style key; anything else (null, a typo, a newer version's style) is <see cref="Steps5"/>.</summary>
    public static string NormalizeStyle(string? style) => style is not null && Styles.Contains(style) ? style : Steps5;

    /// <summary>Steps in a segmented bar (10, 20 or 50); null for the solid and accent bars.</summary>
    public static int? StepsOf(string? style) => NormalizeStyle(style) switch
    {
        Steps10 => 10,
        Steps5 => 20,
        Steps2 => 50,
        _ => null,
    };

    /// <summary>
    /// A 0–1 fraction rounded to the nearest <paramref name="step"/> (halves round up), so a solid bar moves in even
    /// steps rather than by a pixel at every reading. NaN counts as 0.
    /// </summary>
    public static double RoundToStep(double fraction, double step = SolidStep)
    {
        if (double.IsNaN(fraction) || fraction <= 0)
        {
            return 0;
        }

        if (!(step > 0) || fraction >= 1)
        {
            return Math.Min(fraction, 1);
        }

        return Math.Clamp(Math.Round(fraction / step, MidpointRounding.AwayFromZero) * step, 0, 1);
    }

    /// <summary>
    /// What a section saved before the bar settings existed showed, from its <see cref="TileSpec.Metric"/>: "rpm" and
    /// "percent" are fan numbers without bars; "bar", "bar_solid" and "bar_accent" were fan bars without a number; and
    /// "bar_rpm" / "bar_percent" were a small bar beside the number, now a 5 % segment bar with the number after it.
    /// </summary>
    public static SectionBars FromLegacy(string? metric) => metric switch
    {
        "percent" => Default with { FanNumbers = Percent },
        "bar" => Default with { Fans = true },
        "bar_solid" => Default with { Fans = true, Style = Solid },
        "bar_accent" => Default with { Fans = true, Style = Accent },
        "bar_rpm" => Default with { Fans = true, FansNumber = true },
        "bar_percent" => Default with { Fans = true, FansNumber = true, FanNumbers = Percent },
        _ => Default,
    };

    /// <summary>A section's bar settings: its own when it has any, else what its old <see cref="TileSpec.Metric"/> meant.</summary>
    public static SectionBars Of(TileSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        if (spec.Bars is null && spec.BarStyle is null && spec.BarNumbers is null && spec.BarNumber is null && spec.FanNumbers is null)
        {
            return FromLegacy(spec.Metric);
        }

        var rows = spec.Bars ?? [];
        // One switch for every bar (BarNumber) until each kind had its own (BarNumbers).
        var numbers = spec.BarNumbers ?? (spec.BarNumber == true ? new List<string> { FansKey, LoadKey, PowerKey } : new List<string>());
        return new SectionBars(
            rows.Contains(FansKey),
            rows.Contains(LoadKey),
            rows.Contains(PowerKey),
            NormalizeStyle(spec.BarStyle),
            spec.FanNumbers == Percent ? Percent : Rpm,
            numbers.Contains(FansKey),
            numbers.Contains(LoadKey),
            numbers.Contains(PowerKey));
    }

    /// <summary>
    /// Brings a loaded section up to date: an old one's <see cref="TileSpec.Metric"/> becomes the bar settings (and is
    /// cleared), unknown keys are dropped. Other tiles are left alone.
    /// </summary>
    public static void Normalize(TileSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        if (spec.Type == WidgetType.Section)
        {
            Of(spec).ApplyTo(spec);
        }
    }

    /// <summary>Writes these settings into a section tile (and clears its old <see cref="TileSpec.Metric"/>).</summary>
    public void ApplyTo(TileSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        spec.Bars = Keys(Fans, Load, Power);
        spec.BarStyle = NormalizeStyle(Style);
        spec.BarNumbers = Keys(FansNumber, LoadNumber, PowerNumber);
        spec.BarNumber = null;
        spec.FanNumbers = FanNumbers == Percent ? Percent : Rpm;
        spec.Metric = null;
    }

    /// <summary>The keys of the switched-on kinds, in a fixed order; null when none is.</summary>
    private static List<string>? Keys(bool fans, bool load, bool power)
    {
        List<string> keys = [];
        if (fans)
        {
            keys.Add(FansKey);
        }

        if (load)
        {
            keys.Add(LoadKey);
        }

        if (power)
        {
            keys.Add(PowerKey);
        }

        return keys.Count > 0 ? keys : null;
    }
}
