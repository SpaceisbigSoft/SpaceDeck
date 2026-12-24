using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using SpaceDeck.Core.Screens.Art;
using static SpaceDeck.Core.Screens.Pixels.Glsl;

namespace SpaceDeck.Core.Screens.Pixels.Designs;

/// <summary>
/// A cool, elegant star: a granular surface with bright regions, a soft corona and a few large prominences. With the load it
/// swells, turns from ember to blue-white, flares and throws off loops and clouds; an alarm splits it with crimson rifts and
/// drives red shells outwards.
/// </summary>
internal sealed class HeliumStarDesign : IPixelDesign
{
    public string Id => "helium-star";

    public string Name => "Helium Star";

    public string Group => "Helium";

    public int Order => 120;

    public IReadOnlyList<ArtColour> Colours { get; } =
    [
        new("star", "Star under load", "#A9D6F8"),
        new("ember", "Star at rest", "#E8792B"),
        new("prominence", "Prominences", "#F0805F"),
    ];

    public IPixelFrame Begin(PixelInputs u) => new Frame(u);

    private readonly record struct Flare(float Strength, float X, float Y, float Z, float Gap);

    private readonly record struct Loop(
        float K, float Cos, float Sin, float Width, float Height, float Foot, float Lean, float Whip, float Phase, float Open, float Strength,
        float Twist, float Seed1, float Seed3, float KnotScale);

    private readonly record struct Cloud(float K, float Id, float Cos, float Sin, float Front, float Sharp, float Strength);

    private readonly record struct Shell(float K, float Front, float Sharp, float Strength);

    private sealed class Frame : IPixelFrame
    {
        private const float Tau = 6.2831853f;
        private readonly float _load, _t, _pump, _warn, _crit, _beat, _wild, _hot, _radius, _perRadius, _pixel;
        private readonly float _limbGain, _edge, _discGain, _corona, _reach, _spicule, _starLight, _starSize, _lens, _actGain;
        private readonly (float Sin, float Cos) _turn;
        private readonly V3 _tint, _shades, _coronaTint, _rimTint, _promTint, _promHot, _spiculeTint, _edgeTint;
        private readonly V3 _red = vec3(1f, .09f, .025f), _orange = vec3(1f, .34f, .13f), _rift = vec3(1f, .13f, .02f);
        private readonly V3 _starWarm, _starCool;
        private readonly Flare[] _flares;
        private readonly Loop[] _loops;
        private readonly Cloud[] _clouds;
        private readonly Shell[] _shells;

        // What depends only on the direction: worked out once round the star, two values a direction, then one per shell.
        private const int Directions = 4096;
        private readonly float[] _around = new float[Directions * 2];
        private readonly float[] _fronts, _streaks;

