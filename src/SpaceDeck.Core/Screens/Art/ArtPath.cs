using System.Globalization;

namespace SpaceDeck.Core.Screens.Art;

/// <summary>What a path is made of; arcs and quadratic curves are stored as cubic ones, so every backend draws the same.</summary>
public enum ArtVerb
{
    Move,
    Line,
    Cubic,
    Close,
}

/// <param name="P1">The first control point of a cubic curve; the end of a move or line.</param>
/// <param name="P3">The end.</param>
public readonly record struct ArtSegment(ArtVerb Verb, ArtPoint P1, ArtPoint P2, ArtPoint P3);

/// <summary>
/// A shape: build it with MoveTo, LineTo … (absolute), with the ready ones (<see cref="Circle"/>, <see cref="Arc"/> …) or from
/// SVG's own text (<see cref="Parse"/>). One that never changes belongs in a static readonly field: backends keep what they made of it.
/// </summary>
public sealed class ArtPath
{
    private readonly List<ArtSegment> _segments = [];
    private ArtPoint _start;
    private ArtPoint _now;
    private Box? _bounds; // a class, so that two threads that draw the same static path never see half of it
    private List<(ArtPoint Point, double Length, bool IsJump)>? _flat;

    public IReadOnlyList<ArtSegment> Segments => _segments;

    /// <summary>Where the last line ended.</summary>
    public ArtPoint Now => _now;

    public ArtPath MoveTo(double x, double y)
    {
        _start = _now = new(x, y);
        return Add(ArtVerb.Move, _now, _now, _now);
    }

    public ArtPath LineTo(double x, double y)
    {
        _now = new(x, y);
        return Add(ArtVerb.Line, _now, _now, _now);
    }

    public ArtPath CubicTo(double x1, double y1, double x2, double y2, double x, double y)
    {
        _now = new(x, y);
        return Add(ArtVerb.Cubic, new(x1, y1), new(x2, y2), _now);
    }

    public ArtPath QuadTo(double x1, double y1, double x, double y)
    {
        var from = _now;
        return CubicTo(from.X + ((x1 - from.X) * 2 / 3), from.Y + ((y1 - from.Y) * 2 / 3), x + ((x1 - x) * 2 / 3), y + ((y1 - y) * 2 / 3), x, y);
    }

    /// <summary>SVG's A command.</summary>
    public ArtPath ArcTo(double rx, double ry, double rotation, bool isLarge, bool isClockwise, double x, double y)
    {
        (rx, ry) = (Math.Abs(rx), Math.Abs(ry));
        var from = _now;
        if (from == new ArtPoint(x, y))
        {
            return this;
        }

        if (rx < 1e-9 || ry < 1e-9)
        {
            return LineTo(x, y);
        }

        var (sin, cos) = Math.SinCos(rotation * Math.PI / 180);
        var (dx, dy) = ((from.X - x) / 2, (from.Y - y) / 2);
        var (px, py) = ((cos * dx) + (sin * dy), (cos * dy) - (sin * dx));
        var grow = (px * px / (rx * rx)) + (py * py / (ry * ry));
        if (grow > 1)
        {
            (rx, ry) = (rx * Math.Sqrt(grow), ry * Math.Sqrt(grow));
        }

        var below = (rx * rx * py * py) + (ry * ry * px * px);
        var factor = Math.Sqrt(Math.Max(0, ((rx * rx * ry * ry) - below) / below)) * (isLarge == isClockwise ? -1 : 1);
        var (qx, qy) = (factor * rx * py / ry, -factor * ry * px / rx);
        var (cx, cy) = ((cos * qx) - (sin * qy) + ((from.X + x) / 2), (sin * qx) + (cos * qy) + ((from.Y + y) / 2));
        var first = Math.Atan2((py - qy) / ry, (px - qx) / rx);
        var sweep = Math.Atan2((-py - qy) / ry, (-px - qx) / rx) - first;
        sweep += isClockwise && sweep < 0 ? 2 * Math.PI : !isClockwise && sweep > 0 ? -2 * Math.PI : 0;
        AddArc(new(rx * cos, rx * sin, -ry * sin, ry * cos, cx, cy), first, sweep);
        _now = new(x, y);
        var last = _segments[^1];
        _segments[^1] = last with { P3 = _now }; // no drift by rounding
        return this;
    }

