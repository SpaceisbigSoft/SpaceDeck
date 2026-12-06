using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Tests;

public class SectionBarsTests
{
    [Theory]
    [InlineData(null, false, "steps5", false, "rpm")]
    [InlineData("rpm", false, "steps5", false, "rpm")]
    [InlineData("percent", false, "steps5", false, "percent")]
    [InlineData("bar", true, "steps5", false, "rpm")]
    [InlineData("bar_solid", true, "solid", false, "rpm")]
    [InlineData("bar_accent", true, "accent", false, "rpm")]
    [InlineData("bar_rpm", true, "steps5", true, "rpm")]
    [InlineData("bar_percent", true, "steps5", true, "percent")]
    [InlineData("something new", false, "steps5", false, "rpm")]
    public void FromLegacy_MapsTheOldFanDisplay(string? metric, bool fans, string style, bool number, string fanNumbers)
    {
        var bars = SectionBars.FromLegacy(metric);
        Assert.Equal(SectionBars.Default with { Fans = fans, Style = style, FanNumbers = fanNumbers, FansNumber = number }, bars);
    }

    [Fact]
    public void Of_UsesTheNewSettingsOverTheOldMetric()
    {
        var spec = new TileSpec
        {
            Type = WidgetType.Section,
            Metric = "bar_percent",
            Bars = ["load", "power", "unknown"],
            BarStyle = "steps2",
            BarNumbers = ["power", "unknown"],
            FanNumbers = "rpm",
        };

        Assert.Equal(new SectionBars(false, true, true, false, SectionBars.Steps2, SectionBars.Rpm, false, false, true, false), SectionBars.Of(spec));
    }

    [Fact]
    public void Of_AnEarlySingleNumberSwitch_PutsTheNumberAfterEveryBar()
    {
        var spec = new TileSpec { Type = WidgetType.Section, Bars = ["fans", "load"], BarStyle = "steps5", BarNumber = true };

        Assert.Equal(new SectionBars(true, true, false, false, SectionBars.Steps5, SectionBars.Rpm, true, true, true, true), SectionBars.Of(spec));
    }

    [Fact]
    public void ApplyTo_StoresNumbersPerKind_AndClearsTheEarlySwitch()
    {
        var spec = new TileSpec { Type = WidgetType.Section, BarNumber = true };

        new SectionBars(true, true, true, true, SectionBars.Solid, SectionBars.Rpm, false, true, true, false).ApplyTo(spec);

        Assert.Null(spec.BarNumber);
        Assert.Equal(new List<string> { "fans", "load", "power", "memory" }, spec.Bars);
        Assert.Equal(new List<string> { "load", "power" }, spec.BarNumbers);
        Assert.Equal(new SectionBars(true, true, true, true, SectionBars.Solid, SectionBars.Rpm, false, true, true, false), SectionBars.Of(spec));
    }

    [Fact]
    public void Of_FillsMissingSettingsWithDefaults()
    {
        var spec = new TileSpec { Type = WidgetType.Section, BarStyle = "rainbow" };
        Assert.Equal(SectionBars.Default, SectionBars.Of(spec));
    }

    [Fact]
    public void Normalize_MovesAnOldSectionsMetricIntoTheBarSettings()
    {
        var spec = new TileSpec { Type = WidgetType.Section, Section = "gpu", Metric = "bar_accent" };

        SectionBars.Normalize(spec);

        Assert.Null(spec.Metric);
        Assert.Equal(new List<string> { "fans" }, spec.Bars);
        Assert.Equal("accent", spec.BarStyle);
        Assert.Null(spec.BarNumbers);
        Assert.Null(spec.BarNumber);
        Assert.Equal("rpm", spec.FanNumbers);
    }

    [Fact]
    public void Normalize_LeavesOtherTilesAlone()
    {
        var spec = new TileSpec { Type = WidgetType.CoreMap, Metric = "temperature" };

        SectionBars.Normalize(spec);

        Assert.Equal("temperature", spec.Metric);
        Assert.Null(spec.Bars);
        Assert.Null(spec.BarStyle);
    }

