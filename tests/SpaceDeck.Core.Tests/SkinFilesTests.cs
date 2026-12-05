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

    private static string SkinDirectory()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "SpaceDeck.slnx")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        return Path.Combine(directory.FullName, "src", "SpaceDeck.App", "Themes", "Skins");
    }

    private static string Read(string skin) => File.ReadAllText(Path.Combine(SkinDirectory(), skin + ".xaml"));

    private static HashSet<string> Keys(string xaml) =>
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
    internal static double ContrastOn((byte A, byte R, byte G, byte B) colour, (byte A, byte R, byte G, byte B) background)
    {
        static byte Blend(byte fg, byte bg, double alpha) => (byte)Math.Round((fg * alpha) + (bg * (1 - alpha)));

        var a = colour.A / 255.0;
        return ColorContrast.Ratio(
            Blend(colour.R, background.R, a), Blend(colour.G, background.G, a), Blend(colour.B, background.B, a),
            background.R, background.G, background.B);
    }

    [GeneratedRegex("x:Key=\"([^\"]+)\"")]
    private static partial Regex KeyPattern();

    [GeneratedRegex("<SolidColorBrush x:Key=\"([^\"]+)\" Color=\"#([0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})\"")]
    private static partial Regex BrushPattern();
}
