using System.Text.RegularExpressions;

namespace SpaceDeck.Core.Customization;

/// <summary>
/// Finds the device a section was set to. Hardware ids count from 0 per maker ("lhm:/gpu-nvidia/0"), so when a card is
/// taken out another one can get its id: the remembered name decides whether it is still the same device.
/// </summary>
public static partial class TiedHardware
{
    /// <summary>The id to show now, or null when that device is gone (never another one's id).</summary>
    /// <param name="name">The device's name when it was chosen or first seen; null when unknown (then the id alone counts).</param>
    /// <param name="present">Every device there is now.</param>
    public static string? Resolve(string id, string? name, IEnumerable<(string Id, string Name)> present)
    {
        ArgumentNullException.ThrowIfNull(present);
        var all = present.ToList();
        if (all.All(p => p.Id != id))
        {
            return null;
        }

        if (all.Any(p => p.Id == id && IsSame(name, p.Name)))
        {
            return id;
        }

        // The ids changed places (two cards found in another order): follow the name, unless two share it.
        return all.Where(p => IsRealName(p.Name) && IsSame(name, p.Name)).Select(p => p.Id).Distinct().ToList() is [var moved] ? moved : null;
    }

    /// <summary>
    /// False only when the two names are clearly different models. The same device is named differently after a driver,
    /// LibreHardwareMonitor or language change, so everything that isn't the model number is ignored, and a name without
    /// one (a driver that isn't ready says only "NVIDIA") matches: better the numbers than a wrong "Not found".
    /// </summary>
    public static bool IsSame(string? remembered, string? now)
    {
        if (!IsRealName(remembered) || !IsRealName(now))
        {
            return true;
        }

        var (a, b) = (Model(remembered!), Model(now!));
        return a == b
            || (IsSeries(remembered!) && b.StartsWith(a, StringComparison.Ordinal)) // "RX 7900 Series" may well be the RX 7900 XTX
            || (IsSeries(now!) && a.StartsWith(b, StringComparison.Ordinal));
    }

    /// <summary>The name says which model it is: it has a number of three digits or more ("Radeon Graphics", "Vega 8" don't).</summary>
    public static bool IsRealName(string? name) => name is not null && Model(name).Split(' ').Any(t => t.Count(char.IsAsciiDigit) >= 3);

    /// <summary>"NVIDIA GeForce RTX 3060Ti Laptop GPU" → "3060 ti": the parts with a digit, and what makes a model another one after them.</summary>
    private static string Model(string name)
    {
        var text = Noise().Replace(name.ToLowerInvariant(), " ");
        text = GluedVariant().Replace(text, "$1 $2");
        var parts = new List<string>();
        var afterNumber = false;
        foreach (var token in text.Split([' ', '-', '_', '/', ',', '®', '™', '\t', '\u00A0'], StringSplitOptions.RemoveEmptyEntries))
        {
            afterNumber = token.Any(char.IsAsciiDigit) || (afterNumber && Variants.Contains(token));
            if (afterNumber)
            {
                parts.Add(token);
            }
        }

        return string.Join(' ', parts);
    }

    private static bool IsSeries(string name) => name.Contains("series", StringComparison.OrdinalIgnoreCase);

    private static readonly HashSet<string> Variants = new(StringComparer.Ordinal) { "ti", "super", "xt", "xtx", "gre", "d", "ada" };

    /// <summary>Numbers that don't name the model: brackets, generation, core count, clock, memory, an integrated GPU's name after the processor's.</summary>
    [GeneratedRegex(@"\([^)]*\)|\b\d+th gen\b|\b\d+-core\b|@.*$|\b\d+ ?gb\b|\bg?ddr\d\w*|\b(with|w/) .*$", RegexOptions.CultureInvariant)]
    private static partial Regex Noise();

    [GeneratedRegex(@"(\d)(ti|super|xtx|xt|gre)\b", RegexOptions.CultureInvariant)]
    private static partial Regex GluedVariant();

    /// <summary>A device's name from the sensors seen before (<see cref="SensorCustomizations.Known"/>), or null.</summary>
    public static string? NameFromSensors(IReadOnlyDictionary<string, KnownSensor> known, string hardwareId)
    {
        ArgumentNullException.ThrowIfNull(known);
        var prefix = hardwareId + "/";
        foreach (var (id, sensor) in known)
        {
            if (id.StartsWith(prefix, StringComparison.Ordinal) && IsRealName(sensor.Hardware))
            {
                return sensor.Hardware;
            }
        }

        return null;
    }
}
