using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Formatting;

/// <summary>
/// Tells sensors of one name apart: the hardware calls the processor's temperature and its watts both "CPU Package". The kind is
/// added in words, and only where the list has another kind under the same name.
/// </summary>
public static class SensorNames
{
    /// <summary>The names for a list, in its order.</summary>
    /// <param name="sensors">Group: what the list says beside the name anyway (the device); names are only compared within it.</param>
    public static IReadOnlyList<string> Distinct(IEnumerable<(string Name, SensorKind Kind, string Group)> sensors)
    {
        ArgumentNullException.ThrowIfNull(sensors);
        var list = sensors.ToList();
        var shared = list.GroupBy(s => Key(s.Name, s.Group)).Where(g => g.Select(s => WordOf(s.Kind)).Distinct().Skip(1).Any()).Select(g => g.Key).ToHashSet();
        return [.. list.Select(s => shared.Contains(Key(s.Name, s.Group)) ? WithKind(s.Name, s.Kind) : s.Name)];
    }

    /// <summary>The names for a list that says nothing about the device.</summary>
    public static IReadOnlyList<string> Distinct(IEnumerable<(string Name, SensorKind Kind)> sensors) => Distinct(sensors.Select(s => (s.Name, s.Kind, "")));

    /// <summary>
    /// Whether a search asks for this kind of sensor: "power" means the watts first, not the "GPU Power" that is a percentage. At
    /// least three letters of the word, also in the plural.
    /// </summary>
    public static bool IsKindSearched(SensorKind kind, string? search) =>
        (search ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Any(word => word.Length >= 3
            && new[] { WordOf(kind), kind.ToString() }.Any(k => k.StartsWith(word, StringComparison.OrdinalIgnoreCase) || word.Equals(k + "s", StringComparison.OrdinalIgnoreCase)));

    private static (string Name, string Group) Key(string name, string group) => (name.ToUpperInvariant(), group);

    /// <summary>"CPU Package temperature"; a name that ends with the word already stays as it is.</summary>
    private static string WithKind(string name, SensorKind kind) =>
        WordOf(kind) is { Length: > 0 } word && !name.EndsWith(word, StringComparison.OrdinalIgnoreCase) ? $"{name} {word}" : name;

    private static string WordOf(SensorKind kind) => kind switch
    {
        SensorKind.Fan => "speed",
        SensorKind.Control => "duty",
        SensorKind.Data or SensorKind.SmallData => "data",
        SensorKind.Throughput => "rate",
        SensorKind.TimeSpan => "time",
        SensorKind.TemperatureDifference => "temperature difference",
        SensorKind.Other => "",
        _ => kind.ToString().ToLowerInvariant(),
    };
}
