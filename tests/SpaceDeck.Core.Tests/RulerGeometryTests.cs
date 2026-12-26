using System.Globalization;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Readings;

namespace SpaceDeck.Core.Tests;

public class RulerGeometryTests
{
    private static RulerGeometry Of(double position, double mark, int width = 246) =>
        RulerGeometry.Of(width, 2, 4, position, mark);

    [Fact]
    public void BelowTheLimit_TheBarEndsBeforeTheMark()
    {
        var ruler = Of(0.45, 0.85);
        Assert.Equal([new RulerPiece(0, 111)], ruler.Bar);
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
        var ruler = Of(position, 0.95);
        var mark = ruler.Mark!.Value;
        Assert.True(ruler.IsPast);
        Assert.Equal(new RulerPiece(0, mark), ruler.Bar[0]);
        Assert.Equal(mark + 2, ruler.Bar[1].From);
        Assert.True(ruler.Bar[1].To - ruler.Bar[1].From >= 4);
        Assert.InRange(ruler.Bar[1].To, 0, 246);
    }

    [Fact]
    public void TheMarkNeverMoves_AndStaysOnTheScale()
    {
        Assert.Equal(Of(0.1, 0.85).Mark, Of(0.97, 0.85).Mark);
        Assert.Equal(244, Of(1, 1).Mark);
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

    /// <summary>WPF throws on a negative width (2026-12-05).</summary>
    [Fact]
    public void EveryPieceHasAWidth_AtAnySize()
    {
        foreach (var width in new[] { 0, 1, 2, 3, 7, 40, 246 })
        {
            for (var i = -2; i <= 22; i++)
            {
                foreach (var mark in new[] { double.NaN, 0, 0.5, 0.95, 1 })
                {
                    var ruler = Of(i / 20.0, mark, width);
                    Assert.All(ruler.Bar, p => Assert.True(p.From >= 0 && p.To > p.From && p.To <= width));
                    Assert.True(ruler.Mark is null || (ruler.Mark >= 0 && ruler.Mark + 2 <= width));
                    foreach (var second in new[] { 0, 0.52, 0.97, 1 })
                    {
                        var two = RulerGeometry.Of(width, 2, 4, i / 20.0, RulerMarks.Of([new(mark), new(second, IsLow: i % 2 == 0)]));
                        Assert.All(two.Bar, p => Assert.True(p.From >= 0 && p.To > p.From && p.To <= width));
                        Assert.True(two.Marks.Count < 2 || (two.Marks[1].Left > two.Marks[0].Left + 2 && two.Marks[1].Left + 2 <= width));
                    }
                }
            }
        }
    }

    /// <summary>Warns at 85, critical from 95: both marks stand at every reading, and only a limit that is passed cuts the bar.</summary>
    [Theory]
    [InlineData(double.NaN, 0, false, false)]
    [InlineData(0.69, 1, false, false)]
    [InlineData(0.85, 2, true, false)]
    [InlineData(0.949, 2, true, false)]
    [InlineData(0.95, 3, true, true)]
    [InlineData(1, 3, true, true)]
    public void TwoLimits_HaveTwoMarks_ThatNeverMove(double position, int pieces, bool isPast, bool isPastSecond)
    {
        var ruler = RulerGeometry.Of(246, 2, 4, position, RulerMarks.Of([new(0.95), new(0.85)]));
        Assert.Equal([new(208, isPast), new(233, isPastSecond)], ruler.Marks);
        Assert.Equal(pieces, ruler.Bar.Count);
        Assert.All(ruler.Bar, p => Assert.True(p.To <= 208 || (p.From >= 210 && p.To <= 233) || p.From >= 235));
        Assert.True(!isPastSecond || ruler.Bar[2].To - ruler.Bar[2].From >= 4);
    }

    [Fact]
    public void TwoLimits_WithoutRoomForTwoMarks_HaveOne()
    {
        Assert.Single(RulerGeometry.Of(20, 2, 4, 0.5, RulerMarks.Of([new(0.94), new(0.95)])).Marks);
    }

    /// <summary>Warns below 800, critical below 600, of 1,000: a normal bar goes past both marks, and stops before one that is reached.</summary>
    [Theory]
    [InlineData(0.9, true, true)]
    [InlineData(0.8, true, false)] // exactly at the limit counts, as the rule does
    [InlineData(0.7, true, false)]
    [InlineData(0.6, false, false)]
    [InlineData(0, false, false)]
    public void LowLimits_HaveMarksToo(double position, bool pastCritical, bool pastWarning)
    {
        var ruler = RulerGeometry.Of(1000, 2, 4, position, RulerMarks.Of([new(0.8, IsLow: true), new(0.6, IsLow: true)]));
        Assert.Equal([new(599, pastCritical), new(799, pastWarning)], ruler.Marks);
        Assert.All(ruler.Bar, p => Assert.True(p.To <= 599 || (p.From >= 601 && p.To <= 799) || p.From >= 801));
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
