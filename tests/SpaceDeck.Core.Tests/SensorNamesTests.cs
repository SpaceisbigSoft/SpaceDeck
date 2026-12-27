using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Tests;

public class SensorNamesTests
{
    [Fact]
    public void TheKindIsAdded_OnlyWhereTheListHasAnotherKindOfThatName() =>
        Assert.Equal(
            ["CPU Package temperature", "GPU Core", "CPU Package power", "GPU Hot Spot"],
            SensorNames.Distinct([("CPU Package", SensorKind.Temperature), ("GPU Core", SensorKind.Temperature), ("CPU Package", SensorKind.Power), ("GPU Hot Spot", SensorKind.Temperature)]));

    [Fact]
    public void OneKind_OrAnotherDevice_NeedsNoWord()
    {
        // Two drives: the kind wouldn't tell them apart.
        Assert.Equal(["Temperature", "Temperature"], SensorNames.Distinct([("Temperature", SensorKind.Temperature), ("Temperature", SensorKind.Temperature)]));
        Assert.Equal(["Core", "Core"], SensorNames.Distinct([("Core", SensorKind.Clock, "CPU"), ("Core", SensorKind.Load, "GPU")]));
        Assert.Equal(["Used", "Used"], SensorNames.Distinct([("Used", SensorKind.Data), ("Used", SensorKind.SmallData)])); // both "data"
        Assert.Empty(SensorNames.Distinct(Array.Empty<(string, SensorKind)>()));
    }

    [Fact]
    public void TheWordIsNotSaidTwice() =>
        Assert.Equal(
            ["GPU Power", "GPU Power load", "Pump Fan speed", "Pump Fan duty"],
            SensorNames.Distinct([("GPU Power", SensorKind.Power), ("GPU Power", SensorKind.Load), ("Pump Fan", SensorKind.Fan), ("Pump Fan", SensorKind.Control)]));

    [Theory]
    [InlineData("power", SensorKind.Power, true)]
    [InlineData("gpu POW", SensorKind.Power, true)]
    [InlineData("power", SensorKind.Load, false)]
    [InlineData("temp", SensorKind.Temperature, true)]
    [InlineData("fans", SensorKind.Fan, true)]
    [InlineData("duty", SensorKind.Control, true)]
    [InlineData("po", SensorKind.Power, false)]
    [InlineData("", SensorKind.Power, false)]
    [InlineData(null, SensorKind.Power, false)]
    [InlineData("other", SensorKind.Power, false)]
    public void ASearchForAKind(string? search, SensorKind kind, bool isSearched) => Assert.Equal(isSearched, SensorNames.IsKindSearched(kind, search));
}
