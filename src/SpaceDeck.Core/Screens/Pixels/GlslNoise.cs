using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;

namespace SpaceDeck.Core.Screens.Pixels;

/// <content>
/// The shaders' own helpers: the same hashes at the same lattice points, so a design looks as it was drawn. What the corners
/// of a cell share is computed once, which makes noise3 about three times as quick as eight hash31.
/// </content>
public static partial class Glsl
{
    [MethodImpl(Inline)]
    public static F hash11(F p)
    {
        p = fract(p * .1031f);
        p *= p + 33.33f;
        p *= p + p;
        return fract(p);
    }

    [MethodImpl(Inline)]
    public static F hash21(V2 p)
    {
        var (x, y) = (fract(p.x * .1031f), fract(p.y * .1031f));
        var d = (x * (y + 33.33f)) + (y * (x + 33.33f)) + (x * (x + 33.33f));
        return fract((x + d + (y + d)) * (x + d));
    }

    [MethodImpl(Inline)]
    public static V2 hash22(V2 p)
    {
        var (x, y, z) = (fract(p.x * .1031f), fract(p.y * .1030f), fract(p.x * .0973f));
        var d = (x * (y + 33.33f)) + (y * (z + 33.33f)) + (z * (x + 33.33f));
        (x, y, z) = (x + d, y + d, z + d);
        return new(fract((x + y) * z), fract((x + z) * y));
    }

    [MethodImpl(Inline)]
    public static F hash31(V3 p)
    {
        var (x, y, z) = (fract(p.x * .1031f), fract(p.y * .1031f), fract(p.z * .1031f));
        var d = (x * (z + 31.32f)) + (y * (y + 31.32f)) + (z * (x + 31.32f));
        return fract((x + d + (y + d)) * (z + d));
    }

    /// <summary>Smooth value noise 0–1: four lattice points.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static F noise2(V2 p)
    {
        var scale = Vector256.Create(.1031f);
        var one = Vector256<float>.One;
        var ix = Vector256.Floor(p.x.V);
        var iy = Vector256.Floor(p.y.V);
        var fx = Fade(p.x.V - ix);
        var fy = Fade(p.y.V - iy);
        var x0 = Frac(ix * scale);
        var x1 = Frac((ix + one) * scale);
        var y0 = Frac(iy * scale);
        var y1 = Frac((iy + one) * scale);

        // hash21: d = x(y+c) + y(x+c) + x(x+c) = x(x+2c) + y(2x+c)
        var twoC = Vector256.Create(66.66f);
        var c = Vector256.Create(33.33f);
        var ax0 = x0 * (x0 + twoC);
        var ax1 = x1 * (x1 + twoC);
        var bx0 = x0 + x0 + c;
        var bx1 = x1 + x1 + c;
        var a = Lerp(Corner2(x0, y0, ax0, bx0), Corner2(x1, y0, ax1, bx1), fx);
        var b = Lerp(Corner2(x0, y1, ax0, bx0), Corner2(x1, y1, ax1, bx1), fx);
        return new(Lerp(a, b, fy));
    }

