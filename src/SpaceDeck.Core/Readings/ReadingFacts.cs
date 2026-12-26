using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Readings;

/// <summary>
/// Everything the new look's rules (<see cref="ReadingRules"/>, <see cref="ReadingScale"/>) need to know about one reading
/// where it is shown. The dashboard, the sidebar, the cooler screen and the phone page all fill in the same facts, so
/// they can't disagree about a colour or a limit.
/// </summary>
/// <param name="Id">The sensor's id.</param>
/// <param name="Name">The hardware's own name for the sensor, not the user's rename.</param>
/// <param name="HardwareName">The hardware's name (tells Windows' virtual memory from the real one).</param>
public sealed record ReadingFacts(string Id, SensorKind Kind, HardwareKind Hardware, string Name, string HardwareName = "")
{
    /// <summary>A voltage rail's nominal value.</summary>
    public double? Nominal { get; init; }

    /// <summary>
    /// The reading at the end of the bar, in the sensor's base unit: a fan's maximum, the highest watts held, memory's
    /// total, the highest reading seen. Temperatures and percentages don't need it.
    /// </summary>
    public double? Maximum { get; init; }

    /// <summary>
    /// Where the scale starts when that isn't 0: the lowest reading seen of a voltage without a nominal value
    /// (<see cref="SeenRange"/>, with <see cref="Maximum"/> as its end). Null for everything else.
    /// </summary>
    public double? Minimum { get; init; }

    /// <summary>
    /// The maximum isn't just the highest seen. For a fan: FanControl's calibration, or its speed at 100 % duty. For memory
    /// in GB or MB: the total is known. For power: it was learned while the processor or graphics card was busy
    /// (<see cref="ReadingRules.BusyLoad"/>).
    /// </summary>
    public bool MaximumIsReal { get; init; }

    /// <summary>The alert rule in effect (the user's or the default); null = none.</summary>
    public AlertRule? Rule { get; init; }

    /// <summary>False for a fan never seen above its limit (an empty header): its rule doesn't count.</summary>
    public bool IsRuleArmed { get; init; } = true;

    /// <summary>The tile's own warning limit, in the base unit. One of the two replaces the sensor's rule, as on classic tiles.</summary>
    public double? TileWarning { get; init; }

    public double? TileCritical { get; init; }

    /// <summary>The tile's own scale, in the base unit.</summary>
    public double? TileMinimum { get; init; }

    public double? TileMaximum { get; init; }

    /// <summary>
    /// The level its mark has had until now (<see cref="LimitMemory"/>): it stays until the reading is clearly back. Normal where
    /// nobody remembers.
    /// </summary>
    public AlertLevel Held { get; init; }

    /// <summary>The section's near-maximum mode and thresholds.</summary>
    public SectionColours Colours { get; init; } = SectionColours.Default;
}
