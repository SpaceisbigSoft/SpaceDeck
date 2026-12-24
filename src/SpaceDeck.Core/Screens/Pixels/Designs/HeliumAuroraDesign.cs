using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using SpaceDeck.Core.Screens.Art;
using static SpaceDeck.Core.Screens.Pixels.Glsl;

namespace SpaceDeck.Core.Screens.Pixels.Designs;

/// <summary>
/// Three folded curtains of northern lights over a snowy fjord: a quiet ribbon that grows into a sky full of tall, folded
/// light. In an alarm the magnetic zenith sinks into the picture and all rays rush together there, crimson.
/// </summary>
/// <remarks>
/// A curtain is a folded sheet of straight rays, all along the magnetic field, so on the screen every ray points to the same
/// place, the zenith. The light of the rays is added up once a frame in a map by angle around and distance from that place;
/// a pixel, or its mirror image in the water, only looks it up.
/// </remarks>
internal sealed class HeliumAuroraDesign : IPixelDesign
{
    public string Id => "helium-aurora";

    public string Name => "Helium Aurora";

    public string Group => "Helium";

    public int Order => 121;

    public IReadOnlyList<ArtColour> Colours { get; } =
    [
        new("curtain", "Curtains", "#3FD493"),
        new("heights", "Ray tips", "#C2365F"),
        new("night", "Night", "#0A2A30"),
    ];

    public IPixelFrame Begin(PixelInputs u) => new Frame(u);

    /// <summary>What all pixels of a frame share about the curtains.</summary>
    private sealed class Sky
    {
        private const float Focal = .72f;
        private const float Ends = 3.2f; // a ray's end, in its lengths
        private const int Pad = 128; // columns beside the map for light that spills over its ends

        // Kept from frame to frame. A thread has two frames at most (one shining through the other), so two maps for each; the
        // sums are only needed while a map is made.
        [ThreadStatic]
        private static float[]? _kept;

        [ThreadStatic]
        private static float[]? _woven;

        [ThreadStatic]
        private static float[]? _wovenBefore;

        private readonly PixelInputs _u;
        private readonly float[] _planes; // per column three stretches of rows: red, green, blue
        private readonly float[] _map; // the same, the colours of a place side by side
        private readonly int _columns;
        private readonly int _rows;
        private readonly int _plane; // _rows rounded up to eights
        private readonly float _range;
        private readonly float _perAngle;
        private readonly float _first;
        private readonly float _perRow;
        private readonly bool _isRound;
        private readonly float _load;
        private readonly float _corona;
        private readonly float _bz;
        private readonly V3 _low;
        private readonly V3 _mid;
        private readonly V3 _top;
        private readonly V3 _rim;
        private readonly V3 _fringe;
        private readonly float _fringeShare;
        private readonly float _gain;

