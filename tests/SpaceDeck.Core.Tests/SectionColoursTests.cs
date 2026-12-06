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
        Assert.Equal(80, colours.NearMaxWarn);
        Assert.Equal(90, colours.NearMaxCritical);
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
        var spec = new TileSpec { Type = WidgetType.Section, NearMax = "top", TextColor = "own", TextAccent = 2, NearMaxWarn = 70, NearMaxCritical = 75 };

        SectionColours.Default.ApplyTo(spec);

        Assert.Null(spec.NearMax);
        Assert.Null(spec.TextColor);
        Assert.Null(spec.TextAccent);
        Assert.Null(spec.NearMaxWarn);
        Assert.Null(spec.NearMaxCritical);
    }

    [Fact]
    public void ApplyTo_KeepsTheOwnColourOnlyWithOwn()
    {
        var spec = new TileSpec { Type = WidgetType.Section };

        new SectionColours(SectionColours.Top, SectionColours.Own, 4, 80, 90).ApplyTo(spec);
        Assert.Equal("top", spec.NearMax);
        Assert.Equal("own", spec.TextColor);
        Assert.Equal(4, spec.TextAccent);

        new SectionColours(SectionColours.Off, SectionColours.SameAsBar, 4, 80, 90).ApplyTo(spec);
        Assert.Equal("off", spec.NearMax);
        Assert.Equal("bar", spec.TextColor);
        Assert.Null(spec.TextAccent);
    }

    [Fact]
    public void ApplyThenOf_RoundTrips()
    {
        var spec = new TileSpec { Type = WidgetType.Section };
        var colours = new SectionColours(SectionColours.Top, SectionColours.Own, 5, 60, 75);

        colours.ApplyTo(spec);

        Assert.Equal(colours, SectionColours.Of(spec));
    }

    [Fact]
    public void ApplyTo_StoresCustomThresholds_AndDefaultOnesAsNull()
    {
        var spec = new TileSpec { Type = WidgetType.Section };

        new SectionColours(SectionColours.Whole, SectionColours.Ink, 0, 70, 90).ApplyTo(spec);
        Assert.Equal(70, spec.NearMaxWarn);
        Assert.Null(spec.NearMaxCritical);

        new SectionColours(SectionColours.Whole, SectionColours.Ink, 0, 80, 97).ApplyTo(spec);
        Assert.Null(spec.NearMaxWarn);
        Assert.Equal(97, spec.NearMaxCritical);
    }

    [Fact]
    public void ApplyTo_KeepsTheThresholdsWithNearMaximumOff()
    {
        var spec = new TileSpec { Type = WidgetType.Section };

        new SectionColours(SectionColours.Off, SectionColours.Ink, 0, 60, 70).ApplyTo(spec);

        Assert.Equal("off", spec.NearMax);
        Assert.Equal(60, spec.NearMaxWarn);
        Assert.Equal(70, spec.NearMaxCritical);
    }

    [Fact]
    public void ApplyTo_NormalisesTheThresholds()
    {
        var spec = new TileSpec { Type = WidgetType.Section };

        new SectionColours(SectionColours.Whole, SectionColours.Ink, 0, 95, 50).ApplyTo(spec);

        Assert.Equal(95, spec.NearMaxWarn);
        Assert.Equal(96, spec.NearMaxCritical);
    }

    [Theory]
    [InlineData(null, null, 80, 90)]
    [InlineData(70, null, 70, 90)]
    [InlineData(null, 95, 80, 95)]
    [InlineData(60, 75, 60, 75)]
    [InlineData(1, 100, 1, 100)]
    [InlineData(0, 90, 1, 90)] // below 1 %
    [InlineData(-20, 150, 1, 100)] // out of range both ways
    [InlineData(100, null, 99, 100)] // warning at 100 % leaves no room for critical above it
    [InlineData(85, 85, 85, 86)] // critical must be above warning
    [InlineData(95, null, 95, 96)] // a warning past the default critical pushes it up
    [InlineData(null, 50, 80, 81)]
    [InlineData(null, 0, 80, 81)]
    public void NormalizeThresholds_KeepsThemWithin1To100_CriticalAboveWarning(int? warn, int? critical, int expectedWarn, int expectedCritical) =>
        Assert.Equal((expectedWarn, expectedCritical), SectionColours.NormalizeThresholds(warn, critical));

    [Fact]
    public void Of_NormalisesHandEditedThresholds()
    {
        var colours = SectionColours.Of(new TileSpec { Type = WidgetType.Section, NearMaxWarn = 120, NearMaxCritical = 3 });

        Assert.Equal(99, colours.NearMaxWarn);
        Assert.Equal(100, colours.NearMaxCritical);
    }

    [Theory]
    [InlineData(0.0, 0)]
    [InlineData(0.79, 0)]
    [InlineData(0.8, 1)]
    [InlineData(0.89, 1)]
    [InlineData(0.9, 2)]
    [InlineData(1.0, 2)]
    [InlineData(double.NaN, 0)]
    public void LevelOf_ByDefault_WarnsFrom80AndIsCriticalFrom90Percent(double fraction, int expected) =>
        Assert.Equal(expected, SectionColours.LevelOf(fraction, SectionColours.DefaultWarnPercent, SectionColours.DefaultCriticalPercent));

    [Theory]
    [InlineData(0.59, 0)]
    [InlineData(0.6, 1)]
    [InlineData(0.74, 1)]
    [InlineData(0.75, 2)]
    public void LevelOf_UsesTheSectionsOwnThresholds(double fraction, int expected) =>
        Assert.Equal(expected, SectionColours.LevelOf(fraction, 60, 75));

    [Fact]
    public void LevelOf_NormalisesBadThresholds()
    {
        // 95 / 50 is read as 95 / 96.
        Assert.Equal(0, SectionColours.LevelOf(0.94, 95, 50));
        Assert.Equal(1, SectionColours.LevelOf(0.95, 95, 50));
        Assert.Equal(2, SectionColours.LevelOf(0.96, 95, 50));
    }

    [Theory]
    [InlineData(20, new[] { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 2, 2 })]
    [InlineData(10, new[] { 0, 0, 0, 0, 0, 0, 0, 0, 1, 2 })]
    public void SegmentLevel_ByDefault_ColoursTheSegmentsPast80And90Percent(int count, int[] expected)
    {
        var levels = Enumerable.Range(0, count)
            .Select(i => SectionColours.SegmentLevel(i, count, SectionColours.DefaultWarnPercent, SectionColours.DefaultCriticalPercent)).ToArray();
        Assert.Equal(expected, levels);
    }

    [Fact]
    public void SegmentLevel_FiftySegments_SplitsAt80And90Percent()
    {
        var levels = Enumerable.Range(0, 50).Select(i => SectionColours.SegmentLevel(i, 50, 80, 90)).ToArray();

        Assert.All(levels[..40], l => Assert.Equal(0, l)); // top edges 2 % … 80 %
        Assert.Equal(1, levels[40]); // 82 %
        Assert.Equal(1, levels[44]); // 90 %
        Assert.Equal(2, levels[45]); // 92 %
        Assert.Equal(2, levels[49]); // 100 %
    }

    [Fact]
    public void SegmentLevel_UsesTheSectionsOwnThresholds()
    {
        var levels = Enumerable.Range(0, 10).Select(i => SectionColours.SegmentLevel(i, 10, 50, 75)).ToArray();

        // Top edges 10 % … 100 %: past 50 % amber, past 75 % red.
        Assert.Equal(new[] { 0, 0, 0, 0, 0, 1, 1, 2, 2, 2 }, levels);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(-1, 20)]
    [InlineData(5, 0)]
    public void SegmentLevel_NoSegmentsOrBadIndex_IsNormal(int index, int count) =>
        Assert.Equal(0, SectionColours.SegmentLevel(index, count, SectionColours.DefaultWarnPercent, SectionColours.DefaultCriticalPercent));

    [Theory]
    [InlineData(SectionBars.FansKey, true)]
    [InlineData(SectionBars.LoadKey, true)]
    [InlineData(SectionBars.PercentKey, true)]
    [InlineData(SectionBars.MemoryKey, true)]
    [InlineData(SectionBars.TemperatureKey, true)]
    [InlineData(SectionBars.PowerKey, true)]
    [InlineData(SectionBars.HighestKey, false)]
    [InlineData(null, false)]
    public void AppliesTo_BarsWithARealMaximumAndPower(string? kind, bool expected) =>
        Assert.Equal(expected, SectionColours.AppliesTo(kind));

    [Fact]
    public void Clone_CopiesTheColourSettings()
    {
        var tile = new TileSpec { Type = WidgetType.Section, NearMax = "top", TextColor = "own", TextAccent = 3, NearMaxWarn = 70, NearMaxCritical = 85 };

        var copy = tile.Clone();

        Assert.Equal("top", copy.NearMax);
        Assert.Equal("own", copy.TextColor);
        Assert.Equal(3, copy.TextAccent);
        Assert.Equal(70, copy.NearMaxWarn);
        Assert.Equal(85, copy.NearMaxCritical);
    }

    [Fact]
    public void Deserialize_ReadsTheColourSettings_AndOldFilesGetTheDefaults()
    {
        const string json = """
            { "tiles": [
              { "type": "Section", "section": "gpu", "nearMax": "top", "textColor": "own", "textAccent": 2, "nearMaxWarn": 70, "nearMaxCritical": 85 },
              { "type": "Section", "section": "cpu" } ] }
            """;

        var tiles = DashboardRepository.Deserialize(json)!.Tiles;

        Assert.Equal(new SectionColours(SectionColours.Top, SectionColours.Own, 2, 70, 85), SectionColours.Of(tiles[0]));
        Assert.Equal(SectionColours.Default, SectionColours.Of(tiles[1]));
    }

    [Fact]
    public void SerializeThenDeserialize_KeepsTheThresholds()
    {
        var doc = new DashboardDocument();
        doc.Tiles.Add(new TileSpec { Type = WidgetType.Section, Section = "gpu", NearMaxWarn = 65, NearMaxCritical = 88 });

        var tile = DashboardRepository.Deserialize(DashboardRepository.Serialize(doc))!.Tiles[0];

        Assert.Equal(65, tile.NearMaxWarn);
        Assert.Equal(88, tile.NearMaxCritical);
    }
}
