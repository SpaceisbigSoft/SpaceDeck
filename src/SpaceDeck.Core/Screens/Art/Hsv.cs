namespace SpaceDeck.Core.Screens.Art;

/// <summary>A colour as the three sliders of the colour chooser: hue in degrees, colourfulness and brightness 0–1.</summary>
public readonly record struct Hsv(double Hue, double Saturation, double Value)
{
    public static Hsv Of(Rgba c)
    {
        var (max, min) = (Math.Max(c.R, Math.Max(c.G, c.B)), Math.Min(c.R, Math.Min(c.G, c.B)));
        var range = max - min;
        var hue = range <= 0 ? 0
            : max == c.R ? (c.G - c.B) / range
            : max == c.G ? ((c.B - c.R) / range) + 2
            : ((c.R - c.G) / range) + 4;
        return new(((hue * 60) + 360) % 360, max <= 0 ? 0 : range / max, max);
    }

    public Rgba ToRgba()
    {
        var (h, s, v) = ((((Hue % 360) + 360) % 360) / 60, Math.Clamp(Saturation, 0, 1), Math.Clamp(Value, 0, 1));
        double Part(double n)
        {
            var k = (n + h) % 6;
            return v - (v * s * Math.Max(0, Math.Min(Math.Min(k, 4 - k), 1)));
        }

        return new(Part(5), Part(3), Part(1));
    }
}
