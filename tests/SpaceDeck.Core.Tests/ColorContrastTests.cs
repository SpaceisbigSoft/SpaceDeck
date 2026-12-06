using SpaceDeck.Core.Formatting;

namespace SpaceDeck.Core.Tests;

public class ColorContrastTests
{
    [Fact]
    public void Ratio_BlackOnWhiteIs21AndSameColourIs1()
    {
        Assert.Equal(21.0, ColorContrast.Ratio(0, 0, 0, 255, 255, 255), 3);
        Assert.Equal(21.0, ColorContrast.Ratio(255, 255, 255, 0, 0, 0), 3);
        Assert.Equal(1.0, ColorContrast.Ratio(0x16, 0x15, 0x14, 0x16, 0x15, 0x14), 3);
    }

    [Fact]
    public void Ratio_MatchesKnownWcagValues()
    {
        // #777777 on white is the classic "just under 4.5:1" grey.
        Assert.Equal(4.48, ColorContrast.Ratio(0x77, 0x77, 0x77, 255, 255, 255), 2);

        // The dark monochrome skin's old bar track on its ground: 1.3:1 (too faint for a scale).
        Assert.Equal(1.3, ColorContrast.Ratio(0x2E, 0x2B, 0x28, 0x16, 0x15, 0x14), 1);
    }

    [Theory]
    [InlineData(0xFF, 0xFF, 0x00, true)] // yellow
    [InlineData(0x4C, 0xC2, 0xFF, true)] // light blue
    [InlineData(0xC2, 0x41, 0x0C, false)] // dark orange
    [InlineData(0x0F, 0x6C, 0xBD, false)] // Fluent light blue
    [InlineData(0x00, 0x00, 0x00, false)]
    public void PrefersDarkText_PicksTheMoreReadableTextColour(int r, int g, int b, bool dark) =>
        Assert.Equal(dark, ColorContrast.PrefersDarkText((byte)r, (byte)g, (byte)b));
}