    public ArtPath Close()
    {
        _now = _start;
        return Add(ArtVerb.Close, _now, _now, _now);
    }

    /// <summary>All of another path as well.</summary>
    public ArtPath Append(ArtPath other)
    {
        ArgumentNullException.ThrowIfNull(other);
        foreach (var s in other._segments.ToArray())
        {
            Add(s.Verb, s.P1, s.P2, s.P3);
        }

        (_start, _now) = (other._start, other._now);
        return this;
    }

    public ArtPath Moved(ArtMatrix by)
    {
        var moved = new ArtPath();
        moved._segments.AddRange(_segments.Select(s => new ArtSegment(s.Verb, by.At(s.P1), by.At(s.P2), by.At(s.P3))));
        (moved._start, moved._now) = (by.At(_start), by.At(_now));
        return moved;
    }

    public static ArtPath Line(double x1, double y1, double x2, double y2) => new ArtPath().MoveTo(x1, y1).LineTo(x2, y2);

    public static ArtPath Rect(double x, double y, double width, double height) =>
        new ArtPath().MoveTo(x, y).LineTo(x + width, y).LineTo(x + width, y + height).LineTo(x, y + height).Close();

    public static ArtPath RoundRect(double x, double y, double width, double height, double radius, double? radiusY = null)
    {
        (width, height) = (Math.Max(0, width), Math.Max(0, height));
        var rx = Math.Clamp(radius, 0, width / 2);
        var ry = Math.Clamp(radiusY ?? radius, 0, height / 2);
        if (rx < 1e-6 || ry < 1e-6)
        {
            return Rect(x, y, width, height);
        }

        return new ArtPath().MoveTo(x + rx, y)
            .LineTo(x + width - rx, y).ArcTo(rx, ry, 0, false, true, x + width, y + ry)
            .LineTo(x + width, y + height - ry).ArcTo(rx, ry, 0, false, true, x + width - rx, y + height)
            .LineTo(x + rx, y + height).ArcTo(rx, ry, 0, false, true, x, y + height - ry)
            .LineTo(x, y + ry).ArcTo(rx, ry, 0, false, true, x + rx, y).Close();
    }

    public static ArtPath Circle(double cx, double cy, double radius) => Ellipse(cx, cy, radius, radius);

    public static ArtPath Ellipse(double cx, double cy, double rx, double ry)
    {
        var path = new ArtPath().MoveTo(cx + rx, cy);
        path.AddArc(new(rx, 0, 0, ry, cx, cy), 0, 2 * Math.PI);
        return path.Close();
    }

    /// <summary>A part of a circle; angles in degrees, clockwise from three o'clock. Backwards when <paramref name="to"/> is smaller.</summary>
    public static ArtPath Arc(double cx, double cy, double radius, double from, double to)
    {
        var path = new ArtPath();
        var start = On(cx, cy, radius, from);
        path.MoveTo(start.X, start.Y);
        path.AddArc(new(radius, 0, 0, radius, cx, cy), from * Math.PI / 180, Math.Clamp(to - from, -360, 360) * Math.PI / 180);
        return path;
    }

    /// <summary>A filled piece of a ring between two radii.</summary>
    public static ArtPath RingPiece(double cx, double cy, double inner, double outer, double from, double to)
    {
        var path = Arc(cx, cy, outer, from, to);
        var back = On(cx, cy, inner, to);
        path.LineTo(back.X, back.Y);
        path.AddArc(new(inner, 0, 0, inner, cx, cy), to * Math.PI / 180, Math.Clamp(from - to, -360, 360) * Math.PI / 180);
        return path.Close();
    }

