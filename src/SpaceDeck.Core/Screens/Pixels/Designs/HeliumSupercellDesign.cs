using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using SpaceDeck.Core.Screens.Art;
using static SpaceDeck.Core.Screens.Pixels.Glsl;

namespace SpaceDeck.Core.Screens.Pixels.Designs;

/// <summary>
/// A storm photographed at night over a dark plain: a small moonlit cloud tower climbs to an anvil that fills the frame, lit
/// from within by lightning. Warning: greenish storm light and a lowered wall cloud; critical: ground bolts and a funnel.
/// </summary>
internal sealed class HeliumSupercellDesign : IPixelDesign
{
    public string Id => "helium-supercell";

    public string Name => "Helium Supercell";

    public string Group => "Helium";

    public int Order => 123;

    public IReadOnlyList<ArtColour> Colours { get; } =
    [
        new("cloud", "Cloud", "#C3CDE3"),
        new("light", "Lightning", "#9CC8FF"),
        new("night", "Night", "#1C2A44"),
    ];

    public IPixelFrame Begin(PixelInputs u) => new Frame(u);

    private sealed class Frame : IPixelFrame
    {
        private const float Horizon = -.345f;
        private const int Turrets = 8;

        // Towards the moon, and the same turned into the noise's own directions (which hides its lattice).
        private const float Lx = -.74339f, Ly = .56257f, Lz = .36165f;
        private const float TLx = (.36f * Lx) - (.80f * Ly) + (.48f * Lz);
        private const float TLy = (.48f * Lx) + (.60f * Ly) + (.64f * Lz);
        private const float TLz = (-.80f * Lx) + (.60f * Lz);

        // Middle x y, half width, half height, depth; in widths and heights of the storm.
        private static readonly float[] _turrets =
        [
            .00f, .28f, .52f, .36f, .0f,
            .01f, .64f, .45f, .38f, .05f,
            .06f, .84f, .32f, .18f, .02f,
            -.36f, .43f, .32f, .28f, .05f,
            .42f, .52f, .33f, .30f, -.06f,
            -.66f, .14f, .40f, .17f, .02f,
            .70f, .15f, .44f, .17f, -.05f,
            .08f, .15f, .62f, .21f, .08f,
        ];

        private readonly PixelInputs _u;
        private readonly float _g, _w, _h, _base, _anvil, _warn, _crit, _flow;
        private readonly float _amp, _perAmp, _k, _slice, _wall;
        private readonly float[] _tx = new float[Turrets], _ty = new float[Turrets], _tz = new float[Turrets], _tr = new float[Turrets];
        private readonly float[] _perR2 = new float[Turrets], _perH2 = new float[Turrets], _deep = new float[Turrets], _deepAmp = new float[Turrets], _reach = new float[Turrets];
        private readonly V3 _moon, _dark, _skyLow, _skyHigh, _bolt, _star, _strike, _splash, _mist, _plain, _hot, _flashSky;
        private readonly float _f0, _f1, _f2;
        private readonly (float X, float Y) _l0, _l1, _l2;
        private readonly float _starSharp, _starLight, _starFrom;
        private readonly float _s0, _s1, _seed0, _seed1, _e0, _e1, _thin;
        private readonly float _anvilTop, _anvilShare;

        // The cloud, marched once a frame on a grid: red, green, blue and what shines through, row by row.
        private const int Parts = 4;
        private const int Edge = 2; // empty points around it
        private const int Room = 16; // beside each row, for reading two times eight

        [ThreadStatic]
        private static float[]?[]? _grids;

        [ThreadStatic]
        private static int _turn;

        private readonly float[] _grid;
        private readonly int _columns, _rows, _stride;
        private readonly float _left, _bottom, _pitch;
        private readonly bool _isDense;

