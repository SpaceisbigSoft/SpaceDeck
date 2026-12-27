using System.Text.RegularExpressions;
using SpaceDeck.Core.Model;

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
    /// <param name="firstNames">What an id was first seen as. When the id is gone, a device of the same model whose id used to
    /// be another model's has moved there; one that always had its id is a twin, not this one.</param>
    public static string? Resolve(string id, string? name, IEnumerable<(string Id, string Name)> present, Func<string, string?>? firstNames = null)
    {
        ArgumentNullException.ThrowIfNull(present);
        var all = present.ToList();
        var isGone = all.All(p => p.Id != id);
        if (all.Any(p => p.Id == id && IsSame(name, p.Name)))
        {
            // Without a model in one of the names that is only a guess ("AMD Radeon(TM) Graphics" may be the RX 6800): one of that very name wins.
            return all.Exists(p => p.Id == id && IsUnsure(name, p.Name))
                && all.Where(p => p.Id != id && !IsUnsure(name, p.Name) && IsSame(name, p.Name) && (IsRealName(name) || p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                    .Select(p => p.Id).Distinct().ToList() is [var other] ? other : id;
        }

        // The ids changed places (two cards found in another order): follow the name, unless two share it.
        return IsRealName(name) && all.Where(p => IsRealName(p.Name) && IsSame(name, p.Name)).Select(p => p.Id).Distinct().ToList() is [var moved]
            && (!isGone || !IsSame(firstNames?.Invoke(moved), name)) ? moved : null;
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
            || (IsSeries(remembered!) && b.StartsWith(a + " ", StringComparison.Ordinal)) // "RX 7900 Series" may well be the RX 7900 XTX, "RX 570 Series" no RX 5700
            || (IsSeries(now!) && a.StartsWith(b + " ", StringComparison.Ordinal))
            || (a == Vega && b.StartsWith("vega ", StringComparison.Ordinal)) // "Radeon RX Vega" is what some drivers call both
            || (b == Vega && a.StartsWith("vega ", StringComparison.Ordinal));
    }

    /// <summary>Only the maker's name ("NVIDIA"): the driver isn't ready, and which device this is can't be told.</summary>
    public static bool IsBareName(string? name) => string.IsNullOrWhiteSpace(name)
        || Marks().Replace(name, " ").Split([' ', ',', '.', '®', '™', '\u00A0'], StringSplitOptions.RemoveEmptyEntries).All(Makers.Contains);

    /// <summary>One names its model, the other is a full name without one: <see cref="IsSame"/> says yes, but it can be another device.</summary>
    public static bool IsUnsure(string? a, string? b) => IsRealName(a) != IsRealName(b) && !IsBareName(a) && !IsBareName(b);

    /// <summary>
    /// A hardware id now has the name of another device, or of one that may be another ("AMD Radeon(TM) Graphics" after "RX 7900
    /// XTX"). Not when a driver that isn't ready says only "NVIDIA", or names the same model a little differently.
    /// </summary>
    public static bool IsAnother(string before, string now) => !IsBareName(before) && !IsBareName(now) && (!IsSame(before, now) || IsUnsure(before, now));

    /// <summary>The name says which model it is: it has a number of three digits or more ("Radeon Graphics", "Vega 8" don't), or is one of AMD's cards without: Vega and VII.</summary>
    public static bool IsRealName(string? name) => name is not null && Model(name).Split(' ').Any(t => t is Vega or "vii" || t.Count(char.IsAsciiDigit) >= 3);

    private const string Vega = "vega";

    /// <summary>"NVIDIA GeForce RTX 3060Ti Laptop GPU" → "3060 ti": the parts with a digit, and what makes a model another one after them.</summary>
    private static string Model(string name)
    {
        var text = Noise().Replace(name.ToLowerInvariant(), " ");
        text = GluedVariant().Replace(text, "$1 $2");
        var isCard = !GpuNames.IsIntegrated(name);
        var parts = new List<string>();
        var afterNumber = false;
        foreach (var token in text.Split([' ', '-', '_', '/', ',', '®', '™', '\t', '\u00A0'], StringSplitOptions.RemoveEmptyEntries))
        {
            afterNumber = token.Any(char.IsAsciiDigit) || (isCard && token is Vega or "vii") || (afterNumber && Variants.Contains(token));
            if (afterNumber)
            {
                parts.Add(token);
            }
        }

        return string.Join(' ', parts);
    }

    private static bool IsSeries(string name) => name.Contains("series", StringComparison.OrdinalIgnoreCase);

    private static readonly HashSet<string> Makers = new(StringComparer.OrdinalIgnoreCase) { "nvidia", "amd", "ati", "intel", "corporation", "inc", "gpu" };

    private static readonly HashSet<string> Variants = new(StringComparer.Ordinal) { "ti", "super", "xt", "xtx", "gre", "d", "ada" };

    /// <summary>Numbers that don't name the model: brackets, generation, core count, clock, memory, an integrated GPU's name after the processor's.</summary>
    [GeneratedRegex(@"\([^)]*\)|\b\d+th gen\b|\b\d+-core\b|@.*$|\b\d+ ?gb\b|\bg?ddr\d\w*|\b(with|w/) .*$", RegexOptions.CultureInvariant)]
    private static partial Regex Noise();

    [GeneratedRegex(@"\((?:r|tm|c)\)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Marks();

    [GeneratedRegex(@"(\d)(ti|super|xtx|xt|gre)\b", RegexOptions.CultureInvariant)]
    private static partial Regex GluedVariant();

    /// <summary>
    /// Remembers in <see cref="SensorCustomizations.FirstHardware"/> which device this hardware id belongs to. True when that
    /// changed. Call it before the sensors' own last-seen names are overwritten.
    /// </summary>
    /// <remarks>
    /// Only sensors that are there now say what the device was last seen as: after a swap, the ones only the old card had stay
    /// remembered with its name for ever. Early builds of 0.3.0 took the name from those too, so a name they stored is checked
    /// once, and replaced when it is another device's.
    /// </remarks>
    /// <param name="nameNow">What the device is called now.</param>
    /// <param name="sensorIdsNow">Its sensors now.</param>
    public static bool Remember(SensorCustomizations data, string hardwareId, string? nameNow, IEnumerable<string> sensorIdsNow)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(sensorIdsNow);
        if (data.CheckedHardware.Contains(hardwareId))
        {
            return false;
        }

        var seen = sensorIdsNow.Select(id => data.Known.GetValueOrDefault(id)?.Hardware).Where(IsRealName).ToList();

        // Seen before as what it is now, by any of its sensors: no swap. Else it was swapped just now, and most of them know the old one.
        var name = IsRealName(nameNow) && (seen.Count == 0 || seen.Exists(s => IsSame(s, nameNow)))
            ? nameNow
            : seen.GroupBy(s => Model(s!)).MaxBy(g => g.Count())?.First();
        if (name is null)
        {
            return false; // the driver isn't ready: next time
        }

        data.CheckedHardware.Add(hardwareId);
        if (!data.FirstHardware.TryGetValue(hardwareId, out var stored) || !IsSame(stored, name))
        {
            data.FirstHardware[hardwareId] = name;
        }

        return true;
    }

    /// <summary>
    /// A device's name from the sensors seen before (<see cref="SensorCustomizations.Known"/>), or null. Also null when they
    /// name different devices (a card was swapped): which one was there last can't be told.
    /// </summary>
    public static string? NameFromSensors(IReadOnlyDictionary<string, KnownSensor> known, string hardwareId)
    {
        ArgumentNullException.ThrowIfNull(known);
        var prefix = hardwareId + "/";
        string? name = null;
        foreach (var (id, sensor) in known)
        {
            if (id.StartsWith(prefix, StringComparison.Ordinal) && IsRealName(sensor.Hardware))
            {
                if (name is not null && !IsSame(name, sensor.Hardware))
                {
                    return null;
                }

                name ??= sensor.Hardware;
            }
        }

        return name;
    }
}