    public static ArtPath Polyline(IEnumerable<ArtPoint> points, bool isClosed = false)
    {
        ArgumentNullException.ThrowIfNull(points);
        var path = new ArtPath();
        foreach (var p in points)
        {
            _ = path._segments.Count == 0 ? path.MoveTo(p.X, p.Y) : path.LineTo(p.X, p.Y);
        }

        return isClosed && path._segments.Count > 0 ? path.Close() : path;
    }

    public static ArtPath Polygon(params ArtPoint[] points) => Polyline(points, isClosed: true);

    /// <summary>A soft curve through every point that never swings past them.</summary>
    public static ArtPath Curve(IReadOnlyList<ArtPoint> points)
    {
        ArgumentNullException.ThrowIfNull(points);
        var path = new ArtPath();
        if (points.Count == 0)
        {
            return path;
        }

        path.MoveTo(points[0].X, points[0].Y);
        double Slope(int i)
        {
            if (i == 0 || i == points.Count - 1)
            {
                return 0;
            }

            var before = (points[i].Y - points[i - 1].Y) / Math.Max(1e-9, points[i].X - points[i - 1].X);
            var after = (points[i + 1].Y - points[i].Y) / Math.Max(1e-9, points[i + 1].X - points[i].X);
            return before * after <= 0 ? 0 : 2 * before * after / (before + after);
        }

        for (var i = 1; i < points.Count; i++)
        {
            var (a, b) = (points[i - 1], points[i]);
            var third = (b.X - a.X) / 3;
            path.CubicTo(a.X + third, a.Y + (Slope(i - 1) * third), b.X - third, b.Y - (Slope(i) * third), b.X, b.Y);
        }

        return path;
    }

    /// <summary>Dots in rows over a box, in place of an SVG pattern. Keep it in a static field.</summary>
    public static ArtPath Dots(ArtBox box, double step, double radius)
    {
        var path = new ArtPath();
        for (var y = box.Y + (step / 2); y < box.Bottom; y += step)
        {
            for (var x = box.X + (step / 2); x < box.Right; x += step)
            {
                path.Append(Circle(x, y, radius));
            }
        }

        return path;
    }

    /// <summary>
    /// Parallel lines that cover a box, to stroke inside a clip, in place of an SVG pattern: 0 = level, 90 = upright, clockwise.
    /// </summary>
    public static ArtPath Hatch(ArtBox box, double step, double angle)
    {
        var path = new ArtPath();
        var (cx, cy) = (box.X + (box.Width / 2), box.Y + (box.Height / 2));
        var half = Math.Sqrt((box.Width * box.Width) + (box.Height * box.Height)) / 2;
        var turn = ArtMatrix.Rotate(angle, cx, cy);
        for (var d = -Math.Floor(half / step) * step; d <= half; d += step)
        {
            var (a, b) = (turn.At(cx - half, cy + d), turn.At(cx + half, cy + d));
            path.MoveTo(a.X, a.Y).LineTo(b.X, b.Y);
        }

        return path;
    }

    /// <summary>A place on a circle; degrees clockwise from three o'clock.</summary>
    public static ArtPoint On(double cx, double cy, double radius, double degrees)
    {
        var (sin, cos) = Math.SinCos(degrees * Math.PI / 180);
        return new(cx + (radius * cos), cy + (radius * sin));
    }

    /// <summary>The box around its lines, without a stroke's width.</summary>
    public ArtBox Bounds => (_bounds ??= new Box(BoundsOf())).Value;

    /// <summary>How long its lines are together.</summary>
    public double Length => Flat() is { Count: > 0 } flat ? flat[^1].Length : 0;

    /// <summary>The place at this length, and the direction there in degrees.</summary>
    public (ArtPoint Point, double Angle) At(double length)
    {
        var flat = Flat();
        if (flat.Count == 0)
        {
            return (default, 0);
        }

        for (var i = 1; i < flat.Count; i++)
        {
            var (a, b) = (flat[i - 1], flat[i]);
            if (b.IsJump || b.Length - a.Length < 1e-9 || (b.Length < length && i < flat.Count - 1))
            {
                continue;
            }

            var share = (Math.Clamp(length, 0, Length) - a.Length) / (b.Length - a.Length);
            return (new(a.Point.X + ((b.Point.X - a.Point.X) * share), a.Point.Y + ((b.Point.Y - a.Point.Y) * share)),
                Math.Atan2(b.Point.Y - a.Point.Y, b.Point.X - a.Point.X) * 180 / Math.PI);
        }

        return (flat[^1].Point, 0);
    }

