using SpaceDeck.Core.Model;
using SpaceDeck.Core.Status;

namespace SpaceDeck.Core.Dashboards;

/// <summary>A fan or pump as <see cref="CoolingParts.Choose"/> needs to know it.</summary>
/// <param name="Name">The hardware's own name.</param>
/// <param name="IsCooler">It belongs to a liquid cooler, not to a header of the motherboard.</param>
/// <param name="IsDriven">Its duty is known: something controls it.</param>
/// <param name="HasTurned">It has been seen turning; null = no reading yet.</param>
/// <param name="ShownName">The user's own name for it, or the one shown.</param>
public readonly record struct CoolingFan(string Name, bool IsCooler, bool IsDriven, bool? HasTurned, string? ShownName = null);

/// <summary>What a "cooling" section shows of the fans, by their index.</summary>
/// <param name="Pump">The pump; null without one.</param>
/// <param name="Fans">The driven fans.</param>
/// <param name="Unused">Headers left out because nothing seems connected; they belong in as soon as they turn.</param>
public sealed record CoolingChoice(int? Pump, IReadOnlyList<int> Fans, IReadOnlyList<int> Unused);

/// <summary>Finds the parts of a "cooling" section by the names the hardware gives them.</summary>
public static class CoolingParts
{
    private static readonly string[] CoolantWords = ["Coolant", "Liquid", "Water"];

    /// <summary>A temperature that really is the coolant's: only a name that says so counts.</summary>
    public static bool IsCoolant(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return CoolantWords.Any(w => name.Contains(w, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The key of the pump's own row.</summary>
    public const string PumpKey = "Pump";

    /// <summary>
    /// The key a fan's row is saved by: its name. One that is called "Pump" as well, beside the pump's row, goes by the
    /// hardware's name, or the two would share their choices.
    /// </summary>
    /// <param name="hasPumpRow">The section shows the pump in a row of its own.</param>
    public static string FanKey(string name, string originalName, HardwareKind hardware, bool hasPumpRow) =>
        !hasPumpRow || name != PumpKey ? name
        : originalName != PumpKey ? originalName
        : StatusNames.ClassicPump(hardware) ?? name;

    /// <summary>
    /// The pump (the cooler's before a header of that name) and the driven fans. Empty headers are left out; a cooler's own
    /// pump and fan never are, because there 0 RPM means trouble. Where nothing says it is driven, every turning fan counts.
    /// </summary>
    public static CoolingChoice Choose(IReadOnlyList<CoolingFan> fans)
    {
        ArgumentNullException.ThrowIfNull(fans);
        var all = Enumerable.Range(0, fans.Count).ToList();
        bool IsUsed(int i) => fans[i].IsCooler || fans[i].HasTurned != false;
        bool IsPump(int i) => PumpNames.IsPump(fans[i].Name, fans[i].ShownName);
        var someDriven = fans.Any(f => f.IsDriven);
        bool Counts(int i) => !someDriven || fans[i].IsDriven || fans[i].IsCooler;

        var pumps = all.Where(i => IsPump(i) && IsUsed(i)).OrderBy(i => fans[i].IsCooler ? 0 : 1).ToList();
        int? pump = pumps.Count > 0 ? pumps[0] : null;
        return new(pump,
            [.. all.Where(i => i != pump && IsUsed(i) && Counts(i))],
            [.. all.Where(i => !IsUsed(i) && (Counts(i) || IsPump(i)))]);
    }
}
