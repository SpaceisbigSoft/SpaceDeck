using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;

namespace SpaceDeck.Core.Screens.Pixels;

/// <summary>
/// GLSL's functions under their own names, for eight pixels at once: <c>using static SpaceDeck.Core.Screens.Pixels.Glsl;</c>.
/// sin, cos, exp, log and atan are good to about 1e-6, which no picture shows; the noise gives what the shaders'
/// helpers give (hashes and lattice alike), to within float rounding.
/// </summary>
[SuppressMessage("Naming", "IDE1006", Justification = "GLSL's names")]
[SuppressMessage("Naming", "CA1720", Justification = "GLSL's names")]
public static partial class Glsl
{
    private const MethodImplOptions Inline = MethodImplOptions.AggressiveInlining;

    [MethodImpl(Inline)]
    public static V2 vec2(F x, F y) => new(x, y);

    [MethodImpl(Inline)]
    public static V2 vec2(F both) => new(both, both);

    [MethodImpl(Inline)]
    public static V3 vec3(F x, F y, F z) => new(x, y, z);

    [MethodImpl(Inline)]
    public static V3 vec3(F all) => new(all, all, all);

    [MethodImpl(Inline)]
    public static V3 vec3(V2 xy, F z) => new(xy.x, xy.y, z);

    [MethodImpl(Inline)]
    public static V3 vec3(F x, V2 yz) => new(x, yz.x, yz.y);

    [MethodImpl(Inline)]
    public static V4 vec4(V3 xyz, F w) => new(xyz.x, xyz.y, xyz.z, w);

    [MethodImpl(Inline)]
    public static V4 vec4(F x, F y, F z, F w) => new(x, y, z, w);

    [MethodImpl(Inline)]
    public static M2 mat2(F a, F b, F c, F d) => new(a, b, c, d);

    [MethodImpl(Inline)]
    public static M3 mat3(V3 x, V3 y, V3 z) => new(x, y, z);

    /// <summary><c>mask ? a : b</c>, pixel by pixel; both are computed.</summary>
    [MethodImpl(Inline)]
    public static F iif(Mask mask, F a, F b) => new(Vector256.ConditionalSelect(mask.V, a.V, b.V));

    [MethodImpl(Inline)]
    public static V2 iif(Mask mask, V2 a, V2 b) => new(iif(mask, a.x, b.x), iif(mask, a.y, b.y));

    [MethodImpl(Inline)]
    public static V3 iif(Mask mask, V3 a, V3 b) => new(iif(mask, a.x, b.x), iif(mask, a.y, b.y), iif(mask, a.z, b.z));

    /// <summary>True for at least one of the eight pixels.</summary>
    [MethodImpl(Inline)]
    public static bool any(Mask mask) => mask.V.ExtractMostSignificantBits() != 0;

    /// <summary>True for all eight pixels: the condition for leaving early.</summary>
    [MethodImpl(Inline)]
    public static bool all(Mask mask) => mask.V.ExtractMostSignificantBits() == 0xFF;

    [MethodImpl(Inline)]
    public static F abs(F x) => new(Vector256.Abs(x.V));

    [MethodImpl(Inline)]
    public static V2 abs(V2 v) => new(abs(v.x), abs(v.y));

    [MethodImpl(Inline)]
    public static V3 abs(V3 v) => new(abs(v.x), abs(v.y), abs(v.z));

    [MethodImpl(Inline)]
    public static F sign(F x) => iif(x > 0f, 1f, iif(x < 0f, -1f, 0f));

    [MethodImpl(Inline)]
    public static F floor(F x) => new(Vector256.Floor(x.V));

    [MethodImpl(Inline)]
    public static V2 floor(V2 v) => new(floor(v.x), floor(v.y));

    [MethodImpl(Inline)]
    public static V3 floor(V3 v) => new(floor(v.x), floor(v.y), floor(v.z));

    [MethodImpl(Inline)]
    public static F fract(F x) => new(x.V - Vector256.Floor(x.V));

    [MethodImpl(Inline)]
    public static V2 fract(V2 v) => new(fract(v.x), fract(v.y));

    [MethodImpl(Inline)]
    public static V3 fract(V3 v) => new(fract(v.x), fract(v.y), fract(v.z));

    [MethodImpl(Inline)]
    public static F mod(F x, F y) => x - (y * floor(x / y));

    [MethodImpl(Inline)]
    public static V2 mod(V2 v, F y) => new(mod(v.x, y), mod(v.y, y));

