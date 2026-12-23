using System.Globalization;
using System.Text.RegularExpressions;
using SpaceDeck.Core.Formatting;

namespace SpaceDeck.Core.Tests;

/// <summary>
/// Checks the app's skin files (src/SpaceDeck.App/Themes/Skins/*.xaml) as text: they are plain resource dictionaries,
/// and a mistake in one of the 16 only shows when that skin is picked.
/// </summary>
public partial class SkinFilesTests
{
    public static TheoryData<string> Skins()
    {
        var data = new TheoryData<string>();
        foreach (var file in Directory.GetFiles(SkinDirectory(), "*.xaml").Order(StringComparer.Ordinal))
        {
            data.Add(Path.GetFileNameWithoutExtension(file));
        }

        return data;
    }

    [Fact]
    public void ThereAreSixteenSkins() => Assert.Equal(16, Directory.GetFiles(SkinDirectory(), "*.xaml").Length);

    [Theory]
    [MemberData(nameof(Skins))]
    public void EverySkinDefinesTheReferenceKeys(string skin)
    {
        var reference = Keys(Read("Monochrome"));
        var keys = Keys(Read(skin));

        Assert.Empty(reference.Except(keys));
    }

    [Theory]
    [MemberData(nameof(Skins))]
    public void WarningIsNotTheAccentColour(string skin)
    {
        var colours = Colours(Read(skin));

        // Orange meaning both "selected" and "something is wrong" breaks alerting; warnings also carry a glyph.
        Assert.NotEqual(colours["Skin.Accent"], colours["Skin.Warning"]);
    }

    [Theory]
    [MemberData(nameof(Skins))]
    public void BarTrackHasThreeToOneContrast(string skin)
    {
        var colours = Colours(Read(skin));
        var background = colours["Skin.Background"];
        var track = colours["Skin.Track"];

        // WCAG 1.4.11: the track shows where a bar's 100 % is, so it is a graphic needed to read the bar.
        Assert.True(ContrastOn(track, background) >= 3, $"{skin}: track on the background is {ContrastOn(track, background):0.00}:1");
        if (colours.TryGetValue("Skin.Card.Background", out var card))
        {
            var cardOnBackground = (A: (byte)255, R: Blend(card.R, background.R, card.A), G: Blend(card.G, background.G, card.A), B: Blend(card.B, background.B, card.A));
            Assert.True(ContrastOn(track, cardOnBackground) >= 3, $"{skin}: track on a card is {ContrastOn(track, cardOnBackground):0.00}:1");
        }
    }

    [Theory]
    [MemberData(nameof(Skins))]
    public void TextColoursHaveFourAndAHalfToOneContrast(string skin)
    {
        var colours = Colours(Read(skin));
        var background = colours["Skin.Background"];
        var card = colours.TryGetValue("Skin.Card.Background", out var cardColour) ? Over(cardColour, background) : background; // "Transparent"
        var hover = Over(colours["Skin.Hover"], background);
        var failures = new List<string>();

        // WCAG 1.4.3: hints, links, values in warning or critical colour, coloured tile numbers.
        Check(["Skin.Text", "Skin.TextMuted", "Skin.TextFaint", "Skin.Accent", "Skin.Warning", "Skin.Critical"], 4.5, ("page", background), ("card", card));
        Check(["Skin.Text", "Skin.TextMuted", "Skin.Warning", "Skin.Critical"], 4.5, ("hovered row", hover));
        Check([.. Enumerable.Range(0, 6).Select(i => $"Skin.Series.{i}")], 4.5, ("card", card));
        Check(["Skin.OnAccent"], 4.5, ("accent", Over(colours["Skin.Accent"], background)));

        // WCAG 1.4.11: the connection dot.
        Check(["Skin.Connected", "Skin.Connecting", "Skin.Disconnected"], 3, ("navigation", Over(colours["Skin.Surface"], background)));

        Assert.Empty(failures);

        void Check(string[] keys, double need, params (string Name, (byte A, byte R, byte G, byte B) Colour)[] grounds)
        {
            foreach (var key in keys)
            {
                foreach (var (name, ground) in grounds)
                {
                    if (ContrastOn(colours[key], ground) is var ratio && ratio < need)
                    {
                        failures.Add($"{skin}: {key} on {name} is {ratio:0.00}:1, needs {need}");
                    }
                }
            }
        }
    }

    /// <summary>A (possibly translucent) colour drawn over an opaque one, as an opaque colour.</summary>
    internal static (byte A, byte R, byte G, byte B) Over((byte A, byte R, byte G, byte B) colour, (byte A, byte R, byte G, byte B) background) =>
        (255, Blend(colour.R, background.R, colour.A), Blend(colour.G, background.G, colour.A), Blend(colour.B, background.B, colour.A));

    internal static string SkinDirectory()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "SpaceDeck.slnx")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        return Path.Combine(directory.FullName, "src", "SpaceDeck.App", "Themes", "Skins");
    }

    internal static string Read(string skin) => File.ReadAllText(Path.Combine(SkinDirectory(), skin + ".xaml"));

    internal static HashSet<string> Keys(string xaml) =>
        [.. KeyPattern().Matches(xaml).Select(m => m.Groups[1].Value)];

    /// <summary>Solid brushes by key, as (A, R, G, B).</summary>
    internal static Dictionary<string, (byte A, byte R, byte G, byte B)> Colours(string xaml)
    {
        var result = new Dictionary<string, (byte, byte, byte, byte)>(StringComparer.Ordinal);
        foreach (Match match in BrushPattern().Matches(xaml))
        {
            var hex = match.Groups[2].Value;
            var argb = uint.Parse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            var alpha = hex.Length == 8 ? (byte)(argb >> 24) : (byte)255;
            result[match.Groups[1].Value] = (alpha, (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);
        }

        return result;
    }

    /// <summary>Contrast of a (possibly translucent) colour drawn on an opaque background.</summary>
    internal static double ContrastOn((byte A, byte R, byte G, byte B) colour, (byte A, byte R, byte G, byte B) background) =>
        ColorContrast.Ratio(
            Blend(colour.R, background.R, colour.A), Blend(colour.G, background.G, colour.A), Blend(colour.B, background.B, colour.A),
            background.R, background.G, background.B);

    /// <summary>One channel of a colour with alpha <paramref name="alpha"/> (0–255) drawn over an opaque one.</summary>
    private static byte Blend(byte foreground, byte background, byte alpha)
    {
        var a = alpha / 255.0;
        return (byte)Math.Round((foreground * a) + (background * (1 - a)));
    }

    [GeneratedRegex("x:Key=\"([^\"]+)\"")]
    private static partial Regex KeyPattern();

    [GeneratedRegex("<SolidColorBrush x:Key=\"([^\"]+)\" Color=\"#([0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})\"")]
    private static partial Regex BrushPattern();
}
