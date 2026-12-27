using System.Text.RegularExpressions;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Readings;

/// <summary>What a bar in the new look shows; the higher one wins.</summary>
public enum BarState
{
    Normal,

    /// <summary>Working at its maximum, nothing wrong (deep blue).</summary>
    FullLoad,
    Warning,
    Critical,
}

/// <summary>What being near 100 % means for a reading.</summary>
public enum NearMaximum
{
    /// <summary>Nothing: clocks, voltages, temperatures, free memory, battery, fans without a real maximum…</summary>
    Plain,

    /// <summary>It is working hard: CPU and GPU load and power, fans.</summary>
    FullLoad,

    /// <summary>It is running out: RAM, VRAM and drives warn.</summary>
    FillingUp,
}

/// <summary>Where a reading's limits come from.</summary>
public enum LimitSource
{
    Tile,
    AlertRule,

    /// <summary>The section's near-maximum thresholds (memory and drives).</summary>
    Section,
    VoltageRail,
}

/// <summary>The limits in effect, in the sensor's base unit.</summary>
public sealed record ReadingLimits(AlertRule Rule, LimitSource Source);

/// <summary>A bar's state and how much of the bar shows it.</summary>
/// <param name="TopOnly">
/// The section colours only a bar's top end (<see cref="SectionColours.Top"/>): the part past the thresholds. Alert
/// limits always colour the whole bar.
/// </param>
public readonly record struct BarDecision(BarState State, bool TopOnly = false);

/// <summary>
/// The new look's one place that decides a reading's bar state. The classic look keeps its own logic (SensorItem.Level,
/// SectionValue.BarLevel), because nobody's look changes by updating.
/// </summary>
public static partial class ReadingRules
{
    /// <summary>
    /// The temperature of one processor core. It has no alert rule of its own: its mark and line go by the processor's own
    /// temperature ("CPU Package"). It is counted and listed like any mark, but never notifies.
    /// </summary>
    public static bool IsCpuCore(SensorKind kind, HardwareKind hardware, string name) =>
        kind == SensorKind.Temperature && hardware == HardwareKind.Cpu && IsCoreName(name);

    /// <summary>"Core #3", "P-Core #3" or "CPU Core #3": one core itself, not its "(Effective)" clock, a thread or an average.</summary>
    public static bool IsCoreName(string name) => CoreName().IsMatch(name);

