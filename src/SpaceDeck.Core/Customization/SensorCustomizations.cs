using System.Text.Json;
using System.Text.Json.Serialization;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Storage;

namespace SpaceDeck.Core.Customization;

/// <summary>
/// The user's changes to one sensor: a display name, hidden, and a linear correction (value × scale + offset) for
/// boards that report a reading at the wrong scale. Applied in the app; the collector always sends raw values.
/// </summary>
public sealed class SensorOverride
{
    /// <summary>Display name; null keeps the hardware's name.</summary>
    public string? Name { get; set; }

    /// <summary>Hidden from lists and pickers (still works where already used).</summary>
    public bool Hidden { get; set; }

    public double Scale { get; set; } = 1;

    public double Offset { get; set; }

    /// <summary>Keys a newer version wrote that this one doesn't know: kept, and written back.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? OtherKeys { get; set; }

    [JsonIgnore]
    public bool HasCorrection => Scale != 1 || Offset != 0;

    [JsonIgnore]
    public bool IsEmpty => string.IsNullOrWhiteSpace(Name) && !Hidden && !HasCorrection && OtherKeys is not { Count: > 0 };

    public double Apply(double raw) => (raw * Scale) + Offset;

    public SensorOverride Clone() => new() { Name = Name, Hidden = Hidden, Scale = Scale, Offset = Offset, OtherKeys = OtherKeys };
}

/// <summary>What a sensor was last seen as, so a sensor that disappears (hardware swapped) can be matched to a new one.</summary>
public sealed class KnownSensor
{
    public string Name { get; set; } = "";

    public SensorKind Kind { get; set; }

    /// <summary>The name first seen with this id, when another sensor has the id now (a swapped card); else null.</summary>
    public string? FirstName { get; set; }

    /// <summary>Hardware/group name, e.g. "NVIDIA GeForce RTX 3060 Ti".</summary>
    public string Hardware { get; set; } = "";
}

/// <summary>All per-sensor customizations plus the last-known names of every sensor seen. Saved as sensors.json.</summary>
public sealed class SensorCustomizations
{
    public int Version { get; set; } = 1;

    public Dictionary<string, SensorOverride> Overrides { get; set; } = new(StringComparer.Ordinal);

    public Dictionary<string, KnownSensor> Known { get; set; } = new(StringComparer.Ordinal);

    /// <summary>
    /// Processors and graphics cards by hardware id, with the name first seen there; never overwritten, so a section saved
    /// without a name (<see cref="Dashboards.TileSpec.HardwareName"/>) still knows its card after a swap.
    /// </summary>
    public Dictionary<string, string> FirstHardware { get; set; } = new(StringComparer.Ordinal);