        public Sky(PixelInputs u)
        {
            _u = u;
            _load = Math.Max(u.Load, u.Alarm * .85f);
            _corona = Step(.1f, 1, u.Alarm);
            var red = Step(.1f, .75f, u.Alarm);
            X = (.10f * MathF.Sin(u.Flow * .11f) * (1 - u.Alarm)) + (.03f * u.Alarm * MathF.Sin(u.Time * .23f));
            Y = u.Alarm < .5f ? float.Lerp(3.3f, .86f, Step(0, .5f, u.Alarm)) : float.Lerp(.86f, .41f, Step(.5f, 1, u.Alarm));
            _bz = Focal / Y;
            _low = mix(mix(u.Tint("curtain", .05f, 1f, .36f), u.Tint("curtain", .10f, 1.05f, .47f), _load), vec3(1.25f, .10f, .17f), red);
            _mid = mix(mix(u.Tint("curtain", .04f, .42f, .52f), u.Tint("heights", .26f, .20f, .62f), u.Heat * .6f), vec3(.95f, .035f, .20f), red);
            _top = mix(mix(u.Tint("heights", .50f, .035f, .22f), u.Tint("heights", 1f, .05f, .13f), u.Heat), vec3(.62f, .025f, .26f), red);
            _rim = mix(u.Tint("curtain", .55f, .85f, .62f), vec3(1.2f, .55f, .42f), red);
            _fringe = u.Tint("heights", 1f, .10f, .42f);
            _fringeShare = (.05f + (.5f * _load * u.Heat)) * 1.2f * (1 - _corona);
            _gain = float.Lerp(.175f, .20f, _load * _load) * float.Lerp(1, .60f, _corona);
            Core = _corona * (.85f + (.15f * MathF.Sin(u.Time * 3.4f)));

            // The map covers what the picture shows of it.
            _isRound = Y < .70f;
            _range = _isRound ? MathF.PI : MathF.Atan2(.55f + Math.Abs(X), Y - .68f) + .01f;
            _columns = (int)((_isRound ? 640 : 360) / Math.Clamp(u.PixelSize, 1, 1.25f));
            _perAngle = _columns / (2 * _range);
            _first = _isRound ? 0 : Math.Max(Y - .69f, 0);
            var last = MathF.Sqrt((.56f * .56f) + (Y * Y)) + .02f;
            if (_isRound)
            {
                last = .80f;
            }

            _perRow = 380 / Math.Clamp(u.PixelSize, 1, 1.6f);
            _rows = (int)((last - _first) * _perRow) + 2;
            _plane = (_rows + 7) / 8 * 8;
            _planes = Take((_columns + (2 * Pad) + 1) * _plane * 3, ref _kept);
            Array.Clear(_planes, 0, (_columns + (2 * Pad) + 1) * _plane * 3);
            for (var k = 0; k < 3; k++)
            {
                Curtain(k);
            }

            if (_isRound)
            {
                Join();
            }

            (_woven, _wovenBefore) = (_wovenBefore, _woven);
            _map = Take((_columns + (2 * Pad) + 1) * _plane * 4, ref _woven);
            Weave(_planes, _map, _columns + (2 * Pad) + 1, _plane);
        }

        public float X { get; }

        public float Y { get; }

        /// <summary>How bright the middle of the corona is.</summary>
        public float Core { get; }

        public static float Step(float from, float to, float x)
        {
            var t = Math.Clamp((x - from) / (to - from), 0, 1);
            return t * t * (3 - (2 * t));
        }

        /// <summary>The light at a place of the sky: x from the middle, y from the horizon.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public V3 Light(V2 q)
        {
            var e = q - vec2(X, Y);
            var r = max(length(e), .02f);
            var column = clamp((atan(e.x, -e.y) + _range) * _perAngle, 0f, _columns) + (Pad - .5f);
            var row = clamp((r - _first) * _perRow, 0f, _rows - 1.01f);
            var c0 = floor(column);
            var r0 = floor(row);
            var light = Look(Vector256.ConvertToInt32Native(((c0 * _plane) + r0).V) * 4, column - c0, row - r0);
            if (Core > 0)
            {
                var glow = exp(r * -5.5f);
                light += ((_low * (.17f * glow)) + (((_rim * .32f) + (_low * .16f)) * (glow * glow * glow))) * Core;
            }

            return light;
        }

        private static float[] Take(int length, ref float[]? kept) =>
            kept is not null && kept.Length >= length ? kept : kept = new float[length * 5 / 4];

        /// <summary>Between two columns and two rows of the map; <see cref="Light"/> has kept the places inside it.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private V3 Look(Vector256<int> at, F right, F up)
        {
            ref var map = ref MemoryMarshal.GetArrayDataReference(_map);
            Vector128<float> One(ref float map, int i)
            {
                ref var here = ref Unsafe.Add(ref map, at.GetElement(i));
                var a = Vector256.LoadUnsafe(ref here); // two rows of a column, each red, green, blue, nothing
                var b = Vector256.LoadUnsafe(ref here, (nuint)(_plane * 4));
                var c = Vector256.MultiplyAddEstimate(b - a, Vector256.Create(right[i]), a);
                return Vector128.MultiplyAddEstimate(c.GetUpper() - c.GetLower(), Vector128.Create(up[i]), c.GetLower());
            }

            var p = Vector256.Create(One(ref map, 0), One(ref map, 4));
            var q = Vector256.Create(One(ref map, 1), One(ref map, 5));
            var s = Vector256.Create(One(ref map, 2), One(ref map, 6));
            var t = Vector256.Create(One(ref map, 3), One(ref map, 7));
            if (!Avx.IsSupported)
            {
                F Part(int k) => new(Vector256.Create(p[k], q[k], s[k], t[k], p[k + 4], q[k + 4], s[k + 4], t[k + 4]));
                return vec3(Part(0), Part(1), Part(2));
            }

            var ps = Avx.UnpackLow(p, s);
            var qt = Avx.UnpackLow(q, t);
            return vec3(
                new F(Avx.UnpackLow(ps, qt)),
                new F(Avx.UnpackHigh(ps, qt)),
                new F(Avx.UnpackLow(Avx.UnpackHigh(p, s), Avx.UnpackHigh(q, t))));
        }

