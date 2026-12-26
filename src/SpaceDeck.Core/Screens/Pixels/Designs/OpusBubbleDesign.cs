using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using SpaceDeck.Core.Screens.Art;
using static SpaceDeck.Core.Screens.Pixels.Glsl;

namespace SpaceDeck.Core.Screens.Pixels.Designs;

/// <summary>
/// A soap bubble in a dark studio: its colours are light interfering in a film thinner than a wavelength. The load blows it up
/// until it leaves the screen and stirs the film. A warning lets black holes eat into the film; past the critical limit it
/// tears open with a glowing rim and flying drops, heals, and tears again.
/// </summary>
internal sealed class OpusBubbleDesign : IPixelDesign
{
    public string Id => "opus-bubble";

    public string Name => "Opus Bubble";

    public string Group => "Opus";

    public int Order => 103;

    // Interference makes red and blue rise together where green falls: magenta bands beside green ones.
    public IReadOnlyList<ArtColour> Colours => Slots;

    private static readonly ArtColour[] Slots =
    [
        new("bands", "Magenta bands", "#C24FC0"),
        new("tide", "Green bands", "#3FAE78"),
        new("light", "Window light", "#FFF6EA"),
        new("night", "Background", "#121519"),
    ];

    public IPixelFrame Begin(PixelInputs u) => new Frame(u);

    private sealed class Frame : IPixelFrame
    {
        private const float Edge = 1.03f; // the film's map reaches a little past the bubble's outline
        private const int Largest = 192;
        private const int Drops = 22;
        private const int Bands = 32; // the screen in strips, each knowing the drops that touch it

        // A map lives as long as its frame, and at most two frames (a cross-fade) are drawn at once by one caller.
        [ThreadStatic]
        private static float[]?[]? _maps;

        [ThreadStatic]
        private static int _lastMap;

        private readonly float[] _map; // the film's swirls, back and front side by side
        private readonly int _nodes;
        private readonly float _perUnit;
        private readonly (float Sin, float Cos) _turnBack;
        private readonly (float Sin, float Cos) _turnFront;
        private readonly float _rise;
        private readonly float _stir;

        private readonly V2 _middle;
        private readonly float _radius;
        private readonly float _outside2;
        private readonly float _inner;
        private readonly float _fine; // a computed pixel, by the width of the torn rim
        private readonly (float Sin, float Cos) _wave2;
        private readonly (float Sin, float Cos) _wave3;
        private readonly (float Sin, float Cos) _wave5;

        private readonly float _warn;
        private readonly float _critical;
        private readonly float _hole;
        private readonly float _thick;
        private readonly float _uneven;
        private readonly float _sag;
        private readonly float _bright;

        private readonly V3 _red;
        private readonly V3 _green;
        private readonly V3 _blue;
        private readonly V3 _room;
        private readonly V3 _above;
        private readonly V3 _window;
        private readonly V3 _strip;
        private readonly V3 _night;
        private readonly float _veil;

        private readonly float[] _drops = []; // x, y, 1/w², strength
        private readonly int[] _near = [];

