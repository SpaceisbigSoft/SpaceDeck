using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Tests;

/// <summary>How high a part group has to be, added up by hand from the views (an i9-14900K, an RTX 3060 Ti, a cooler with four fans).</summary>
public sealed class PartHeightTests
{
    private static readonly PartCoreCounts Cores = new([8, 16]);

    private static readonly PartReading[] Cpu =
        [new("Temperature", SensorKind.Temperature), new("Load", SensorKind.Load), new("Power", SensorKind.Power), new("Vcore", SensorKind.Voltage)];

    private static readonly PartReading[] Card =
    [
        new("Temperature", SensorKind.Temperature), new("Hot spot", SensorKind.Temperature), new("Load", SensorKind.Load), new("VRAM used", SensorKind.SmallData, HasTotal: true),
        new("Power", SensorKind.Power), new("Fan", SensorKind.Fan), new("Core clock", SensorKind.Clock), new("Memory clock", SensorKind.Clock),
    ];

    private static readonly PartReading[] Cooling =
    [
        new("Coolant", SensorKind.Temperature), new("Pump", SensorKind.Fan),
        .. new[] { 2, 3, 5, 6 }.Select(n => new PartReading($"System Fan #{n}", SensorKind.Fan)),
    ];

    private static readonly PartReading[] Memory =
    [
        new("Used", SensorKind.Data, HasTotal: true), new("DIMM 2", SensorKind.Temperature), new("DIMM 4", SensorKind.Temperature), new("Available", SensorKind.Data, HasTotal: true),
    ];

    private static readonly PartReading[] Voltages =
        [.. new[] { 12, 5, 3.3, 3.3, 3.3 }.Select((v, i) => new PartReading($"rail {i}", SensorKind.Voltage, Nominal: v)), new(PartRules.CmosBattery, SensorKind.Voltage, Nominal: 3)];

    private static int Height(string section, int columns, PartReading[] rows, PartCoreCounts? cores = null, List<string>? big = null) =>
        PartHeight.Of(new TileSpec { Type = WidgetType.Section, Section = section, Layout = SectionLayouts.Part, ColSpan = columns, BigRows = big }, rows, cores ?? PartCoreCounts.None);

    [Fact]
    public void AGroup_IsAsHighAsItsRows()
    {
        // A card's frame and the heading 52, the big numbers 140, 24 cores 104, Vcore 22.
        Assert.Equal(318, Height("cpu", 6, Cpu, Cores));
        Assert.Equal(52 + 140 + (5 * 26), Height("gpu", 6, Card));
        Assert.Equal(52 + (6 * 26), Height("cooling", 4, Cooling));
        Assert.Equal(52 + (4 * 26), Height("memory", 4, Memory));

        // Three columns: four cores a line at most, and no line for low and peak.
        Assert.True(Height("cpu", 3, Cpu, Cores) > 318);
        Assert.InRange(Height("memory", 3, Memory[..3], big: ["Used"]) + 26, 200, PartHeight.PixelsOf(5));
    }

    [Fact]
    public void RowsHoldTheirPixels()
    {
        Assert.Equal((324, 7, 8), (PartHeight.PixelsOf(7), PartHeight.RowsFor(324), PartHeight.RowsFor(325)));
        Assert.Equal(40, PartHeight.RowsFor(5000));
    }
}