        public Frame(PixelInputs u)
        {
            _u = u;
            _flow = u.Flow;
            _g = MathF.Pow(u.Load, .85f);
            _warn = Smooth(.08f, .5f, u.Alarm);
            _crit = Smooth(.55f, 1f, u.Alarm);
            _w = float.Lerp(.115f, .50f, _g);
            _h = float.Lerp(.155f, .575f, _g);
            _base = float.Lerp(-.20f, -.165f, _g);
            _anvil = Smooth(.36f, .95f, u.Load);
            _anvilTop = _base + (_h * .95f);
            _anvilShare = .95f * Smooth(0f, .45f, _anvil);
            _amp = float.Lerp(.030f, .062f, _g);
            _perAmp = 1 / _amp;
            _k = float.Lerp(34f, 14.5f, MathF.Pow(_g, .7f));
            _slice = _amp * .56f;
            _wall = Math.Max(_warn, .45f * Smooth(.7f, 1f, u.Load)) * .06f;
            for (var i = 0; i < Turrets; i++)
            {
                var r = (_turrets[(i * 5) + 2] + (i == 2 ? .24f * _anvil : 0f)) * _w;
                var y = _turrets[(i * 5) + 3] * _h;
                (_tx[i], _ty[i], _tz[i]) = (_turrets[i * 5] * _w, _turrets[(i * 5) + 1] * _h, _turrets[(i * 5) + 4] * _w);
                (_tr[i], _perR2[i], _perH2[i]) = (r, 1 / (r * r), 1 / (y * y));
                _deep[i] = Math.Min(r, y) * .5f;
                _deepAmp[i] = _deep[i] * _perAmp;
                _reach[i] = _amp * 1.9f / Math.Min(r, y);
            }

            var dim = float.Lerp(1f, .74f, _g * _g);
            _moon = mix(u.Tint("cloud", .60f, .70f, .90f), new V3(.27f, .43f, .36f), _warn * .9f) * dim;
            _dark = mix(u.Tint("night", .0085f, .0125f, .022f), new V3(.006f, .019f, .014f), _warn);
            _skyLow = mix(u.Tint("night", .010f, .017f, .031f), new V3(.022f, .050f, .036f), _warn);
            _skyHigh = mix(u.Tint("night", .0016f, .0026f, .0062f), new V3(.003f, .0085f, .0085f), _warn);
            _plain = u.Tint("night", .0006f, .0009f, .0013f);
            var warm = mix(u.Tint("light", .42f, .72f, 1.25f), u.Tint("light", 1.05f, .82f, .66f), u.Heat * .45f);
            _bolt = mix(warm, new V3(.55f, 1.05f, .85f), _warn * .6f);
            _hot = u.Tint("light", .9f, .95f, 1f);
            _strike = u.Tint("light", .80f, .90f, 1.15f);
            _splash = u.Tint("light", .35f, .5f, .75f);
            _mist = u.Tint("light", .3f, .45f, .7f);
            _star = u.Tint("cloud", .75f, .85f, 1f);

            var rare = float.Lerp(.82f, .12f, u.Load) * (1 - (.6f * u.Alarm));
            var power = float.Lerp(.7f, 1.5f, _g);
            var glow = Smooth(.55f, 1f, u.Load) * (.24f + (.08f * MathF.Sin(_flow * 2.1f)) + (.05f * MathF.Sin(_flow * 5.3f)));
            _f0 = (Pulse(_flow * .61f, 1f, rare) * power) + glow;
            _f1 = (Pulse((_flow * .47f) + .3f, 5f, rare) * power) + (glow * .6f);
            _f2 = (Pulse((_flow * .53f) + .6f, 9f, rare) * power) + (glow * .8f);
            _l0 = (.07f * _w, _base + (.50f * _h));
            _l1 = (-.42f * _w, _base + (.22f * _h));
            _l2 = (.50f * _w, _base + (.24f * _h));
            _flashSky = _bolt * ((_f0 + (_f1 * .5f) + (_f2 * .5f)) * .030f * _g);

            var size = Math.Max(u.PixelSize, 1f);
            _starSharp = Math.Max(190f / (size * size), 45f);
            _starLight = .55f / (size * size) * (1 - (.8f * _warn));
            _starFrom = float.Lerp(.03f, .30f, _g);
            _thin = MathF.Sqrt(size);

            var (t0, t1) = (u.Time * .55f, (u.Time * .43f) + .45f);
            var (i0, i1) = (MathF.Floor(t0), MathF.Floor(t1));
            var (q0, q1) = (t0 - i0, t1 - i1);
            _s0 = _crit * (MathF.Exp(q0 * -5) + (.8f * MathF.Exp(Math.Abs(q0 - .22f) * -22)) + (.12f * (1 - q0)));
            _s1 = _crit * (MathF.Exp(q1 * -5) + (.7f * MathF.Exp(Math.Abs(q1 - .3f) * -22)) + (.10f * (1 - q1)));
            _e0 = .20f + (.12f * (Hash(i0 * 3.1f) - .5f));
            _e1 = -.30f + (.10f * (Hash(i1 * 5.3f) - .5f));
            (_seed0, _seed1) = (i0 * 7, (i1 * 7) + 3);

            // The grid reaches as far as the cloud, finer for a small one.
            var (left, right, high) = (0f, 0f, 0f);
            for (var i = 0; i < Turrets; i++)
            {
                var far = MathF.Sqrt(1 + _reach[i]);
                left = Math.Min(left, _tx[i] - (_tr[i] * far));
                right = Math.Max(right, _tx[i] + (_tr[i] * far) + .02f);
                high = Math.Max(high, _ty[i] + (far / MathF.Sqrt(_perH2[i])));
            }

            _pitch = Math.Max(float.Lerp(1.8f, 4f, _g), u.PixelSize) / PixelInputs.Res;
            _isDense = 7 * u.PixelSize / PixelInputs.Res > 4 * _pitch;
            (left, right) = (Math.Max(left, -.70f), Math.Min(right, .70f));
            _bottom = _base - _wall - .035f - (Edge * _pitch);
            _left = left - (Edge * _pitch);
            _columns = (((int)((right - left) / _pitch) + 8) / 8 * 8) + (2 * Edge);
            _rows = (int)((high + _wall + .035f) / _pitch) + 1 + (2 * Edge);
            _stride = _columns + Room;
            var room = _rows * _stride * Parts;
            _grids ??= new float[2][];
            _turn ^= 1;
            _grid = _grids[_turn] is { } grid && grid.Length >= room ? grid : _grids[_turn] = new float[room];
            FillGrid();
        }