        /// <summary>Puts the three colours of each place of the map side by side, so that a pixel finds them with one load.</summary>
        private static void Weave(float[] planes, float[] map, int columns, int plane)
        {
            for (var c = 0; c < columns; c++)
            {
                var from = planes.AsSpan(c * plane * 3, plane * 3);
                var to = MemoryMarshal.Cast<float, Vector128<float>>(map.AsSpan(c * plane * 4, plane * 4));
                var red = from[..plane];
                var green = from.Slice(plane, plane);
                var blue = from[(2 * plane)..];
                for (var y = 0; y < to.Length; y += 4)
                {
                    var r = Vector128.Create<float>(red.Slice(y, 4));
                    var g = Vector128.Create<float>(green.Slice(y, 4));
                    var b = Vector128.Create<float>(blue.Slice(y, 4));
                    if (Sse.IsSupported)
                    {
                        var (low, high) = (Sse.UnpackLow(r, g), Sse.UnpackHigh(r, g));
                        to[y] = Sse.MoveLowToHigh(low, b);
                        to[y + 1] = Sse.Shuffle(low, b, 0b_01_01_11_10);
                        to[y + 2] = Sse.Shuffle(high, b, 0b_10_10_01_00);
                        to[y + 3] = Sse.Shuffle(high, b, 0b_11_11_11_10);
                    }
                    else
                    {
                        for (var i = 0; i < 4; i++)
                        {
                            to[y + i] = Vector128.Create(r[i], g[i], b[i], 0);
                        }
                    }
                }
            }
        }

