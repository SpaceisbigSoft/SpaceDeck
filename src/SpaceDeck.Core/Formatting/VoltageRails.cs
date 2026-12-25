using System.Globalization;
using System.Text.RegularExpressions;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Formatting;

/// <summary>
/// Recognizes standard voltage rails from sensor names and judges how far a reading is from nominal.
/// </summary>
public static partial class VoltageRails
{
    /// <summary>ATX allows ±5% on +12V, +5V, +3.3V and +5VSB.</summary>
    public const double AtxTolerance = 0.05;

    /// <summary>Beyond this deviation a rail is critical rather than a warning.</summary>
    public const double CriticalTolerance = 0.08;

    /// <summary>How far from nominal a rail warns and is critical. ATX allows −12 V twice as much as the others.</summary>
    public static (double Warning, double Critical) TolerancesOf(double nominal) => nominal < 0 ? (0.10, 0.15) : (AtxTolerance, CriticalTolerance);

    /// <summary>CMOS battery: below this it's worth replacing soon; below the critical level, settings may be lost.</summary>
    public const double BatteryWarningVolts = 2.8;
    public const double BatteryCriticalVolts = 2.6;

    // Names LHM and board vendors commonly use for fixed rails, matched case-insensitively and ignoring spaces.
    private static readonly Dictionary<string, double> KnownNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["3VCC"] = 3.3,
        ["AVCC"] = 3.3,
        ["AVCC3"] = 3.3,
        ["3VSB"] = 3.3,
        ["VSB"] = 3.3,
        ["AVSB"] = 3.3,
        ["3VSB_ATX"] = 3.3,
        ["5VSB"] = 5.0,
        ["5VCC"] = 5.0,
        ["12VCC"] = 12.0,
        ["VBAT"] = 3.0,
        ["VBATTERY"] = 3.0,
        ["CMOSBATTERY"] = 3.0,
        ["BATTERY"] = 3.0,
    };

    // "+12V", "12V", "+3.3V", "-12 V", "+5V Standby"… but not "Vcore", "VDDSOC" or "Voltage #3".
    [GeneratedRegex(@"^(?<sign>[+-]?)\s*(?<num>\d{1,2}(?:\.\d{1,2})?)\s*V(?:\b|SB|CC|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RailPattern();

    /// <summary>Returns the nominal voltage for a recognizable rail name, or null.</summary>
    public static double? InferNominal(string? sensorName)
    {
        if (string.IsNullOrWhiteSpace(sensorName))
        {
            return null;
        }

        var name = sensorName.Trim();
        var compact = name.Replace(" ", "", StringComparison.Ordinal);

        if (KnownNames.TryGetValue(compact, out var known))
        {
            return known;
        }

        var match = RailPattern().Match(name);
        if (!match.Success)
        {
            return null;
        }

        var number = double.Parse(match.Groups["num"].Value, CultureInfo.InvariantCulture);

        // Only standard rails. Other "x.xV" labels are usually setpoints (DRAM 1.35V etc.) rather than rails.
        if (number is not (12.0 or 5.0 or 3.3))
        {
            return null;
        }

        return match.Groups["sign"].Value == "-" ? -number : number;
    }

    public static bool IsBattery(double nominal) => Math.Abs(nominal - 3.0) < 0.001;

    /// <summary>Signed fractional deviation from nominal, e.g. +0.021 for 12.25 V on a 12 V rail.</summary>
    public static double Deviation(double value, double nominal) =>
        nominal == 0 ? 0 : (value - nominal) / Math.Abs(nominal);

    /// <summary>Judges a reading against its nominal value.</summary>
    public static RailStatus Evaluate(float? value, double? nominal)
    {
        if (value is not { } v || nominal is not { } n || float.IsNaN(v))
        {
            return RailStatus.Unknown;
        }

        if (IsBattery(n))
        {
            return v > BatteryWarningVolts ? RailStatus.Ok
                : v > BatteryCriticalVolts ? RailStatus.Warning
                : RailStatus.Critical;
        }

        // Rounded, as 11.4 V is a hair less in a reading's precision; and at the limit counts as past it, as for alerts.
        var (tolerance, critical) = TolerancesOf(n);
        var deviation = Math.Round(Math.Abs(Deviation(v, n)), 6);

        return deviation < tolerance ? RailStatus.Ok
            : deviation < critical ? RailStatus.Warning
            : RailStatus.Critical;
    }

    /// <summary>The same bands as <see cref="Evaluate"/> as limits, for a rail without an alert rule (the default rules leave out −12 V).</summary>
    public static AlertRule LimitsFor(string sensorId, double nominal)
    {
        if (IsBattery(nominal))
        {
            return new AlertRule { SensorId = sensorId, WarningBelow = BatteryWarningVolts, CriticalBelow = BatteryCriticalVolts };
        }

        var (warning, critical) = TolerancesOf(nominal);
        warning *= Math.Abs(nominal);
        critical *= Math.Abs(nominal);
        return new AlertRule
        {
            SensorId = sensorId,
            WarningBelow = Math.Round(nominal - warning, 3),
            WarningAbove = Math.Round(nominal + warning, 3),
            CriticalBelow = Math.Round(nominal - critical, 3),
            CriticalAbove = Math.Round(nominal + critical, 3),
        };
    }

    /// <summary>The verdict without the CMOS battery among the rails: it has a lowest voltage and no tolerance, so it is named only when low.</summary>
    /// <param name="batteries">Each battery's status and reading.</param>
    public static (RailStatus Status, string Text) Summarize(
        IReadOnlyList<(RailStatus Status, string Text)> rails, IReadOnlyList<(RailStatus Status, string Text)> batteries)
    {
        ArgumentNullException.ThrowIfNull(rails);
        ArgumentNullException.ThrowIfNull(batteries);
        var (status, text) = rails.Count == 0 && batteries.Count > 0
            ? (RailStatus.Unknown, "No standard rails (+12V, +5V, +3.3V, standby) were recognized on this board.")
            : Summarize(rails);
        foreach (var low in batteries.Where(b => b.Status is RailStatus.Warning or RailStatus.Critical))
        {
            status = status == RailStatus.Critical ? status : low.Status;
            text = $"{text.TrimEnd()} The CMOS battery is low: {low.Text}.";
        }

        return (status, text);
    }

    /// <summary>
    /// The Voltages page's one-line verdict. "Within tolerance" needs a reading from every rail: one without counts as
    /// unknown, never as good.
    /// </summary>
    /// <param name="rails">Each standard rail's status and how to name it when it is out of tolerance.</param>
    public static (RailStatus Status, string Text) Summarize(IReadOnlyList<(RailStatus Status, string Text)> rails)
    {
        ArgumentNullException.ThrowIfNull(rails);
        if (rails.Count == 0)
        {
            return (RailStatus.Unknown, "No standard rails (+12V, +5V, +3.3V, standby, battery) were recognized on this board.");
        }

        var unknown = rails.Count(r => r.Status == RailStatus.Unknown);
        if (unknown == rails.Count)
        {
            return (RailStatus.Unknown, "No voltage readings right now.");
        }

        var missing = unknown switch { 0 => "", 1 => "1 has no reading.", _ => $"{unknown} have no reading." };
        var bad = rails.Where(r => r.Status is RailStatus.Warning or RailStatus.Critical).ToList();
        if (bad.Count == 0)
        {
            return unknown == 0
                ? (RailStatus.Ok, $"All {rails.Count} standard rails are within tolerance.")
                : (RailStatus.Unknown, $"{rails.Count - unknown} of {rails.Count} standard rails are within tolerance; {missing}");
        }

        return (bad.Any(r => r.Status == RailStatus.Critical) ? RailStatus.Critical : RailStatus.Warning,
            $"{bad.Count} of {rails.Count} rails out of tolerance: {string.Join(", ", bad.Select(r => r.Text))}. "
            + (unknown == 0 ? "" : missing + " ")
            + "Board sensors can be off by a few percent; confirm with a multimeter before worrying.");
    }
}