    [MethodImpl(Inline)]
    public static F min(F a, F b) => new(Vector256.MinNative(a.V, b.V));

    [MethodImpl(Inline)]
    public static V3 min(V3 a, V3 b) => new(min(a.x, b.x), min(a.y, b.y), min(a.z, b.z));

    [MethodImpl(Inline)]
    public static V2 min(V2 a, F b) => new(min(a.x, b), min(a.y, b));

    [MethodImpl(Inline)]
    public static V3 min(V3 a, F b) => new(min(a.x, b), min(a.y, b), min(a.z, b));

    [MethodImpl(Inline)]
    public static F max(F a, F b) => new(Vector256.MaxNative(a.V, b.V));

    [MethodImpl(Inline)]
    public static V3 max(V3 a, V3 b) => new(max(a.x, b.x), max(a.y, b.y), max(a.z, b.z));

    [MethodImpl(Inline)]
    public static V2 max(V2 a, F b) => new(max(a.x, b), max(a.y, b));

    [MethodImpl(Inline)]
    public static V3 max(V3 a, F b) => new(max(a.x, b), max(a.y, b), max(a.z, b));

    [MethodImpl(Inline)]
    public static F clamp(F x, F low, F high) => min(max(x, low), high);

    [MethodImpl(Inline)]
    public static V2 clamp(V2 v, F low, F high) => new(clamp(v.x, low, high), clamp(v.y, low, high));

    [MethodImpl(Inline)]
    public static V3 clamp(V3 v, F low, F high) => new(clamp(v.x, low, high), clamp(v.y, low, high), clamp(v.z, low, high));

    /// <summary><c>clamp(x, 0, 1)</c>.</summary>
    [MethodImpl(Inline)]
    public static F saturate(F x) => clamp(x, 0f, 1f);

    [MethodImpl(Inline)]
    public static F mix(F a, F b, F share) => new(Vector256.MultiplyAddEstimate(b.V - a.V, share.V, a.V));

    [MethodImpl(Inline)]
    public static V2 mix(V2 a, V2 b, F share) => new(mix(a.x, b.x, share), mix(a.y, b.y, share));

    [MethodImpl(Inline)]
    public static V3 mix(V3 a, V3 b, F share) => new(mix(a.x, b.x, share), mix(a.y, b.y, share), mix(a.z, b.z, share));

    [MethodImpl(Inline)]
    public static V3 mix(V3 a, V3 b, V3 share) => new(mix(a.x, b.x, share.x), mix(a.y, b.y, share.y), mix(a.z, b.z, share.z));

    /// <summary>a·b + c in one step.</summary>
    [MethodImpl(Inline)]
    public static F mad(F a, F b, F c) => new(Vector256.MultiplyAddEstimate(a.V, b.V, c.V));

    [MethodImpl(Inline)]
    public static F step(F edge, F x) => iif(x >= edge, 1f, 0f);

    /// <summary>As in GLSL, and also with the edges the other way round (which GLSL leaves open, but every GPU does).</summary>
    [MethodImpl(Inline)]
    public static F smoothstep(F from, F to, F x)
    {
        var t = saturate((x - from) / (to - from));
        return t * t * (3f - (2f * t));
    }

    /// <summary>The same with edges that are alike for all pixels: no division for each of them.</summary>
    [MethodImpl(Inline)]
    public static F smoothstep(float from, float to, F x)
    {
        var t = saturate((x - from) * (1 / (to - from)));
        return t * t * (3f - (2f * t));
    }

    [MethodImpl(Inline)]
    public static F sqrt(F x) => new(Vector256.Sqrt(x.V));

    [MethodImpl(Inline)]
    public static V3 sqrt(V3 v) => new(sqrt(v.x), sqrt(v.y), sqrt(v.z));

    [MethodImpl(Inline)]
    public static F inversesqrt(F x) => 1f / sqrt(x);

    [MethodImpl(Inline)]
    public static F dot(V2 a, V2 b) => mad(a.x, b.x, a.y * b.y);

    [MethodImpl(Inline)]
    public static F dot(V3 a, V3 b) => mad(a.x, b.x, mad(a.y, b.y, a.z * b.z));

    [MethodImpl(Inline)]
    public static F length(V2 v) => sqrt(dot(v, v));

    [MethodImpl(Inline)]
    public static F length(V3 v) => sqrt(dot(v, v));

    [MethodImpl(Inline)]
    public static F distance(V2 a, V2 b) => length(a - b);

