using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Export;

/// <summary>
/// One sensor as the integration endpoints (<c>/data.json</c>, <c>/metrics</c>) see it: the name the user sees and the
/// current reading in the canonical unit of its kind (<see cref="Formatting.Units"/>; temperatures always in °C).
/// </summary>
/// <param name="Id">Catalog id, e.g. <c>lhm:/intelcpu/0/temperature/0</c>.</param>
/// <param name="HardwareId">Catalog id of the hardware it belongs to (<c>calc</c> for calculated sensors).</param>
/// <param name="Unit">The sensor's own unit text; only used for kinds without a fixed unit (<see cref="SensorKind.Other"/>).</param>
public sealed record ExportSensor(
    string Id,
    string HardwareId,
    string Name,
    SensorKind Kind,
    string Unit,
    float? Value,
    float? Min,
    float? Max);