        public Frame(PixelInputs u)
        {
            var (load, hot) = (u.Load, Smooth(.1f, 1, u.Heat));
            _critical = Smooth(.5f, 1, u.Alarm);
            _warn = Smooth(0, .5f, u.Alarm);
            var sway = 1 - (.5f * load);
            _middle = vec2(.02f * MathF.Sin(u.Time * .31f) * sway, .03f * MathF.Sin(u.Time * .43f) * sway);
            _radius = float.Lerp(.20f, 1.06f, MathF.Pow(load, .85f));
            var wobble = .006f + (.030f * load * load) + (.03f * _warn);
            _outside2 = _radius * _radius * (1 + (1.95f * wobble)) * (1 + (1.95f * wobble));
            _inner = 1 - (.012f / _radius);
            _fine = u.PixelSize / (240 * _radius) * 90;
            _wave2 = Wave(wobble, u.Flow * 3.1f);
            _wave3 = Wave(.6f * wobble, 1 - (u.Flow * 4.3f));
            _wave5 = Wave(.35f * wobble, u.Flow * 5.7f);

            _thick = float.Lerp(300, 430, load) - (.48f * float.Lerp(560, 1000, load));
            _uneven = float.Lerp(560, 1000, load);
            _sag = float.Lerp(90, 150, load);
            _bright = 3.6f * float.Lerp(.8f, 1.5f, load);
            var cycle = Phase(u.Time);
            _hole = _critical * 2 * Smooth(0, .35f, cycle) * Smooth(1, .55f, cycle);

            (_red, _blue) = (Band(u, "bands", 1, 0, 0, .5f), Band(u, "bands", 0, 0, 1, .5f));
            _green = Band(u, "tide", 0, 1, 0, 1);
            _room = u.Tint("light", .17f, .19f, .22f);
            _above = u.Tint("light", .37f, .36f, .37f) - _room;
            var key = mix(u.Tint("light", .85f, .97f, 1.1f), u.Tint("light", 1.15f, .95f, .75f), hot);
            (_window, _strip) = (key * 4.2f, key * 1.1f);
            _night = Night(u);
            _veil = .2f + (.18f * Light(u.Palette.Colours["night"].G)); // seen before something light a bubble is darker than it

            (_turnBack, _turnFront) = (MathF.SinCos(u.Flow * .23f), MathF.SinCos((u.Flow * .23f) + 2.7f));
            _rise = -u.Flow * .16f;
            _stir = 2.6f * (.35f + (.9f * load));
            _nodes = Math.Clamp((int)(_radius * 240 / u.PixelSize * .8f), 48, Largest);
            _perUnit = (_nodes - 1.01f) / (2 * Edge);
            _map = NextMap();
            Stir();

            if (_critical > 0)
            {
                (_drops, _near) = (new float[Drops * 4], new int[Bands]);
                Scatter(cycle, u.PixelSize);
            }
        }

        public V3 Shade(V2 at)
        {
            var v = (at * (2 / PixelInputs.Res)) - 1f - _middle;
            var d2 = dot(v, v);
            var c = _night * (1.3f - (.6f * sqrt(d2)));
            if (any(d2 < _outside2))
            {
                c = Bubble(v, d2, c);
            }

            if (_critical > 0)
            {
                c = Spray(v, c);
            }

            return Film(c);
        }

        /// <summary>
        /// One of the three lights the film's colours are made of. Turned alone they would stay a rainbow and mix to grey:
        /// the further the user moves the slot, the more of the light is simply that colour.
        /// </summary>
        private static V3 Band(PixelInputs u, string slot, float r, float g, float b, float part)
        {
            var (from, to) = (Slot(slot), u.Palette.Colours[slot]);
            var own = Math.Min(4 * (Math.Abs(to.R - from.R) + Math.Abs(to.G - from.G) + Math.Abs(to.B - from.B)), 1) * .65;
            var scale = part / Light(Math.Max(from.R, Math.Max(from.G, from.B)));
            return mix(u.Tint(slot, r, g, b), vec3(Light(to.R), Light(to.G), Light(to.B)) * scale, (float)own);
        }

        /// <summary>The background is as light as the user's colour, not only of its hue: the inverse of <see cref="Film"/>.</summary>
        private static V3 Night(PixelInputs u)
        {
            var (from, to) = (Slot("night"), u.Palette.Colours["night"]);
            static float Part(double c) => Math.Min(Light(c), .9f) is var y ? y / (1 - y) / 1.3f : 0;
            return from.Hex == to.Hex ? vec3(.0022f, .0030f, .0048f) : vec3(Part(to.R), Part(to.G), Part(to.B));
        }

        private static Rgba Slot(string id) => Array.Find(Slots, s => s.Id == id)!.Default;

        private static float Light(double shown) => (float)Math.Pow(shown, 2.2);

        private static float Smooth(float from, float to, float x)
        {
            var t = Math.Clamp((x - from) / (to - from), 0, 1);
            return t * t * (3 - (2 * t));
        }

        private static float Phase(float time) => (time * .28f) + .42f is var p ? p - MathF.Floor(p) : 0;

        private static (float Sin, float Cos) Wave(float strength, float phase)
        {
            var (sin, cos) = MathF.SinCos(phase);
            return (strength * sin, strength * cos);
        }

        private static float[] NextMap()
        {
            _maps ??= new float[4][];
            _lastMap = (_lastMap + 1) % _maps.Length;
            return _maps[_lastMap] ??= new float[Largest * (Largest + 8) * 2];
        }

