using System.Text.RegularExpressions;

namespace SpaceDeck.Core.Tests;

/// <summary>The templates of "Closest to limit" and "Warnings" (Views/Styles/Limits.xaml), checked as text like the other tiles'.</summary>
public sealed class LimitsTilesFileTests
{
    private static readonly string Views = Path.Combine(SkinFilesTests.SkinDirectory(), "..", "..", "Views");
    private static readonly string Tiles = File.ReadAllText(Path.Combine(Views, "Styles", "Limits.xaml"));

    [Fact]
    public void BothTiles_HaveATemplate_TheCanvasLoads()
    {
        Assert.Contains("x:Key=\"New.Tile.ClosestToLimit\"", Tiles, StringComparison.Ordinal);
        Assert.Contains("x:Key=\"New.Tile.ActiveWarnings\"", Tiles, StringComparison.Ordinal);
        Assert.Contains("Source=\"Styles/Limits.xaml\"", File.ReadAllText(Path.Combine(Views, "DashboardCanvas.xaml")), StringComparison.Ordinal);
    }

    [Fact]
    public void ColoursAndTextSizes_ComeFromTheSkin()
    {
        Assert.DoesNotMatch("\"#[0-9A-Fa-f]{3,8}\"", Tiles);
        Assert.DoesNotMatch("FontSize=\"[0-9]|\"FontSize\" Value=\"[0-9]", Tiles);
        Assert.Empty(Regex.Matches(Tiles, @"\{DynamicResource (Skin\.[A-Za-z0-9.]+)\}").Select(m => m.Groups[1].Value)
            .Except(SkinFilesTests.Keys(SkinFilesTests.Read("Monochrome"))));
    }

    [Fact]
    public void TheFileStandsOnItsOwn() =>
        Assert.Empty(Regex.Matches(Tiles, @"\{StaticResource ([A-Za-z0-9.]+)\}").Select(m => m.Groups[1].Value).Except(SkinFilesTests.Keys(Tiles)));
}