    [Fact]
    public void Deserialize_MigratesAnOldSection()
    {
        const string json = """{ "tiles": [ { "type": "Section", "section": "motherboard", "metric": "bar_rpm" } ] }""";

        var tile = Assert.Single(DashboardRepository.Deserialize(json)!.Tiles);

        Assert.Null(tile.Metric);
        Assert.Equal(SectionBars.Default with { Fans = true, FansNumber = true }, SectionBars.Of(tile));
    }

    [Fact]
    public void ApplyTo_WithoutBars_StoresNoRows()
    {
        var spec = new TileSpec { Type = WidgetType.Section };

        (SectionBars.Default with { FanNumbers = SectionBars.Percent }).ApplyTo(spec);

        Assert.Null(spec.Bars);
        Assert.Equal(SectionBars.Steps5, spec.BarStyle);
        Assert.Equal(SectionBars.Percent, spec.FanNumbers);
        Assert.Equal(SectionBars.Default with { FanNumbers = SectionBars.Percent }, SectionBars.Of(spec));
    }

    [Fact]
    public void Clone_CopiesBarSettings()
    {
        var tile = new TileSpec
        {
            Type = WidgetType.Section,
            Bars = ["fans"],
            BarStyle = "solid",
            BarNumbers = ["fans"],
            FanNumbers = "percent",
            BarRows = ["Load", "Fan"],
            BarNumberRows = ["Fan"],
        };

        var copy = tile.Clone();

        Assert.Equal(tile.BarRows, copy.BarRows);
        Assert.NotSame(tile.BarRows, copy.BarRows);
        Assert.Equal(tile.BarNumberRows, copy.BarNumberRows);
        Assert.NotSame(tile.BarNumberRows, copy.BarNumberRows);

        Assert.Equal(tile.Bars, copy.Bars);
        Assert.NotSame(tile.Bars, copy.Bars);
        Assert.Equal("solid", copy.BarStyle);
        Assert.Equal(tile.BarNumbers, copy.BarNumbers);
        Assert.NotSame(tile.BarNumbers, copy.BarNumbers);
        Assert.Equal("percent", copy.FanNumbers);
    }

    [Theory]
    [InlineData(SensorKind.Fan, false, "fans")]
    [InlineData(SensorKind.Control, false, "fans")]
    [InlineData(SensorKind.Load, false, "load")]
    [InlineData(SensorKind.Power, false, "power")]
    [InlineData(SensorKind.SmallData, true, "memory")]
    [InlineData(SensorKind.Data, true, "memory")]
    [InlineData(SensorKind.Data, false, "highest")]
    [InlineData(SensorKind.Temperature, false, "temperature")]
    [InlineData(SensorKind.Level, false, "percent")]
    [InlineData(SensorKind.Clock, false, "highest")]
    [InlineData(SensorKind.Voltage, false, "highest")]
    [InlineData(SensorKind.Throughput, false, "highest")]
    public void KindOf_SaysWhatABarCountsAsFull(SensorKind kind, bool hasTotal, string expected) =>
        Assert.Equal(expected, SectionBars.KindOf(kind, hasTotal));

    [Fact]
    public void RowBar_WithBarRows_EachRowChoosesForItself()
    {
        var spec = new TileSpec
        {
            Type = WidgetType.Section,
            Bars = ["fans"], // left over from before: BarRows decides
            BarNumbers = ["fans"],
            BarRows = ["Core clock", "Temperature", "Fan"],
            BarNumberRows = ["Core clock", "Load"],
        };

        Assert.Equal(new SectionRowBar("highest", true), SectionBars.RowBar(spec, "Core clock", SensorKind.Clock, hasTotal: false));
        Assert.Equal(new SectionRowBar("temperature", false), SectionBars.RowBar(spec, "Temperature", SensorKind.Temperature, hasTotal: false));
        Assert.Equal(new SectionRowBar("fans", false), SectionBars.RowBar(spec, "Fan", SensorKind.Fan, hasTotal: false));
        Assert.Null(SectionBars.RowBar(spec, "Load", SensorKind.Load, hasTotal: false)); // a number without its bar is just a number
        Assert.Null(SectionBars.RowBar(spec, "Power", SensorKind.Power, hasTotal: false));
    }