        /// <summary>Walks along a curtain and adds up its rays.</summary>
        private void Curtain(int k)
        {
            var load = _load;
            var a = _u.Flow;
            var strength = k switch
            {
                0 => float.Lerp(.85f, 1, load),
                1 => .8f * Step(.10f, .55f, load),
                _ => .62f * Step(.33f, .85f, load),
            };
            if (strength < .005f)
            {
                return;
            }

            var (z0, az) = k switch
            {
                0 => (float.Lerp(float.Lerp(3.1f, 2.25f, MathF.Pow(load, .85f)), 2.05f, _corona), float.Lerp(.34f, 1, load) * float.Lerp(1, .7f, _corona)),
                1 => (float.Lerp(float.Lerp(4.7f, 3.3f, load), 3.7f, _corona), float.Lerp(.5f, 1.15f, load) * float.Lerp(1, .85f, _corona)),
                _ => (float.Lerp(float.Lerp(6.6f, 4.7f, load), 1.1f, _corona), float.Lerp(.6f, 1.5f, load) * float.Lerp(1, .85f, _corona)),
            };
            var curl = float.Lerp(.05f, .25f, load) * (1 + (.25f * k)) * float.Lerp(1, 1.15f, _corona);
            var half = (float.Lerp(.44f, 9, MathF.Pow(_u.Load, 1.7f)) * (1 + (.35f * k))) + (_u.Alarm * 6);
            var reach = Math.Min(float.Lerp(Math.Min((z0 * 1.05f) + .35f, 9), 3.4f, _corona), half * 1.7f);
            var count = k switch { 0 => 384, 1 => 608, _ => 896 };
            if (half < 1)
            {
                count /= 2;
            }

            var step = 2 * reach / count;
            var thick = float.Lerp(.034f, .040f, _corona);
            var length = float.Lerp(.30f, .98f, MathF.Pow(load, 1.15f)) * (1 + (1.5f * _corona));
            var density = k switch { 0 => 1f, 1 => .8f, _ => .62f };
            var amount = strength * step / (thick * 1.7725f * _bz) * _gain;
            var eight = new F(Vector256.Create(0f, 1, 2, 3, 4, 5, 6, 7));
            for (var i = 0; i < count; i += 8)
            {
                var s = ((eight + (i + .5f)) * step) - reach;
                var sd = s + (k * 7.3f);
                Fold(s, sd, a, z0, az, curl, out var x, out var z);
                var dx = (x * Focal) - (z * X);
                var dy = Focal - (z * Y);
                var far = max(sqrt((dx * dx) + (dy * dy)), .05f);
                var angle = atan(dx, -dy);
                var beside = abs(s - (k == 1 ? -.15f : .1f)) / half;
                var envelope = exp(-pow(beside, 2.4f));
                var n1 = noise2(vec2((sd * 1.5f) - (.12f * a), (k * 7) + (.13f * a)));
                var w = (sd + (.16f * sin((sd * 3.1f) + (.2f * a))) + (.05f * sin(sd * 8.3f))) * density;
                var n2 = noise2(vec2((w * 6.5f) + (.25f * a), 31 + (k * 5) + (.33f * a)));
                var n3 = noise2(vec2((w * 21f) - (.3f * a), 77 + (k * 9) + (.7f * a)));
                var patches = mix(.35f, 1f, smoothstep(.18f, .62f, n1)) * mix(1f, smoothstep(.12f, .55f, n1), .75f * load);
                var tall = length * (.35f + (.75f * n1) + (.65f * n2 * n2) + (.25f * n3)) * mix(.5f, 1f, envelope);
                var strand = .12f + (1.25f * n2 * n2) + (.95f * n3 * (.3f + n2));
                var bright = envelope * patches * amount;
                for (var j = 0; j < 8; j++)
                {
                    if (bright[j] > amount * .003f)
                    {
                        Ray(z[j], far[j], angle[j], thick, tall[j], strand[j], n1[j], n2[j], bright[j]);
                    }
                }
            }
        }

        /// <summary>Where the sheet stands, seen from above.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Fold(F s, F sd, float a, float z0, float az, float curl, out F x, out F z)
        {
            var w1 = (sd * 5.1f) + (.55f * a) + (1.4f * sin((sd * 1.3f) - (.17f * a)));
            var w2 = (sd * 11.7f) - (.83f * a) + (1.7f * sin((sd * 2.3f) + (.29f * a)));
            x = s + (curl * ((.60f * sin((sd * 1.7f) - (.21f * a))) + (.72f * cos(w1)) + (.20f * cos(w2))));
            z = z0 + (az * ((.55f * sin((sd * .92f) + ((.23f * a) + .35f))) + (.30f * sin((sd * 2.05f) - ((.31f * a) + .65f)))))
                + (curl * ((.8f * sin(w1)) + (.24f * sin(w2))));
        }

        /// <summary>One ray: its colours by height once, then into the few columns it is wide.</summary>
        private void Ray(float z, float far, float angle, float thick, float tall, float strand, float n1, float n2, float bright)
        {
            // Along a ray the depth is z + bz·h, and the distance from the zenith is far / depth.
            var top = far / (z + (_bz * tall * Ends));
            if (z + (_bz * tall * Ends) <= 0)
            {
                return;
            }

            var under = z - (.05f * _bz);
            var bottom = under > 0 ? far / under : float.MaxValue;
            var from = Math.Max((int)((top - _first) * _perRow), 0) / 8 * 8;
            var to = (int)Math.Min(((bottom - _first) * _perRow) + 1, _rows);
            var width = Math.Max(Math.Max(Focal * thick / far, .0034f * Math.Max(z, .1f) / far) * _perAngle, .75f);
            var column = ((angle + _range) * _perAngle) - .5f;
            var left = Math.Max((int)MathF.Ceiling(column - (2.3f * width)), _isRound ? 1 - Pad : -1);
            var right = Math.Min((int)MathF.Floor(column + (2.3f * width)), _isRound ? _columns + Pad - 1 : _columns);
            if (to <= from || right < left)
            {
                return;
            }

            Span<float> light = stackalloc float[_plane * 3];
            Colour(light, from, to, z, far, tall, strand, n1, n2, bright);
            ref var source = ref MemoryMarshal.GetReference(light);
            for (var c = left; c <= right; c++)
            {
                var d = (c - column) / width;
                var share = Vector256.Create(MathF.Exp(-d * d));
                ref var target = ref _planes[(c + Pad) * _plane * 3];
                for (var part = 0; part < 3; part++)
                {
                    for (var y = from + (part * _plane); y < to + (part * _plane); y += 8)
                    {
                        Vector256.MultiplyAddEstimate(Vector256.LoadUnsafe(ref source, (nuint)y), share, Vector256.LoadUnsafe(ref target, (nuint)y))
                            .StoreUnsafe(ref target, (nuint)y);
                    }
                }
            }
        }

