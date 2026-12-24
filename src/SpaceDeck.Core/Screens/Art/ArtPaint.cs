namespace SpaceDeck.Core.Screens.Art;

/// <summary>A colour of a gradient at a place on it (0–1).</summary>
public readonly record struct ArtStop(double Offset, Rgba Colour);

/// <summary>What a shape is filled or stroked with. A colour converts to it by itself.</summary>
public abstract record ArtPaint
{
    public static implicit operator ArtPaint(Rgba colour) => new ArtSolid(colour);

    /// <summary>From one point to another, in the drawing's own units.</summary>
    public static ArtLinear Linear(double x1, double y1, double x2, double y2, params ArtStop[] stops) => new(x1, y1, x2, y2, stops);

    /// <summary>From one point to another as shares of the shape's box (SVG's default): 0,0,1,0 = left to right.</summary>
    public static ArtLinear LinearInBox(double x1, double y1, double x2, double y2, params ArtStop[] stops) => new(x1, y1, x2, y2, stops) { InBox = true };

    /// <summary>From a centre outwards, in the drawing's own units.</summary>
    public static ArtRadial Radial(double cx, double cy, double r, params ArtStop[] stops) => new(cx, cy, r, stops);

    /// <summary>As shares of the shape's box (SVG's default); an ellipse when the box isn't square.</summary>
    public static ArtRadial RadialInBox(double cx, double cy, double r, params ArtStop[] stops) => new(cx, cy, r, stops) { InBox = true };

    /// <summary>The same with every colour's opacity multiplied.</summary>
    public abstract ArtPaint Fainter(double factor);

    /// <summary>The same in user space, for a shape in this box.</summary>
    internal abstract ArtPaint For(ArtBox box);
}

public sealed record ArtSolid(Rgba Colour) : ArtPaint
{
    public override ArtPaint Fainter(double factor) => new ArtSolid(Colour.Alpha(Colour.A * factor));

    internal override ArtPaint For(ArtBox box) => this;
}

public abstract record ArtGradient(IReadOnlyList<ArtStop> Stops) : ArtPaint
{
    public bool InBox { get; init; }

    /// <summary>SVG's gradientTransform; null = none.</summary>
    public ArtMatrix? Transform { get; init; }

    public override ArtPaint Fainter(double factor) => this with { Stops = [.. Stops.Select(s => s with { Colour = s.Colour.Alpha(s.Colour.A * factor) })] };

    internal override ArtPaint For(ArtBox box)
    {
        if (!InBox)
        {
            return this;
        }

        var place = new ArtMatrix(Math.Max(box.Width, 1e-6), 0, 0, Math.Max(box.Height, 1e-6), box.X, box.Y);
        return this with { InBox = false, Transform = Transform is { } own ? place.Around(own) : place };
    }
}

public sealed record ArtLinear(double X1, double Y1, double X2, double Y2, IReadOnlyList<ArtStop> Stops) : ArtGradient(Stops);

public sealed record ArtRadial(double X, double Y, double Radius, IReadOnlyList<ArtStop> Stops) : ArtGradient(Stops)
{
    /// <summary>SVG's fx, fy; null = the centre.</summary>
    public ArtPoint? Focus { get; init; }
}

public enum ArtCap
{
    Butt,
    Round,
    Square,
}

public enum ArtJoin
{
    Miter,
    Round,
    Bevel,
}

/// <summary>How a line is drawn. A number converts to a line of that width.</summary>
public sealed record ArtStroke(double Width, ArtCap Cap = ArtCap.Butt, ArtJoin Join = ArtJoin.Miter)
{
    /// <summary>SVG's stroke-dasharray, in the drawing's units.</summary>
    public IReadOnlyList<double>? Dashes { get; init; }

    public double DashOffset { get; init; }

    public static ArtStroke Round(double width) => new(width, ArtCap.Round, ArtJoin.Round);

    public static implicit operator ArtStroke(double width) => new(width);
}
