using System.Globalization;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Readings;

namespace SpaceDeck.Core.Tests;

public class RulerGeometryTests
{
    private static RulerGeometry Of(double position, double mark, BarState state = BarState.Normal, bool topOnly = false, int width = 246) =>
        RulerGeometry.Of(width, 2, 4, position, mark, new BarDecision(state, topOnly));

    [Fact]
    public void BelowTheLimit_TheBarEndsBeforeTheMark()
    {
        var ruler = Of(0.45, 0.85);
        Assert.Equal([new RulerPiece(0, 111, BarState.Normal)], ruler.Bar);
        Assert.Equal(208, ruler.Mark);
        Assert.False(ruler.IsPast);

        // 84.9 of 85 would round into the mark: it must not look passed.
        Assert.Equal(208, Assert.Single(Of(0.849, 0.85).Bar).To);
    }

    [Theory]
    [InlineData(0.95)] // exactly at the limit counts as past it, as the rule does
    [InlineData(0.96)]
    [InlineData(1)]
    public void PastTheLimit_TheMarkIsCutOut_AndEnoughBarShowsBeyondIt(double position)
    {
        var ruler = Of(position, 0.95, BarState.Warning);
        var mark = ruler.Mark!.Value;
        Assert.True(ruler.IsPast);
        Assert.Equal(new RulerPiece(0, mark, BarState.Warning), ruler.Bar[0]);
        Assert.Equal(mark + 2, ruler.Bar[1].From);
        Assert.True(ruler.Bar[1].To - ruler.Bar[1].From >= 4);
        Assert.InRange(ruler.Bar[1].To, 0, 246);
    }

    [Fact]
    public void TheMarkNeverMoves_AndStaysOnTheScale()
    {
        Assert.Equal(Of(0.1, 0.85).Mark, Of(0.97, 0.85, BarState.Critical).Mark);
        Assert.Equal(244, Of(1, 1, BarState.Critical).Mark);
        Assert.Equal(0, Of(0.5, 0).Mark);
        Assert.Null(Of(0.5, double.NaN).Mark);
    }

    [Fact]
    public void WithoutAReading_OnlyTheMarkIsLeft()
    {
        Assert.Empty(Of(double.NaN, 0.85).Bar);
        Assert.Equal(208, Of(double.NaN, 0.85).Mark);
        Assert.Empty(Of(0, double.NaN).Bar);
        Assert.Equal(1, Assert.Single(Of(0.0001, double.NaN).Bar).To); // turning, however slowly
    }

    [Fact]
    public void TopOnly_ColoursThePartPastTheThresholds()
    {
        Assert.Equal([new RulerPiece(0, 90, BarState.Normal), new RulerPiece(90, 99, BarState.FullLoad)],
            Of(0.99, double.NaN, BarState.FullLoad, topOnly: true, width: 100).Bar);
        Assert.Equal([new RulerPiece(0, 80, BarState.Normal), new RulerPiece(80, 85, BarState.Warning)],
            Of(0.85, double.NaN, BarState.Warning, topOnly: true, width: 100).Bar);
        Assert.Equal([new RulerPiece(0, 80, BarState.Normal), new RulerPiece(80, 90, BarState.Warning), new RulerPiece(90, 95, BarState.Critical)],
            Of(0.95, double.NaN, BarState.Critical, topOnly: true, width: 100).Bar);

        // With the mark at the first threshold the pieces still don't cover it.
        Assert.DoesNotContain(Of(0.95, 0.8, BarState.Critical, topOnly: true, width: 100).Bar, p => p.From < 81 && p.To > 79);
    }

    /// <summary>WPF throws on a negative width (2026-12-05).</summary>
    [Fact]
    public void EveryPieceHasAWidth_AtAnySize()
    {
        foreach (var width in new[] { 0, 1, 2, 3, 7, 40, 246 })
        {
            foreach (var state in Enum.GetValues<BarState>())
            {
                for (var i = -2; i <= 22; i++)
                {
                    foreach (var mark in new[] { double.NaN, 0, 0.5, 0.95, 1 })
                    {
                        foreach (var topOnly in new[] { false, true })
                        {
                            var ruler = Of(i / 20.0, mark, state, topOnly, width);
                            Assert.All(ruler.Bar, p => Assert.True(p.From >= 0 && p.To > p.From && p.To <= width));
                            Assert.True(ruler.Mark is null || (ruler.Mark >= 0 && ruler.Mark + 2 <= width));
                        }
                    }
                }
            }
        }
    }

    [Fact]
    public void TheLimitsWords_EndAtTheMark_ButKeepClearOfTheEnds()
    {
        Assert.Equal(246 * 0.6 - 3 - 66, RulerGeometry.LimitTextLeft(246, 0.6, 66, 7, 20)!.Value, 6);
        Assert.Equal(246 - 20 - 16 - 66, RulerGeometry.LimitTextLeft(246, 0.95, 66, 7, 20)); // "warns at 95  100"
        Assert.Equal(246 - 20 - 16 - 66, RulerGeometry.LimitTextLeft(246, double.NaN, 66, 7, 20)); // "no limit set"
        Assert.Equal(15, RulerGeometry.LimitTextLeft(246, 0.1, 66, 7, 20)); // a low limit
        Assert.Null(RulerGeometry.LimitTextLeft(160, 0.85, 160, 7, 20)); // both limits in a narrow tile
        Assert.Equal(0, RulerGeometry.LimitTextLeft(100, double.NaN, 100, 0, 0)); // nothing else there
    }

    [Theory]
    [InlineData(SensorKind.Power, 95.24f, null, false, "95 W")]
    [InlineData(SensorKind.Power, 4.24f, null, false, "4.2 W")]
    [InlineData(SensorKind.Voltage, 12.096f, null, true, "12.10 V")]
    [InlineData(SensorKind.Voltage, 1.2344f, null, false, "1.234 V")]
    [InlineData(SensorKind.Temperature, 96.4f, null, false, "96 °C")]
    [InlineData(SensorKind.Temperature, 96.4f, 1, false, "96.4 °C")]
    [InlineData(SensorKind.Fan, 2910f, null, false, "2,910 RPM")]
    public void TileText_IsShort(SensorKind kind, float value, int? decimals, bool isRail, string expected) =>
        Assert.Equal(expected, ReadingText.Tile(kind, value, decimals, isRail, TemperatureUnit.Celsius, CultureInfo.InvariantCulture));

    [Fact]
    public void TheMiddleOfAScale_IsPrintedInTheShownUnit()
    {
        var facts = new ReadingFacts("t", SensorKind.Temperature, HardwareKind.Cpu, "CPU Package");
        Assert.Equal("50", ReadingScale.Of(facts, TemperatureUnit.Celsius, CultureInfo.InvariantCulture).HalfText);
        Assert.Equal("122", ReadingScale.Of(facts, TemperatureUnit.Fahrenheit, CultureInfo.InvariantCulture).HalfText);
    }
}
