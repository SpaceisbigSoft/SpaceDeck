using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;

namespace SpaceDeck.Core.Screens.Pixels;

// GLSL's float, vec2, vec3, vec4, mat2 and mat3 for eight pixels at once, so that a shader's port reads like the shader.
// Every operator is inlined: a method of a design should stay under about 60 of them (docs of PixelDesign).

/// <summary>A GLSL float: one number for each of eight pixels. A C# float converts to it by itself.</summary>
[method: MethodImpl(MethodImplOptions.AggressiveInlining)]
public readonly struct F(Vector256<float> value)
{
    public readonly Vector256<float> V = value;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static implicit operator F(float value) => new(Vector256.Create(value));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static F operator +(F a, F b) => new(a.V + b.V);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static F operator -(F a, F b) => new(a.V - b.V);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static F operator *(F a, F b) => new(a.V * b.V);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static F operator /(F a, F b) => new(a.V / b.V);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static F operator -(F a) => new(-a.V);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Mask operator <(F a, F b) => new(Vector256.LessThan(a.V, b.V));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Mask operator >(F a, F b) => new(Vector256.GreaterThan(a.V, b.V));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Mask operator <=(F a, F b) => new(Vector256.LessThanOrEqual(a.V, b.V));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Mask operator >=(F a, F b) => new(Vector256.GreaterThanOrEqual(a.V, b.V));

    /// <summary>One pixel's number.</summary>
    public float this[int pixel] => V.GetElement(pixel);
}

/// <summary>A GLSL bool for each of eight pixels: what <c>a &lt; b</c> gives. Use with <c>iif</c>, <c>any</c> and <c>all</c>.</summary>
[method: MethodImpl(MethodImplOptions.AggressiveInlining)]
public readonly struct Mask(Vector256<float> value)
{
    public readonly Vector256<float> V = value;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Mask operator &(Mask a, Mask b) => new(a.V & b.V);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Mask operator |(Mask a, Mask b) => new(a.V | b.V);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Mask operator !(Mask a) => new(~a.V);
}

/// <summary>A GLSL vec2.</summary>
[method: MethodImpl(MethodImplOptions.AggressiveInlining)]
[SuppressMessage("Naming", "IDE1006", Justification = "GLSL's names")]
public struct V2(F x, F y)
{
    public F x = x;

    public F y = y;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static V2 operator +(V2 a, V2 b) => new(a.x + b.x, a.y + b.y);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static V2 operator +(V2 a, F b) => new(a.x + b, a.y + b);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static V2 operator -(V2 a, V2 b) => new(a.x - b.x, a.y - b.y);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static V2 operator -(V2 a, F b) => new(a.x - b, a.y - b);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static V2 operator -(V2 a) => new(-a.x, -a.y);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static V2 operator *(V2 a, V2 b) => new(a.x * b.x, a.y * b.y);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static V2 operator *(V2 a, F b) => new(a.x * b, a.y * b);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static V2 operator *(F a, V2 b) => new(a * b.x, a * b.y);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static V2 operator /(V2 a, V2 b) => new(a.x / b.x, a.y / b.y);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static V2 operator /(V2 a, F b) => a * (1f / b);

    public readonly V2 yx { [MethodImpl(MethodImplOptions.AggressiveInlining)] get => new(y, x); }

    public readonly V3 xyx { [MethodImpl(MethodImplOptions.AggressiveInlining)] get => new(x, y, x); }
}

/// <summary>A GLSL vec3: a place, a direction or a colour.</summary>
[method: MethodImpl(MethodImplOptions.AggressiveInlining)]
[SuppressMessage("Naming", "IDE1006", Justification = "GLSL's names")]
public struct V3(F x, F y, F z)
{
    public F x = x;

    public F y = y;

    public F z = z;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static V3 operator +(V3 a, V3 b) => new(a.x + b.x, a.y + b.y, a.z + b.z);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static V3 operator +(V3 a, F b) => new(a.x + b, a.y + b, a.z + b);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static V3 operator +(F a, V3 b) => b + a;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static V3 operator -(V3 a, V3 b) => new(a.x - b.x, a.y - b.y, a.z - b.z);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static V3 operator -(V3 a, F b) => new(a.x - b, a.y - b, a.z - b);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static V3 operator -(F a, V3 b) => new(a - b.x, a - b.y, a - b.z);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static V3 operator -(V3 a) => new(-a.x, -a.y, -a.z);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static V3 operator *(V3 a, V3 b) => new(a.x * b.x, a.y * b.y, a.z * b.z);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static V3 operator *(V3 a, F b) => new(a.x * b, a.y * b, a.z * b);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static V3 operator *(F a, V3 b) => new(a * b.x, a * b.y, a * b.z);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static V3 operator /(V3 a, V3 b) => new(a.x / b.x, a.y / b.y, a.z / b.z);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static V3 operator /(V3 a, F b) => a * (1f / b);

