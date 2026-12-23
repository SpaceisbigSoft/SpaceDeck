using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Tests;

/// <summary>How high a part group has to be, added up by hand from the views (an i9-14900K, an RTX 3060 Ti, a cooler with four fans).</summary>
public sealed class PartHeightTests
{
    private static readonly PartCoreCounts Cores = new([8, 16], HaveTemperatures: true);

    private static readonly PartReading[] Cpu =
        [new("Temperature", SensorKind.Temperature), new("Load", SensorKind.Load), new("Power", SensorKind.Power), new("Vcore", SensorKind.Voltage)];

    private static readonly PartReading[] Card =
    [
        new("Temperature", SensorKind.Temperature), new("Hot spot", SensorKind.Temperature), new("Load", SensorKind.Load), new("VRAM used", SensorKind.SmallData, HasTotal: true),
        new("Power", SensorKind.Power), new("Fan", SensorKind.Fan, HardwareKind.Gpu), new("Core clock", SensorKind.Clock), new("Memory clock", SensorKind.Clock),
    ];

    private static readonly PartReading[] Cooling =
    [
        new("Coolant", SensorKind.Temperature, HardwareKind.Cooler), new("Pump", SensorKind.Fan, HardwareKind.Cooler),
        .. new[] { 2, 3, 5, 6 }.Select(n => new PartReading($"System Fan #{n}", SensorKind.Fan, HardwareKind.SuperIo)),
    ];

    private static readonly PartReading[] Memory =
    [
        new("Used", SensorKind.Data, HasTotal: true), new("DIMM 2", SensorKind.Temperature), new("DIMM 4", SensorKind.Temperature), new("Available", SensorKind.Data, HasTotal: true),
    ];

    private static readonly PartReading[] Voltages =
        [.. new[] { 12, 5, 3.3, 3.3, 3.3 }.Select((v, i) => new PartReading($"rail {i}", SensorKind.Voltage, Nominal: v)), new(PartRules.CmosBattery, SensorKind.Voltage, Nominal: 3)];

    private static int Height(string? style, string section, int columns, PartReading[] rows, PartCoreCounts? cores = null, List<string>? big = null) =>
        PartHeight.Of(style, new TileSpec { Type = WidgetType.Section, Section = section, Layout = SectionLayouts.Part, ColSpan = columns, BigRows = big }, rows, cores ?? PartCoreCounts.None);

    [Fact]
    public void ByPart()
    {
        // A card's frame and the heading 52, the big numbers 140, 24 cores 104, Vcore 22.
        Assert.Equal(318, Height(null, "cpu", 6, Cpu, Cores));
        Assert.Equal(52 + 140 + (5 * 26), Height(null, "gpu", 6, Card));
        Assert.Equal(52 + (6 * 26), Height(null, "cooling", 4, Cooling));
        Assert.Equal(52 + (4 * 26), Height(null, "memory", 4, Memory));

        // Three columns: four cores a line at most, and no line for low and peak.
        Assert.True(Height(null, "cpu", 3, Cpu, Cores) > 318);
        Assert.InRange(Height(null, "memory", 3, Memory[..3], big: ["Used"]) + 26, 200, PartHeight.PixelsOf(5));
    }

    [Fact]
    public void Headroom()
    {
        // Frame 53, large number 60, three tracks of 49, Vcore 48, the chart 130; 6 to spare.
        Assert.Equal(53 + 60 + (3 * 49) + 48 + 130 + 6, Height(DashboardStyles.Headroom, "cpu", 4, Cpu, Cores, ["Temperature"]));
        Assert.Equal(53 + 86 + (5 * 49) + 98 + 6, Height(DashboardStyles.Headroom, "gpu", 4, Card, big: []));
        Assert.Equal(53 + (6 * 49) + 33 + 6, Height(DashboardStyles.Headroom, "cooling", 4, Cooling));
        Assert.Equal(53 + (3 * 49) + 32 + 6, Height(DashboardStyles.Headroom, "memory", 3, Memory));
        Assert.Equal(53 + (5 * 26) + 24 + 32 + 6, Height(DashboardStyles.Headroom, "voltages", 3, Voltages));

        // The cores alone: cells, eight a line in six columns.
        Assert.Equal(53 + 84 + 150 + 6, Height(DashboardStyles.Headroom, "cpu", 6, [], Cores));
    }

    [Fact]
    public void QuietRuler()
    {
        // Frame 46, two rows of boxes 172, the table of cores 218.
        Assert.Equal(46 + 172 + 218 + 6, Height(DashboardStyles.QuietRuler, "cpu", 6, Cpu, Cores));
        Assert.Equal(46 + 98 + 246 + 36 + 6, Height(DashboardStyles.QuietRuler, "gpu", 6, Card));
        Assert.Equal(46 + 86 + 148 + 6, Height(DashboardStyles.QuietRuler, "cooling", 6, Cooling));
        Assert.Equal(46 + 98 + 86 + 36 + 6, Height(DashboardStyles.QuietRuler, "memory", 6, Memory));
        Assert.Equal(46 + 56 + 6, Height(DashboardStyles.QuietRuler, "voltages", 12, Voltages)); // six boxes in a line

        // Narrow: one large number 86, the others 41 each.
        Assert.Equal(46 + 86 + (5 * 41) + 6 + 6, Height(DashboardStyles.QuietRuler, "cooling", 4, Cooling));
    }

    [Fact]
    public void RowsHoldTheirPixels()
    {
        Assert.Equal((324, 7, 8), (PartHeight.PixelsOf(7), PartHeight.RowsFor(324), PartHeight.RowsFor(325)));
        Assert.Equal(40, PartHeight.RowsFor(5000));
    }
}
