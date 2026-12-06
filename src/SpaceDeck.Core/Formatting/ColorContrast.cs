namespace SpaceDeck.Core.Formatting;

/// <summary>WCAG 2.x relative luminance and contrast ratio of sRGB colours (alpha ignored).</summary>
public static class ColorContrast
{
    /// <summary>Relative luminance, 0 (black) to 1 (white).</summary>
    public static double Luminance(byte r, byte g, byte b) =>
        (0.2126 * Channel(r)) + (0.7152 * Channel(g)) + (0.0722 * Channel(b));

    /// <summary>Contrast ratio of two colours, 1 (same) to 21 (black on white). Order doesn't matter.</summary>
    public static double Ratio(byte r1, byte g1, byte b1, byte r2, byte g2, byte b2)
    {
        var a = Luminance(r1, g1, b1);
        var b = Luminance(r2, g2, b2);
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    /// <summary>
    /// Whether black text reads better than white on a fill of this colour (the text colour for a user-picked accent,
    /// e.g. on accent-filled buttons).
    /// </summary>
    public static bool PrefersDarkText(byte r, byte g, byte b) =>
        Ratio(r, g, b, 0, 0, 0) >= Ratio(r, g, b, 255, 255, 255);

    private static double Channel(byte value)
    {
        var c = value / 255.0;
        return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
    }
}
