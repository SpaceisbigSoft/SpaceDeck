namespace SpaceDeck.Core.Screens.Art;

/// <summary>A place on the drawing.</summary>
public readonly record struct ArtPoint(double X, double Y);

/// <summary>A rectangle on the drawing.</summary>
public readonly record struct ArtBox(double X, double Y, double Width, double Height)
{
    public double Right => X + Width;

    public double Bottom => Y + Height;
}

/// <summary>SVG's matrix(a b c d e f): x' = ax + cy + e, y' = bx + dy + f.</summary>
public readonly record struct ArtMatrix(double A, double B, double C, double D, double E, double F)
{
    public static ArtMatrix Identity { get; } = new(1, 0, 0, 1, 0, 0);

    public static ArtMatrix Translate(double x, double y) => new(1, 0, 0, 1, x, y);

    public static ArtMatrix Scale(double x, double y) => new(x, 0, 0, y, 0, 0);

    /// <summary>Clockwise, about a centre.</summary>
    public static ArtMatrix Rotate(double degrees, double cx = 0, double cy = 0)
    {
        var (sin, cos) = Math.SinCos(degrees * Math.PI / 180);
        return new(cos, sin, -sin, cos, cx - (cos * cx) + (sin * cy), cy - (sin * cx) - (cos * cy));
    }

    public static ArtMatrix SkewX(double degrees) => new(1, 0, Math.Tan(degrees * Math.PI / 180), 1, 0, 0);

    public static ArtMatrix SkewY(double degrees) => new(1, Math.Tan(degrees * Math.PI / 180), 0, 1, 0, 0);

    /// <summary>First the other, then this: as an SVG group around another.</summary>
    public ArtMatrix Around(ArtMatrix inner) => new(
        (A * inner.A) + (C * inner.B), (B * inner.A) + (D * inner.B),
        (A * inner.C) + (C * inner.D), (B * inner.C) + (D * inner.D),
        (A * inner.E) + (C * inner.F) + E, (B * inner.E) + (D * inner.F) + F);

    public ArtPoint At(double x, double y) => new((A * x) + (C * y) + E, (B * x) + (D * y) + F);

    public ArtPoint At(ArtPoint p) => At(p.X, p.Y);

    public bool IsFinite => double.IsFinite(A + B + C + D + E + F);
}