        private void Colour(Span<float> light, int from, int to, float z, float far, float tall, float strand, float n1, float n2, float bright)
        {
            var eight = new F(Vector256.Create(0f, 1, 2, 3, 4, 5, 6, 7));
            var perHeight = far / _bz;
            var ground = z / _bz;
            var perTall = 1 / tall;
            var edge = float.Lerp(.030f, .34f, _corona);
            var rimShare = (.45f + (.75f * _load)) * (.5f + (.8f * n2)) * (1 - (.9f * _corona));
            var fringeShare = _fringeShare * n2;
            var up = eight * (1 / _perRow);
            for (var y = from; y < to; y += 8)
            {
                var r = up + ((y / _perRow) + _first);
                var h = (perHeight / max(r, .004f)) - ground;
                var x = max(h * perTall, -.2f);
                var shape = smoothstep(-.022f, edge, h) * (1f - smoothstep(2.2f, Ends, x)) * (bright / max(r, .05f));
                var thin = mix(1f, strand, smoothstep(-.02f, .22f, h) * .9f) * shape;
                var (low, mid, high) = Fade(x);
                var foot = any(h < .3f) ? exp(max(h, 0f) * -22f) * rimShare * shape : 0f;
                F lip = 0f;
                if (fringeShare > .004f && any(h < .05f))
                {
                    var f = (h + .006f) * (1 / .017f);
                    lip = exp(-(f * f)) * (bright / max(r, .05f)) * fringeShare;
                }

                if (_u.Alarm > .01f)
                {
                    thin *= Surge(h, n1);
                }

                Store(light, y, low * thin, mid * thin, high * thin, foot, lip);
            }
        }

        /// <summary>How the three colours of a ray come and go with its height.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static (F Low, F Mid, F High) Fade(F x)
        {
            var t = exp(x * -.52f);
            var t2 = t * t;
            var t4 = t2 * t2;
            return (t4 * t2, t4 * t * x * 1.8f, t4 * sqrt(t) * x * x * 3.2f);
        }

        /// <summary>An alarm's pulses, which run down the rays.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private F Surge(F h, float n1)
        {
            var surge = (fract((_u.Time * .55f) - (h * .35f) + (n1 * .7f)) - .4f) * 5f;
            return 1f + (_u.Alarm * ((1.1f * exp(-(surge * surge))) - .25f));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void Store(Span<float> light, int y, F low, F mid, F high, F foot, F lip)
        {
            mad(_low.x, low, mad(_mid.x, mid, mad(_top.x, high, mad(_rim.x, foot, _fringe.x * lip)))).V.CopyTo(light[y..]);
            mad(_low.y, low, mad(_mid.y, mid, mad(_top.y, high, mad(_rim.y, foot, _fringe.y * lip)))).V.CopyTo(light[(y + _plane)..]);
            mad(_low.z, low, mad(_mid.z, mid, mad(_top.z, high, mad(_rim.z, foot, _fringe.z * lip)))).V.CopyTo(light[(y + (2 * _plane))..]);
        }

        /// <summary>A full turn: what spilled over one end of the map belongs to the other.</summary>
        private void Join()
        {
            var size = _plane * 3;
            for (var c = 0; c < Pad; c++)
            {
                Add(c, c + _columns);
                Add(Pad + _columns + c, Pad + c);
            }

            _planes.AsSpan(Pad * size, size).CopyTo(_planes.AsSpan((Pad + _columns) * size, size));
            _planes.AsSpan((Pad + _columns - 1) * size, size).CopyTo(_planes.AsSpan((Pad - 1) * size, size));

            void Add(int source, int target)
            {
                var s = _planes.AsSpan(source * size, size);
                var t = _planes.AsSpan(target * size, size);
                for (var i = 0; i < size; i += 8)
                {
                    (Vector256.Create<float>(s.Slice(i, 8)) + Vector256.Create<float>(t.Slice(i, 8))).CopyTo(t[i..]);
                }
            }
        }
    }