        public V3 Shade(V2 at)
        {
            var p = (at / PixelInputs.Res) - .5f;
            var up = p.y - Horizon;
            F struck = 0f;
            if (_crit > 0)
            {
                struck = (exp(abs(p.x - _e0) * -7f) * _s0) + (exp(abs(p.x - _e1) * -7f) * _s1);
            }

            V3 c;
            if (all(up < -.012f))
            {
                return Film(Plain(vec3(0f), p, struck), p);
            }

            var (light, through) = Cloud(p);
            if (all((through < .004f) & (up > .012f)))
            {
                return Film(light, p);
            }

            c = Sky(p, max(up, 0f));
            if (any(p.y < _base + .05f))
            {
                c = Below(c, p, up, struck);
            }

            if (_anvil > 0 && any((p.y > _base + (_h * .40f)) & (p.y < _anvilTop + .06f)))
            {
                c = Anvil(c, p);
            }

            c = light + (c * through);
            if (any(up < .01f))
            {
                c = Plain(c, p, struck);
            }

            return Film(c, p);
        }

        private static float Smooth(float from, float to, float x)
        {
            var t = Math.Clamp((x - from) / (to - from), 0f, 1f);
            return t * t * (3 - (2 * t));
        }

        private static float Hash(float p)
        {
            p *= .1031f;
            p -= MathF.Floor(p);
            p *= p + 33.33f;
            p *= p + p;
            return p - MathF.Floor(p);
        }

        /// <summary>A flash and its return stroke, dying away; not in every turn.</summary>
        private static float Pulse(float t, float seed, float rare)
        {
            var i = MathF.Floor(t);
            var f = t - i;
            var h = Hash((i * 7.31f) + seed);
            if (h < rare)
            {
                return 0;
            }

            var first = MathF.Exp(f * -5) * Smooth(0f, .04f, f);
            var second = f > .3f ? MathF.Exp((f - .3f) * -4.5f) * Smooth(.3f, .36f, f) : 0;
            return ((first * 1.3f) + (second * 1.6f)) * (.5f + (.6f * ((h * 17) % 1)));
        }

        private static V3 Film(V3 c, V2 p)
        {
            c *= (1f - (.35f * smoothstep(.40f, .75f, length(p)))) * 1.35f;
            c = c * ((c * 2.51f) + .03f) / ((c * ((c * 2.43f) + .59f)) + .14f);
            return pow(clamp(c, 0f, 1f), 1 / 2.2f);
        }

        private static F Puff(F n)
        {
            n = (n * 2f) - 1f;
            return sqrt((n * n) + .03f);
        }

