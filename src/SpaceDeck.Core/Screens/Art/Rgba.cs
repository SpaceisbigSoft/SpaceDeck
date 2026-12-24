using System.Globalization;

namespace SpaceDeck.Core.Screens.Art;

/// <summary>A colour with its opacity; every part 0–1. "#3B9EFF" converts to it by itself.</summary>
public readonly record struct Rgba(double R, double G, double B, double A = 1)
{
    public static Rgba White { get; } = new(1, 1, 1);

    public static Rgba Black { get; } = new(0, 0, 0);

    public static implicit operator Rgba(string hex) => Parse(hex);

    /// <summary>"#RGB" or "#RRGGBB".</summary>
    public static Rgba Parse(string hex) => TryParse(hex, out var colour) ? colour : throw new FormatException($"'{hex}' isn't a colour.");

    public static bool TryParse(string? hex, out Rgba colour)
    {
        colour = Black;
        var digits = hex?.Trim() is ['#', .. var rest] ? rest : hex?.Trim() ?? "";
        if (digits.Length == 3)
        {
            digits = string.Concat(digits.Select(d => new string(d, 2)));
        }

        if (digits.Length != 6 || !digits.All(char.IsAsciiHexDigit))
        {
            return false;
        }

        var all = int.Parse(digits, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        colour = new(((all >> 16) & 255) / 255d, ((all >> 8) & 255) / 255d, (all & 255) / 255d);
        return true;
    }

    /// <summary>"#3B9EFF", without the opacity.</summary>
    public string Hex => string.Create(CultureInfo.InvariantCulture, $"#{Byte(R):X2}{Byte(G):X2}{Byte(B):X2}");

    /// <summary>The same colour with this opacity.</summary>
    public Rgba Alpha(double opacity) => this with { A = Math.Clamp(opacity, 0, 1) };

    /// <summary>This colour moved towards another: 0 = this, 1 = the other.</summary>
    public Rgba Mix(Rgba other, double share)
    {
        var s = Math.Clamp(share, 0, 1);
        return new(R + ((other.R - R) * s), G + ((other.G - G) * s), B + ((other.B - B) * s), A + ((other.A - A) * s));
    }

    /// <summary>Lighter by so much of OKLCH's lightness (0–1).</summary>
    public Rgba Lighter(double amount) => Oklch.Of(this) is var c ? (c with { L = Math.Clamp(c.L + amount, 0, 1) }).ToRgba() : this;

    public Rgba Darker(double amount) => Lighter(-amount);

    /// <summary>Its hue turned by so many degrees; the lightness stays.</summary>
    public Rgba TurnHue(double degrees) => Oklch.Of(this) is var c ? (c with { H = c.H + degrees }).ToRgba() : this;

    /// <summary>More (over 1) or less (under 1) colourful; 0 = grey.</summary>
    public Rgba Saturate(double factor) => Oklch.Of(this) is var c ? (c with { C = c.C * factor }).ToRgba() : this;

    /// <summary>WCAG's relative luminance.</summary>
    public double Luminance
    {
        get
        {
            static double Linear(double v) => v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
            return (0.2126 * Linear(R)) + (0.7152 * Linear(G)) + (0.0722 * Linear(B));
        }
    }

    /// <summary>WCAG's contrast, 1–21.</summary>
    public double ContrastTo(Rgba other)
    {
        var (a, b) = (Luminance, other.Luminance);
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    internal static byte Byte(double part) => (byte)Math.Round(Math.Clamp(part, 0, 1) * 255);
}

/// <summary>A colour as lightness (0–1), colourfulness (0 to about 0.35) and hue (degrees), as the eye sees them.</summary>
public readonly record struct Oklch(double L, double C, double H, double A = 1)
{
    public static Oklch Of(Rgba colour)
    {
        static double Linear(double v) => v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        var (r, g, b) = (Linear(colour.R), Linear(colour.G), Linear(colour.B));
        var l = Math.Cbrt((0.4122214708 * r) + (0.5363325363 * g) + (0.0514459929 * b));
        var m = Math.Cbrt((0.2119034982 * r) + (0.6806995451 * g) + (0.1073969566 * b));
        var s = Math.Cbrt((0.0883024619 * r) + (0.2817188376 * g) + (0.6299787005 * b));
        var a = (1.9779984951 * l) - (2.4285922050 * m) + (0.4505937099 * s);
        var bb = (0.0259040371 * l) + (0.7827717662 * m) - (0.8086757660 * s);
        return new((0.2104542553 * l) + (0.7936177850 * m) - (0.0040720468 * s), Math.Sqrt((a * a) + (bb * bb)),
            Math.Atan2(bb, a) * 180 / Math.PI, colour.A);
    }

    /// <summary>The nearest colour a screen can show: the colourfulness gives way, not the lightness or the hue.</summary>
    public Rgba ToRgba()
    {
        if (Raw(C) is var exact && IsShown(exact))
        {
            return Clamped(exact);
        }

        var (low, high) = (0d, C);
        for (var i = 0; i < 14; i++)
        {
            var middle = (low + high) / 2;
            (low, high) = IsShown(Raw(middle)) ? (middle, high) : (low, middle);
        }

        return Clamped(Raw(low));
    }

    private static bool IsShown(Rgba c) => Math.Min(c.R, Math.Min(c.G, c.B)) > -0.002 && Math.Max(c.R, Math.Max(c.G, c.B)) < 1.002;

    private static Rgba Clamped(Rgba c) => new(Math.Clamp(c.R, 0, 1), Math.Clamp(c.G, 0, 1), Math.Clamp(c.B, 0, 1), c.A);

    private Rgba Raw(double chroma)
    {
        static double Gamma(double v) => v <= 0.0031308 ? v * 12.92 : (1.055 * Math.Pow(v, 1 / 2.4)) - 0.055;
        var (a, b) = (chroma * Math.Cos(H * Math.PI / 180), chroma * Math.Sin(H * Math.PI / 180));
        var l = Math.Pow(L + (0.3963377774 * a) + (0.2158037573 * b), 3);
        var m = Math.Pow(L - (0.1055613458 * a) - (0.0638541728 * b), 3);
        var s = Math.Pow(L - (0.0894841775 * a) - (1.2914855480 * b), 3);
        return new(Gamma((4.0767416621 * l) - (3.3077115913 * m) + (0.2309699292 * s)),
            Gamma((-1.2684380046 * l) + (2.6097574011 * m) - (0.3413193965 * s)),
            Gamma((-0.0041960863 * l) - (0.7034186147 * m) + (1.7076147010 * s)), A);
    }
}