    private sealed class Frame : IPixelFrame
    {
        private const float Horizon = -.17f;

        private readonly PixelInputs _u;
        private readonly Sky _sky;
        private readonly float _power;
        private readonly float _snow;
        private readonly float _ripple;
        private readonly float _glow;
        private readonly float _glowHigh;
        private readonly float _glowWide;
        private readonly V3 _tint;
        private readonly V3 _up;
        private readonly V3 _down;
        private readonly V3 _rock;
        private readonly V3 _water;
        private readonly FaintStars _faint;

        public Frame(PixelInputs u)
        {
            _u = u;
            _sky = new Sky(u);
            _faint = FaintStars.For(u.PixelSize);
            _power = Math.Max(u.Load, u.Alarm * .85f);
            _glow = .016f + (.020f * _power);
            _glowHigh = -float.Lerp(14, 5, _power);
            _glowWide = -float.Lerp(9, 1.5f, _power);
            _snow = .018f + (.075f * _power);
            _ripple = .10f + (.50f * u.Pump) + (.25f * _power);
            var red = Sky.Step(.08f, .8f, u.Alarm);
            _tint = mix(u.Tint("curtain", .07f, .50f, .30f), vec3(.60f, .07f, .13f), red);
            _up = mix(u.Tint("night", .0016f, .0034f, .0085f), vec3(.008f, .002f, .006f), red);
            _down = mix(u.Tint("night", .004f, .013f, .017f), vec3(.020f, .004f, .009f), red);
            _rock = u.Tint("night", .0012f, .0022f, .0035f);
            _water = u.Tint("night", .0007f, .0016f, .0030f);
        }

