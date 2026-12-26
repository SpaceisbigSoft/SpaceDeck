using System.Text.RegularExpressions;

namespace SpaceDeck.Core.Tests;

/// <summary>The part group's view (Views/PartView.xaml), checked as text like the other tiles.</summary>
public partial class PartViewFileTests
{
    private static readonly string Views = Path.Combine(SkinFilesTests.SkinDirectory(), "..", "..", "Views");
    private static readonly string View = File.ReadAllText(Path.Combine(Views, "PartView.xaml"));

    [Fact]
    public void ColoursAndTextSizes_ComeFromTheSkin()
    {
        Assert.Empty(OwnColourOrSize().Matches(View));
        Assert.Empty(SkinKey().Matches(View).Select(m => m.Groups[1].Value).Except(SkinFilesTests.Keys(SkinFilesTests.Read("Monochrome"))));
    }

    [Fact]
    public void EveryStaticResource_IsInTheFile_OrInTheApp()
    {
        var app = SkinFilesTests.Keys(File.ReadAllText(Path.Combine(Views, "..", "Themes", "Tokens.xaml")));
        Assert.Empty(StaticKey().Matches(View).Select(m => m.Groups[1].Value).Except(SkinFilesTests.Keys(View)).Except(app));
        Assert.Contains("x:Key=\"Part.Tile.Section\"", File.ReadAllText(Path.Combine(Views, "Styles", "Part.xaml")), StringComparison.Ordinal);
    }

    [GeneratedRegex("\"#[0-9A-Fa-f]{3,8}\"|FontSize=\"[0-9]|\"FontSize\" Value=\"[0-9]")]
    private static partial Regex OwnColourOrSize();

    [GeneratedRegex(@"\{DynamicResource (Skin\.[A-Za-z0-9.]+)\}")]
    private static partial Regex SkinKey();

    [GeneratedRegex(@"\{StaticResource ([A-Za-z0-9.]+)\}")]
    private static partial Regex StaticKey();
}
