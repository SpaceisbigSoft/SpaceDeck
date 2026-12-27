using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Readings;

namespace SpaceDeck.Core.Tests;

/// <summary>A part group's sizes by width, and the ruler's peak marker and spoken words.</summary>
public class PartFitTests
{
    private static readonly PartContent Card = new(3, HasCores: false, HasBars: true, SharesScale: false);
    private static readonly PartContent Fans = new(0, HasCores: false, HasBars: true, SharesScale: true);
    private static readonly PartContent Cpu = new(3, HasCores: true, HasBars: false, SharesScale: false);

    [Fact]
    public void SixColumns_AreAsInThePicture()
    {
        var card = PartFit.For(492, Card);
        Assert.Equal((3, 24, 44, 54, 18), (card.BigColumns, card.BigGap, card.NumberSize, card.NumberHeight, card.UnitSize));
        Assert.Equal((88, 88, 72, 72, 26), (card.LabelMin, card.ValueMin, card.PeakMin, card.LimitMin, card.RowHeight));
        Assert.True(card is { IsWide: true, HasBars: true, HasPeaks: true, HasLimits: true });

        // Heading, big numbers with their texts, two core lines and three rows, then Vcore, inside 7 grid rows with a card's frame.
        var cpu = PartFit.For(474, Cpu);
        Assert.Equal((8, 22, 20, 86, false), (cpu.CoresPerLine, cpu.RowHeight, cpu.CoreHeight, cpu.PeakMin, cpu.HasLimits));
        var height = 22 + 6 + 20 + cpu.NumberHeight + 14 + 16 + 18 + 12 + (3 * cpu.RowHeight) + (3 * cpu.CoreHeight);
        Assert.True(height + 26 <= (7 * GridLayout.RowPitchPx) - GridLayout.GapPx, $"{height}");
    }

    [Fact]
    public void FourColumns_KeepBarsAndPeaks_WithoutTheLimits()
    {
        var fans = PartFit.For(320, Fans);
        Assert.Equal((98, 78, 40, 0, 26), (fans.LabelMin, fans.ValueMin, fans.PeakMin, fans.LimitMin, fans.RowHeight));
        Assert.True(fans is { IsWide: false, HasBars: true, HasPeaks: true, HasLimits: false });

        var card = PartFit.For(302, Card);
        Assert.Equal((3, false), (card.BigColumns, card.IsWide));
        Assert.InRange(card.NumberSize, 28, 44);
        Assert.Equal(4, PartFit.For(302, Cpu).CoresPerLine);
        Assert.False(PartFit.For(492, Fans).IsWide); // the heading says it for all of them
    }

    [Theory]
    [InlineData(216)]
    [InlineData(246)]
    [InlineData(302)]
    [InlineData(320)]
    [InlineData(474)]
    [InlineData(492)]
    [InlineData(1020)]
    public void EveryWidth_HasRoomForItsColumns(double width)
    {
        foreach (var content in new[] { Card, Fans, Cpu })
        {
            var fit = PartFit.For(width, content);
            var gaps = PartFit.ColumnGap * (2 + (fit.HasPeaks ? 1 : 0) + (fit.HasLimits ? 1 : 0));
            Assert.True(fit.LabelMax + 20 + fit.ValueMin + fit.PeakMin + fit.LimitMax + gaps + (!fit.HasBars ? 0 : fit.HasPeaks ? 40 : 32) <= width + 0.01);
            Assert.True(fit.LabelMin <= fit.LabelMax);
            Assert.True(width / fit.CoresPerLine >= 58 || fit.CoresPerLine == 2);
            var column = ((width + fit.BigGap) / fit.BigColumns) - fit.BigGap;
            Assert.True((fit.NumberSize * 2.3) + 22 <= column + 0.01);
        }
    }

    /// <summary>"Motherboard pump" (about 122 px) made the bars of a Cooling group half as long as those beside it.</summary>
    [Fact]
    public void ALongName_IsWritten_OnlyWhereTheBarsStayGood()
    {
        Assert.Equal((124, 100), (PartFit.For(320, Fans).LabelMax, PartFit.For(320, Fans).LabelRoom));
        Assert.Equal(98, PartFit.For(246, Fans).LabelRoom); // never less than the column takes anyway
        Assert.True(PartFit.For(492, Fans).LabelRoom > 150);
        var noBars = PartFit.For(216, Fans);
        Assert.Equal(noBars.LabelMax, noBars.LabelRoom);
    }

    [Fact]
    public void CoresWithoutRoom_TakeFourPerLine_AndLargeTextNeedsMoreWidth()
    {
        Assert.Equal(4, PartFit.For(474, Cpu, coreWidth: 61).CoresPerLine);
        Assert.False(PartFit.For(474, Card, text: 16.0 / 14).IsWide);
    }

    [Fact]
    public void ThePeakMarker_StandsBeyondTheBar_AndInsideTheScale()
    {
        Assert.Equal(75, Middle(0.30, 0.51));
        Assert.Equal(143, Middle(0.51, 1)); // whole at the end of the scale
        Assert.Equal(75, Middle(double.NaN, 0.51));
        Assert.Null(Middle(0.83, 0.84)); // the bar is as good as there
        Assert.Null(Middle(1, 1));
        Assert.Null(Middle(0.3, double.NaN));
        Assert.Null(RulerPeak.MiddleOf(8, 5, [], 0.5));

        static int? Middle(double position, double peak) =>
            RulerPeak.MiddleOf(148, 5, RulerGeometry.Of(148, 2, 4, position, double.NaN).Bar, peak);
    }

    [Fact]
    public void ARuler_IsReadOutInWords()
    {
        var culture = Thread.CurrentThread.CurrentCulture;
        Thread.CurrentThread.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        try
        {
            Assert.Equal("66 % of the scale, limit at 95 %, peak at 81 %", RulerWords.Of(0.66, 0.95, 0.81));
            Assert.Equal("97 % of the scale, past the limit at 95 %", RulerWords.Of(0.97, 0.95));
            var both = RulerMarks.Of([new(0.85), new(0.95)]);
            Assert.Equal("66 % of the scale, limits at 85 % and 95 %, peak at 81 %", RulerWords.Of(0.66, both, 0.81));
            Assert.Equal("90 % of the scale, past the limit at 85 %, another at 95 %", RulerWords.Of(0.9, both));
            Assert.Equal("97 % of the scale, past the limit at 85 % and the one at 95 %", RulerWords.Of(0.97, both));
            Assert.Equal("70 % of the scale, past the limit at 80 %, another at 60 %", RulerWords.Of(0.7, RulerMarks.Of([new(0.8, IsLow: true), new(0.6, IsLow: true)])));
            Assert.Equal("", RulerWords.Of(double.NaN, 0.95, 0.81));
            Assert.Equal("2.2 % above nominal", RulerWords.OfDeviation(0.6375));
            Assert.Equal("at nominal", RulerWords.OfDeviation(0.5));
            Assert.Equal("8.0 % or more below nominal", RulerWords.OfDeviation(0));
        }
        finally
        {
            Thread.CurrentThread.CurrentCulture = culture;
        }
    }
}