        public V3 Shade(V2 at)
        {
            var p = (at - 240f) * (1 / 480f);
            var y = p.y - Horizon;
            var away = abs(y);
            var sky = Backdrop(p.x, away);
            var ridge = any(away < .13f) ? Ridge(p.x) : 0f;
            var isSky = y > 0f;
            V3 c;
            if (all(isSky))
            {
                c = Above(p, y, sky, ridge);
            }
            else if (any(isSky))
            {
                c = iif(isSky, Above(p, y, sky, ridge), Below(p, -y, sky, ridge));
            }
            else
            {
                c = Below(p, -y, sky, ridge);
            }

            return Film(c * Corners(p));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static F Corners(V2 p) => 1f - (.30f * smoothstep(.42f, .76f, length(p)));

        /// <summary>The night sky with the glow of the curtains in the air.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private V3 Backdrop(F x, F away)
        {
            var glow = exp((away * away * _glowHigh) + (x * x * _glowWide)) * _glow;
            var high = smoothstep(0f, .45f, away);
            return vec3(
                mix(_down.x, _up.x, high) + (_tint.x * glow),
                mix(_down.y, _up.y, high) + (_tint.y * glow),
                mix(_down.z, _up.z, high) + (_tint.z * glow));
        }

        private static V3 Film(V3 c)
        {
            c = clamp((c * ((c * 2.51f) + .03f)) / ((c * ((c * 2.43f) + .59f)) + .14f), 0f, 1f);
            return Encode(c, (pow(c, 1 / 2.4f) * 1.055f) - .055f);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static V3 Encode(V3 c, V3 high) =>
            vec3(iif(c.x < .0031308f, c.x * 12.92f, high.x), iif(c.y < .0031308f, c.y * 12.92f, high.y), iif(c.z < .0031308f, c.z * 12.92f, high.z));

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static F Ridge(F x) =>
            .020f + (.030f * (.5f - (.5f * cos((x * 4.9f) - .22f)))) + (.042f * (noise2(vec2((x * 5.3f) + 4.1f, 1.7f)) - .4f))
            + (.016f * (noise2(vec2((x * 17f) + 9f, 5.1f)) - .5f)) + (.006f * (noise2(vec2(x * 52f, 8.3f)) - .5f));

        [MethodImpl(MethodImplOptions.NoInlining)]
        private V3 Above(V2 p, F y, V3 sky, F ridge)
        {
            if (all(y > ridge + .001f))
            {
                return Open(p, y, sky);
            }

            var c = any(y > ridge - .004f) ? Open(p, y, sky) : sky;
            var land = 1f - smoothstep(-.004f, .001f, y - ridge);
            return any(land > 0f) ? mix(c, Hills(p.x, y, ridge), land) : c;
        }

        /// <summary>The sky over the hills: light only adds, and drowns the stars behind it.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private V3 Open(V2 p, F y, V3 sky)
        {
            var light = _sky.Light(vec2(p.x, y));
            var stars = Stars(p);
            var dim = smoothstep(0f, .18f, y) / (1f + (2.7f * light.x) + (5.4f * light.y) + (.9f * light.z));
            return vec3(sky.x + light.x + (stars.x * dim), sky.y + light.y + (stars.y * dim), sky.z + light.z + (stars.z * dim));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private V3 Hills(F x, F y, F ridge)
        {
            var u = saturate((ridge - y) / max(ridge, .01f));
            var n = (noise2(vec2((x * 46f) + (y * 95f), y * 42f)) * .65f) + (noise2(vec2((x * 120f) - (y * 160f), y * 110f)) * .35f);
            var snow = smoothstep(.22f, .80f, n + (.30f * (1f - u)) - .12f);
            return _rock + (_tint * (_snow * (.10f + (.75f * snow)) * (1f - (.65f * u)))) + (_down * (.8f * u * u));
        }

        /// <summary>The bright stars twinkle; the many faint ones stand still and are worked out once for each inner size.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private V3 Stars(V2 p)
        {
            var bright = FaintStars.Layer(vec2((p.x * .83f) - (p.y * .56f), (p.x * .56f) + (p.y * .83f)) + 3f, 17, .42f, 1.5f, _u.PixelSize, _u.Time, .25f);
            var column = ((p.x[0] + .5f) * _faint.Side) - .5f;
            var row = ((p.y[0] + .5f) * _faint.Side) - .5f;
            var (x, y) = ((int)MathF.Round(column), (int)MathF.Round(row));
            if (x < 0 || y < 0 || x % 8 != 0 || x >= _faint.Side || y >= _faint.Side || MathF.Abs(column - x) + MathF.Abs(row - y) > .1f)
            {
                return bright + FaintStars.At(p, _u.PixelSize); // a picture that isn't square, or whose pixels lie elsewhere
            }

            var stars = _faint.Light.AsSpan(_faint.Place(x, y), 24);
            return bright + vec3(new F(Vector256.Create<float>(stars)), new F(Vector256.Create<float>(stars[8..])), new F(Vector256.Create<float>(stars[16..])));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private V3 Below(V2 p, F depth, V3 sky, F ridge)
        {
            var w = max(depth, .001f);
            var near = 1f / (w + .045f);
            var uv = vec2(p.x * near * .9f, near * 1.25f);
            var a = _u.Flow * .5f;
            var n1 = noise2(vec2((uv.x * 1.6f) + (a * .4f), (uv.y * 2.3f) + a));
            var n2 = noise2(vec2((uv.x * 4.1f) - (a * .7f), (uv.y * 5.6f) + (a * 1.6f)));
            var ripple = (((n1 - .5f) * .75f) + ((n2 - .5f) * .6f / (1f + (near * near * .02f)))) * _ripple;
            var qx = p.x + (ripple * .016f);
            var qy = (w * 1.12f) + (ripple * (.016f + (.13f * w)));
            var spread = (.010f + (.075f * w)) * (.5f + _ripple);
            var light = (_sky.Light(vec2(qx, max(qy - spread, .002f))) + _sky.Light(vec2(qx + (ripple * .008f), qy + spread))) * .5f;
            var mirrored = ridge * .95f;
            var open = smoothstep(-.008f, .008f, qy - mirrored);
            var share = .10f + (.62f * exp(w * -5.5f));
            var c = _water + (((sky * (.7f * mix(.35f, 1f, open))) + (light * open * (.9f + (.8f * (n2 - .5f) * _ripple)))) * share);
            return c * (.45f + (.55f * smoothstep(0f, .006f, w)));
        }
    }

    /// <summary>The stars that stand still, for a square picture of one inner size: eight reds, eight greens, eight blues by turns.</summary>
    private sealed class FaintStars
    {
        private static FaintStars? _last;

        private readonly float _pixel;

        private FaintStars(float pixel)
        {
            _pixel = pixel;
            Side = (int)MathF.Round(PixelInputs.Res / pixel);
            Light = new float[((Side + 7) / 8 * 24) * Side];
            var eight = new F(Vector256.Create(0f, 1, 2, 3, 4, 5, 6, 7));
            for (var y = 0; y < Side; y++)
            {
                for (var x = 0; x < Side; x += 8)
                {
                    var c = At(vec2((eight + (x + .5f)) / Side, (y + .5f) / Side) - .5f, pixel);
                    var at = Place(x, y);
                    c.x.V.CopyTo(Light, at);
                    c.y.V.CopyTo(Light, at + 8);
                    c.z.V.CopyTo(Light, at + 16);
                }
            }
        }

        public int Side { get; }

        public float[] Light { get; }

        public static FaintStars For(float pixel)
        {
            var last = _last;
            return last is not null && last._pixel == pixel ? last : _last = new FaintStars(pixel);
        }

        public int Place(int x, int y) => ((y * ((Side + 7) / 8)) + (x / 8)) * 24;

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static V3 At(V2 p, float pixel)
        {
            var cloud = (noise2((p * 3.1f) + 7f) * .6f) + (noise2((p * 7.3f) + 2f) * .4f);
            var band = .10f + (.90f * smoothstep(.30f, .75f, cloud + .18f - (.5f * abs((p.y * .8f) - (p.x * .55f) - .12f))));
            var turned = vec2((p.x * .83f) - (p.y * .56f), (p.x * .56f) + (p.y * .83f));
            return (Layer(turned + 9f, 47, .40f * band, .95f, pixel, 0, 0) * .55f) + (Layer(p + 5f, 83, .55f * band, .8f, pixel, 0, 0) * .16f);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static V3 Layer(V2 p, float cells, F share, float size, float pixel, float time, float twinkle)
        {
            var g = p * cells;
            var i = floor(g);
            var isStar = hash21(i + 19.3f) >= 1f - share;
            if (!any(isStar))
            {
                return vec3(0f);
            }

            return iif(isStar, Star(g, i, cells, size, pixel, time, twinkle), vec3(0f));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static V3 Star(V2 g, V2 i, float cells, float size, float pixel, float time, float twinkle)
        {
            var h = hash22(i + 3.7f);
            var b = hash21(i + 71.1f);
            b *= b;
            b *= b;
            b = .04f + (.96f * b * b);
            var d = (.18f + (.64f * h.x) - fract(g.x), .18f + (.64f * h.y) - fract(g.y));
            var d2 = ((d.Item1 * d.Item1) + (d.Item2 * d.Item2)) * (480 / cells * (480 / cells));

            // At a small inner size a star is wider and dimmer, not flickering.
            var narrow = size * (.6f + (.9f * b));
            var wide = max(narrow, .55f * pixel * pixel);
            var light = b * (1f + (twinkle * sin((time * (1f + (2f * h.x))) + (h.y * 40f)))) * exp(-d2 / wide) * (narrow / wide);
            var warm = h.y * h.y;
            return vec3(mix(.62f, 1f, warm), mix(.78f, .80f, warm), mix(1f, .60f, warm)) * light;
        }
    }
}
