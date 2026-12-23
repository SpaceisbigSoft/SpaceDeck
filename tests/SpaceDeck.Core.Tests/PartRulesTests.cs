using System.Globalization;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Tests;

/// <summary>Order, big numbers, bars and peaks of a dashboard group, and what belongs to its cooling.</summary>
public class PartRulesTests
{
    private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");

    private static TileSpec Part(string section) => new() { Type = WidgetType.Section, Section = section, Layout = SectionLayouts.Part };

    private static IReadOnlyList<string> Sort(TileSpec spec, params string[] rows) =>
        PartRules.Sort(rows, r => r.TrimStart('#'), r => r.StartsWith('#'), spec);

    [Fact]
    public void AList_KeepsItsOrder()
    {
        var spec = new TileSpec { Type = WidgetType.Section, Section = "cpu" };
        string[] rows = ["P-Core 1", "E-Core 1", "Temperature", "Load", "Vcore"];
        Assert.Equal(rows, Sort(spec, rows));

        spec.RowOrder = ["Load"]; // for the new look's list, which sorts itself; the classic one stays
        Assert.Equal(rows, Sort(spec, rows));
    }

    [Fact]
    public void AGroup_HasTheOrderOfItsPicture()
    {
        Assert.Equal(["Temperature", "Load", "Power", "Core 1", "Core 2", "Vcore"], Sort(Part("cpu"), "Core 1", "Core 2", "Temperature", "Load", "Power", "Vcore"));
        Assert.Equal(["Temperature", "Hot spot", "Load", "VRAM used", "Power", "Fan", "Core clock", "Memory clock"],
            Sort(Part("gpu"), "Temperature", "Hot spot", "Core clock", "Memory clock", "Load", "VRAM used", "Power", "Fan"));
        Assert.Equal(["Used", "Slot 2", "Slot 4", "Available"], Sort(Part("memory"), "Used", "Available", "Slot 2", "Slot 4"));

        var own = Part("memory");
        own.RowOrder = ["Available"];
        Assert.Equal(["Available", "Used", "Slot 2"], Sort(own, "Used", "Available", "Slot 2"));
    }

    [Fact]
    public void EachDrive_KeepsItsRows()
    {
        var spec = Part("storage");
        spec.RowOrder = ["B", "Used space"]; // a drive's name stays where it is
        Assert.Equal(["#A", "Used space", "Temperature", "#B", "Used space", "Temperature"],
            Sort(spec, "#A", "Temperature", "Used space", "#B", "Temperature", "Used space"));
    }

    [Fact]
    public void BigNumbers_AreAtMostThree_AndNothingTakesThePlaceOfAMissingOne()
    {
        string[] keys = ["Temperature", "Load", "VRAM used", "Power"];
        var spec = Part("gpu");
        Assert.Equal([0, 1], PartRules.Big(keys, spec)); // no hot spot

        spec.BigRows = ["Hot spot", "Power", "VRAM used", "Load", "Temperature"];
        Assert.Equal([1, 2, 3], PartRules.Big(keys, spec));
        spec.BigRows = [];
        Assert.Empty(PartRules.Big(keys, spec));
        Assert.Empty(PartRules.Big(["Used"], Part("memory")));

        spec.BigRows = ["Temperature"]; // four drives have one
        Assert.Equal([0, 1, 2], PartRules.Big(["Temperature", "Temperature", "Temperature", "Temperature"], spec));
    }

    [Fact]
    public void ClocksAndVcore_NeverHaveABar()
    {
        var spec = Part("cpu");
        Assert.True(PartRules.ShowsBar(spec, "Load", SensorKind.Load, null, false));
        Assert.True(PartRules.ShowsBar(spec, "+12V", SensorKind.Voltage, 12, false));
        Assert.False(PartRules.ShowsBar(spec, "Available", SensorKind.Data, null, true));
        Assert.False(PartRules.ShowsBar(spec, "Read", SensorKind.Throughput, null, false));

        spec.BarRows = ["Core clock", "Vcore", "CMOS battery", "Available"];
        Assert.False(PartRules.ShowsBar(spec, "Core clock", SensorKind.Clock, null, false));
        Assert.False(PartRules.ShowsBar(spec, "Vcore", SensorKind.Voltage, null, false));
        Assert.False(PartRules.ShowsBar(spec, "CMOS battery", SensorKind.Voltage, 3, false));
        Assert.True(PartRules.ShowsBar(spec, "Available", SensorKind.Data, null, true)); // the user asked for it
        Assert.False(PartRules.ShowsBar(spec, "Load", SensorKind.Load, null, false));
    }