    [Fact]
    public void RowBar_EmptyBarRows_ShowsNoBars()
    {
        var spec = new TileSpec { Type = WidgetType.Section, Bars = ["fans", "load"], BarRows = [] };

        Assert.Null(SectionBars.RowBar(spec, "Fan", SensorKind.Fan, hasTotal: false));
        Assert.Null(SectionBars.RowBar(spec, "Load", SensorKind.Load, hasTotal: false));
    }

    [Fact]
    public void RowBar_WithoutBarRows_FallsBackToTheKindSettings()
    {
        var spec = new TileSpec
        {
            Type = WidgetType.Section,
            Bars = ["fans", "power", "memory"],
            BarStyle = "steps5",
            BarNumbers = ["power"],
        };

        Assert.Equal(new SectionRowBar("fans", false), SectionBars.RowBar(spec, "Fan", SensorKind.Fan, hasTotal: false));
        Assert.Equal(new SectionRowBar("fans", false), SectionBars.RowBar(spec, "Fan", SensorKind.Control, hasTotal: false));
        Assert.Equal(new SectionRowBar("power", true), SectionBars.RowBar(spec, "Power", SensorKind.Power, hasTotal: false));
        Assert.Equal(new SectionRowBar("memory", false), SectionBars.RowBar(spec, "VRAM used", SensorKind.SmallData, hasTotal: true));
        Assert.Null(SectionBars.RowBar(spec, "VRAM used", SensorKind.SmallData, hasTotal: false));
        Assert.Null(SectionBars.RowBar(spec, "Load", SensorKind.Load, hasTotal: false));
        Assert.Null(SectionBars.RowBar(spec, "Core clock", SensorKind.Clock, hasTotal: false));
        Assert.Null(SectionBars.RowBar(spec, "Temperature", SensorKind.Temperature, hasTotal: false));
    }

    [Fact]
    public void RowBar_OldMetric_StillShowsFanBars()
    {
        var spec = new TileSpec { Type = WidgetType.Section, Metric = "bar_rpm" };

        Assert.Equal(new SectionRowBar("fans", true), SectionBars.RowBar(spec, "System Fan #1", SensorKind.Fan, hasTotal: false));
        Assert.Null(SectionBars.RowBar(spec, "Temperature", SensorKind.Temperature, hasTotal: false));
    }

    [Fact]
    public void Deserialize_KeepsBarRows()
    {
        const string json = """{ "tiles": [ { "type": "Section", "section": "gpu", "barStyle": "solid", "barRows": [ "Load" ], "barNumberRows": [ "Load" ] } ] }""";

        var tile = Assert.Single(DashboardRepository.Deserialize(json)!.Tiles);

        Assert.Equal(new List<string> { "Load" }, tile.BarRows);
        Assert.Equal(new SectionRowBar("load", true), SectionBars.RowBar(tile, "Load", SensorKind.Load, hasTotal: false));
        Assert.Null(tile.Bars);
    }

    [Theory]
    [InlineData("steps10", 10)]
    [InlineData("steps5", 20)]
    [InlineData("steps2", 50)]
    [InlineData(null, 20)]
    [InlineData("solid", null)]
    [InlineData("accent", null)]
    public void StepsOf_GivesTheSegmentCount(string? style, int? expected) => Assert.Equal(expected, SectionBars.StepsOf(style));

    [Theory]
    [InlineData(0.0, 0.0)]
    [InlineData(-0.5, 0.0)]
    [InlineData(double.NaN, 0.0)]
    [InlineData(0.009, 0.0)]
    [InlineData(0.01, 0.02)]
    [InlineData(0.371, 0.38)]
    [InlineData(0.369, 0.36)]
    [InlineData(0.5, 0.5)]
    [InlineData(0.995, 1.0)]
    [InlineData(1.0, 1.0)]
    [InlineData(3.0, 1.0)]
    public void RoundToStep_MovesInTwoPercentSteps(double fraction, double expected) =>
        Assert.Equal(expected, SectionBars.RoundToStep(fraction), 9);
}

