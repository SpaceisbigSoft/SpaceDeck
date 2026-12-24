using System.Globalization;
using System.Text;

namespace SpaceDeck.Core.Screens.Art;

/// <summary>Draws a cooler display as SVG text: for previews and tests on any system.</summary>
public sealed class SvgArtCanvas : ArtCanvas
{
    private readonly StringBuilder _body = new();
    private readonly StringBuilder _defs = new();
    private readonly Dictionary<ArtPaint, string> _gradients = [];
    private readonly SortedSet<ArtFont> _fonts = [];
    private readonly string _prefix;
    private int _next;

    /// <param name="prefix">Keeps the ids of several drawings on one page apart.</param>
    public SvgArtCanvas(string prefix = "a") => _prefix = prefix;

    /// <summary>The fonts it needs.</summary>
    public IReadOnlyCollection<ArtFont> Fonts => _fonts;

    /// <summary>The design as an svg element of 480 × 480.</summary>
    /// <param name="styles">@font-face rules, or nothing.</param>
    public static string Draw(IArtDesign design, ArtModel model, ArtPalette? palette = null, string prefix = "a", string styles = "") =>
        DrawOn(new SvgArtCanvas(prefix), design, model, palette).ToSvg(styles);

    /// <summary>The same on a given canvas, whose texts and fonts can then be looked at.</summary>
    public static SvgArtCanvas DrawOn(SvgArtCanvas canvas, IArtDesign design, ArtModel model, ArtPalette? palette = null)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(design);
        palette ??= new ArtPalette(design.Colours);
        canvas.Fill(ArtPath.Rect(0, 0, PumpDisplayModel.Units, PumpDisplayModel.Units), design.Background(palette));
        design.Draw(canvas, model, palette);
        return canvas;
    }

    public string ToSvg(string styles = "") =>
        $"""<svg xmlns="http://www.w3.org/2000/svg" width="480" height="480" viewBox="0 0 480 480" style="font-kerning:none;font-variant-ligatures:none">{(styles.Length > 0 ? $"<style>{styles}</style>" : "")}<defs>{_defs}</defs>{_body}</svg>""";

    protected override void FillPath(ArtPath path, ArtPaint paint, bool evenOdd) =>
        _body.Append($"""<path d="{Data(path)}"{Paint("fill", paint)}{(evenOdd ? " fill-rule=\"evenodd\"" : "")}/>""").Append('\n');

    protected override void StrokePath(ArtPath path, ArtPaint paint, ArtStroke stroke)
    {
        _body.Append($"""<path d="{Data(path)}" fill="none"{Paint("stroke", paint)} stroke-width="{N(stroke.Width)}" """);
        if (stroke.Cap != ArtCap.Butt)
        {
            _body.Append($"""stroke-linecap="{(stroke.Cap == ArtCap.Round ? "round" : "square")}" """);
        }

        if (stroke.Join != ArtJoin.Miter)
        {
            _body.Append($"""stroke-linejoin="{(stroke.Join == ArtJoin.Round ? "round" : "bevel")}" """);
        }

        if (stroke.Dashes is { Count: > 0 } dashes)
        {
            _body.Append($"""stroke-dasharray="{string.Join(' ', dashes.Select(N))}" stroke-dashoffset="{N(stroke.DashOffset)}" """);
        }

        _body.Append("/>\n");
    }

    protected override void Glyphs(ArtFont font, double size, IReadOnlyList<ArtGlyph> glyphs, double y, ArtPaint fill, ArtPaint? stroke, double strokeWidth)
    {
        _fonts.Add(font);
        _body.Append($"""<text x="{string.Join(' ', glyphs.Select(g => N(g.X)))}" y="{N(y)}" font-family="{ArtFonts.FamilyOf(font)}" font-size="{N(size)}"{Paint("fill", fill)}""");
        if (stroke is not null)
        {
            _body.Append($"""{Paint("stroke", stroke)} stroke-width="{N(strokeWidth)}" stroke-linejoin="round" paint-order="stroke" """);
        }

        _body.Append('>');
        foreach (var g in glyphs)
        {
            _body.Append(g.Sign switch { '<' => "&lt;", '&' => "&amp;", '>' => "&gt;", _ => g.Sign.ToString() });
        }

        _body.Append("</text>\n");
    }

    protected override void PushOpacity(double opacity) => _body.Append($"""<g opacity="{N(opacity)}">""");

    protected override void PushClip(ArtPath path, bool evenOdd)
    {
        var id = Id();
        _defs.Append($"""<clipPath id="{id}"><path d="{Data(path)}"{(evenOdd ? " clip-rule=\"evenodd\"" : "")}/></clipPath>""");
        _body.Append($"""<g clip-path="url(#{id})">""");
    }

    protected override void PushFade(ArtPaint mask)
    {
        var id = Id();
        var fill = Paint("fill", mask); // first: a gradient writes itself into the definitions too
        _defs.Append($"""<mask id="{id}" mask-type="alpha" maskUnits="userSpaceOnUse" x="-2000" y="-2000" width="4480" height="4480"><rect x="-2000" y="-2000" width="4480" height="4480"{fill}/></mask>""");
        _body.Append($"""<g mask="url(#{id})">""");
    }

    protected override void PushTransform(ArtMatrix m) => _body.Append($"""<g transform="{M(m)}">""");

    protected override void Pop() => _body.Append("</g>\n");

    private string Id() => _prefix + (++_next).ToString(CultureInfo.InvariantCulture);

    private string Paint(string attribute, ArtPaint paint)
    {
        if (paint is ArtSolid solid)
        {
            return $" {attribute}=\"{solid.Colour.Hex}\"" + (solid.Colour.A < 1 ? $" {attribute}-opacity=\"{N(solid.Colour.A)}\"" : "");
        }

        var gradient = (ArtGradient)paint;
        if (!_gradients.TryGetValue(gradient, out var id))
        {
            _gradients[gradient] = id = Id();
            var transform = gradient.Transform is { } t ? $" gradientTransform=\"{M(t)}\"" : "";
            var stops = string.Concat(gradient.Stops.Select(s => $"""<stop offset="{N(s.Offset)}" stop-color="{s.Colour.Hex}" stop-opacity="{N(s.Colour.A)}"/>"""));
            _defs.Append(gradient switch
            {
                ArtLinear l => $"""<linearGradient id="{id}" gradientUnits="userSpaceOnUse" x1="{N(l.X1)}" y1="{N(l.Y1)}" x2="{N(l.X2)}" y2="{N(l.Y2)}"{transform}>{stops}</linearGradient>""",
                ArtRadial r => $"""<radialGradient id="{id}" gradientUnits="userSpaceOnUse" cx="{N(r.X)}" cy="{N(r.Y)}" r="{N(r.Radius)}" fx="{N(r.Focus?.X ?? r.X)}" fy="{N(r.Focus?.Y ?? r.Y)}"{transform}>{stops}</radialGradient>""",
                _ => throw new NotSupportedException(),
            });
        }

        return $" {attribute}=\"url(#{id})\"";
    }

    private static string M(ArtMatrix m) => $"matrix({N(m.A)} {N(m.B)} {N(m.C)} {N(m.D)} {N(m.E)} {N(m.F)})";

    private static string Data(ArtPath path)
    {
        var data = new StringBuilder();
        foreach (var s in path.Segments)
        {
            data.Append(s.Verb switch
            {
                ArtVerb.Move => $"M{P(s.P3)}",
                ArtVerb.Line => $"L{P(s.P3)}",
                ArtVerb.Cubic => $"C{P(s.P1)} {P(s.P2)} {P(s.P3)}",
                _ => "Z",
            });
        }

        return data.ToString();
    }

    private static string P(ArtPoint p) => $"{N(p.X)} {N(p.Y)}";

    /// <summary>Not-a-number stays readable in the text, so a test can find it.</summary>
    private static string N(double value) => double.IsFinite(value) ? Math.Round(value, 5).ToString("0.#####", CultureInfo.InvariantCulture) : "NaN";
}
