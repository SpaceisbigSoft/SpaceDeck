using SpaceDeck.Core.Readings;

namespace SpaceDeck.Core.Tests;

public class EnvelopeGeometryTests
{
    private const double None = double.NaN;

    [Fact]
    public void TheMarks_StandAtTheirShareOfTheScale() =>
        Assert.Equal(new EnvelopeGeometry(120, 107, 203, 339, 379), EnvelopeGeometry.Of(400, 2, 4, 0.3, 0.27, 0.51, 0.85, 0.95));

    [Theory]
    [InlineData(0.8499, 339)] // just below: it ends at the mark
    [InlineData(0.85, 345)] // reached: some of it shows past the mark
    [InlineData(1.0, 400)]
    [InlineData(1.7, 400)]
    [InlineData(0.0001, 1)] // not zero, so not empty
    [InlineData(0, 0)]
    [InlineData(None, 0)]
    public void TheFill_ShowsWhichSideOfTheLimitItIs(double position, int fill) =>
        Assert.Equal(fill, EnvelopeGeometry.Of(400, 2, 4, position, None, None, 0.85, None).Fill);

    [Fact]
    public void WithoutAReading_NothingIsCutOutOfTheFill() =>
        Assert.Equal(new EnvelopeGeometry(0, null, 203, null, null), EnvelopeGeometry.Of(400, 2, 4, None, 0.27, 0.51, None, None));

    [Fact]
    public void ATrackWithoutRoom_DrawsNothing() => Assert.Equal(default, EnvelopeGeometry.Of(2, 2, 4, 0.5, 0.1, 0.9, 0.8, 0.9));

    /// <summary>Any limits, any widths: no two texts touch, and none leaves the track.</summary>
    [Fact]
    public void TheTexts_NeverTouch()
    {
        foreach (var width in new double[] { 20, 60, 100, 148, 246, 404, 800 })
        {
            for (var warning = 0.0; warning <= 1; warning += 0.05)
            {
                for (var critical = warning; critical <= 1; critical += 0.05)
                {
                    var texts = EnvelopeTexts.Place(width, 21, 60, 34, 52, 22, warning, critical);
                    var placed = new[] { (texts.Start, 21.0), (texts.Middle, 60), (texts.End, 34), (texts.Warning, 52), (texts.Critical, 22) }
                        .Where(t => t.Item1 is not null).Select(t => (Left: t.Item1!.Value, Right: t.Item1.Value + t.Item2)).OrderBy(t => t.Left).ToList();
                    Assert.All(placed, t => Assert.True(t.Left >= 0 && t.Right <= width + 0.001));
                    Assert.All(placed.Zip(placed.Skip(1)), pair => Assert.True(pair.First.Right + 5.999 <= pair.Second.Left, $"{width} {warning} {critical}"));
                }
            }
        }
    }

    [Fact]
    public void ALimitsText_StandsUnderItsMark()
    {
        var texts = EnvelopeTexts.Place(400, 21, 60, 34, 52, 0, 0.7, None);
        Assert.Equal((0, 254, 366), (texts.Start, texts.Warning, texts.End));
        Assert.Equal(170, texts.Middle);
        Assert.Null(EnvelopeTexts.Place(400, 21, 60, 34, 52, 0, 0.55, None).Middle);
    }

    [Fact]
    public void TheLimit_BeatsTheScalesEnd_InANarrowTrack()
    {
        var texts = EnvelopeTexts.Place(100, 21, 0, 34, 60, 22, 0.85, 0.95);
        Assert.Equal((0, null, null), (texts.Start, texts.End, texts.Critical));
        Assert.Equal(40, texts.Warning);
    }
}