    [MethodImpl(Inline)]
    public static F distance(V3 a, V3 b) => length(a - b);

    /// <summary>No direction (instead of GLSL's NaN) for a vector of no length.</summary>
    [MethodImpl(Inline)]
    public static V2 normalize(V2 v) => v * inversesqrt(max(dot(v, v), 1e-30f));

    [MethodImpl(Inline)]
    public static V3 normalize(V3 v) => v * inversesqrt(max(dot(v, v), 1e-30f));

    [MethodImpl(Inline)]
    public static V3 cross(V3 a, V3 b) => new((a.y * b.z) - (a.z * b.y), (a.z * b.x) - (a.x * b.z), (a.x * b.y) - (a.y * b.x));

    [MethodImpl(Inline)]
    public static V3 reflect(V3 i, V3 n) => i - (n * (2f * dot(n, i)));

    [MethodImpl(Inline)]
    public static F sin(F x)
    {
        // x = k·π + r with r in ±π/2; sin x = ±sin r.
        var k = Vector256.Round(x.V * (1 / MathF.PI));
        return SinPart(x.V, k, k);
    }

    [MethodImpl(Inline)]
    public static F cos(F x)
    {
        var k = Vector256.Round((x.V * (1 / MathF.PI)) + Vector256.Create(0.5f));
        return SinPart(x.V, k - Vector256.Create(0.5f), k);
    }

    [MethodImpl(Inline)]
    public static V2 sin(V2 v) => new(sin(v.x), sin(v.y));

    [MethodImpl(Inline)]
    public static V3 sin(V3 v) => new(sin(v.x), sin(v.y), sin(v.z));

    [MethodImpl(Inline)]
    public static V3 cos(V3 v) => new(cos(v.x), cos(v.y), cos(v.z));

    [MethodImpl(Inline)]
    public static F tan(F x) => sin(x) / cos(x);

    [MethodImpl(Inline)]
    public static F exp(F x) => exp2(x * 1.44269504f);

    [MethodImpl(Inline)]
    public static V3 exp(V3 v) => new(exp(v.x), exp(v.y), exp(v.z));

    /// <summary>
    /// Exactly 0 under 2^-60 (exp under -41), which no picture shows: what is smaller soon becomes a denormal number, and those
    /// take the processor ten times as long. The product of two such numbers still isn't one.
    /// </summary>
    [MethodImpl(Inline)]
    public static F exp2(F x)
    {
        var v = Vector256.MinNative(Vector256.MaxNative(x.V, Vector256.Create(-126f)), Vector256.Create(127f));
        var whole = Vector256.Round(v);
        var f = v - whole;
        var p = Vector256.MultiplyAddEstimate(Vector256.Create(1.5403530e-4f), f, Vector256.Create(1.3333558e-3f));
        p = Vector256.MultiplyAddEstimate(p, f, Vector256.Create(9.6181291e-3f));
        p = Vector256.MultiplyAddEstimate(p, f, Vector256.Create(5.5504109e-2f));
        p = Vector256.MultiplyAddEstimate(p, f, Vector256.Create(2.4022651e-1f));
        p = Vector256.MultiplyAddEstimate(p, f, Vector256.Create(6.9314718e-1f));
        p = Vector256.MultiplyAddEstimate(p, f, Vector256<float>.One);
        return new((p.AsInt32() + Vector256.ShiftLeft(Vector256.ConvertToInt32Native(whole), 23)).AsSingle() & Vector256.GreaterThan(v, Vector256.Create(-60f)));
    }

    /// <summary>The logarithm to base 2; -126 or so for 0 and less, where GLSL says nothing.</summary>
    [MethodImpl(Inline)]
    public static F log2(F x)
    {
        // x = 2^e · m with m in [√½, √2).
        var bits = Vector256.MaxNative(x.V, Vector256.Create(1.17549435e-38f)).AsInt32();
        var e = Vector256.ShiftRightArithmetic(bits - Vector256.Create(0x3F3504F3), 23);
        var m = (bits - Vector256.ShiftLeft(e, 23)).AsSingle();
        var s = (m - Vector256<float>.One) / (m + Vector256<float>.One);
        var t = s * s;
        var p = Vector256.MultiplyAddEstimate(Vector256.Create(0.4342597f), t, Vector256.Create(0.57707815f));
        p = Vector256.MultiplyAddEstimate(p, t, Vector256.Create(0.96179651f));
        p = Vector256.MultiplyAddEstimate(p, t, Vector256.Create(2.88539008f));
        return new(Vector256.MultiplyAddEstimate(p, s, Vector256.ConvertToSingle(e)));
    }