        public Frame(PixelInputs u)
        {
            _load = Math.Clamp(u.Load, 0, 1);
            _t = u.Flow;
            _pump = u.Pump;
            var alarm = Math.Clamp(u.Alarm, 0, 1);
            _warn = Smooth(.05f, .5f, alarm);
            _crit = Smooth(.55f, 1, alarm);
            _hot = Math.Clamp((_load * .88f) + (.12f * u.Heat), 0, 1);
            _wild = Smooth(.55f, 1, _load);

            // Half way to critical the pulse is gone and comes back at the other rate: a rate that glides would race through beats.
            var bp = Fract(u.Time % 20 * (_crit > .5f ? 1.15f : .75f));
            _beat = (Bell((bp - .14f) / .07f) + (.6f * Bell((bp - .36f) / .09f))) * _warn * MathF.Abs((2 * _crit) - 1);
            _radius = (.195f + (.615f * _load)) * (1 + (.03f * _beat)) * (1 - (.1f * _crit));
            _perRadius = 1 / _radius;
            _pixel = u.PixelSize * 2 / PixelInputs.Res;
            _turn = MathF.SinCos(_t * .06f % Tau);

            // The three stops of the ramp follow two slots; so do the shades, through the colour the star has at .3 of its light.
            var pearl = Bell((_hot - .665f) / .085f);
            var (rest, restShades) = Stop(u, "ember", (1, .36f, .09f), (.95f, 1.75f, 2.9f));
            var (half, halfShades) = Stop(u, "ember", (1.1f, .8f, .5f), (.75f, 1.25f, 1.9f));
            var (full, fullShades) = Stop(u, "star", (.66f, .92f, 1.25f), (1.75f, 1.1f, .62f));
            _tint = Ramp(rest, half, full) * vec3(1 + (.03f * pearl), 1 - (.05f * pearl), 1 + (.04f * pearl));
            _shades = Ramp(restShades, halfShades, fullShades) + (pearl * vec3(.1f, .38f, 0f));
            _coronaTint = Ramp(u.Tint("ember", 1, .36f, .12f), u.Tint("ember", .95f, .68f, .46f), u.Tint("star", .34f, .62f, 1.15f));
            _promTint = Ramp(u.Tint("prominence", 1, .22f, .05f), u.Tint("prominence", 1, .26f, .08f), u.Tint("prominence", 1, .22f, .13f));
            _rimTint = mix(_coronaTint, vec3(1f), .55f);
            _promHot = mix(_coronaTint, vec3(1f), .6f);
            _spiculeTint = mix(_promTint, _coronaTint, .25f * _hot);
            _edgeTint = mix(_promTint, mix(_coronaTint, vec3(1f), .35f), _hot);
            _starWarm = u.Tint("ember", 1, .78f, .55f);
            _starCool = u.Tint("star", .65f, .8f, 1);

            _limbGain = 1 + (.42f * _load);
            _edge = float.Lerp(.35f, 1.5f, _load) * (1 - (.6f * _warn));
            _discGain = float.Lerp(1.25f, 1.5f, _load);
            _actGain = float.Lerp(.55f, .85f, _load);
            _corona = float.Lerp(.22f, .62f, _load);
            _reach = float.Lerp(.5f, 1, _load);
            _spicule = .016f + (.018f * _load) + (.022f * _wild) + (.03f * _warn);
            _starLight = .8f * (1 - Smooth(0, .9f, _load));
            _starSize = u.PixelSize;
            _lens = float.Lerp(.008f, .05f, _load * _load);
            _flares = Flares();
            _loops = Loops();
            _clouds = Clouds();
            _shells = Shells(u.Time);
            _fronts = _warn > 0 ? new float[Directions * 3] : [];
            _streaks = _warn > 0 ? new float[Directions * 3] : [];
            LookAround();
        }

        public V3 Shade(V2 at)
        {
            var p = (at * (2 / PixelInputs.Res)) - 1f;
            var r = length(p);
            var h = (r - _radius) * _perRadius;
            var cover = smoothstep(_pixel, -_pixel, r - _radius);
            var isOn = cover > 0f;
            V3 c = vec3(0f);
            if (any(isOn))
            {
                c = Surface(p * _perRadius) * cover;
            }

            if (any(cover < 1f))
            {
                c += Above(p, r, max(h, 0f)) * (1f - cover);
            }

            c += _coronaTint * (_lens * Fade(max(h, 0f) * -2.4f));
            return Film(c);
        }

        private static V3 Film(V3 c)
        {
            c = c * ((2.3f * c) + .05f) / ((c * ((2.1f * c) + .66f)) + .16f);
            return vec3(Shown(c.x), Shown(c.y), Shown(c.z));
        }

        /// <summary>pow(x, 1 / 2.2) from two roots, to within half a step of 255 where a screen shows it.</summary>
        private static F Shown(F x)
        {
            x = clamp(x, 0f, 1f);
            var root = sqrt(x);
            return (x * (-.17311f + (.06317f * root))) + (1.04859f * root) + (.06216f * sqrt(root));
        }

        // ---- the surface

