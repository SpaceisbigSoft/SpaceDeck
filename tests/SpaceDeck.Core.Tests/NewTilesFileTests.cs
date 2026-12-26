using System.Text.RegularExpressions;
using SpaceDeck.Core.Dashboards;

namespace SpaceDeck.Core.Tests;

/// <summary>The new look's tile templates (Views/NewTiles.xaml), checked as text like the skin files.</summary>
public partial class NewTilesFileTests
{
    private static readonly string Tiles = File.ReadAllText(Path.Combine(
        SkinFilesTests.SkinDirectory(), "..", "..", "Views", "NewTiles.xaml"));

    [Fact]
    public void EveryTile_HasANewTemplate()
    {
        // A heading and a picture look the same in both; sections have their own file.
        var expected = Enum.GetValues<WidgetType>().Except([WidgetType.Label, WidgetType.Image, WidgetType.Section, WidgetType.ClosestToLimit, WidgetType.ActiveWarnings]);
        Assert.All(expected, type => Assert.Contains($"x:Key=\"New.Tile.{type}\"", Tiles, StringComparison.Ordinal));
        Assert.Contains("x:Key=\"New.Tile.Missing\"", Tiles, StringComparison.Ordinal);
    }

    [Fact]
    public void ColoursAndTextSizes_ComeFromTheSkin()
    {
        Assert.Empty(OwnColour().Matches(Tiles));
        Assert.Empty(OwnTextSize().Matches(Tiles));
        Assert.Empty(SkinKey().Matches(Tiles).Select(m => m.Groups[1].Value).Except(SkinFilesTests.Keys(SkinFilesTests.Read("Monochrome"))));
    }

    [Fact]
    public void TheFileStandsOnItsOwn()
    {
        // Loaded by itself, a StaticResource to a key of another file would throw at the first dashboard.
        var own = SkinFilesTests.Keys(Tiles);
        Assert.Empty(StaticKey().Matches(Tiles).Select(m => m.Groups[1].Value).Except(own));
    }

    [GeneratedRegex("\"#[0-9A-Fa-f]{3,8}\"")]
    private static partial Regex OwnColour();

    [GeneratedRegex("FontSize=\"[0-9]|\"FontSize\" Value=\"[0-9]")]
    private static partial Regex OwnTextSize();

    [GeneratedRegex(@"\{DynamicResource (Skin\.[A-Za-z0-9.]+)\}")]
    private static partial Regex SkinKey();

    [GeneratedRegex(@"\{StaticResource ([A-Za-z0-9.]+)\}")]
    private static partial Regex StaticKey();
}