public class HighestSeenTests
{
    [Theory]
    [InlineData(null, false)]
    [InlineData(0f, false)]
    [InlineData(-12f, false)]
    [InlineData(float.NaN, false)]
    [InlineData(float.PositiveInfinity, false)]
    [InlineData(65535f, false)]
    [InlineData(250f, true)]
    public void IsUsable_IgnoresZeroNegativeNaNAndGlitches(float? value, bool expected) =>
        Assert.Equal(expected, HighestSeen.IsUsable(value, 30_000));

    [Fact]
    public void Raise_KeepsTheHighestUsableReading()
    {
        var highest = new Dictionary<string, float>();

        Assert.True(HighestSeen.Raise(highest, "cpu", 120, 5_000));
        Assert.False(HighestSeen.Raise(highest, "cpu", 80, 5_000));
        Assert.False(HighestSeen.Raise(highest, "cpu", float.NaN, 5_000));
        Assert.False(HighestSeen.Raise(highest, "cpu", 0, 5_000));
        Assert.False(HighestSeen.Raise(highest, "cpu", 9_999, 5_000));
        Assert.True(HighestSeen.Raise(highest, "cpu", 180, 5_000));
        Assert.False(HighestSeen.Raise(highest, "gpu", null, 5_000));

        Assert.Equal(180f, highest["cpu"]);
        Assert.False(highest.ContainsKey("gpu"));
    }

    [Theory]
    [InlineData(0f, null, null)]
    [InlineData(200f, null, 200f)]
    [InlineData(200f, 250f, 250f)]
    [InlineData(300f, 250f, 300f)]
    [InlineData(0f, 65535f, null)]
    [InlineData(float.NaN, 90f, 90f)]
    public void Max_TakesTheLargerUsableOfLearnedAndSession(float learned, float? session, float? expected) =>
        Assert.Equal(expected, HighestSeen.Max(learned, session, 30_000));

    [Theory]
    [InlineData(50.0, 100.0, 0.5)]
    [InlineData(150.0, 100.0, 1.0)]
    [InlineData(-5.0, 100.0, 0.0)]
    [InlineData(null, 100.0, 0.0)]
    [InlineData(50.0, null, 0.0)]
    [InlineData(50.0, 0.0, 0.0)]
    [InlineData(double.NaN, 100.0, 0.0)]
    public void Fraction_IsAShareOfTheMaximum(double? value, double? max, double expected) =>
        Assert.Equal(expected, HighestSeen.Fraction(value, max), 9);

    [Theory]
    [InlineData("marker", "marker")]
    [InlineData("accent", "accent")]
    [InlineData("Marker", "steps5")]
    [InlineData(null, "steps5")]
    public void NormalizeStyle_KnowsTheMarkerStyle(string? style, string expected) =>
        Assert.Equal(expected, SectionBars.NormalizeStyle(style));

    [Theory]
    [InlineData("marker", null)]
    [InlineData("solid", null)]
    [InlineData("steps10", 10)]
    [InlineData("steps2", 50)]
    public void StepsOf_MarkerHasNoSteps(string style, int? expected) => Assert.Equal(expected, SectionBars.StepsOf(style));

    [Fact]
    public void Styles_AppendsMarkerLast() => Assert.Equal("marker", SectionBars.Styles[^1]);

    [Theory]
    [InlineData(0.2, 0.7, 0.2, 0.7)]
    [InlineData(0.7, 0.2, 0.2, 0.7)]
    [InlineData(-0.5, 1.5, 0, 1)]
    public void Band_IsOrderedAndKeptWithinTheBar(double low, double high, double expectedLow, double expectedHigh)
    {
        var (l, h) = SectionBars.Band(low, high);
        Assert.Equal(expectedLow, l, 6);
        Assert.Equal(expectedHigh, h, 6);
    }

    [Theory]
    [InlineData(double.NaN, 0.5)]
    [InlineData(0.5, double.NaN)]
    [InlineData(0.1, double.PositiveInfinity)]
    public void Band_UnknownEnd_HasNoBand(double low, double high)
    {
        var (l, h) = SectionBars.Band(low, high);
        Assert.True(double.IsNaN(l));
        Assert.True(double.IsNaN(h));
    }
}
