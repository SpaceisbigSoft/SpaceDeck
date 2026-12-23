using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Readings;

namespace SpaceDeck.Core.Tests;

/// <summary>The Quiet Ruler style: where its marks and texts go, and its file of templates.</summary>
public partial class QuietRulerTests
{
    private static readonly string Style = File.ReadAllText(Path.Combine(
        SkinFilesTests.SkinDirectory(), "..", "..", "Views", "Styles", "Quiet.xaml"));

    [Fact]
    public void Marks_StandAtTheirShare_AndStayInTheFrame()
    {
        Assert.Equal(new QuietMarks(60, 53, 101, 169, 198), QuietRuler.Marks(200, 2, 4, 0.3, 0.27, 0.51, 0.85, 1));
        Assert.Equal(new QuietMarks(0, null, null, null, null), QuietRuler.Marks(200, 2, 4, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN));
        Assert.Equal(1, QuietRuler.Marks(200, 2, 4, 0.0001, double.NaN, double.NaN, double.NaN, double.NaN).Fill); // turning, however slowly
    }

    [Fact]
    public void TheFill_SaysExactlyWhetherALimitIsReached()
    {
        Assert.Equal(169, QuietRuler.Marks(200, 2, 4, 0.8499, 0, 1, 0.85, 0.95).Fill);
        Assert.Equal(175, QuietRuler.Marks(200, 2, 4, 0.85, 0, 1, 0.85, 0.95).Fill);
        Assert.Equal(200, QuietRuler.Marks(200, 2, 4, 1, 0, 1, 0.85, 1).Fill);
    }

    [Theory]
    [InlineData(245)]
    [InlineData(160)]
    [InlineData(90)]
    [InlineData(40)]
    public void Texts_NeverTouch(double width)
    {
        var sizes = new QuietTextWidths(7, 20, 50, 14, 14, 110, 62);
        for (var i = 0; i <= 20; i++)
        {
            for (var j = i; j <= 20; j++)
            {
                var texts = QuietRuler.Texts(width, sizes, i / 20.0, j / 20.0);
                var placed = new (double? Left, double Width)[]
                {
                    (0, sizes.Minimum), (texts.Middle, sizes.Middle), (texts.ShortMiddle, sizes.ShortMiddle), (texts.Warning, sizes.Warning),
                    (texts.ShortWarning, sizes.ShortWarning), (texts.Critical, sizes.Critical), (width - sizes.Maximum, sizes.Maximum),
                }.Where(t => t.Left is not null).Select(t => (From: t.Left!.Value, To: t.Left.Value + t.Width)).ToList();
                Assert.True(texts.Warning is null || texts.ShortWarning is null);
                for (var k = 1; k < placed.Count && placed.Count > 2; k++)
                {
                    Assert.True(placed[k].From >= placed[k - 1].To + QuietRuler.TextGap - 0.001, $"{width}: {i} {j}");
                }
            }
        }
    }

    [Fact]
    public void ALimitsText_EndsUnderItsMark_AndTheWarningIsTheLastToGo()
    {
        var sizes = new QuietTextWidths(7, 20, 50, 14, 14, 0, 0);
        Assert.Equal((0.5 * 245) - 50, QuietRuler.Texts(245, sizes, 0.5, 0.7).Warning!.Value, 6);
        Assert.Equal((0.7 * 245) - 14, QuietRuler.Texts(245, sizes, 0.5, 0.7).Critical!.Value, 6);
        var narrow = QuietRuler.Texts(60, sizes, 0.85, 0.95);
        Assert.Null(narrow.Critical);
        Assert.NotNull(narrow.ShortWarning);
        Assert.Null(QuietRuler.Texts(245, sizes, double.NaN, double.NaN).Warning);
        Assert.NotNull(QuietRuler.Texts(245, sizes with { Warning = 0, ShortWarning = 0 }, double.NaN, 0.95).Critical);
    }

    [Theory]
    [InlineData(new[] { 8, 16 }, 3, 8)]
    [InlineData(new[] { 6, 8 }, 3, 6)]
    [InlineData(new[] { 6, 4 }, 3, 4)]
    [InlineData(new[] { 6 }, 3, 2)]
    [InlineData(new[] { 32 }, 3, 11)]
    [InlineData(new[] { 8, 16, 2 }, 1, 16)] // a kind never shares a column
    [InlineData(new int[0], 3, 0)]
    public void Cores_FillTheColumnsKindByKind(int[] groups, int columns, int rows) => Assert.Equal(rows, QuietRuler.CoreRows(groups, columns));

    [Fact]
    public void Since_IsTheCrossing_AndAShortDipDoesNotStartItAgain()
    {
        static long? Of(params float[] values)
        {
            var since = new QuietSince(80, quietMs: 3);
            for (var i = 0; i < values.Length; i++)
            {
                since.Add(i, values[i]);
            }

            return since.Since;
        }

        Assert.Equal(2, Of(70, 79, 80, 85));
        Assert.Equal(1, Of(70, 80, 79, 85));
        Assert.Equal(6, Of(70, 80, 70, 70, 70, 70, 85));
        Assert.Null(Of(70, 85, 79)); // back within it
        Assert.Null(Of(85, 86)); // past it before the first reading kept
        Assert.Null(Of());
    }

    [Fact]
    public void TheFile_HasItsTilesAndColours()
    {
        XDocument.Parse(Style);
        var keys = SkinFilesTests.Keys(Style).ToHashSet();
        string[] expected =
        [
            "Quiet.Background", "Quiet.Panel", "Quiet.Edge", "Quiet.Track", "Quiet.Text", "Quiet.TextMuted", "Quiet.Fill", "Quiet.Warning", "Quiet.Critical",
            "Quiet.FullLoad", "Quiet.Tile.BigNumber.Screen", "Quiet.Tile.Missing", "Quiet.Tile.Missing.Screen",
        ];
        Assert.All(expected, key => Assert.Contains(key, keys));

        // A picture is only the picture: it keeps the look's template.
        Assert.All(Enum.GetValues<WidgetType>().Except([WidgetType.Image]), type => Assert.Contains($"Quiet.Tile.{type}", keys));
    }

    [Fact]
    public void TheFile_StandsOnItsOwn_WithReadableTexts()
    {
        var keys = SkinFilesTests.Keys(Style).ToHashSet();
        Assert.Empty(StaticKey().Matches(Style).Select(m => m.Groups[1].Value).Except(keys));
        Assert.Empty(QuietKey().Matches(Style).Select(m => m.Groups[1].Value).Except(keys));
        Assert.All(TextSize().Matches(Style), m => Assert.True(double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) >= 12, m.Value));
        Assert.Equal(Colour().Count(Style), NamedColour().Count(Style)); // a colour is written once, with its name
    }

    [GeneratedRegex(@"\{StaticResource ([A-Za-z0-9.]+)\}")]
    private static partial Regex StaticKey();

    [GeneratedRegex(@"\{DynamicResource (Quiet\.[A-Za-z0-9.]+)\}")]
    private static partial Regex QuietKey();

    [GeneratedRegex("FontSize(?:=\"|\" Value=\")([0-9.]+)")]
    private static partial Regex TextSize();

    [GeneratedRegex("\"#[0-9A-Fa-f]{3,8}\"")]
    private static partial Regex Colour();

    [GeneratedRegex("<SolidColorBrush x:Key=\"Quiet\\.[A-Za-z0-9.]+\" Color=\"#")]
    private static partial Regex NamedColour();
}