    /// <summary>Smooth value noise 0–1: eight lattice points, about twice the time of <see cref="noise2"/>.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static F noise3(V3 p)
    {
        var scale = Vector256.Create(.1031f);
        var one = Vector256<float>.One;
        var ix = Vector256.Floor(p.x.V);
        var iy = Vector256.Floor(p.y.V);
        var iz = Vector256.Floor(p.z.V);
        var fx = Fade(p.x.V - ix);
        var fy = Fade(p.y.V - iy);
        var fz = Fade(p.z.V - iz);
        var x0 = Frac(ix * scale);
        var x1 = Frac((ix + one) * scale);
        var y0 = Frac(iy * scale);
        var y1 = Frac((iy + one) * scale);
        var z0 = Frac(iz * scale);
        var z1 = Frac((iz + one) * scale);

        // hash31: d = x(z+c) + y(y+c) + z(x+c) = [x(2z+c) + cz] + [y(y+c)]
        var c = Vector256.Create(31.32f);
        var b0 = y0 * (y0 + c);
        var b1 = y1 * (y1 + c);
        var z20 = z0 + z0 + c;
        var z21 = z1 + z1 + c;
        var cz0 = c * z0;
        var cz1 = c * z1;
        var near = Face(x0, x1, y0, y1, b0, b1, z0, Vector256.MultiplyAddEstimate(x0, z20, cz0), Vector256.MultiplyAddEstimate(x1, z20, cz0), fx, fy);
        var far = Face(x0, x1, y0, y1, b0, b1, z1, Vector256.MultiplyAddEstimate(x0, z21, cz1), Vector256.MultiplyAddEstimate(x1, z21, cz1), fx, fy);
        return new(Lerp(near, far, fz));
    }

    /// <summary>The helpers' fbm2: every octave turned, doubled in frequency and half as strong; 0–1.</summary>
    public static F fbm2(V2 p, int octaves)
    {
        F sum = 0f;
        var (a, total) = (.5f, 0f);
        for (var i = 0; i < octaves; i++)
        {
            sum = mad(noise2(p), a, sum);
            total += a;
            p = new((1.6f * p.x) - (1.2f * p.y) + 17.3f, (1.2f * p.x) + (1.6f * p.y) + 9.1f);
            a *= .5f;
        }

        return sum * (1 / total);
    }

    /// <summary>The helpers' fbm3; 0–1.</summary>
    public static F fbm3(V3 p, int octaves)
    {
        F sum = 0f;
        var (a, total) = (.5f, 0f);
        for (var i = 0; i < octaves; i++)
        {
            sum = mad(noise3(p), a, sum);
            total += a;
            p = new((p.y * 2.03f) + 11.7f, (p.z * 2.03f) + 5.3f, (p.x * 2.03f) + 8.9f);
            a *= .5f;
        }

        return sum * (1 / total);
    }

    [MethodImpl(Inline)]
    private static Vector256<float> Face(Vector256<float> x0, Vector256<float> x1, Vector256<float> y0, Vector256<float> y1,
        Vector256<float> b0, Vector256<float> b1, Vector256<float> z, Vector256<float> a0, Vector256<float> a1, Vector256<float> fx, Vector256<float> fy) =>
        Lerp(Lerp(Corner3(x0 + y0, z, a0 + b0), Corner3(x1 + y0, z, a1 + b0), fx), Lerp(Corner3(x0 + y1, z, a0 + b1), Corner3(x1 + y1, z, a1 + b1), fx), fy);

    [MethodImpl(Inline)]
    private static Vector256<float> Corner3(Vector256<float> xy, Vector256<float> z, Vector256<float> d) => Frac((xy + d + d) * (z + d));

    [MethodImpl(Inline)]
    private static Vector256<float> Corner2(Vector256<float> x, Vector256<float> y, Vector256<float> a, Vector256<float> b)
    {
        var d = Vector256.MultiplyAddEstimate(y, b, a);
        return Frac((x + y + d + d) * (x + d));
    }

    [MethodImpl(Inline)]
    private static Vector256<float> Frac(Vector256<float> x) => x - Vector256.Floor(x);

    [MethodImpl(Inline)]
    private static Vector256<float> Lerp(Vector256<float> a, Vector256<float> b, Vector256<float> share) => Vector256.MultiplyAddEstimate(b - a, share, a);

    /// <summary>f³(f(6f−15)+10).</summary>
    [MethodImpl(Inline)]
    private static Vector256<float> Fade(Vector256<float> f)
    {
        var p = Vector256.MultiplyAddEstimate(Vector256.Create(6f), f, Vector256.Create(-15f));
        p = Vector256.MultiplyAddEstimate(p, f, Vector256.Create(10f));
        return p * f * f * f;
    }
}
