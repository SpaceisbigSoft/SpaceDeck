using System.Globalization;

namespace SpaceDeck.Core.Screens.Art;

/// <summary>The fonts that come with the program, one file each; a design can use no other.</summary>
public enum ArtFont
{
    InterExtraLight,
    InterLight,
    InterRegular,
    InterMedium,
    InterSemiBold,
    InterBold,
    InterExtraBold,
    InterBlack,
    InterItalic,
    InterMediumItalic,
    InterSemiBoldItalic,
    InterBoldItalic,
    InterExtraBoldItalic,
    InterBlackItalic,
    FiraSemiBoldItalic,
    FiraExtraBoldItalic,
    Mono,
    MonoBold,
}

public enum ArtAnchor
{
    Start,
    Middle,
    End,
}

/// <summary>How a text looks.</summary>
/// <param name="Fill">A gradient in a box spans the text's line: from the font's top to its bottom, as in SVG.</param>
public sealed record ArtText(ArtFont Font, double Size, ArtPaint Fill)
{
    public ArtAnchor Anchor { get; init; }

    /// <summary>SVG's letter-spacing: also after the last letter.</summary>
    public double Spacing { get; init; }

    /// <summary>A wider text gets smaller until it fits; null = as wide as it is. Give one wherever a value may grow.</summary>
    public double? MaxWidth { get; init; }

    /// <summary>All digits take the same width, so nothing moves when a number changes; off = the font's own, with kerning.</summary>
    public bool EqualDigits { get; init; }

    /// <summary>An outline under the fill.</summary>
    public ArtPaint? Stroke { get; init; }

    public double StrokeWidth { get; init; } = 1;

    public ArtText Middle => this with { Anchor = ArtAnchor.Middle };

    public ArtText End => this with { Anchor = ArtAnchor.End };
}

/// <summary>A piece of a line of text with its own look (SVG's tspan); <paramref name="Dx"/> and <paramref name="Dy"/> also move what follows.</summary>
public sealed record ArtRun(string Text, ArtText Style, double Dx = 0, double Dy = 0);

/// <summary>One sign of a text and where it starts.</summary>
public readonly record struct ArtGlyph(char Sign, double X);

/// <summary>The fonts' widths, so that a text can be measured on any system.</summary>
public static class ArtFonts
{
    /// <summary>The digits of equal width stand here in each file, after one another.</summary>
    private const char EqualZero = '\uE000';

    private static readonly Dictionary<ArtFont, Face> Faces = Load();

    /// <summary>The font's file in Assets/Fonts.</summary>
    public static string FileOf(ArtFont font) => Faces[font].File;

    /// <summary>The name of its family; every file is one of its own, regular and upright as far as a system can tell.</summary>
    public static string FamilyOf(ArtFont font) => "SD " + font;

    /// <summary>How high its capitals and digits are; × 0.5 is how far the baseline lies below the middle of a number.</summary>
    public static double CapHeight(ArtFont font, double size) => Faces[font].Cap * size / 1000;

    public static double Ascent(ArtFont font, double size) => Faces[font].Ascent * size / 1000;

    public static double Descent(ArtFont font, double size) => Faces[font].Descent * size / 1000;

    /// <summary>Every sign of it is in the font.</summary>
    public static bool CanShow(ArtFont font, string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.All(c => Faces[font].Widths.ContainsKey(Usual(c)));
    }

    /// <summary>The width the text takes, after shrinking to its maximum.</summary>
    public static double Measure(string text, ArtText style) => Lay(text, style).Width;

    /// <summary>Its size after shrinking to its maximum width.</summary>
    public static double SizeOf(string text, ArtText style) => Lay(text, style).Size;

    /// <summary>The places of its signs from 0 on, its width and its size after shrinking.</summary>
    internal static (List<ArtGlyph> Glyphs, double Width, double Size) Lay(string text, ArtText style)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(style);
        var face = Faces[style.Font];
        var glyphs = new List<ArtGlyph>(text.Length);
        var width = 0d;
        for (var i = 0; i < text.Length; i++)
        {
            var sign = Usual(text[i]);
            if (!face.Widths.TryGetValue(sign, out var own))
            {
                sign = '?';
                own = face.Widths[sign];
            }

            if (style.EqualDigits && char.IsAsciiDigit(sign))
            {
                sign = (char)(EqualZero + (sign - '0'));
                own = face.Widths[sign];
            }
            else if (i + 1 < text.Length && face.Kerning.TryGetValue((sign, Usual(text[i + 1])), out var pull)
                && !(style.EqualDigits && char.IsAsciiDigit(text[i + 1])))
            {
                own += pull;
            }

            glyphs.Add(new(sign, width));
            width += (own * style.Size / 1000) + style.Spacing;
        }

        if (style.MaxWidth is not { } room || width <= room || width <= 0)
        {
            return (glyphs, width, style.Size);
        }

        var shrink = Math.Max(0.01, room / width);
        return (glyphs.ConvertAll(g => g with { X = g.X * shrink }), width * shrink, style.Size * shrink);
    }

    /// <summary>Windows writes narrow and fixed spaces into times and numbers, and a real minus.</summary>
    private static char Usual(char sign) => sign is '\u202F' or '\u00A0' or '\u2009' ? ' ' : sign;

    private static Dictionary<ArtFont, Face> Load()
    {
        using var stream = typeof(ArtFonts).Assembly.GetManifestResourceStream("ArtFontWidths.txt")!;
        using var reader = new StreamReader(stream);
        var faces = new Dictionary<ArtFont, Face>();
        while (reader.ReadLine() is { Length: > 0 } head)
        {
            var parts = head.Split('|');
            int Number(int i) => int.Parse(parts[i], CultureInfo.InvariantCulture);
            var widths = reader.ReadLine()!.Split(' ').Select(w => w.Split(':'))
                .ToDictionary(w => (char)int.Parse(w[0], NumberStyles.HexNumber, CultureInfo.InvariantCulture), w => double.Parse(w[1], CultureInfo.InvariantCulture));
            var kerning = reader.ReadLine()!.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .ToDictionary(k => (k[0], k[1]), k => double.Parse(k.AsSpan(2), CultureInfo.InvariantCulture));
            faces[Enum.Parse<ArtFont>(parts[0])] = new(parts[1], Number(2), Number(3), Number(4), widths, kerning);
        }

        return faces;
    }

    private sealed record Face(string File, int Ascent, int Descent, int Cap, Dictionary<char, double> Widths, Dictionary<(char, char), double> Kerning);
}
