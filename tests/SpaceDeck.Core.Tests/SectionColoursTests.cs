using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Tests;

public class SectionColoursTests
{
    [Fact]
    public void Of_AnUnsetSectionIsTheDefault_WholeBarAndInk()
    {
        var colours = SectionColours.Of(new TileSpec { Type = WidgetType.Section });

        Assert.Equal(SectionColours.Default, colours);
        Assert.Equal(SectionColours.Whole, colours.NearMax);
        Assert.Equal(SectionColours.Ink, colours.TextColor);
    }

    [Theory]
    [InlineData("whole", "whole")]
    [InlineData("top", "top")]
    [InlineData("off", "off")]
    [InlineData(null, "whole")]
    [InlineData("rainbow", "whole")]
    public void NormalizeNearMax_KeepsKnownModes(string? mode, string expected) =>
        Assert.Equal(expected, SectionColours.NormalizeNearMax(mode));

    [Theory]
    [InlineData("ink", "ink")]
    [InlineData("bar", "bar")]
    [InlineData("own", "own")]
    [InlineData(null, "ink")]
    [InlineData("plaid", "ink")]
    public void NormalizeTextColor_KeepsKnownColours(string? color, string expected) =>
        Assert.Equal(expected, SectionColours.NormalizeTextColor(color));

    [Theory]
    [InlineData(null, 0)]
    [InlineData(3, 3)]
    [InlineData(7, 1)]
    [InlineData(-1, 5)]
    public void NormalizeAccent_FoldsIntoTheSixSeriesColours(int? accent, int expected) =>
        Assert.Equal(expected, SectionColours.NormalizeAccent(accent));

    [Fact]
    public void ApplyTo_StoresDefaultsAsNull()
    {
        var spec = new TileSpec { Type = WidgetType.Section, NearMax = "top", TextColor = "own", TextAccent = 2 };

        SectionColours.Default.ApplyTo(spec);

        Assert.Null(spec.NearMax);
        Assert.Null(spec.TextColor);
        Assert.Null(spec.TextAccent);
    }

    [Fact]
    public void ApplyTo_KeepsTheOwnColourOnlyWithOwn()
    {
        var spec = new TileSpec { Type = WidgetType.Section };

        new SectionColours(SectionColours.Top, SectionColours.Own, 4).ApplyTo(spec);
        Assert.Equal("top", spec.NearMax);
        Assert.Equal("own", spec.TextColor);
        Assert.Equal(4, spec.TextAccent);

        new SectionColours(SectionColours.Off, SectionColours.SameAsBar, 4).ApplyTo(spec);
        Assert.Equal("off", spec.NearMax);
        Assert.Equal("bar", spec.TextColor);
        Assert.Null(spec.TextAccent);
    }

    [Fact]
    public void ApplyThenOf_RoundTrips()
    {
        var spec = new TileSpec { Type = WidgetType.Section };
        var colours = new SectionColours(SectionColours.Top, SectionColours.Own, 5);

        colours.ApplyTo(spec);

        Assert.Equal(colours, SectionColours.Of(spec));
    }

    [Theory]
    [InlineData(0.0, 0)]
    [InlineData(0.84, 0)]
    [InlineData(0.85, 1)]
    [InlineData(0.94, 1)]
    [InlineData(0.95, 2)]
    [InlineData(1.0, 2)]
    [InlineData(double.NaN, 0)]
    public void LevelOf_WarnsFrom85AndIsCriticalFrom95Percent(double fraction, int expected) =>
        Assert.Equal(expected, SectionColours.LevelOf(fraction));

    [Theory]
    [InlineData(20, new[] { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 2 })]
    [InlineData(10, new[] { 0, 0, 0, 0, 0, 0, 0, 0, 1, 2 })]
    public void SegmentLevel_ColoursTheSegmentsPast85And95Percent(int count, int[] expected)
    {
        var levels = Enumerable.Range(0, count).Select(i => SectionColours.SegmentLevel(i, count)).ToArray();
        Assert.Equal(expected, levels);
    }

    [Fact]
    public void SegmentLevel_FiftySegments_SplitsAt85And95Percent()
    {
        var levels = Enumerable.Range(0, 50).Select(i => SectionColours.SegmentLevel(i, 50)).ToArray();

        Assert.All(levels[..42], l => Assert.Equal(0, l)); // top edges 2 % … 84 %
        Assert.Equal(1, levels[42]); // 86 %
        Assert.Equal(1, levels[46]); // 94 %
        Assert.Equal(2, levels[47]); // 96 %
        Assert.Equal(2, levels[49]); // 100 %
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(-1, 20)]
    [InlineData(5, 0)]
    public void SegmentLevel_NoSegmentsOrBadIndex_IsNormal(int index, int count) =>
        Assert.Equal(0, SectionColours.SegmentLevel(index, count));

    [Theory]
    [InlineData(SectionBars.FansKey, true)]
    [InlineData(SectionBars.LoadKey, true)]
    [InlineData(SectionBars.PercentKey, true)]
    [InlineData(SectionBars.MemoryKey, true)]
    [InlineData(SectionBars.TemperatureKey, true)]
    [InlineData(SectionBars.PowerKey, false)]
    [InlineData(SectionBars.HighestKey, false)]
    [InlineData(null, false)]
    public void AppliesTo_OnlyBarsWithARealMaximum(string? kind, bool expected) =>
        Assert.Equal(expected, SectionColours.AppliesTo(kind));

    [Fact]
    public void Clone_CopiesTheColourSettings()
    {
        var tile = new TileSpec { Type = WidgetType.Section, NearMax = "top", TextColor = "own", TextAccent = 3 };

        var copy = tile.Clone();

        Assert.Equal("top", copy.NearMax);
        Assert.Equal("own", copy.TextColor);
        Assert.Equal(3, copy.TextAccent);
    }

    [Fact]
    public void Deserialize_ReadsTheColourSettings_AndOldFilesGetTheDefaults()
    {
        const string json = """
            { "tiles": [
              { "type": "Section", "section": "gpu", "nearMax": "top", "textColor": "own", "textAccent": 2 },
              { "type": "Section", "section": "cpu" } ] }
            """;

        var tiles = DashboardRepository.Deserialize(json)!.Tiles;

        Assert.Equal(new SectionColours(SectionColours.Top, SectionColours.Own, 2), SectionColours.Of(tiles[0]));
        Assert.Equal(SectionColours.Default, SectionColours.Of(tiles[1]));
    }
}