        [MethodImpl(MethodImplOptions.NoInlining)]
        private V3 Surface(V2 s)
        {
            var mu = sqrt(max(1f - dot(s, s), 0f));
            var n = OnTheSphere(s, mu);
            var a = Noise(vec3((n.x * 2.1f) + 3.1f, (n.y * 2.1f) + 7.7f, (n.z * 2.1f) + (_t * .06f)));
            var b = Noise((Turned(n) * 2.7f) + vec3(9.2f, 1.3f - (_t * .07f), 4f));
            var w = vec3(a, b, a - b);
            var q = Turned(n + (w * .1f));
            var c = Noise((q * 5.3f) + (w * .5f) + vec3(0f, _t * .12f, 0f));
            var d = Noise((Turned(q) * 11.5f) + (c * .5f) + vec3(_t * .2f, 0f, 5f));
            var v = n + (vec3(c, d, -c) * .018f) + (w * .03f);
            var g1 = Noise((Turned(v) * 23f) + (w * .8f) + vec3(0f, 0f, _t * .42f));
            var g2 = Noise((Turned(v.zxy) * 43f) + (g1 * .9f) + vec3(_t * .6f, 4f, 8f));
            var see = smoothstep(0f, .4f, mu);
            var g12 = g1 * g1;
            var g22 = g2 * g2;
            var gran = (1.15f - (1.45f / (1f + (g12 * 9f))) - (.95f / (1f + (g22 * 7f))) + (.5f * g2) + (.55f * g1 * g2) + (.3f * d)) * see;
            return Light(n, mu, see, a, b, c, d, g1, g2, gran);
        }