    /// <summary>The part between two shares of its length (0–1): how a gauge along any path is filled.</summary>
    public ArtPath Part(double from, double to)
    {
        var part = new ArtPath();
        var flat = Flat();
        var (start, end) = (Math.Clamp(from, 0, 1) * Length, Math.Clamp(to, 0, 1) * Length);
        if (end - start < 1e-6)
        {
            return part;
        }

        var isOpen = false;
        for (var i = 1; i < flat.Count; i++)
        {
            var (a, b) = (flat[i - 1], flat[i]);
            isOpen &= !b.IsJump;
            if (b.IsJump || b.Length <= start || a.Length >= end || b.Length - a.Length < 1e-12)
            {
                continue;
            }

            ArtPoint Between(double at) => (at - a.Length) / (b.Length - a.Length) is var s
                ? new(a.Point.X + ((b.Point.X - a.Point.X) * s), a.Point.Y + ((b.Point.Y - a.Point.Y) * s)) : default;
            if (!isOpen)
            {
                var first = Between(Math.Max(start, a.Length));
                part.MoveTo(first.X, first.Y);
                isOpen = true;
            }

            var next = Between(Math.Min(end, b.Length));
            part.LineTo(next.X, next.Y);
        }

        return part;
    }

    /// <summary>SVG's path text (the d attribute), all of its commands.</summary>
    public static ArtPath Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var path = new ArtPath();
        var at = 0;
        var command = ' ';
        ArtPoint? control = null; // the last curve's, for S and T
        void Skip()
        {
            while (at < text.Length && (char.IsWhiteSpace(text[at]) || text[at] == ','))
            {
                at++;
            }
        }

        double Number()
        {
            Skip();
            var start = at;
            var (dot, exponent) = (false, false);
            for (; at < text.Length; at++)
            {
                var c = text[at];
                var isSign = c is '-' or '+' && (at == start || text[at - 1] is 'e' or 'E');
                if (!char.IsAsciiDigit(c) && !isSign && !(c == '.' && !dot && !exponent) && !(c is 'e' or 'E' && !exponent))
                {
                    break;
                }

                (dot, exponent) = (dot || c == '.', exponent || c is 'e' or 'E');
            }

            return double.Parse(text.AsSpan(start, at - start), NumberStyles.Float, CultureInfo.InvariantCulture);
        }

        bool Flag()
        {
            Skip();
            return text[at++] == '1'; // may stand right before the next number
        }

        for (Skip(); at < text.Length; Skip())
        {
            if (char.IsAsciiLetter(text[at]))
            {
                command = text[at++];
            }
            else if (command is 'M' or 'm')
            {
                command = command == 'M' ? 'L' : 'l';
            }

            var (ox, oy) = char.IsLower(command) ? (path._now.X, path._now.Y) : (0, 0);
            var now = path._now;
            var reflected = control is { } c ? new ArtPoint((2 * now.X) - c.X, (2 * now.Y) - c.Y) : now;
            control = null;
            switch (char.ToUpperInvariant(command))
            {
                case 'M':
                    path.MoveTo(ox + Number(), oy + Number());
                    break;
                case 'L':
                    path.LineTo(ox + Number(), oy + Number());
                    break;
                case 'H':
                    path.LineTo(ox + Number(), now.Y);
                    break;
                case 'V':
                    path.LineTo(now.X, oy + Number());
                    break;
                case 'C':
                case 'S':
                    var one = command is 'C' or 'c' ? new ArtPoint(ox + Number(), oy + Number()) : reflected;
                    var two = new ArtPoint(ox + Number(), oy + Number());
                    path.CubicTo(one.X, one.Y, two.X, two.Y, ox + Number(), oy + Number());
                    control = two;
                    break;
                case 'Q':
                case 'T':
                    var bend = command is 'Q' or 'q' ? new ArtPoint(ox + Number(), oy + Number()) : reflected;
                    path.QuadTo(bend.X, bend.Y, ox + Number(), oy + Number());
                    control = bend;
                    break;
                case 'A':
                    path.ArcTo(Number(), Number(), Number(), Flag(), Flag(), ox + Number(), oy + Number());
                    break;
                case 'Z':
                    path.Close();
                    break;
                default:
                    throw new FormatException($"'{command}' isn't a path command.");
            }
        }