    /// <summary>The hardware ids whose name in <see cref="FirstHardware"/> is known to be right (<see cref="TiedHardware.Remember"/>).</summary>
    public HashSet<string> CheckedHardware { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Sensor ids another device has now, with what they were before (<see cref="SwappedSensors"/>).</summary>
    public Dictionary<string, SwappedSensor> Swapped { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Missing sensors → the ones the user put in their place by hand, so that the list for the rest of the device keeps to it.</summary>
    public Dictionary<string, string> Chosen { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Keys a newer version wrote that this one doesn't know: kept, and written back.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? OtherKeys { get; set; }
}

/// <summary>
/// A shareable set of customizations for one motherboard model (renames, hidden sensors, scale fixes), so people
/// with the same board get correct names and voltages. Sensor ids from LibreHardwareMonitor are stable per chip.
/// </summary>
public sealed class BoardProfile
{
    public int Version { get; set; } = 1;

    /// <summary>The motherboard name the profile was made on, e.g. "MSI PRO Z790-A WIFI (MS-7E07)".</summary>
    public string Board { get; set; } = "";

    public Dictionary<string, SensorOverride> Overrides { get; set; } = new(StringComparer.Ordinal);
}

/// <summary>JSON load/save for <see cref="SensorCustomizations"/> and <see cref="BoardProfile"/>. Bad files never throw on load.</summary>
public static class CustomizationStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault,
        Converters = { new JsonStringEnumConverter() },
    };

    public static SensorCustomizations Load(string path) => Load(new SafeJsonFile(path));

    /// <summary>
    /// The customizations in <paramref name="file"/>, or its last good copy; empty when there are none to read. Keep using
    /// the same <paramref name="file"/> to save: it refuses when the real file couldn't be read.
    /// </summary>
    public static SensorCustomizations Load(SafeJsonFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        return file.Load(Parse) ?? new SensorCustomizations();
    }

    /// <exception cref="JsonException">Not a sensors.json this version can read.</exception>
    public static SensorCustomizations? Parse(string json) =>
        JsonSerializer.Deserialize<SensorCustomizations>(json, JsonOptions) is { } loaded ? Repair(loaded) : null;

    public static string Serialize(SensorCustomizations customizations) => JsonSerializer.Serialize(customizations, JsonOptions);

    public static void Save(string path, SensorCustomizations customizations)
    {
        ArgumentNullException.ThrowIfNull(customizations);
        SafeJsonFile.WriteAtomic(path, Serialize(customizations));
    }

    public static void ExportProfile(string path, BoardProfile profile) =>
        File.WriteAllText(path, JsonSerializer.Serialize(profile, JsonOptions));

    /// <summary>Largest file <see cref="ImportProfile"/> accepts; real profiles are a few KB.</summary>
    public const long MaxProfileBytes = 4L * 1024 * 1024;

    /// <exception cref="InvalidDataException">Not a board profile.</exception>
    public static BoardProfile ImportProfile(string path)
    {
        if (new FileInfo(path).Length > MaxProfileBytes)
        {
            throw new InvalidDataException("This file is too big to be a SpaceDeck board profile.");
        }

        BoardProfile? profile;
        try
        {
            profile = JsonSerializer.Deserialize<BoardProfile>(File.ReadAllText(path), JsonOptions);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("This file isn't a SpaceDeck board profile.", ex);
        }

        if (profile?.Overrides is not { Count: > 0 })
        {
            throw new InvalidDataException("This file isn't a SpaceDeck board profile (no sensor settings in it).");
        }

        profile.Overrides = Clean(profile.Overrides);
        return profile;
    }

    private static SensorCustomizations Repair(SensorCustomizations c)
    {
        c.Overrides = Clean(c.Overrides);
        c.Known = new Dictionary<string, KnownSensor>(
            (c.Known ?? new Dictionary<string, KnownSensor>()).Where(kv => !string.IsNullOrEmpty(kv.Key) && kv.Value is { Name: not null, Hardware: not null }),
            StringComparer.Ordinal);
        c.FirstHardware = new Dictionary<string, string>(
            (c.FirstHardware ?? new Dictionary<string, string>()).Where(kv => !string.IsNullOrEmpty(kv.Key) && !string.IsNullOrWhiteSpace(kv.Value)),
            StringComparer.Ordinal);
        c.Swapped = new Dictionary<string, SwappedSensor>(
            (c.Swapped ?? new Dictionary<string, SwappedSensor>()).Where(kv => !string.IsNullOrEmpty(kv.Key) && kv.Value is { Name: not null, Hardware: not null }),
            StringComparer.Ordinal);
        foreach (var swapped in c.Swapped.Keys.SelectMany(id => SwappedSensors.Of(c, id)))
        {
            swapped.Settings ??= [];
            swapped.Next = swapped.Next is { Name: not null, Hardware: not null } next ? next : null;
        }

        c.Chosen = new Dictionary<string, string>(
            (c.Chosen ?? new Dictionary<string, string>()).Where(kv => !string.IsNullOrEmpty(kv.Key) && !string.IsNullOrEmpty(kv.Value)),
            StringComparer.Ordinal);

        c.CheckedHardware = new HashSet<string>((c.CheckedHardware ?? []).Where(c.FirstHardware.ContainsKey), StringComparer.Ordinal);
        return c;
    }

    private static Dictionary<string, SensorOverride> Clean(Dictionary<string, SensorOverride>? overrides)
    {
        var result = new Dictionary<string, SensorOverride>(StringComparer.Ordinal);
        foreach (var (id, o) in overrides ?? new Dictionary<string, SensorOverride>())
        {
            if (string.IsNullOrEmpty(id) || o is null)
            {
                continue;
            }

            // A zero or non-finite scale would wipe out the reading; treat it as "no correction".
            if (!double.IsFinite(o.Scale) || o.Scale == 0)
            {
                o.Scale = 1;
            }

            if (!double.IsFinite(o.Offset))
            {
                o.Offset = 0;
            }

            o.Name = string.IsNullOrWhiteSpace(o.Name) ? null : o.Name.Trim();
            if (!o.IsEmpty)
            {
                result[id] = o;
            }
        }

        return result;
    }
}