        private V3 OnTheSphere(V2 s, F mu)
        {
            // rot(-.28) in the picture, rot(.16) towards the viewer, then the star's own turn
            var x = (.9610555f * s.x) + (.2763557f * s.y);
            var y0 = (.9610555f * s.y) - (.2763557f * s.x);
            var y = (.9872273f * y0) - (.1593182f * mu);
            var z = (.9872273f * mu) + (.1593182f * y0);
            return vec3((x * _turn.Cos) + (z * _turn.Sin), y, (z * _turn.Cos) - (x * _turn.Sin));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private V3 Light(V3 n, F mu, F see, F a, F b, F c, F d, F g1, F g2, F gran)
        {
            var act = smoothstep(0f, .75f, (a * .8f) + (b * .35f) + (c * .3f) + .1f);
            var thread = Eighth(1f - abs(c + (.35f * d)));
            var fine = Fourth(1f - abs(d + (.4f * g1)));
            var light = .46f + (.17f * c) + (.15f * d) + (.24f * gran) + (.1f * b);
            light += act * (.12f + (.45f * thread) + (.55f * fine * (.6f + gran))) * _actGain;
            var fil = 1f - smoothstep(0f, .1f, abs(b + (.3f * c) + (.12f * d)) + (.12f * smoothstep(-.1f, .4f, -a)));
            var spot = smoothstep(.66f, 1.02f, act * (.66f - (.5f * d) - (.22f * c) + (.2f * g1) + (.14f * g2))) * see;
            light *= (1f - (.45f * fil)) * (1f - (.8f * spot));
            foreach (ref readonly var flare in _flares.AsSpan())
            {
                light += Ribbons(in flare, n, c, d, g1, g2, gran);
            }

            var limb = mix(.16f, 1f, .5f * (mu + sqrt(mu)));
            light *= limb * (_limbGain + (.22f * _wild * mu * mu));
            var rift = 0f * mu;
            if (_warn > 0)
            {
                rift = _warn * smoothstep(.06f, -.46f, (a * .7f) + (.45f * c) + (.22f * d) - (.3f * _crit) + .12f);
            }

            var l = log(max(light * (1f - (.985f * rift)), .002f));
            var o = _tint * exp(_shades * l) * _discGain;
            if (_warn > 0)
            {
                o += _rift * (rift * (.07f + (.05f * gran) + (.9f * fine * fine) + (.4f * thread)) * (.6f + (.9f * _beat)) * limb);
            }

            var edge = 1f - mu;
            edge *= edge;
            return o + (_edgeTint * (edge * edge * edge * _edge));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static F Ribbons(in Flare flare, V3 n, F c, F d, F g1, F g2, F gran)
        {
            var o = vec3(n.x - flare.X, n.y - flare.Y, n.z - flare.Z);
            var dd = dot(o, o);
            if (all(dd > .3f))
            {
                return 0f;
            }

            dd *= 1f + (.5f * d) + (.4f * c);
            var u = abs(o.y + (.16f * c) + (.1f * d) + (.03f * g1)) - flare.Gap;
            return flare.Strength * ((Fade((dd * -24f) - (u * u * 700f)) * (1.9f + (1.4f * g2))) + (Fade(dd * -42f) * .42f * (1f + (.6f * gran))));
        }

        // ---- everything above the limb; hh is the height in radii

        [MethodImpl(MethodImplOptions.NoInlining)]
        private V3 Above(V2 p, F r, F hh)
        {
            // Dark space: only stars
            if (_warn <= 0 && all(hh > 3.4f))
            {
                return Background(p, hh);
            }

            var dir = p / max(r, 1e-4f);
            var bend = Noise(vec2((dir.x * 2.1f) + 4f + (hh * .5f), (dir.y * 2.1f) + 9f - (_t * .09f) + (hh * .5f)));
            var angle = ((bend * .35f) + (.25f * _pump * _load)) * hh / (1f + (.4f * hh));
            var (cos1, sin1) = (cos(angle), sin(angle));
            var d2 = vec2((cos1 * dir.x) - (sin1 * dir.y), (cos1 * dir.y) + (sin1 * dir.x));
            var o = Corona(dir, d2, r, hh);
            if (any(hh < _spicule * 3))
            {
                o += Spicules(d2, hh);
            }

            foreach (ref readonly var loop in _loops.AsSpan())
            {
                var y = ((p.x * loop.Cos) + (p.y * loop.Sin)) * _perRadius;
                var x = ((p.x * loop.Sin) - (p.y * loop.Cos)) * _perRadius;
                y -= loop.Foot;
                var isIn = (y > -.06f) & (y < (loop.Height * 1.6f) + .05f) & (abs(x) < (loop.Width * 2.4f) + .1f);
                if (any(isIn))
                {
                    o += Prominence(in loop, x, y, isIn);
                }
            }

            foreach (ref readonly var cloud in _clouds.AsSpan())
            {
                var along = (dir.x * cloud.Cos) + (dir.y * cloud.Sin);
                if (any(along > .72f))
                {
                    o += Thrown(in cloud, (dir.x * cloud.Sin) - (dir.y * cloud.Cos), along, hh, bend);
                }
            }

            foreach (ref readonly var shell in _shells.AsSpan())
            {
                o += Driven(in shell, d2, hh);
            }

            return _starLight > .01f ? o + Background(p, hh) : o;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private V3 Corona(V2 dir, V2 d2, F r, F hh)
        {
            var eq = 1f - abs((.9610555f * dir.y) - (.2763557f * dir.x));
            var (s, rays) = Around(d2);
            var st = s * (.45f + (.75f * eq));
            var ray = 1f + (rays * smoothstep(0f, .5f, hh));
            var glow = (.75f * Fade(-hh * mix(6.5f, 2.2f, st)) * (.22f + (.95f * st)) * ray) + (.07f / (1f + (9f * hh * hh)));
            var inner = Fade(hh * -11f);
            var rim = Fade(hh * -38f);
            return (_coronaTint * (((glow * smoothstep(1.5f, .75f, r) * smoothstep(3.4f, 1.7f, hh)) + (.55f * inner)) * _corona))
                + (_rimTint * (((.3f * inner) + (.9f * rim)) * (_reach * _corona)));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private V3 Spicules(V2 d2, F hh)
        {
            var n3 = noise2(vec2((d2.x * 70f) + (_t * .5f), (d2.y * 70f) + (hh * 9f)));
            var n4 = noise2(vec2((d2.x * 12f) + (_t * .3f), (d2.y * 12f) + (hh * 6f)));
            var q = smoothstep(.05f, 1.15f, (n3 * .45f) + (n4 * .8f) - (hh * (.4f / _spicule)));
            return iif(hh < _spicule * 3, _spiculeTint * (q * q * float.Lerp(.8f, 1.9f, _load)), vec3(0f));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private V3 Prominence(in Loop loop, F x, F y, Mask isIn)
        {
            var k = loop.K;
            var up = max(y, 0f);
            var un = up / loop.Height;
            x += (up * loop.Lean) + (loop.Whip * un * sin((un * 2.9f) + loop.Phase));
            var wide = 1f / (loop.Width * (1f + (.7f * loop.Open * un)));
            var room = (.028f * (1 + loop.Open) * wide) + (.015f / loop.Height);
            var rough = length(vec2(x * wide, y / loop.Height)) - 1f;
            if (!any(isIn & (rough < .75f + room) & (rough > -.85f - room)))
            {
                return vec3(0f);
            }

            var m = Noise(vec2((x * loop.KnotScale) + (k * 7.3f), (y * loop.KnotScale) + (k * 3.1f) - (_t * .35f)));
            x += m * (.028f * (1 + loop.Open));
            var u = vec2(x * wide, (y + (m * .015f)) / loop.Height);
            var e = length(u) - 1f;
            isIn &= (e < .75f) & (e > -.85f);
            if (!any(isIn))
            {
                return vec3(0f);
            }

            var al = atan(u.y, u.x);
            var tw = .35f * sin((al * 2f) + loop.Twist);
            var a1 = Noise(vec2((e * 8f) + tw + (k * 5f), (al * 1.1f) - (_t * .25f) + (loop.Seed1 * 20)));
            var a2 = Noise(vec2((e * 23f) + (tw * 2f) + (a1 * .8f), (al * 1.9f) + (_t * .4f) + (loop.Seed3 * 20)));
            var a3 = Noise(vec2((e * 5f) + k, (al * 7f) + (a1 * .6f) - (_t * .55f) + (loop.Seed3 * 9)));
            var v = Threads(in loop, e, un, y, a1, a2, a3);
            return iif(isIn, mix(_promTint, _promHot, clamp((v * .24f) - .02f, 0f, .65f)) * (v * float.Lerp(1, 2.5f, _load)), vec3(0f));
        }

        private static F Threads(in Loop loop, F e, F un, F y, F a1, F a2, F a3)
        {
            var e2 = e * e;
            var dn = clamp(.42f + (.55f * a1) + (.55f * a2) + (.25f * a3), 0f, 1.6f);
            var v = ((Fade(-e2 * iif(e > 0f, 34f, 13f)) * (.05f + (1.5f * dn * dn))) + (.13f * Fade(e2 * -7f))) * smoothstep(.75f, .35f, e);
            v *= 1f - (Math.Min(loop.Open, 1) * .85f * smoothstep(.25f, .95f, un + (.35f * a3)));
            return v * smoothstep(-.06f, .03f, y) * mix(1.2f, .75f, saturate(un)) * loop.Strength;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private V3 Thrown(in Cloud cloud, F x, F along, F hh, F bend)
        {
            var q = (hh - (cloud.Front * (1f - (.9f * x * x)))) * cloud.Sharp;
            var isIn = (along > .72f) & (q < 3f);
            if (!any(isIn))
            {
                return vec3(0f);
            }

            var xs = x / (1f + (.9f * hh));
            var n1 = Noise(vec2((xs * 12f) + (cloud.K * 9f) + cloud.Id + (.8f * bend), (hh * 3.2f) - (cloud.Front * 4f)));
            var n2 = Noise(vec2((xs * 38f) + (n1 * 2.2f), (hh * 7f) - (cloud.Front * 9f) + (n1 * 1.5f)));
            var n3 = Noise(vec2((xs * 80f) + (n2 * 1.5f), (hh * 9f) - (cloud.Front * 12f) + n1));
            var lobe = (x / (.13f + (.22f * hh))) + (.35f * n1);
            q += .1f * n1 * cloud.Sharp;
            var v = Fade(-(lobe * lobe) - (q * q * iif(q > 0f, 1.3f, .22f))) * .9f;
            v *= .16f + (1.5f * pow(clamp(.46f + (.55f * n1) + (.42f * n2) + (.28f * n3), 0f, 1.5f), 2.2f));
            return iif(isIn, mix(_promTint, _coronaTint * 1.1f, smoothstep(.1f, 1.1f, hh) * .7f) * (v * cloud.Strength), vec3(0f));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private V3 Driven(in Shell shell, V2 d2, F hh)
        {
            var q = (hh - At(_fronts, shell.K, d2)) * shell.Sharp;
            if (all((q > 2.6f) | (q < -6f)))
            {
                return vec3(0f);
            }

            var v = Fade(-q * q * iif(q > 0f, 1.1f, .16f)) * shell.Strength;
            return mix(_red, _orange, Fade(q * q * -2f) * .6f) * (v * At(_streaks, shell.K, d2));
        }

        private V3 Background(V2 p, F hh)
        {
            var g = (p * 5f) + 20f;
            var cell = floor(g);
            var m = hash21(cell + 3.7f);
            var isStar = m > .42f;
            if (!any(isStar))
            {
                return vec3(0f);
            }

            var ds = (g - cell - (hash22(cell) * .7f) - .15f) * .2f;
            var size = mix(.0032f, .0046f, m);
            var m2 = m * m;

            // No thinner than a computed pixel, and dimmer in proportion
            var wide = max(size, .0032f * _starSize);
            var share = size / wide;
            var v = Fade(-dot(ds, ds) / (wide * wide)) * share * m2 * m2 * m * _starLight * smoothstep(.1f, .9f, hh);
            return iif(isStar, mix(_starWarm, _starCool, hash21(cell + 9.1f)) * v, vec3(0f));
        }

        /// <summary>The place of a direction in the tables: runs evenly enough round the circle, without atan.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector256<int> Place(V2 d)
        {
            var part = d.y / (abs(d.x) + abs(d.y));
            var round = iif(d.x < 0f, 3f - part, 1f + part);
            return Vector256.ConvertToInt32(clamp(round * (Directions / 4), 0f, Directions - 1).V);
        }

        private (F Broad, F Rays) Around(V2 d)
        {
            var i = Place(d);
            var t = _around;
            const int R = Directions;
            return (
                new(Vector256.Create(t[i[0]], t[i[1]], t[i[2]], t[i[3]], t[i[4]], t[i[5]], t[i[6]], t[i[7]])),
                new(Vector256.Create(t[i[0] + R], t[i[1] + R], t[i[2] + R], t[i[3] + R], t[i[4] + R], t[i[5] + R], t[i[6] + R], t[i[7] + R])));
        }

        private static F At(float[] t, float row, V2 d)
        {
            var i = Place(d) + Vector256.Create((int)row * Directions);
            return new(Vector256.Create(t[i[0]], t[i[1]], t[i[2]], t[i[3]], t[i[4]], t[i[5]], t[i[6]], t[i[7]]));
        }

        // ---- once a frame

        private void LookAround()
        {
            for (var i = 0; i < Directions; i += 8)
            {
                // The inverse of Place
                var at = new F(Vector256.Create(i, i + 1f, i + 2f, i + 3f, i + 4f, i + 5f, i + 6f, i + 7f)) * (4f / Directions);
                var y = iif(at < 2f, at - 1f, 3f - at);
                var x = (1f - abs(y)) * iif(at < 2f, 1f, -1f);
                var d = normalize(vec2(x, y));
                var s = (noise2(vec2((d.x * 2.3f) + 11f + (_t * .04f), (d.y * 2.3f) + 3f)) * .65f)
                    + (noise2(vec2((d.x * 5.1f) + 2f, (d.y * 5.1f) + 7f - (_t * .05f))) * .35f);
                var f1 = Noise(vec2((d.x * 14f) + (_t * .05f), (d.y * 14f) + 31f));
                var f2 = Noise(vec2((d.x * 31f) + 5f, (d.y * 31f) + (_t * .08f)));
                smoothstep(.22f, .8f, s).V.CopyTo(_around, i);
                ((.34f * f1) + (.2f * f2)).V.CopyTo(_around, i + Directions);
                foreach (var (k, front, _, _) in _shells)
                {
                    var n1 = Noise(vec2((d.x * 2.7f) + (k * 7f) + 3f, (d.y * 2.7f) + (front * .9f)));
                    var n2 = Noise(vec2((d.x * (10f + k)) + (n1 * 1.6f), (d.y * (10f + k)) - (front * .9f)));
                    var n3 = Noise(vec2((d.x * 33f) + (n2 * 1.8f) + (k * 5f), (d.y * 33f) - (front * 1.3f)));
                    var knots = clamp(.47f + (n1 * .55f) + (n2 * .32f) + (n3 * .42f), 0f, 1.6f);
                    var row = i + ((int)k * Directions);
                    ((front * (1f + (.34f * n1))) + (((.1f * n2) + (.05f * n3)) * (.4f + front))).V.CopyTo(_fronts, row);
                    (.1f + (1.5f * knots * knots)).V.CopyTo(_streaks, row);
                }
            }
        }

        private Flare[] Flares()
        {
            var strength = Smooth(.35f, .95f, _load) * 1.6f;
            var all = new List<Flare>();
            for (var k = 0; k < 3 && strength > 0; k++)
            {
                var f = (_t * (.19f + (.05f * k))) + (k * .37f);
                var id = MathF.Floor(f);
                var ph = f - id;
                var y = (Hash((id * 2.11f) + (k * 17.1f)) * 1.1f) - .55f;
                var (sin, cos) = MathF.SinCos((_t * .06f % Tau) + ((Hash((id * 1.37f) + (k * 31.7f)) - .5f) * 2));
                var ring = MathF.Sqrt(1 - (y * y));
                var e = Smooth(0, .1f, ph) * MathF.Exp(ph * -4) * (1 - Smooth(.8f, 1, ph)) * strength;
                if (e > .002f)
                {
                    all.Add(new(e, sin * ring, y, cos * ring, .02f + (.1f * ph)));
                }
            }

            return [.. all];
        }

        private Loop[] Loops()
        {
            var all = new List<Loop>();
            for (var k = 0; k < 5; k++)
            {
                var isTorn = k >= 3;
                var on = isTorn
                    ? Smooth(.55f + (.1f * (k - 3)), .8f + (.1f * (k - 3)), _load + (.25f * _warn))
                    : float.Lerp(.55f, 1, Smooth(0, .3f, _load));
                var f = (_t * (isTorn ? .115f : .045f + (.008f * k))) + (k * .31f) + .12f;
                var id = MathF.Floor(f);
                var ph = f - id;
                on *= Smooth(0, .14f, ph) * (1 - Smooth(.8f, 1, ph));
                if (on <= .001f)
                {
                    continue;
                }

                var h1 = Hash((id * 3.3f) + (k * 7.7f) + 1);
                var h3 = Hash((id * 5.9f) + (k * 3.1f) + 2);
                var place = k switch { 0 => .52f, 1 => 3.06f, 2 => 4.02f, 3 => 1.55f, _ => 5.35f };
                var (sin, cos) = MathF.SinCos(place + ((h1 - .5f) * .7f));
                var width = float.Lerp(.17f, .27f, h3) * float.Lerp(.8f, 1, _load);
                var open = ((isTorn ? 1 : .35f + (.65f * _wild)) * Smooth(.62f, 1, ph)) + (.6f * _crit);
                var height = width * float.Lerp(1, 1.65f, h1) * float.Lerp(.7f, 1.15f, _load) * (.35f + (.65f * Smooth(0, .35f, ph)))
                    * (1 + (.55f * _warn) + (.2f * _beat)) * (1 + (open * (isTorn ? 2.6f : .9f)));
                all.Add(new(
                    k, cos, sin, width, height, MathF.Sqrt(1 - (width * width)) - .02f, (h3 - .5f) * .55f,
                    (.18f + (.5f * _wild) + (.4f * _warn)) * width, (k * 2) - (_t * 1.5f % Tau), open, on,
                    (_t * .4f) + k, h1, h3, 9 / (.6f + (width * 2))));
            }

            return [.. all];
        }

        private Cloud[] Clouds()
        {
            var strength = Smooth(.62f, .95f, _load);
            var all = new List<Cloud>();
            for (var k = 0; k < 2 && strength > 0; k++)
            {
                var f = (_t * .16f) + (k * .5f);
                var id = MathF.Floor(f);
                var ph = f - id;
                var (sin, cos) = MathF.SinCos(Tau * Hash((id * 1.71f) + (k * 23.9f)));
                var fade = Smooth(0, .1f, ph) * (1 - ph) * (1 - ph) * 1.6f * 3.6f * strength;
                if (fade > .004f)
                {
                    all.Add(new(k, id, cos, sin, ph * 1.1f, 1 / (.05f + (.16f * ph)), fade));
                }
            }

            return [.. all];
        }

        private Shell[] Shells(float time)
        {
            var all = new List<Shell>();
            for (var k = 0; k < 3 && _warn > 0; k++)
            {
                var ph = Fract((time % 30 * .3f) + (k / 3f));
                var strength = (1 - ph) * (1 - ph) * Smooth(0, .08f, ph) * float.Lerp(.55f, 1.25f, _crit) * 1.25f * Math.Min(1, _warn * 4);
                if (strength > .004f)
                {
                    all.Add(new(k, ph * 1.5f, 1 / (.05f + (.13f * ph)), strength));
                }
            }

            return [.. all];
        }

        private V3 Ramp(V3 rest, V3 half, V3 full) =>
            _hot < .5f ? mix(rest, half, _hot / .5f) : mix(half, full, Smooth(.5f, .86f, _hot));

        private static (V3 Tint, V3 Shades) Stop(PixelInputs u, string slot, (float R, float G, float B) tint, (float R, float G, float B) shades)
        {
            const float Dim = .3f;
            var light = u.Tint(slot, tint.R, tint.G, tint.B);
            var dark = u.Tint(slot, tint.R * MathF.Pow(Dim, shades.R), tint.G * MathF.Pow(Dim, shades.G), tint.B * MathF.Pow(Dim, shades.B));
            F Shade(F l, F d) => Math.Clamp(MathF.Log(MathF.Max(d[0], 1e-5f) / MathF.Max(l[0], 1e-5f)) / MathF.Log(Dim), .3f, 4);
            return (light, vec3(Shade(light.x, dark.x), Shade(light.y, dark.y), Shade(light.z, dark.z)));
        }

        private static float Hash(float x) => hash11(x)[0];

        private static float Fract(float x) => x - MathF.Floor(x);

        private static float Bell(float x) => MathF.Exp(-x * x);

        private static float Smooth(float from, float to, float x)
        {
            x = Math.Clamp((x - from) / (to - from), 0, 1);
            return x * x * (3 - (2 * x));
        }

        private static F Fourth(F x)
        {
            x *= x;
            return x * x;
        }

        private static F Eighth(F x)
        {
            x = Fourth(x);
            return x * x;
        }

        /// <summary>exp for light that dies away: stops far below what shows, before numbers so small that the processor crawls.</summary>
        private static F Fade(F x) => exp(max(x, -30f));

        private static F Noise(V3 p) => (noise3(p) * 2f) - 1f;

        private static F Noise(V2 p) => (noise2(p) * 2f) - 1f;

        private static V3 Turned(V3 p) => vec3(
            (.36f * p.x) + (.48f * p.y) - (.8f * p.z), (.6f * p.y) - (.8f * p.x), (.48f * p.x) + (.64f * p.y) + (.6f * p.z));
    }
}
