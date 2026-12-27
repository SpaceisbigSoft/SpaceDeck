using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Dashboards;

/// <summary>What the device cards need to know about a sensor (the app maps its live sensors to this).</summary>
/// <param name="HardwareName">"NVIDIA GeForce RTX 3060 Ti".</param>
/// <param name="OriginalName">The name the hardware reports (never the user's rename), so the rules recognize it.</param>
/// <param name="Name">The name shown elsewhere.</param>
/// <param name="IsHidden">Hidden by the user on the Sensors page: on no card and in no list.</param>
/// <param name="IsAdvanced">A reading few people want (a fixed limit, a distance): offered in the list, never on a card by itself.</param>
/// <param name="HasDelivered">It has given a reading at least once.</param>
/// <param name="HasTurned">A fan that has been seen turning; null = not known yet.</param>
/// <param name="NominalValue">Of a voltage rail: what it should be.</param>
/// <param name="BoardName">The motherboard's name, on any sensor (its sensors sit on a chip with a name of its own).</param>
public sealed record CardSensor(string Id, string HardwareId, string HardwareName, HardwareKind HardwareKind, SensorKind Kind, string OriginalName, string Name,
    bool IsHidden = false, bool IsAdvanced = false, bool HasDelivered = true, bool? HasTurned = null, double? NominalValue = null, string? BoardName = null);

/// <summary>How the readings of a <see cref="CardGroup"/> are drawn.</summary>
public enum CardGroupStyle
{
    Readings,

    /// <summary>The small grid with an entry per processor core.</summary>
    Cores,
}

/// <param name="Heading">The small heading above it; null = none.</param>
public sealed record CardGroup(string? Heading, CardGroupStyle Style, IReadOnlyList<string> SensorIds);

/// <summary>One device's card on a <see cref="WidgetType.Devices"/> tile.</summary>
/// <param name="Key">The hardware's id, or <see cref="DeviceCards.BoardKey"/> or <see cref="DeviceCards.MemoryKey"/> where several devices share a card.</param>
/// <param name="AllSensorIds">Every reading that can be chosen for it, also those not shown.</param>
/// <param name="HiddenCount">Usable readings that aren't shown.</param>
public sealed record DeviceCard(string Key, string Title, string KindText, IReadOnlyList<CardGroup> Groups, IReadOnlyList<string> AllSensorIds, int HiddenCount);

/// <summary>Which cards a <see cref="WidgetType.Devices"/> tile has, and which readings are on them. Pure.</summary>
public static class DeviceCards
{
    public const string BoardKey = "board";
    public const string MemoryKey = "memory";

    public static IReadOnlyList<DeviceCard> Build(IReadOnlyList<CardSensor> sensors, TileSpec spec) => [];

    /// <summary>"P-core 1", "E-core 9" or "Core 1" for a core's reading; null for any other.</summary>
    public static string? ShortCoreName(string originalName) => null;
}
