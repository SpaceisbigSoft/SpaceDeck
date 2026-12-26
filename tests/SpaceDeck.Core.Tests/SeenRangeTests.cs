using System.Globalization;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Readings;

namespace SpaceDeck.Core.Tests;

public sealed class SeenRangeTests
{
    private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");

    [Theory]
    [InlineData(0.712, 0.02)] // the lowest: one step stays lit
    [InlineData(0.6, 0.02)]
    [InlineData(1.014, 0.5)]
    [InlineData(1.316, 1.0)]
    [InlineData(1.4, 1.0)]
    [InlineData(0.0, 0.0)] // switched off
    [InlineData(null, double.NaN)]
    public void ABar_RunsFromTheLowestToTheHighest(double? value, double expected) =>
        Assert.Equal(expected, SeenRange.Of(0.712, 1.316)!.Value.ShareOf(value), 6);

    [Theory]
    [InlineData(1.250, 1.250)] // the first level learned
    [InlineData(1.248, 1.252)]
    [InlineData(null, 1.250)] // from settings older than the lowest
    [InlineData(1.250, null)]
    public void ARailThatHardlyChanges_StillEndsAtItsHighest_AndStaysNearlyFull(double? lowest, double? highest)
    {
        var range = SeenRange.Of(lowest, highest)!.Value;

        Assert.True(range.IsWidened);
        Assert.Equal(range.Highest, range.End);
        Assert.Equal(range.Highest * SeenRange.LeastSpan, range.End - range.Start, 6);
        Assert.Equal(1, range.ShareOf(range.Highest));
        Assert.InRange(range.ShareOf(1.248), 0.9, 1);
    }

    [Fact]
    public void LevelsAreInOrder_AndUnusableOnesDontCount()
    {
        Assert.Equal(SeenRange.Of(0.7, 1.3), SeenRange.Of(1.3, 0.7)); // a voltage that never rests
        Assert.False(SeenRange.Of(0.7, 1.3)!.Value.IsWidened);
        Assert.Null(SeenRange.Of(null, null));
        Assert.Null(SeenRange.Of(0, 1.3));
        Assert.Null(SeenRange.Of(double.NaN, 1.3));
    }

    [Fact]
    public void Lower_KeepsTheLowestUsableReading()
    {
        var lowest = new Dictionary<string, float>();

        Assert.True(HighestSeen.Lower(lowest, "vcore", 1.2f, 100));
        Assert.False(HighestSeen.Lower(lowest, "vcore", 1.3f, 100));
        Assert.False(HighestSeen.Lower(lowest, "vcore", 0, 100));
        Assert.False(HighestSeen.Lower(lowest, "vcore", float.NaN, 100));
        Assert.False(HighestSeen.Lower(lowest, "vcore", null, 100));
        Assert.True(HighestSeen.Lower(lowest, "vcore", 0.7f, 100));
        Assert.Equal(0.7f, lowest["vcore"]);

        lowest["vcore"] = 0; // edited by hand
        Assert.True(HighestSeen.Lower(lowest, "vcore", 0.9f, 100));
    }

    [Fact]
    public void AScale_StartsAtTheLowest_ExceptOnATileWithItsOwn()
    {
        var facts = new ReadingFacts("v", SensorKind.Voltage, HardwareKind.SuperIo, "Vcore") { Minimum = 0.712, Maximum = 1.316 };
        var scale = ReadingScale.Of(facts, TemperatureUnit.Celsius, Us);

        Assert.Equal((true, "0.712", "1.014", "1.316"), (scale.IsSeenRange, scale.MinimumText, scale.HalfText, scale.MaximumText));
        Assert.Equal(0.5, scale.PositionOf(1.014)!.Value, 6);
        Assert.Equal(BarState.Normal, ReadingRules.Decide(facts, 1.316, isFullLoad: true).State);

        var own = ReadingScale.Of(facts with { TileMaximum = 1.5 }, TemperatureUnit.Celsius, Us);
        Assert.Equal((false, 0, 1.5), (own.IsSeenRange, own.Minimum, own.Maximum));
        var clock = ReadingScale.Of(new ReadingFacts("c", SensorKind.Clock, HardwareKind.Cpu, "Core") { Maximum = 5400 }, TemperatureUnit.Celsius, Us);
        Assert.Equal((false, 0), (clock.IsSeenRange, clock.Minimum));
    }