        /// <summary>1 + the wobble of the skin in this direction: three waves round the outline, without any angle.</summary>
        private F Skin(V2 v, F d2)
        {
            var e = v * inversesqrt(max(d2, 1e-12f));
            var (c2, s2) = ((e.x * e.x) - (e.y * e.y), 2f * e.x * e.y);
            var (c3, s3) = ((c2 * e.x) - (s2 * e.y), (s2 * e.x) + (c2 * e.y));
            var (c5, s5) = ((c3 * c2) - (s3 * s2), (s3 * c2) + (c3 * s2));
            return 1f + (s2 * _wave2.Cos) + (c2 * _wave2.Sin) + (s3 * _wave3.Cos) + (c3 * _wave3.Sin) + (s5 * _wave5.Cos) + (c5 * _wave5.Sin);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private V3 Bubble(V2 v, F d2, V3 night)
        {
            var q = v / (_radius * Skin(v, d2));
            var r2 = dot(q, q);
            var isOn = r2 < 1f;
            if (!any(isOn))
            {
                return night;
            }

            var z = sqrt(max(1f - r2, 0f));
            var near = min(q * inversesqrt(1f + z), 1f);
            var s = Swirl((near + Edge) * _perUnit);
            var far = Side(q, z, s.x, -1);
            var close = Side(q, z, s.y, 1);
            var sum = (far.rgb * .93f) + close.rgb;
            var share = iif(isOn, smoothstep(1f, _inner, sqrt(r2)), 0f);
            return mix(night, (night * (1f - (_veil * (far.w + close.w)))) + (sum * _bright), share);
        }

        /// <summary>The light from one of the two walls, the far one (-1) or the near one (1), and how much of the wall is there.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private V4 Side(V2 q, F z, F s, float side)
        {
            F film = 1f;
            F rim = 0f;
            if (_hole > 0)
            {
                (film, rim) = Torn(q, z, s, side);
                if (all(film <= 0f))
                {
                    return vec4(rim, rim * .42f, rim * .16f, 0f);
                }
            }

            var nm = max(mad(s, _uneven, _thick) - (q.y * _sag), 40f);
            if (_warn > 0)
            {
                nm = mix(nm, 14f, smoothstep(.44f, .60f, s + (.22f * q.y)) * _warn);
            }

            var edge = 1f - z;
            var f = (.085f + (.9f * edge * edge * edge)) * (side < 0 ? .75f : 1f);
            var c = Room(q, z, s, side) * Interfere(nm, z) * (f * film);
            return vec4(_hole > 0 ? c + vec3(rim, rim * .42f, rim * .16f) : c, film);
        }

        /// <summary>What is left of white light in a film this many nanometres thick.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private V3 Interfere(F nm, F z)
        {
            const float path = 12.566f * 1.33f;
            var way = nm * sqrt(mad(z * z, 1 / 1.77f, 1 - (1 / 1.77f)));

            // exp(-nm² · (3.5, 4.6, 6.0)e-7), by powers of one.
            var e = exp(nm * nm * -1.17e-7f);
            var e3 = e * e * e;
            var e4 = e3 * e;
            var r = .5f - (.5f * cos(way * (path / 640)) * e3);
            var g = .5f - (.5f * cos(way * (path / 535)) * e4);
            var b = .5f - (.5f * cos(way * (path / 455)) * e4 * e);
            return (_red * r) + (_green * g) + (_blue * b);
        }

        /// <summary>The studio as this wall mirrors it: grey walls, a window with a cross, a strip lamp.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private V3 Room(V2 q, F z, F s, float side)
        {
            var bend = (s - .5f) * (.10f * side);
            var m = vec2((q.x * side) + bend, (q.y * side) - bend);

            // reflect((0, 0, -1), m) = (2·m.z·m.xy, 2·m.z² - 1) for an m of length 1; divided by its z + 1 that is m.xy / m.z.
            var up = 2f * z * m.y * (1f - (2f * bend * (m.x - m.y)));
            var u = m * (1f / max(z, .025f));
            var x = abs(u.x + .52f);
            var y = abs(u.y - .50f);
            var c = _room + (_above * up);
            if (any((x < .30f) & (y < .36f)))
            {
                var pane = smoothstep(.30f, .22f, x) * smoothstep(.36f, .28f, y);
                c += _window * (pane * smoothstep(.008f, .022f, x) * smoothstep(.008f, .022f, abs(u.y - .52f)));
            }

            x = abs(u.x - .78f);
            if (any(x < .13f))
            {
                c += _strip * (smoothstep(.13f, .05f, x) * smoothstep(.5f, .25f, abs(u.y + .12f)));
            }

            return c;
        }

        /// <summary>The hole that opens at the upper right: what is left of the film, and the glow of its rim.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private (F Film, F Rim) Torn(V2 q, F z, F s, float side)
        {
            const float x = .4772f, y = .5833f, w = .6575f; // normalize(.45, .55, .62)
            var angle = acos(clamp((q.x * x) + (q.y * y) + (z * (w * side)), -1f, 1f)) + ((s - .5f) * .5f);
            
            // Where the film turns away from the viewer the rim is thinner than a pixel: there it keeps a pixel's width.
            var e = (angle - _hole) / max(max(z, .35f), _fine / max(z, .12f));
            var film = smoothstep(_hole - .02f, _hole + .03f, angle);
            if (_hole < .02f || !any((e > -.05f) & (e < .5f)))
            {
                return (film, 0f);
            }

            // No smaller than e^-20: numbers near nothing would slow the processor down.
            var rim = exp(max(e * e * -9000f, -20f)) + iif(e >= 0f, .22f * exp(max(e * -30f, -20f)), 0f);
            return (film, rim * (.35f + (.9f * s * s)) * (1.1f * _critical));
        }

        private static V3 Film(V3 c) => pow(c * (1f + (c * .10f)) / (1f + c), 1 / 2.2f);

        /// <summary>Works the film's swirls out on a map of the two half spheres; it is as fine in the middle as at the outline.</summary>
        private void Stir()
        {
            var step = 1 / _perUnit;
            var lanes = new F(Vector256.Create(0f, 1, 2, 3, 4, 5, 6, 7) * step);
            for (var row = 0; row < _nodes; row++)
            {
                F y = (row * step) - Edge;
                for (var x = 0; x < _nodes; x += 8)
                {
                    var p = vec2(lanes + ((x * step) - Edge), y);
                    var r2 = dot(p, p);
                    if (all(r2 > 1.1f))
                    {
                        continue;
                    }

                    // An equal-area map: the point's place on the sphere, going on smoothly behind the outline.
                    var q = p * sqrt(max(2f - r2, 0f));
                    var z = 1f - r2;
                    var back = Swirl(q, -z, _turnBack, 0).V;
                    var front = Swirl(q, z, _turnFront, 7).V;
                    var at = _map.AsSpan(((row * (Largest + 8)) + x) * 2, 16);
                    for (var k = 0; k < 8; k++)
                    {
                        (at[2 * k], at[(2 * k) + 1]) = (back.GetElement(k), front.GetElement(k));
                    }
                }
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private F Swirl(V2 at, F z, (float Sin, float Cos) turn, float seed)
        {
            // The shader's s is 0 behind and 2.7 in front; its noise is moved by 7 s.
            seed *= 2.7f;
            var q = vec3((at.x * turn.Cos) + (z * turn.Sin), at.y, (z * turn.Cos) - (at.x * turn.Sin));
            var w1 = noise3(vec3(q.x * 1.5f, (q.y * 1.5f) + _rise, (q.z * 1.5f) + seed));
            var w2 = noise3(vec3((q.z * 1.5f) + _rise + 9f, (q.x * 1.5f) + 9f, (q.y * 1.5f) + seed + 9f));
            var w = w1 - w2;
            var d = vec3(
                (q.x * 1.6f) + ((w1 - .5f) * _stir),
                (q.y * 2.7f) + ((w2 - .5f) * _stir) + (_rise * .6f),
                (q.z * 1.6f) + (w * _stir) + (seed * .6f));
            return (noise3(d) * .56f) + (noise3((d.yzx * 2.1f) + 3f) * .28f) + (noise3((d.zxy * 4.6f) + (w * 2f) + 7f) * .13f);
        }

        /// <summary>The map between its nodes: x = the far wall, y = the near one.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private V2 Swirl(V2 at)
        {
            var (column, row) = (floor(at.x), floor(at.y));
            var (fx, fy) = (at.x - column, at.y - row);
            var index = Vector256.ConvertToInt32Native(((row * (Largest + 8)) + column).V) * 2;
            ref var map = ref MemoryMarshal.GetArrayDataReference(_map);
            var (a0, b0, a1, b1) = Nodes(ref map, index);
            var (c0, d0, c1, d1) = Nodes(ref Unsafe.Add(ref map, (Largest + 8) * 2), index);
            return vec2(mix(mix(a0, a1, fx), mix(c0, c1, fx), fy), mix(mix(b0, b1, fx), mix(d0, d1, fx), fy));
        }

        /// <summary>Both walls at a node and at the one to its right, for eight pixels.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static (F Back0, F Front0, F Back1, F Front1) Nodes(ref float map, Vector256<int> index)
        {
            var a = Pair(ref map, index.GetElement(0), index.GetElement(4));
            var b = Pair(ref map, index.GetElement(1), index.GetElement(5));
            var c = Pair(ref map, index.GetElement(2), index.GetElement(6));
            var d = Pair(ref map, index.GetElement(3), index.GetElement(7));
            if (!Avx.IsSupported)
            {
                F Part(int k) => new(Vector256.Create(a[k], b[k], c[k], d[k], a[k + 4], b[k + 4], c[k + 4], d[k + 4]));
                return (Part(0), Part(1), Part(2), Part(3));
            }

            var (ab0, cd0) = (Avx.UnpackLow(a, b).AsDouble(), Avx.UnpackLow(c, d).AsDouble());
            var (ab1, cd1) = (Avx.UnpackHigh(a, b).AsDouble(), Avx.UnpackHigh(c, d).AsDouble());
            return (new(Avx.UnpackLow(ab0, cd0).AsSingle()), new(Avx.UnpackHigh(ab0, cd0).AsSingle()),
                new(Avx.UnpackLow(ab1, cd1).AsSingle()), new(Avx.UnpackHigh(ab1, cd1).AsSingle()));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector256<float> Pair(ref float map, int low, int high) =>
            Vector256.Create(Vector128.LoadUnsafe(ref map, (nuint)low), Vector128.LoadUnsafe(ref map, (nuint)high));

        /// <summary>Where the drops of the torn film are now.</summary>
        private void Scatter(float cycle, float pixel)
        {
            for (var i = 0; i < Drops; i++)
            {
                var (h, g) = (hash11(i + 3.1f)[0], hash11((i * 1.7f) + 8.3f)[0]);
                var t = Math.Clamp((cycle - .04f - (.12f * h)) * 2.4f, 0, 1);
                if (t is < .001f or >= 1)
                {
                    continue;
                }

                var (sin, cos) = MathF.SinCos(.88f + ((g - .5f) * 3.6f));
                var way = t * (.35f + (.9f * h)) * (.6f + (_radius * .5f));
                var (x, y) = ((.4772f * _radius * .9f) + (cos * way), (.5833f * _radius * .9f) + (sin * way) - (.45f * t * t));

                // Never thinner than a computed pixel, but then dimmer.
                var drawn = .003f + (.006f * g * g);
                var w = Math.Max(drawn, pixel * .0032f);
                (_drops[4 * i], _drops[(4 * i) + 1], _drops[(4 * i) + 2]) = (x, y, -1 / (w * w));
                _drops[(4 * i) + 3] = _critical * (1 - t) * 1.6f * (drawn / w) * (drawn / w);
                for (var band = Math.Max(Band(y - (3 * w)), 0); band <= Math.Min(Band(y + (3 * w)), Bands - 1); band++)
                {
                    _near[band] |= 1 << i;
                }
            }
        }

        private static int Band(float y) => (int)MathF.Floor((y + 1.05f) * (Bands / 2.1f));

        [MethodImpl(MethodImplOptions.NoInlining)]
        private V3 Spray(V2 v, V3 c)
        {
            // The eight pixels lie side by side: one height, one strip.
            for (var left = _near[Math.Clamp(Band(v.y[0]), 0, Bands - 1)]; left != 0; left &= left - 1)
            {
                var i = 4 * BitOperations.TrailingZeroCount(left);
                var (x, y) = (v.x - _drops[i], v.y - _drops[i + 1]);
                var far = ((x * x) + (y * y)) * _drops[i + 2];
                if (any(far > -9f))
                {
                    var light = exp(max(far, -20f)) * _drops[i + 3];
                    c += vec3(light, light * .72f, light * .5f);
                }
            }

            return c;
        }
    }
}
