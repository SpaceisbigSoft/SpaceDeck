using System.Globalization;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Tests;

/// <summary>The room a big number tile keeps (<see cref="ReadingText.WidestTile"/>).</summary>
public sealed class ReadingTextWidestTests
{
    [Theory]
    [InlineData(SensorKind.Fan, null, 720f, "8,888 RPM")]
    [InlineData(SensorKind.Fan, null, 1139f, "8,888 RPM")]
    [InlineData(SensorKind.Fan, 999.0, 1004f, "8,888 RPM")]
    [InlineData(SensorKind.Fan, null, 12_000f, "88,888 RPM")]
    [InlineData(SensorKind.Power, 9.5, 9.5f, "888 W")]
    [InlineData(SensorKind.Power, 172.0, 1010f, "8,888 W")]
    [InlineData(SensorKind.Temperature, 100.0, 45f, "888 °C")]
    [InlineData(SensorKind.Load, 100.0, null, "888 %")]
    [InlineData(SensorKind.Voltage, 1.3, 1.316f, "8.888 V")]
    [InlineData(SensorKind.Data, 47.7, 9.8f, "88.8 GB")]
    [InlineData(SensorKind.Throughput, null, 5000f, "8888.8 MB/s")]
    public void GoesByTheNumberOfDigits_NotByThePeak(SensorKind kind, double? scaleEnd, float? highest, string expected) =>
        Assert.Equal(expected, ReadingText.WidestTile(kind, scaleEnd is null ? null : 0, scaleEnd, 0, highest, culture: CultureInfo.GetCultureInfo("en-US")));

    [Fact]
    public void HasTheTilesDecimals_AndRoomForAMinus()
    {
        var us = CultureInfo.GetCultureInfo("en-US");
        Assert.Equal("888.8 °C", ReadingText.WidestTile(SensorKind.Temperature, 0, 100, 30, 80, decimals: 1, culture: us));
        Assert.Equal("-88.88 V", ReadingText.WidestTile(SensorKind.Voltage, -13.2, -10.8, -12.1f, -12.05f, isRail: true, culture: us));
        Assert.Equal("-8.8 W", ReadingText.WidestTile(SensorKind.Power, 0, 60, -10, 45, culture: us)); // a battery that discharges
        Assert.Equal("-8.8 W", ReadingText.WidestTile(SensorKind.Power, null, double.NaN, -9.5f, 45, culture: us));
        Assert.Equal("-888 W", ReadingText.WidestTile(SensorKind.Power, 0, 60, -120, 45, culture: us));
        Assert.Equal("888 °C", ReadingText.WidestTile(SensorKind.Temperature, 0, 100, -12, 80, culture: us));
        Assert.Equal("888 °F", ReadingText.WidestTile(SensorKind.Temperature, 0, 100, 30, 80, temperatureUnit: TemperatureUnit.Fahrenheit, culture: us));
    }
}