    [Fact]
    public void AGraphOfSeveralVoltages_StartsAtTheLowestOfAll()
    {
        ReadingScale Of(double low, double high) =>
            ReadingScale.Of(new ReadingFacts("v", SensorKind.Voltage, HardwareKind.SuperIo, "V") { Minimum = low, Maximum = high }, TemperatureUnit.Celsius, Us);

        var together = ReadingScale.Together([Of(0.7, 1.3), Of(1.36, 1.4)], Us)!;
        Assert.Equal((0.7, 1.4, "0.70", "1.05"), (together.Minimum, together.Maximum, together.MinimumText, together.HalfText));
        Assert.Null(ReadingScale.Together([], Us));
        Assert.Null(ReadingScale.Together([Of(0.7, 1.3), ReadingScale.Of(new ReadingFacts("c", SensorKind.Clock, HardwareKind.Cpu, "Core"))], Us));
    }

    [Fact]
    public void AGraphOfDifferentRails_IsInVolts()
    {
        ReadingScale Rail(double nominal) => ReadingScale.Of(new ReadingFacts("r", SensorKind.Voltage, HardwareKind.SuperIo, "R") { Nominal = nominal }, TemperatureUnit.Celsius, Us);

        var together = ReadingScale.Together([Rail(12), Rail(5)], Us)!;
        Assert.Equal((4.6, 12.96), (Math.Round(together.Minimum, 6), Math.Round(together.Maximum, 6)));
        Assert.Equal(("4.60", "8.78", "12.96", null), (together.MinimumText, together.HalfText, together.MaximumText, together.MiddleText));
        Assert.Equal("+8 %", ReadingScale.Together([Rail(12), Rail(12)], Us)!.MaximumText);
    }

    [Fact]
    public void AGraph_StartsAtTheLowestMinimum_AndKeepsTheLimitInPlace()
    {
        ReadingScale Of(double from, double to) => ReadingScale.Of(new ReadingFacts("t", SensorKind.Temperature, HardwareKind.Gpu, "T")
        {
            TileMinimum = from, TileMaximum = to, Rule = new Alerts.AlertRule { WarningAbove = 75 },
        }, TemperatureUnit.Celsius, Us);

        var together = ReadingScale.Together([Of(50, 100), Of(0, 90)], Us)!;
        Assert.Equal((0, 100, "0", "50", 0.75), (together.Minimum, together.Maximum, together.MinimumText, together.HalfText, together.Mark));
        Assert.Equal((new RulerMark(0.75), 0.75, 0.75), (Assert.Single(together.Marks.All), together.SingleMark, together.LineMark));
    }

    [Fact]
    public void Minus12V_HasALongerScale()
    {
        var scale = ReadingScale.Of(new ReadingFacts("r", SensorKind.Voltage, HardwareKind.SuperIo, "-12V") { Nominal = -12 }, TemperatureUnit.Celsius, Us);
        Assert.Equal(("−15 %", "+15 %"), (scale.MinimumText, scale.MaximumText));
        Assert.Equal((-13.8, -10.2), (Math.Round(scale.Minimum, 6), Math.Round(scale.Maximum, 6)));
        Assert.StartsWith("7", RulerWords.OfDeviation(0.75, -12), StringComparison.Ordinal);
        Assert.StartsWith("4", RulerWords.OfDeviation(0.75), StringComparison.Ordinal);
    }

    [Fact]
    public void AFanBelow200_SaysTheNumberOnceItIsCritical()
    {
        var scale = ReadingScale.Of(new ReadingFacts("f", SensorKind.Fan, HardwareKind.SuperIo, "CPU Fan") { Maximum = 2000, Rule = new Alerts.AlertRule { CriticalBelow = 200 } }, TemperatureUnit.Celsius, Us);
        Assert.Equal(("if it stops", "if it stops (200 or less)"), (scale.LimitTextFor(BarState.Normal), scale.LimitTextFor(BarState.Critical)));
    }
}
