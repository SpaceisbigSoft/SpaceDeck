using System.Globalization;
using System.Text.RegularExpressions;

namespace SpaceDeck.Core.Tests;

/// <summary>The Headroom style's templates and colours (Views/Styles/Headroom.xaml), checked as text like the skin files.</summary>
public partial class HeadroomFileTests
{
    private static readonly string Style = File.ReadAllText(Path.Combine(SkinFilesTests.SkinDirectory(), "..", "..", "Views", "Styles", "Headroom.xaml"));

    private static readonly Dictionary<string, string> Colours = Colour().Matches(Style).ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value, StringComparer.Ordinal);

    [Fact]
    public void TheFileStandsOnItsOwn()
    {
        var own = SkinFilesTests.Keys(Style);
        Assert.Empty(StaticKey().Matches(Style).Select(m => m.Groups[1].Value).Except(own));
        Assert.DoesNotContain("{DynamicResource Skin.", Style, StringComparison.Ordinal); // its colours are its own
    }

    [Fact]
    public void TheColoursOthersUse_AreThere() =>
        Assert.Empty(new[]
        {
            "Background", "Panel", "Edge", "Track", "Text", "TextMuted", "Cpu", "Gpu", "Cooling", "ECore", "Warning", "WarningGround", "Critical", "FullLoad", "Ok",
        }.Select(k => "Headroom." + k).Except(Colours.Keys));

    [Fact]
    public void NoTextIsSmallerThan12() =>
        Assert.All(TextSize().Matches(Style), m => Assert.True(double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) >= 12, m.Value));

    [Theory]
    [InlineData("Text")]
    [InlineData("TextMuted")]
    [InlineData("TextFaint")]
    [InlineData("WarningText")]
    [InlineData("Critical")]
    [InlineData("Ok")]
    [InlineData("Cpu")]
    [InlineData("ECore")]
    public void WordsAreReadable_OnEveryGround(string text)
    {
        foreach (var ground in new[] { "Background", "Panel", "PanelHead", "Cell", "WarningGround", "CriticalGround" })
        {
            Assert.True(Contrast(Colours["Headroom." + text], Colours["Headroom." + ground]) >= 4.5, $"{text} on {ground}");
        }
    }

    /// <summary>The bars, in every state, against the track they lie on.</summary>
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Gpu")]
    [InlineData("Cooling")]
    [InlineData("ECore")]
    [InlineData("FullLoad")]
    [InlineData("Warning")]
    [InlineData("Critical")]
    public void BarsStandOutFromTheTrack(string bar) => Assert.True(Contrast(Colours["Headroom." + bar], Colours["Headroom.Track"]) >= 3);

    private static double Contrast(string a, string b)
    {
        var (x, y) = (Luminance(a), Luminance(b));
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    private static double Luminance(string hex)
    {
        double Part(int at)
        {
            var c = int.Parse(hex.AsSpan(at, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0;
            return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }

        return (0.2126 * Part(1)) + (0.7152 * Part(3)) + (0.0722 * Part(5));
    }

    [GeneratedRegex("<SolidColorBrush x:Key=\"([A-Za-z0-9.]+)\" Color=\"(#[0-9A-F]{6})\"")]
    private static partial Regex Colour();

    [GeneratedRegex(@"\{StaticResource ([A-Za-z0-9.]+)\}")]
    private static partial Regex StaticKey();

    [GeneratedRegex("(?:FontSize\"? ?(?:Value)?=\"|<sys:Double x:Key=\"Skin.Size.[A-Za-z]+\">)([0-9]+)")]
    private static partial Regex TextSize();
}