        private static F Ball(F x2)
        {
            var t = max(1f - (x2 * .54f), 0f);
            t *= t;
            return t * t * t;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private V3 Sky(V2 p, F up)
        {
            var c = mix(_skyHigh, _skyLow, exp(up * -5.5f));
            var m = p - vec2(-.62f, .42f);
            c += _moon * (.013f * exp(dot(m, m) * -3.2f));
            var l = p - vec2(_l0.X, _l0.Y);
            c += _flashSky * exp(dot(l, l) * -7f);

            var cell = p * 62f;
            var i = floor(cell);
            var mag = smoothstep(.90f, 1f, hash21(i + 9f));
            if (any(mag > 0f))
            {
                var h = hash22(i);
                var d = cell - i - .5f - ((h - .5f) * .7f);
                var light = mag * mag * exp(dot(d, d) * -_starSharp) * smoothstep(_starFrom, .42f, up) * _starLight;
                c += _star * (light * (.8f + (.2f * sin((_u.Time * (1f + (h.x * 2f))) + (h.y * 40f)))));
            }

            return c;
        }

        /// <summary>Bolts, rain, mist and funnel: what is between the cloud and the plain.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private V3 Below(V3 c, V2 p, F up, F struck)
        {
            var below = max(_base + .03f - p.y, 0f);
            var rx = p.x - ((p.y - _base) * (.10f + (.22f * _u.Pump)));
            var side = (rx - (.10f * _w)) * (1 / (_w * .62f));
            var env = exp(side * side * -1.6f) * smoothstep(0f, .06f, below);
            var shaft = noise2(vec2((rx * 13f) + (_flow * .10f), (_flow * .07f) + 3f));
            var fine = noise2(vec2(rx * 95f, (p.y * 5f) + (_flow * 1.6f)));
            var d = env * float.Lerp(.10f, 1.5f, _g) * (.25f + (1.1f * shaft * shaft)) * (.86f + (.28f * fine));
            d *= mix(smoothstep(0f, .12f, up), 1f, _g);
            var r = (_skyLow * .42f) + (_moon * (.012f * smoothstep(.3f, -.4f, p.x))) + (_splash * (struck * .13f));
            var lit = (_f0 * .05f) + (_f1 * .07f * exp(abs(rx - _l1.X) * -6f)) + (_f2 * .07f * exp(abs(rx - _l2.X) * -6f));
            r += _bolt * (lit * exp(below * -7f));
            c = mix(c, r, 1f - exp(d * -1.6f));
            if (_crit > 0)
            {
                c += Bolts(p);
            }

            c += ((_skyLow * .35f) + (_mist * (struck * .12f))) * exp(abs(up) * -45f);
            return _crit > 0 ? Funnel(c, p, struck) : c;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private V3 Bolts(V2 p)
        {
            var from = _base + .03f;
            var (y0, y1) = (Horizon - .006f, Horizon - .004f);
            var b0 = Bolt(p, _e0 - .05f, from, _e0, y0, _seed0, .0021f * _thin, true);
            var b1 = Bolt(p, _e1 + .05f, from, _e1, y1, _seed1, .0018f * _thin, true);
            var k0 = Bolt(p, _e0 - .0205f, from + ((y0 - from) * .35f), _e0 + .075f, y0 + .075f, _seed0 + 4, .0013f * _thin, false);
            var fork = iif(p.y >= y0 + .075f, k0.x * .8f, 0f);
            var light = (((b0.x * 3f) + (b0.y * .30f) + fork) * _s0) + (((b1.x * 3f) + (b1.y * .26f)) * _s1);
            return _strike * iif(p.y < _base + .05f, light, 0f);
        }

        private V2 Bolt(V2 p, float ax, float ay, float bx, float by, float seed, float width, bool glows)
        {
            var tall = ay - by;
            var u = (ay - p.y) * (1 / tall);
            var v = saturate(u);
            var line = mix(ax, bx, v);
            var wide = Zig(v, 5f, seed) * (.225f * tall);
            var dy = (u - v) * tall;
            var dx = p.x - line - wide - (((Zig(v, 13f, seed + 9) * .102f) + (Zig(v, 33f, seed + 31) * .042f)) * tall);
            var d2 = (dx * dx * .64f) + (dy * dy);
            var core = width * width / (d2 + (width * width * .6f));
            if (!glows)
            {
                return vec2(core, 0f);
            }

            var e = p.x - line - wide;
            return vec2(core, (exp(sqrt(d2) * -60f) * .8f) + (.45f * exp(sqrt((e * e) + (dy * dy)) * -13f)));
        }

        private static F Zig(F u, float steps, float seed)
        {
            var x = u * steps;
            var i = floor(x);
            return mix(hash11((i * 3.7f) + seed), hash11((i * 3.7f) + 3.7f + seed), x - i) - .5f;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private V3 Funnel(V3 c, V2 p, F struck)
        {
            var v = (_base + .01f - p.y) * (1 / ((_base + .01f - Horizon) * _crit));
            var x = p.x + .055f - (.022f * sin((v * 3.2f) + (_u.Time * .35f))) - (.018f * v);
            var across = x / mix(.115f, .013f, pow(saturate(v), .45f));
            var isOn = (v > -.2f) & (v < 1.05f) & (abs(across) < 1.4f);
            if (any(isOn))
            {
                var tw = noise2(vec2((across * 1.3f) - (_u.Time * 2.2f), (v * 7f) + (across * 1.2f)));
                var a = smoothstep(1.15f, .55f, abs(across) + ((tw - .5f) * .35f)) * smoothstep(1.04f, .9f, v);
                var nx = clamp(across, -1f, 1f);
                var back = (_s0 * smoothstep(-.1f, 1f, nx)) + (_s1 * smoothstep(.1f, -1f, nx));
                var f = (_dark * (.15f + (.35f * tw))) + (_moon * (.05f * smoothstep(.1f, -1f, nx) * (.5f + tw))) + (_splash * (back * .21f));
                c = mix(c, f, iif(isOn, a * .98f, 0f));
            }

            var q = (p - vec2(-.035f, Horizon + .004f)) * vec2(1 / .075f, 1 / .030f);
            var away = length(q);
            if (any(away < 1.4f))
            {
                var n = noise2((p * vec2(30f, 40f)) + vec2(_u.Time * 1.5f, -_u.Time));
                var dust = (1f - smoothstep(.2f, 1f, away + (.8f * (n - .5f)))) * (Smooth(.7f, 1f, _crit) * .85f);
                c = mix(c, (_skyLow * .5f) + (_splash * (struck * .06f)), dust);
            }

            return c;
        }

        /// <summary>Ice blown out from the top, fibrous and smooth.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private V3 Anvil(V3 c, V2 p)
        {
            var x = p.x - .02f;
            var ax = abs(x);
            var y = p.y - _anvilTop;
            var u = ax * iif(x < 0f, 1 / float.Lerp(.14f, .66f, _anvil), 1 / float.Lerp(.14f, .95f, _anvil));
            var thick = _h * (.15f + (.42f * exp(ax * (-1 / (_w * .75f))))) * smoothstep(1.1f, .25f, u);
            var hi = (.030f * _anvil * u) - y;
            if (all((hi < -.02f) | (y + thick < -.075f) | (u > 1.4f)))
            {
                return c;
            }

            var sx = sqrt(ax + .01f) * 2f;
            var blow = iif(x < 0f, -1f, 1f) * _flow;
            var fib = noise2(vec2((x * 4f) - (.05f * blow), (y * (9f + (16f * exp(ax * -3f)))) + (sx * 1.4f) + (_flow * .02f)));
            var lump = (fib * .68f) + (.32f * noise2(vec2((x * 8f) - (.09f * blow), (y * 54f) + (sx * 5f))));
            hi += .030f * (fib - .5f);
            var lo = y + thick + ((lump - .5f) * .10f);
            var den = smoothstep(-.004f, .040f, hi) * smoothstep(-.02f, .085f, lo) * smoothstep(1.08f, .5f, u + ((lump - .5f) * .6f));
            var lit = smoothstep(.11f, 0f, hi) * (.35f + (.65f * smoothstep(.45f, -.45f, p.x)));
            return mix(c, AnvilLight(p, lump, lit), den * _anvilShare);
        }

        private V3 AnvilLight(V2 p, F lump, F lit)
        {
            var (a, b, d) = (p - vec2(_l0.X, _l0.Y + (.12f * _h)), p - vec2(_l1.X, _l1.Y), p - vec2(_l2.X, _l2.Y));
            var flash = (_f0 * .42f * exp(dot(a, a) * -16f)) + (_f1 * .16f * exp(dot(b, b) * -12f)) + (_f2 * .16f * exp(dot(d, d) * -12f));
            return (_dark * (.5f + (.8f * lump))) + (_moon * ((.020f + (.46f * lit)) * (.35f + (1.1f * lump)))) + (_bolt * (flash * (.3f + (1.2f * lump))));
        }

        private void FillGrid()
        {
            var lanes = Vector256.Create(0f, 1, 2, 3, 4, 5, 6, 7);
            for (var row = 0; row < _rows; row++)
            {
                var line = _grid.AsSpan(row * _stride * Parts, _stride * Parts);
                line[..(3 * _stride)].Clear();
                line[(3 * _stride)..].Fill(1f);
                if (row < Edge || row >= _rows - Edge)
                {
                    continue;
                }

                F y = _bottom + (row * _pitch);
                for (var x = Edge; x < _columns - Edge; x += 8)
                {
                    F struck = 0f;
                    var p = vec2(new F((lanes * _pitch) + Vector256.Create(_left + (x * _pitch))), y);
                    if (_crit > 0)
                    {
                        struck = (exp(abs(p.x - _e0) * -7f) * _s0) + (exp(abs(p.x - _e1) * -7f) * _s1);
                    }

                    if (Tower(p, struck, out var light, out var through))
                    {
                        light.x.V.CopyTo(line[x..]);
                        light.y.V.CopyTo(line[(_stride + x)..]);
                        light.z.V.CopyTo(line[((2 * _stride) + x)..]);
                        through.V.CopyTo(line[((3 * _stride) + x)..]);
                    }
                }
            }
        }

        /// <summary>The cloud from the grid (Catmull-Rom), with the finest crumbs of its edges worked out for each pixel.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private (V3 Light, F Through) Cloud(V2 p)
        {
            var gy = (p.y[0] - _bottom) * (1 / _pitch);
            var gx = clamp((p.x - _left) * (1 / _pitch), 1f, _columns - 2.01f);
            if (gy < 1 || gy >= _rows - 2 || all((gx <= 1f) | (gx >= _columns - 2.01f)))
            {
                return (vec3(0f), 1f);
            }

            var row = (int)gy;
            var ty = gy - row;
            var whole = floor(gx);
            var tx = gx - whole;
            var column = (int)whole[0] - 1;
            var index = Vector256.ConvertToInt32Native((whole - (column + 1f)).V);
            var (x0, x1, x2, x3) = Weights(tx);
            var y0 = ((((-.5f * ty) + 1) * ty) - .5f) * ty;
            var y1 = (((1.5f * ty) - 2.5f) * ty * ty) + 1;
            var y2 = ((((-1.5f * ty) + 2) * ty) + .5f) * ty;
            var y3 = ((.5f * ty) - .5f) * ty * ty;
            ref var from = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(_grid), ((row - 1) * _stride * Parts) + column);
            var through = saturate(Part(ref Unsafe.Add(ref from, 3 * _stride)));
            if (all(through > .996f))
            {
                return (vec3(0f), 1f);
            }

            var light = vec3(Part(ref from), Part(ref Unsafe.Add(ref from, _stride)), Part(ref Unsafe.Add(ref from, 2 * _stride)));
            var fine = noise2((p * (_k * 5.5f)) + vec2(3f, _flow * -1.1f)) - .5f;
            var cover = 1f - through;
            var crumbled = saturate(cover + (fine * 1.5f * cover * through));
            light = max(light, 0f) * (crumbled / max(cover, .004f) * (1f + (fine * .16f)));
            return (light, 1f - crumbled);

            F Part(ref float at)
            {
                var step = _stride * Parts;
                var a = Column(ref at, step, y0, y1, y2, y3);
                if (!_isDense)
                {
                    return Across(a, a, false);
                }

                return Across(a, Column(ref Unsafe.Add(ref at, 8), step, y0, y1, y2, y3), true);
            }

            F Across(Vector256<float> a, Vector256<float> b, bool isWide) =>
                (Pick(a, b, index, isWide) * x0) + (Pick(a, b, index + Vector256.Create(1), isWide) * x1)
                + (Pick(a, b, index + Vector256.Create(2), isWide) * x2) + (Pick(a, b, index + Vector256.Create(3), isWide) * x3);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector256<float> Column(ref float at, int step, float a, float b, float c, float d) =>
            (Vector256.LoadUnsafe(ref at) * a) + (Vector256.LoadUnsafe(ref at, (nuint)step) * b)
            + (Vector256.LoadUnsafe(ref at, (nuint)(2 * step)) * c) + (Vector256.LoadUnsafe(ref at, (nuint)(3 * step)) * d);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static F Pick(Vector256<float> a, Vector256<float> b, Vector256<int> index, bool isWide)
        {
            if (!isWide)
            {
                return new(Vector256.ShuffleNative(a, index));
            }

            var low = index & Vector256.Create(7);
            return new(Vector256.ConditionalSelect(Vector256.GreaterThan(index, Vector256.Create(7)).AsSingle(), Vector256.ShuffleNative(b, low), Vector256.ShuffleNative(a, low)));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static (F A, F B, F C, F D) Weights(F t) =>
            (((((t * -.5f) + 1f) * t) - .5f) * t, (((t * 1.5f) - 2.5f) * t * t) + 1f, ((((t * -1.5f) + 2f) * t) + .5f) * t, ((t * .5f) - .5f) * t * t);

        /// <summary>A short march through the outer shell of the cloud, in fixed slices; the light follows the gradient of the density.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private bool Tower(V2 p, F struck, out V3 light, out F left)
        {
            light = vec3(0f);
            left = 1f;
            var oy = p.y - _base;
            var ox = p.x - (oy * (.02f * _g / _h));
            var wallX = (p.x + .055f) * (1 / .15f);
            var wall = _wall > 0 ? exp(wallX * wallX * -2f) * _wall : 0f;
            var inside = oy > -wall - .03f;
            if (!any(inside))
            {
                return false;
            }

            // What of each turret's formula stays the same along the ray; those out of reach are left out.
            Span<F> flat = stackalloc F[Turrets];
            Span<int> which = stackalloc int[Turrets];
            var count = 0;
            F front = -9f;
            for (var i = 0; i < Turrets; i++)
            {
                var (dx, dy) = (ox - _tx[i], oy - _ty[i]);
                var e = 1f - (dx * dx * _perR2[i]) - (dy * dy * _perH2[i]);
                var reach = e + _reach[i];
                var isNear = reach > 0f;
                if (any(isNear))
                {
                    front = iif(isNear, max(front, _tz[i] + (_tr[i] * sqrt(max(reach, 0f)))), front);
                    (flat[count], which[count]) = (e, i);
                    count++;
                }
            }

            var alive = inside & (front > -8f);
            if (!any(alive))
            {
                return false;
            }

            flat = flat[..count];
            which = which[..count];
            front = -floor(front * (-1 / _slice)) * _slice;
            const float Fine = -.40f * 1.7f;
            var floor0 = (((oy + wall) * 1.2f) + .004f) * _perAmp;
            var (kx, ky) = (ox * _k, (oy * _k) - (_flow * .17f));
            var turned = vec3((kx * .36f) - (ky * .80f), (kx * .48f) + (ky * .60f), kx * -.80f);
            var foot = smoothstep(0f, .42f, saturate(oy * (1 / _h)));

            var low = _skyLow * ((1f - foot) * (.5f * (.3f + (.5f * _warn))));
            if (_crit > 0)
            {
                low += _splash * (struck * .26f * (1f - smoothstep(0f, .35f, oy * (1 / _h))));
            }

            var darkFoot = _dark * (.35f + (.75f * foot));
            F was = 0f, sumLow = 0f, sumDark = 0f, sumKey = 0f, sumGlow = 0f, sumHot = 0f;
            for (var i = 0; i < 26; i++)
            {
                var z = front - (_slice * i);
                alive &= z > -.6f * _w;
                if (!any(alive))
                {
                    break;
                }

                var fa = min(Heap(flat, which, z), floor0);
                var may = alive & (fa > -.92f);
                if (!any(may))
                {
                    was = 0f;
                    continue;
                }

                var kz = (z * _k) + (_flow * .05f);
                var w = vec3(turned.x + (kz * .48f), turned.y + (kz * .64f), turned.z + (kz * .60f));
                var n1 = Puff(noise3(w));
                var d = fa + (n1 * (.62f * 1.7f)) + Fine;
                if (!any(may & (d > -.45f)))
                {
                    was = 0f;                                    // the second octave can't fill it either
                    continue;
                }

                var n2 = Puff(noise3((w * 2.13f) + vec3(3.1f, 1.7f - (_flow * .12f), 5.2f)));
                d += n2 * (.34f * 1.7f);
                var now = iif(may, max(d, 0f), 0f);
                var optical = (now + was) * .5f;
                was = now;
                if (!any(optical > .02f))
                {
                    continue;
                }

                HeapLight(ox, oy, z, out var slope, out var shade);
                var rise = Puff(noise3(w + vec3(TLx * .55f, TLy * .55f, TLz * .55f))) - n1;
                var share = left * (1f - exp(min(optical, 1.5f) * -2f));
                var weight = share * mix(.34f, 1f, smoothstep(.12f, .95f, n1 + (n2 * .45f)));
                var air = weight * (1f - (.55f * smoothstep(0f, 1.6f, d)));
                var glow = FlashAt(ox, oy, z) * (.20f + (2.7f * (1f - saturate((n1 * 1.15f) + (n2 * .35f)))));
                sumLow += weight;
                sumDark += air;
                sumKey += air * shade * saturate(slope - (rise * .95f) + (n2 * .25f));
                sumGlow += weight * glow;
                sumHot += weight * glow * glow;
                left -= share;
                alive &= left > .05f;
            }

            var sum = (low * sumLow) + (darkFoot * sumDark) + (_moon * (((.05f + foot) * sumKey) + (foot * sumDark * .016f)));
            light = sum + (_bolt * (sumGlow * .42f)) + (_hot * (sumHot * .13f));
            return true;
        }

        /// <summary>How deep inside the heap of turrets at this depth, without billows; in heights of a billow.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private F Heap(ReadOnlySpan<F> flat, ReadOnlySpan<int> which, F z)
        {
            F f = -9f;
            for (var i = 0; i < flat.Length; i++)
            {
                var t = which[i];
                var dz = z - _tz[t];
                f = max(f, mad(dz * dz, -_perR2[t], flat[i]) * _deepAmp[t]);
            }

            return f;
        }

        /// <summary>The heap's slope towards the moon, as light, and its neighbours' shadow.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void HeapLight(F x, F y, F z, out F slope, out F shade)
        {
            var (near, far) = (.55f / _k, _w * .30f);
            var rise = (HeapAt(x, y, z) - HeapAt(x + (Lx * near), y + (Ly * near), z + (Lz * near))) * (1 / near);
            slope = (.10f - .125f) + (.52f * clamp(rise, -1f, 1f));
            shade = mix(1f, .05f, smoothstep(-.8f, .9f, HeapAt(x + (Lx * far), y + (Ly * far), z + (Lz * far)) * (1 / (_w * .12f))));
        }

        /// <summary>The same at any place, in units of the screen.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private F HeapAt(F x, F y, F z)
        {
            F f = -9f;
            for (var i = 0; i < Turrets; i++)
            {
                var (dx, dy, dz) = (x - _tx[i], y - _ty[i], z - _tz[i]);
                f = max(f, (1f - (((dx * dx) + (dz * dz)) * _perR2[i]) - (dy * dy * _perH2[i])) * _deep[i]);
            }

            return f;
        }

        /// <summary>The three flashes inside the cloud.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private F FlashAt(F x, F y, F z) =>
            (Ball(Away(x, y, z, _l0, .10f, .55f)) * _f0) + (Ball(Away(x, y, z, _l1, .14f, .42f)) * _f1) + (Ball(Away(x, y, z, _l2, .08f, .45f)) * _f2);

        private F Away(F x, F y, F z, (float X, float Y) l, float depth, float size)
        {
            var (dx, dy, dz) = (x - l.X, y - (l.Y - _base), (z - (depth * _w)) * .7f);
            return ((dx * dx) + (dy * dy) + (dz * dz)) * (1 / (size * size * _w * _w));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private V3 Plain(V3 c, V2 p, F struck)
        {
            var y = Horizon + (.0035f * sin((p.x * 7f) + .6f)) + (.002f * sin(p.x * 19f)) - p.y;
            var depth = saturate(y * (1 / .155f));
            var e = mix(_skyLow * .16f, _plain, smoothstep(0f, .35f, depth));
            if (_crit > 0 || _g > .2f)
            {
                var wet = .55f + (.5f * noise2(vec2(p.x * 7f, y * 70f)));
                var light = _bolt * ((_f0 + (_f1 * .6f) + (_f2 * .6f)) * .022f * _g * exp(p.x * p.x * -6f));
                e += (light + (_mist * (struck * .19f))) * (exp(depth * -5f) * wet);
            }

            return mix(c, e, smoothstep(-.0015f, .0025f, y));
        }
    }
}