    [GeneratedRegex(@"^(CPU )?([PE]-)?Core #[0-9]+$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CoreName();

    /// <summary>What being near 100 % means for this reading.</summary>
    public static NearMaximum NearMaximumOf(ReadingFacts reading)
    {
        ArgumentNullException.ThrowIfNull(reading);
        if (reading.Hardware == HardwareKind.Battery || Has(reading.Name, "Limit"))
        {
            return NearMaximum.Plain; // a full battery is good; "GPU Power Limit" is a setting
        }

        var isRam = reading.Hardware == HardwareKind.Memory && !Has(reading.HardwareName, "Virtual");
        switch (reading.Kind)
        {
            case SensorKind.Load:
                return reading.Hardware switch
                {
                    HardwareKind.Cpu => NearMaximum.FullLoad,
                    // On NVIDIA cards this load is the share of VRAM in use; on AMD cards it is how busy the memory is.
                    HardwareKind.Gpu when reading.Name == "GPU Memory" && Has(reading.Id, "gpu-nvidia") => NearMaximum.FillingUp,
                    HardwareKind.Gpu => NearMaximum.FullLoad,
                    HardwareKind.Memory when isRam => NearMaximum.FillingUp,
                    // Drives also report how busy they are as a load: only the used space warns.
                    HardwareKind.Storage when Has(reading.Name, "Used") => NearMaximum.FillingUp,
                    _ => NearMaximum.Plain,
                };

            // Other hardware's power often never changes, so it always sits at its highest. So does an idle card's on a new
            // installation: its maximum counts only once it was learned while the card (or processor) was busy.
            case SensorKind.Power:
                return reading.MaximumIsReal && reading.Hardware is HardwareKind.Cpu or HardwareKind.Gpu ? NearMaximum.FullLoad : NearMaximum.Plain;

            case SensorKind.Fan:
                return reading.MaximumIsReal ? NearMaximum.FullLoad : NearMaximum.Plain;

            case SensorKind.Control: // fan duty: 100 % is real
                return NearMaximum.FullLoad;

            // "Available" has the same total, but there a full bar means empty memory.
            case SensorKind.Data or SensorKind.SmallData:
                return reading.MaximumIsReal && Has(reading.Name, "Used") && !Has(reading.Name, "Shared")
                    && (isRam || reading.Hardware is HardwareKind.Gpu or HardwareKind.Storage)
                    ? NearMaximum.FillingUp
                    : NearMaximum.Plain;

            default:
                return NearMaximum.Plain;
        }
    }

    /// <summary>
    /// The limits in effect: the tile's own, else the sensor's alert rule, else the section's thresholds for memory and
    /// drives, else a rail's tolerance. Null = no limit set (also when the user switched the alert off); there is no
    /// hidden limit for temperatures.
    /// </summary>
    public static ReadingLimits? LimitsOf(ReadingFacts reading)
    {
        ArgumentNullException.ThrowIfNull(reading);
        if (reading.TileWarning is not null || reading.TileCritical is not null)
        {
            return new(new AlertRule { SensorId = reading.Id, WarningAbove = reading.TileWarning, CriticalAbove = reading.TileCritical }, LimitSource.Tile);
        }

        if (reading.Rule is { } rule)
        {
            return rule is { Enabled: true, HasLimits: true } ? new(rule, LimitSource.AlertRule) : null;
        }

        if (reading.Colours.NearMax != SectionColours.Off && NearMaximumOf(reading) == NearMaximum.FillingUp && !IsShareOfRam(reading.Hardware, reading.HardwareName) && MaximumOf(reading) is { } full)
        {
            var (warn, critical) = SectionColours.NormalizeThresholds(reading.Colours.NearMaxWarn, reading.Colours.NearMaxCritical);
            return new(new AlertRule { SensorId = reading.Id, WarningAbove = full * warn / 100, CriticalAbove = full * critical / 100 }, LimitSource.Section);
        }

        return reading.Nominal is { } nominal ? new(VoltageRails.LimitsFor(reading.Id, nominal), LimitSource.VoltageRail) : null;
    }

    /// <summary>
    /// Graphics in the processor have a small part of the RAM set aside, often 512 MB, and take more as they need it: that part
    /// is full in every game and nothing runs out.
    /// </summary>
    public static bool IsShareOfRam(HardwareKind hardware, string hardwareName) => hardware == HardwareKind.Gpu && GpuNames.IsIntegrated(hardwareName);

    /// <summary>The limits that count now: not the rule of a fan that was never seen above its limit.</summary>
    internal static ReadingLimits? LimitsInEffect(ReadingFacts reading) =>
        LimitsOf(reading) is { } limits && (limits.Source != LimitSource.AlertRule || reading.IsRuleArmed) ? limits : null;

    /// <summary>
    /// The reading at 100 % of the bar: 100 for percentages, and for temperatures (°C) unless a limit is that high
    /// (<see cref="TemperatureEnd"/>); null when it isn't known.
    /// </summary>
    public static double? MaximumOf(ReadingFacts reading)
    {
        ArgumentNullException.ThrowIfNull(reading);
        return reading.Kind == SensorKind.Temperature ? TemperatureEnd(LimitsOf(reading)?.Rule)
            : reading.Kind is SensorKind.Load or SensorKind.Control or SensorKind.Level or SensorKind.Humidity
            ? 100
            : reading.Maximum is { } max && double.IsFinite(max) && max > 0 ? max : null;
    }

    /// <summary>
    /// A temperature bar ends at 100 °C. With a limit of 100 °C or more (105 for a hot spot) that bar would be full before
    /// the limit, so it ends at the next ten above the highest one: 110.
    /// </summary>
    private static double TemperatureEnd(AlertRule? limits)
    {
        var highest = Math.Max(limits?.WarningAbove ?? 0, limits?.CriticalAbove ?? 0);
        return highest >= 100 ? (Math.Floor(highest / 10) + 1) * 10 : 100;
    }

    /// <summary>Percent load from which a processor or graphics card is busy enough for its watts to be a maximum (<see cref="ReadingFacts.MaximumIsReal"/>).</summary>
    public const double BusyLoad = 90;

    /// <summary>
    /// What the <see cref="FullLoadTracker"/> goes by: the reading's share of its maximum. For power never more than the
    /// load of the same device: near the highest watts seen so far isn't full load while the device idles. Null when unknown.
    /// </summary>
    /// <param name="deviceLoad">The load of the whole processor or graphics card in percent; only power needs it.</param>
    public static double? FullLoadShareOf(ReadingFacts reading, double? value, double? deviceLoad)
    {
        ArgumentNullException.ThrowIfNull(reading);
        var share = value / MaximumOf(reading);
        return reading.Kind != SensorKind.Power ? share
            : share is { } s && deviceLoad is { } load ? Math.Min(s, load / 100) : null;
    }

    /// <summary>A fan that stands still can't be at full speed.</summary>
    public static bool IsStopped(SensorKind kind, double? value) => kind == SensorKind.Fan && value < 1;

    /// <summary>
    /// Percent of the maximum from which this reading is at full load (for <see cref="FullLoadTracker"/>): the section's
    /// second threshold, 90 % by default. Null when it never shows full load.
    /// </summary>
    public static int? FullLoadPercentOf(ReadingFacts reading) =>
        NearMaximumOf(reading) == NearMaximum.FullLoad && reading.Colours.NearMax != SectionColours.Off
            ? SectionColours.NormalizeThresholds(reading.Colours.NearMaxWarn, reading.Colours.NearMaxCritical).Critical
            : null;

    /// <summary>The bar's state now: critical, else warning, else full load, else normal. Without a reading it is normal.</summary>
    /// <param name="isFullLoad">What the reading's <see cref="FullLoadTracker"/> says.</param>
    public static BarDecision Decide(ReadingFacts reading, double? value, bool isFullLoad)
    {
        ArgumentNullException.ThrowIfNull(reading);
        if (value is not { } v || !double.IsFinite(v))
        {
            return default;
        }

        var topOnly = reading.Colours.NearMax == SectionColours.Top;
        if (LimitsInEffect(reading) is { } limits)
        {
            var level = limits.Rule.Classify(v, reading.Held, reading.Nominal);
            if (level != AlertLevel.Normal)
            {
                return new(level == AlertLevel.Critical ? BarState.Critical : BarState.Warning, topOnly && limits.Source == LimitSource.Section);
            }
        }

        return isFullLoad && !IsStopped(reading.Kind, v) && FullLoadPercentOf(reading) is not null ? new(BarState.FullLoad, topOnly) : default;
    }

    /// <summary>The state in words, for the corner of a tile; empty when normal.</summary>
    public static string TextOf(BarState state, SensorKind kind) => state switch
    {
        BarState.Critical => "Critical",
        BarState.Warning => "Warning",
        // The duty is what the fan is told to do: it may stand still at 100 %.
        BarState.FullLoad => kind == SensorKind.Fan ? "Full speed" : kind == SensorKind.Control ? "Full duty" : "Full load",
        _ => "",
    };

    private static bool Has(string text, string word) => text.Contains(word, StringComparison.OrdinalIgnoreCase);
}