    [MethodImpl(Inline)]
    public static F log(F x) => log2(x) * 0.693147181f;

    /// <summary>x to the power y; 0 for x at or under 0. A small whole power is quicker multiplied out.</summary>
    [MethodImpl(Inline)]
    public static F pow(F x, F y) => new(exp2(log2(x) * y).V & Vector256.GreaterThan(x.V, Vector256<float>.Zero));

    [MethodImpl(Inline)]
    public static V3 pow(V3 v, V3 y) => new(pow(v.x, y.x), pow(v.y, y.y), pow(v.z, y.z));

    [MethodImpl(Inline)]
    public static V3 pow(V3 v, F y) => new(pow(v.x, y), pow(v.y, y), pow(v.z, y));

    /// <summary>The angle of (x, y), -π to π; mind the order, as in GLSL.</summary>
    [MethodImpl(Inline)]
    public static F atan(F y, F x)
    {
        var (ax, ay) = (Vector256.Abs(x.V), Vector256.Abs(y.V));
        var (high, low) = (Vector256.MaxNative(ax, ay), Vector256.MinNative(ax, ay));
        var a = AtanPart(low / Vector256.MaxNative(high, Vector256.Create(1e-30f)));
        a = Vector256.ConditionalSelect(Vector256.GreaterThan(ay, ax), Vector256.Create(MathF.PI / 2) - a, a);
        a = Vector256.ConditionalSelect(Vector256.LessThan(x.V, Vector256<float>.Zero), Vector256.Create(MathF.PI) - a, a);
        return new(a | (y.V & Vector256.Create(-0f)));
    }

    [MethodImpl(Inline)]
    public static F atan(F x)
    {
        var a = Vector256.Abs(x.V);
        var isLarge = Vector256.GreaterThan(a, Vector256<float>.One);
        var part = AtanPart(Vector256.ConditionalSelect(isLarge, Vector256<float>.One / a, a));
        return new(Vector256.ConditionalSelect(isLarge, Vector256.Create(MathF.PI / 2) - part, part) | (x.V & Vector256.Create(-0f)));
    }

    [MethodImpl(Inline)]
    public static F acos(F x) => atan(sqrt(max(1f - (x * x), 0f)), x);

    [MethodImpl(Inline)]
    public static F asin(F x) => atan(x, sqrt(max(1f - (x * x), 0f)));

    [MethodImpl(Inline)]
    private static F SinPart(Vector256<float> x, Vector256<float> turns, Vector256<float> k)
    {
        var r = Vector256.MultiplyAddEstimate(turns, Vector256.Create(-3.14159274f), x);
        r = Vector256.MultiplyAddEstimate(turns, Vector256.Create(8.74227766e-8f), r);
        var t = r * r;
        var p = Vector256.MultiplyAddEstimate(Vector256.Create(2.6083159e-6f), t, Vector256.Create(-1.9810690e-4f));
        p = Vector256.MultiplyAddEstimate(p, t, Vector256.Create(8.3330255e-3f));
        p = Vector256.MultiplyAddEstimate(p, t, Vector256.Create(-1.6666657e-1f));
        p = Vector256.MultiplyAddEstimate(p * t, r, r);
        return new((p.AsInt32() ^ Vector256.ShiftLeft(Vector256.ConvertToInt32Native(k), 31)).AsSingle());
    }

    /// <summary>atan for 0 to 1 (minimax, error under 2e-6).</summary>
    [MethodImpl(Inline)]
    private static Vector256<float> AtanPart(Vector256<float> x)
    {
        var t = x * x;
        var p = Vector256.MultiplyAddEstimate(Vector256.Create(0.0028662257f), t, Vector256.Create(-0.0161657367f));
        p = Vector256.MultiplyAddEstimate(p, t, Vector256.Create(0.0429096138f));
        p = Vector256.MultiplyAddEstimate(p, t, Vector256.Create(-0.0752896400f));
        p = Vector256.MultiplyAddEstimate(p, t, Vector256.Create(0.1065626393f));
        p = Vector256.MultiplyAddEstimate(p, t, Vector256.Create(-0.1420889944f));
        p = Vector256.MultiplyAddEstimate(p, t, Vector256.Create(0.1999355085f));
        p = Vector256.MultiplyAddEstimate(p, t, Vector256.Create(-0.3333314528f));
        return Vector256.MultiplyAddEstimate(p * t, x, x);
    }
}