    [Fact]
    public void NumbersAndPeaks_FollowTheTicks()
    {
        var spec = Part("gpu");
        Assert.True(PartRules.ShowsNumber(spec, "Load", showsBar: true));
        Assert.Equal((true, false, false), (PartRules.ShowsPeak(spec, "Load"), PartRules.ShowsPeak(spec, "Memory clock"), PartRules.ShowsPeak(spec, "+5V", 5)));

        (spec.BarNumberRows, spec.PeakRows) = ([], ["Memory clock"]);
        Assert.False(PartRules.ShowsNumber(spec, "Load", showsBar: true));
        Assert.True(PartRules.ShowsNumber(spec, "Load", showsBar: false));
        Assert.Equal((false, true), (PartRules.ShowsPeak(spec, "Load"), PartRules.ShowsPeak(spec, "Memory clock")));
    }

    [Theory]
    [InlineData("P-Core 1", "P-cores", "1")]
    [InlineData("E-Core 16", "E-cores", "16")]
    [InlineData("Core 32", "Cores", "32")]
    [InlineData("Core clock", null, "")]
    [InlineData("CPU Core 1", null, "")]
    public void Cores_AreKnownByTheirKey(string key, string? group, string number) =>
        Assert.Equal((group, number), (PartRules.CoreGroupOf(key), PartRules.CoreNumberOf(key)));

    [Fact]
    public void TheClock_IsOneNumber_WhenAllRunAlike()
    {
        Assert.Equal("5,677 MHz", PartRules.ClockText([5677, 5676.6f, null], Us));
        Assert.Equal("up to 4,382 MHz", PartRules.ClockText([4382, 996], Us));
        Assert.Equal("–", PartRules.ClockText([null, float.NaN], Us));
        Assert.Equal("", PartRules.ClockText([], Us));
    }

    [Fact]
    public void TheHottestCores_AreThoseThatShowTheHighestNumber()
    {
        Assert.Equal([false, true, true, false], PartRules.Hottest([28, 29.6f, 30.4f, null], TemperatureUnit.Celsius));
        Assert.Equal([false, false, true, false], PartRules.Hottest([28, 29.6f, 30.4f, null], TemperatureUnit.Fahrenheit)); // 85 and 87
        Assert.Equal([false, false], PartRules.Hottest([30, 30], TemperatureUnit.Celsius));
        Assert.Equal([false, false], PartRules.Hottest([null, null], TemperatureUnit.Celsius));
        Assert.Empty(PartRules.Hottest([], TemperatureUnit.Celsius));
    }

    [Theory]
    [InlineData("Coolant", true)]
    [InlineData("Liquid Temperature", true)]
    [InlineData("Water In", true)]
    [InlineData("Radiator", false)]
    [InlineData("Temperature #1", false)]
    public void OnlyACoolant_IsOne(string name, bool isOne) => Assert.Equal(isOne, CoolingParts.IsCoolant(name));

    [Fact]
    public void Cooling_HasThePumpAndTheDrivenFans_WithoutEmptyHeaders()
    {
        var choice = CoolingParts.Choose(
        [
            new("Pump Fan #1", IsCooler: false, IsDriven: true, HasTurned: false),
            new("System Fan #1", false, true, false),
            new("System Fan #2", false, true, true),
            new("System Fan #3", false, true, null),
            new("Chassis", false, false, true),
            new("Pump", IsCooler: true, false, false), // stands still: trouble, not an empty header
        ]);
        Assert.Equal(5, choice.Pump);
        Assert.Equal([2, 3], choice.Fans);
        Assert.Equal([0, 1], choice.Unused);
    }

    [Fact]
    public void Cooling_WithoutAnyDuty_ShowsEveryFanThatTurns()
    {
        var choice = CoolingParts.Choose([new("Fan #1", false, false, true), new("Fan #2", false, false, false)]);
        Assert.Null(choice.Pump);
        Assert.Equal([0], choice.Fans);
        Assert.Equal([1], choice.Unused);
        Assert.Empty(CoolingParts.Choose([]).Fans);
    }

    [Fact]
    public void AGroup_IsAsHighAsItsRows()
    {
        Assert.Equal(306, PartRules.Height(3, [], 5)); // the graphics card on the picture
        Assert.True(PartRules.Height(3, [32], 1) > PartRules.Height(3, [16], 1));
    }
}
