using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Dashboards;

/// <summary>
/// How a section tile (<see cref="WidgetType.Section"/>) shows its bars: the bars' style and whether fan numbers are RPM
/// or a percentage of the fan's maximum (<see cref="TileSpec.BarStyle"/>, <see cref="TileSpec.FanNumbers"/>), and which
/// rows are a wide bar with or without their number after it. Rows choose for themselves in
/// <see cref="TileSpec.BarRows"/> and <see cref="TileSpec.BarNumberRows"/> (<see cref="RowBar"/>); sections saved before
/// that chose per kind of row (fans, load, power, memory) in <see cref="TileSpec.Bars"/> and
/// <see cref="TileSpec.BarNumbers"/>, which this record holds and which still apply to them until they are saved again.
/// Older sections kept one choice in <see cref="TileSpec.Metric"/> (read by <see cref="FromLegacy"/>), and a few days'
/// builds kept one number switch for every bar in <see cref="TileSpec.BarNumber"/>.
/// </summary>
/// <param name="Fans">Fan rows (and fan duty) as bars.</param>
/// <param name="Load">Load rows (0–100 %) as bars.</param>
/// <param name="Power">Power rows as bars (100 % = the highest watts seen for that sensor).</param>
/// <param name="Memory">Memory-used rows as bars (100 % = the memory's total: VRAM, or RAM used + available).</param>
/// <param name="Style">One of <see cref="Styles"/>, for every bar in the section.</param>
/// <param name="FanNumbers"><see cref="Rpm"/> or <see cref="Percent"/>: fan numbers, with or without bars.</param>
/// <param name="FansNumber">A fan bar has its number after it.</param>
/// <param name="LoadNumber">A load bar has its number after it.</param>
/// <param name="PowerNumber">A power bar has its number after it.</param>
/// <param name="MemoryNumber">A memory bar has its number after it.</param>
public sealed record SectionBars(
    bool Fans, bool Load, bool Power, bool Memory, string Style, string FanNumbers,
    bool FansNumber, bool LoadNumber, bool PowerNumber, bool MemoryNumber)
{
    // Keys of TileSpec.Bars: the kinds of row that show as bars. With TemperatureKey, PercentKey and HighestKey they are
    // also a bar's kind (KindOf), which says what its 100 % is.
    public const string FansKey = "fans";
    public const string LoadKey = "load";
    public const string PowerKey = "power";
    public const string MemoryKey = "memory";
    public const string TemperatureKey = "temperature";
    public const string PercentKey = "percent";
    public const string HighestKey = "highest";

    // Bar styles, stored by these keys (rename = breaking).
    public const string Steps10 = "steps10";
    public const string Steps5 = "steps5";
    public const string Steps2 = "steps2";
    public const string Solid = "solid";
    public const string Accent = "accent";

    /// <summary>
    /// A thin line with a marker at the reading and a band from the lowest to the highest reading since the collector
    /// started or its min/max was last reset (the Voltages page's look).
    /// </summary>
    public const string Marker = "marker";

    // Fan numbers.
    public const string Rpm = "rpm";
    public const string Percent = "percent";

    /// <summary>The solid, accent and marker bars move in steps of this share (2 %), like a 50-step meter without the gaps.</summary>
    public const double SolidStep = 0.02;

    public static IReadOnlyList<string> Styles { get; } = [Steps10, Steps5, Steps2, Solid, Accent, Marker];

    /// <summary>No bars, 5 % segments when bars are switched on, no number after a bar, fans in RPM.</summary>
    public static SectionBars Default { get; } = new(false, false, false, false, Steps5, Rpm, false, false, false, false);

    /// <summary>True when fan numbers show as a percentage of the fan's maximum.</summary>
    public bool FanPercent => FanNumbers == Percent;

    /// <summary>A known style key; anything else (null, a typo, a newer version's style) is <see cref="Steps5"/>.</summary>
    public static string NormalizeStyle(string? style) => style is not null && Styles.Contains(style) ? style : Steps5;

    /// <summary>Steps in a segmented bar (10, 20 or 50); null for the solid, accent and marker bars.</summary>
    public static int? StepsOf(string? style) => NormalizeStyle(style) switch
    {
        Steps10 => 10,
        Steps5 => 20,
        Steps2 => 50,
        _ => null,
    };

    /// <summary>
    /// A marker bar's low–high band as 0–1 shares of the bar, in order and kept within the bar; (NaN, NaN) when either
    /// end is unknown (NaN or infinite), so no band is drawn.
    /// </summary>
    public static (double Low, double High) Band(double low, double high)
    {
        if (!double.IsFinite(low) || !double.IsFinite(high))
        {
            return (double.NaN, double.NaN);
        }

        var a = Math.Clamp(low, 0, 1);
        var b = Math.Clamp(high, 0, 1);
        return a <= b ? (a, b) : (b, a);
    }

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
        var numbers = spec.BarNumbers ?? (spec.BarNumber == true ? new List<string> { FansKey, LoadKey, PowerKey, MemoryKey } : new List<string>());
        return new SectionBars(
            rows.Contains(FansKey),
            rows.Contains(LoadKey),
            rows.Contains(PowerKey),
            rows.Contains(MemoryKey),
            NormalizeStyle(spec.BarStyle),
            spec.FanNumbers == Percent ? Percent : Rpm,
            numbers.Contains(FansKey),
            numbers.Contains(LoadKey),
            numbers.Contains(PowerKey),
            numbers.Contains(MemoryKey));
    }

    /// <summary>
    /// What a bar of this kind of reading counts as 100 %: <see cref="FansKey"/> for fans (their maximum) and fan duty
    /// (100 %), <see cref="LoadKey"/> and <see cref="PercentKey"/> 100 %, <see cref="PowerKey"/> the highest watts seen,
    /// <see cref="MemoryKey"/> the memory's total (memory used with a known total), <see cref="TemperatureKey"/>
    /// 100 °C, and <see cref="HighestKey"/> the highest reading seen (clocks, voltages, memory without a total, rates…).
    /// </summary>
    public static string KindOf(SensorKind kind, bool hasTotal) => kind switch
    {
        SensorKind.Fan or SensorKind.Control => FansKey,
        SensorKind.Load => LoadKey,
        SensorKind.Power => PowerKey,
        SensorKind.Data or SensorKind.SmallData when hasTotal => MemoryKey,
        SensorKind.Temperature => TemperatureKey,
        SensorKind.Level or SensorKind.Humidity => PercentKey,
        _ => HighestKey,
    };

    /// <summary>
    /// Whether a section row shows as a bar, and with its number after it. A row is a bar when its key is in
    /// <see cref="TileSpec.BarRows"/>; a section saved before rows chose for themselves (no BarRows) goes by its kind
    /// settings (<see cref="Of"/>), where only fans, load, power and memory used with a total could be bars.
    /// </summary>
    /// <param name="rowKey">The row's automatic name, as <see cref="TileSpec.HiddenRows"/> and <see cref="TileSpec.Labels"/> use.</param>
    /// <param name="kind">The kind of the row's one value (a row with more than one value is never a bar).</param>
    /// <param name="hasTotal">The value is memory used whose total is known.</param>
    /// <returns>The bar, or null when the row shows its number only.</returns>
    public static SectionRowBar? RowBar(TileSpec spec, string rowKey, SensorKind kind, bool hasTotal)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(rowKey);
        var barKind = KindOf(kind, hasTotal);
        if (spec.BarRows is { } rows)
        {
            return rows.Contains(rowKey) ? new SectionRowBar(barKind, spec.BarNumberRows?.Contains(rowKey) == true) : null;
        }

        var bars = Of(spec);
        var (isBar, number) = barKind switch
        {
            FansKey => (bars.Fans, bars.FansNumber),
            LoadKey => (bars.Load, bars.LoadNumber),
            PowerKey => (bars.Power, bars.PowerNumber),
            MemoryKey => (bars.Memory, bars.MemoryNumber),
            _ => (false, false),
        };
        return isBar ? new SectionRowBar(barKind, number) : null;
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

    /// <summary>
    /// Writes these settings into a section tile (and clears its old <see cref="TileSpec.Metric"/>); its
    /// <see cref="TileSpec.BarRows"/> are left as they are.
    /// </summary>
    public void ApplyTo(TileSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        spec.Bars = Keys(Fans, Load, Power, Memory);
        spec.BarStyle = NormalizeStyle(Style);
        spec.BarNumbers = Keys(FansNumber, LoadNumber, PowerNumber, MemoryNumber);
        spec.BarNumber = null;
        spec.FanNumbers = FanNumbers == Percent ? Percent : Rpm;
        spec.Metric = null;
    }

    /// <summary>The keys of the switched-on kinds, in a fixed order; null when none is.</summary>
    private static List<string>? Keys(bool fans, bool load, bool power, bool memory)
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

        if (memory)
        {
            keys.Add(MemoryKey);
        }

        return keys.Count > 0 ? keys : null;
    }
}