        return path;
    }

    private ArtPath Add(ArtVerb verb, ArtPoint p1, ArtPoint p2, ArtPoint p3)
    {
        (_bounds, _flat) = (null, null);
        _segments.Add(new(verb, p1, p2, p3));
        return this;
    }

    /// <param name="unit">Makes the ellipse of a circle of radius 1.</param>
    private void AddArc(ArtMatrix unit, double from, double sweep)
    {
        var pieces = Math.Max(1, (int)Math.Ceiling(Math.Abs(sweep) / (Math.PI / 4) - 1e-9));
        var step = sweep / pieces;
        var pull = 4 / 3d * Math.Tan(step / 4);
        for (var i = 0; i < pieces; i++)
        {
            var (s1, c1) = Math.SinCos(from + (step * i));
            var (s2, c2) = Math.SinCos(from + (step * (i + 1)));
            var (a, b, end) = (unit.At(c1 - (pull * s1), s1 + (pull * c1)), unit.At(c2 + (pull * s2), s2 - (pull * c2)), unit.At(c2, s2));
            CubicTo(a.X, a.Y, b.X, b.Y, end.X, end.Y);
        }
    }

    private ArtBox BoundsOf()
    {
        var points = Flat();
        if (points.Count == 0)
        {
            return default;
        }

        var (left, right, top, bottom) = (double.MaxValue, double.MinValue, double.MaxValue, double.MinValue);
        foreach (var (p, _, _) in points)
        {
            (left, right, top, bottom) = (Math.Min(left, p.X), Math.Max(right, p.X), Math.Min(top, p.Y), Math.Max(bottom, p.Y));
        }

        return new(left, top, right - left, bottom - top);
    }

    /// <summary>Its curves as short lines, with the length up to each point.</summary>
    private List<(ArtPoint Point, double Length, bool IsJump)> Flat()
    {
        if (_flat is not null)
        {
            return _flat;
        }

        var flat = new List<(ArtPoint, double, bool)>();
        var (now, start, length) = (default(ArtPoint), default(ArtPoint), 0d);
        void To(ArtPoint p)
        {
            length += Math.Sqrt(((p.X - now.X) * (p.X - now.X)) + ((p.Y - now.Y) * (p.Y - now.Y)));
            flat.Add((p, length, false));
            now = p;
        }

        foreach (var s in _segments)
        {
            switch (s.Verb)
            {
                case ArtVerb.Move:
                    flat.Add((s.P3, length, true));
                    (now, start) = (s.P3, s.P3);
                    break;
                case ArtVerb.Line:
                    To(s.P3);
                    break;
                case ArtVerb.Close:
                    To(start);
                    break;
                default:
                    const int steps = 24;
                    var from = now;
                    for (var i = 1; i <= steps; i++)
                    {
                        var t = i / (double)steps;
                        var (a, b, c, d) = ((1 - t) * (1 - t) * (1 - t), 3 * (1 - t) * (1 - t) * t, 3 * (1 - t) * t * t, t * t * t);
                        To(new((a * from.X) + (b * s.P1.X) + (c * s.P2.X) + (d * s.P3.X), (a * from.Y) + (b * s.P1.Y) + (c * s.P2.Y) + (d * s.P3.Y)));
                    }

                    break;
            }
        }

        return _flat = flat;
    }

    private sealed record Box(ArtBox Value);
}