    public V2 xy
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        readonly get => new(x, y);
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        set => (x, y) = (value.x, value.y);
    }

    public V2 xz
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        readonly get => new(x, z);
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        set => (x, z) = (value.x, value.y);
    }

    public V2 yz
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        readonly get => new(y, z);
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        set => (y, z) = (value.x, value.y);
    }

    public readonly V3 yzx { [MethodImpl(MethodImplOptions.AggressiveInlining)] get => new(y, z, x); }

    public readonly V3 zxy { [MethodImpl(MethodImplOptions.AggressiveInlining)] get => new(z, x, y); }

    public readonly V3 zyx { [MethodImpl(MethodImplOptions.AggressiveInlining)] get => new(z, y, x); }

    public readonly V3 xzy { [MethodImpl(MethodImplOptions.AggressiveInlining)] get => new(x, z, y); }

    public readonly V3 yxz { [MethodImpl(MethodImplOptions.AggressiveInlining)] get => new(y, x, z); }

    /// <summary>GLSL's other names for the parts of a colour.</summary>
    public F r { [MethodImpl(MethodImplOptions.AggressiveInlining)] readonly get => x; [MethodImpl(MethodImplOptions.AggressiveInlining)] set => x = value; }

    public F g { [MethodImpl(MethodImplOptions.AggressiveInlining)] readonly get => y; [MethodImpl(MethodImplOptions.AggressiveInlining)] set => y = value; }

    public F b { [MethodImpl(MethodImplOptions.AggressiveInlining)] readonly get => z; [MethodImpl(MethodImplOptions.AggressiveInlining)] set => z = value; }
}

/// <summary>A GLSL vec4.</summary>
[method: MethodImpl(MethodImplOptions.AggressiveInlining)]
[SuppressMessage("Naming", "IDE1006", Justification = "GLSL's names")]
public struct V4(F x, F y, F z, F w)
{
    public F x = x;

    public F y = y;

    public F z = z;

    public F w = w;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static V4 operator +(V4 a, V4 b) => new(a.x + b.x, a.y + b.y, a.z + b.z, a.w + b.w);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static V4 operator -(V4 a, V4 b) => new(a.x - b.x, a.y - b.y, a.z - b.z, a.w - b.w);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static V4 operator *(V4 a, F b) => new(a.x * b, a.y * b, a.z * b, a.w * b);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static V4 operator *(V4 a, V4 b) => new(a.x * b.x, a.y * b.y, a.z * b.z, a.w * b.w);

    public readonly V2 xy { [MethodImpl(MethodImplOptions.AggressiveInlining)] get => new(x, y); }

    public readonly V2 zw { [MethodImpl(MethodImplOptions.AggressiveInlining)] get => new(z, w); }

    public readonly V3 xyz { [MethodImpl(MethodImplOptions.AggressiveInlining)] get => new(x, y, z); }

    public readonly V3 rgb { [MethodImpl(MethodImplOptions.AggressiveInlining)] get => new(x, y, z); }
}

/// <summary>A GLSL mat2, given by columns as there: <c>mat2(a, b, c, d) * p</c> = (a·x + c·y, b·x + d·y).</summary>
[method: MethodImpl(MethodImplOptions.AggressiveInlining)]
public readonly struct M2(F a, F b, F c, F d)
{
    public readonly F A = a;

    public readonly F B = b;

    public readonly F C = c;

    public readonly F D = d;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static V2 operator *(M2 m, V2 p) => new((m.A * p.x) + (m.C * p.y), (m.B * p.x) + (m.D * p.y));

    /// <summary><c>p * m</c> = the transposed matrix, as in GLSL.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static V2 operator *(V2 p, M2 m) => new((m.A * p.x) + (m.B * p.y), (m.C * p.x) + (m.D * p.y));
}

/// <summary>A GLSL mat3 of three columns.</summary>
[method: MethodImpl(MethodImplOptions.AggressiveInlining)]
public readonly struct M3(V3 x, V3 y, V3 z)
{
    public readonly V3 X = x;

    public readonly V3 Y = y;

    public readonly V3 Z = z;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static V3 operator *(M3 m, V3 p) => (m.X * p.x) + (m.Y * p.y) + (m.Z * p.z);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static V3 operator *(V3 p, M3 m) => new(Glsl.dot(p, m.X), Glsl.dot(p, m.Y), Glsl.dot(p, m.Z));
}
