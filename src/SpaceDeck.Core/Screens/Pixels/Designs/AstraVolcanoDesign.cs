using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using SpaceDeck.Core.Screens.Art;
using static SpaceDeck.Core.Screens.Pixels.Glsl;

namespace SpaceDeck.Core.Screens.Pixels.Designs;

/// <summary>
/// Stromboli: a distant volcanic island at night that grows into a close view of a lava fountain. Every clot flies on its own
/// parabola: the parabolas of a few heights are solved backwards for each pixel, which gives a clot's direction and age. Heat
/// opens channels of lava in the mountain; a warning brings lightning on one side, critical on both.
/// </summary>
internal sealed class AstraVolcanoDesign : IPixelDesign
{
    public string Id => "astra-volcano";

    public string Name => "Astra Volcano";

    public string Group => "Astra";

    public int Order => 112;

    public IReadOnlyList<ArtColour> Colours { get; } =
    [
        new("lava", "Lava", "#FF9A3C"),
        new("smoke", "Smoke", "#4A5062"),
        new("sky", "Night", "#1A2438"),
    ];

    public IPixelFrame Begin(PixelInputs u) => new Frame(u);

    /// <summary>The clots thrown to one height.</summary>
    private sealed class Shell(float peak, float spread, float across, float along, float shift, float seed, float heat, float gain, float px, bool rises)
    {
        public readonly float Peak = peak;
        public readonly bool Rises = rises;
        public readonly float Flat = .9f / ((spread * spread) + .12f);
        public readonly float Narrow = 1 / (spread * spread);
        public readonly float Along = along;
        public readonly float Shift = shift;
        public readonly float Seed = seed;
        public readonly float Warm = 1.10f + heat;
        public readonly float Gain = gain;
        public readonly float Up = across;
        public readonly float Down = across * 1.7f;
        public readonly float UpWidth = .62f * px * across;
        public readonly float DownWidth = .62f * px * across * 1.7f;
    }

    private sealed class Frame : IPixelFrame
    {
        private const float Horizon = -.335f;
        private const int Row = 7; // numbers a row of a bolt's path

        private readonly float _load;
        private readonly float _zoom;
        private readonly float _px;
        private readonly float _light; // the fire's strength now
        private readonly float _electric;
        private readonly float _wind;
        private readonly float _peak;
        private readonly float _fireTop;
        private readonly float _smokeSway;
        private readonly float _smokeEnd;
        private readonly float _meltWarm;
        private readonly float _starGain;
        private readonly float _pixel;
        private readonly (float Sky, float SeaA, float SeaB, float Lava, float Rise, float Smoke0, float Smoke1, float Smoke2, float Smoke3, float Gust, float Fray, float Jet) _move;
        private readonly (float Width, float Reach, float Warm, float Gain, float Halo) _stream;
        private readonly (float Right, float Left, float Phase) _bolt;
        private readonly Shell[] _shells;
        private readonly float[] _rightBolt = []; // per row: where the lightning, its forks and its glow are
        private readonly float[] _leftBolt = [];

        private readonly V3 _ember;
        private readonly V3 _orange;
        private readonly V3 _gold;
        private readonly V3 _white;
        private readonly V3 _skyGlow;
        private readonly V3 _seaGlow;
        private readonly V3 _airGlow;
        private readonly V3 _rockGlow;
        private readonly V3 _rimGlow;
        private readonly V3 _streamGlow;
        private readonly V3 _smokeGlow;
        private readonly V3 _smokeDeep;
        private readonly V3 _smokeDark;
        private readonly V3 _smokeSky;
        private readonly V3 _skyHigh;
        private readonly V3 _skyLow;
        private readonly V3 _star;
        private readonly V3 _sea;
        private readonly V3 _rock;
        private readonly V3 _flashSky;
        private readonly V3 _flashRock;
        private readonly V3 _flashSmoke;

        public Frame(PixelInputs u)
        {
            var (load, heat, alarm) = (Math.Clamp(u.Load, 0, 1), Math.Clamp(u.Heat, 0, 1), Math.Clamp(u.Alarm, 0, 1));
            var t = u.Flow % 8192;
            var fly = (u.Flow + (.4f * u.Time)) % 16384; // what flies falls also at idle: not in slow motion
            var turn = u.Time % 64 * .0981747704f;
            var scale = .25f + (.80f * load);
            _pixel = u.PixelSize;
            _load = load;
            _zoom = 1 / scale;
            _px = u.PixelSize / (scale * PixelInputs.Res);
            _light = (.62f + (.70f * load) + (.2f * heat)) * (.88f + (.09f * MathF.Sin(2.1f * t)) + (.05f * MathF.Sin((3.7f * t) + 1.3f)));
            // The lightning always stands there; the flashes only add to it: a glance between two must be enough.
            var flash = MathF.Pow(.5f + (.5f * MathF.Sin((83 * turn) + (.81f * MathF.Sin(31 * turn)))), 12);
            var flash2 = MathF.Pow(.5f + (.5f * MathF.Cos((109 * turn) + .26f)), 18);
            _electric = alarm * (.6f + (.6f * flash) + (.3f * flash2));
            _wind = .10f + (.05f * MathF.Sin(.31f * t));
            _peak = .36f + (.24f * load) + (.05f * heat) + (.04f * alarm);
            _fireTop = 1.6f * _peak;
            _smokeSway = 1.3f * t;
            _smokeEnd = .45f + (.3f * load);
            _meltWarm = .14f + (.10f * heat);
            _starGain = MathF.Max(0, 1 - (1.45f * load)) * .30f / MathF.Max(1, u.PixelSize * .8f);
            _move = (.02f * t, .21f * t, .5f * t, 1.6f * t, .34f * t, .1f * t, .10f * t, .35f * t, .65f * t, .8f * t, 2.3f * fly, 3.1f * fly);
            _stream = (.022f + (.060f * heat) + (.035f * load), .10f + (.22f * load) + (.28f * heat), .60f + (.12f * heat),
                .40f + (.6f * heat) + (.3f * load), .35f + (.6f * heat));
            _bolt = (MathF.Min(1, 2 * alarm) * (1.1f + (.9f * flash) + (.4f * flash2)),
                Math.Clamp((alarm - .53f) / .47f, 0, 1) * (1.1f + flash2 + (.4f * flash)),
                (.42f * MathF.Sin(13 * turn)) + (.17f * MathF.Cos(29 * turn)));
            _shells =
            [
                new(_peak * 1.02f, .40f, 17, 30, 5.0f * fly, 3.7f, .10f * heat, 1, _px, true),
                new(_peak * 1.34f, .33f, 19, 38, 6.2f * fly, 41.3f, .08f * heat, 1, _px, true),
                new(_peak * .50f, .72f, 14, 30, 5.3f * fly, 59.9f, .02f * heat, 1, _px, false),
                new(_peak * 1.16f, .80f, 9, 15, 2.5f * fly, 77.7f, .16f * heat, 1.5f, _px, true),
                .. _pixel > 1.9f ? Array.Empty<Shell>() : [new(_peak * .74f, .52f, 15, 34, 5.6f * fly, 17.1f, .06f * heat, 1, _px, false)], // nobody misses it in a small picture
            ];

            if (alarm > 0)
            {
                _rightBolt = Path(1, _bolt.Phase);
                _leftBolt = _bolt.Left > 0 ? Path(-1, _bolt.Phase + 13.17f) : [];
            }

            _ember = u.Tint("lava", .30f, .012f, .001f);
            _orange = u.Tint("lava", 1f, .17f, .012f);
            _gold = u.Tint("lava", 1.35f, .56f, .10f);
            _white = u.Tint("lava", 1.75f, 1.22f, .58f);
            _skyGlow = u.Tint("lava", .120f, .021f, .0040f) * (_light * 1.5f);
            _seaGlow = u.Tint("lava", .27f, .060f, .010f) * _light;
            _airGlow = u.Tint("lava", .50f, .070f, .009f) * (_light * .55f);
            _rockGlow = u.Tint("lava", .105f, .017f, .0035f) * _light;
            _rimGlow = u.Tint("lava", .55f, .095f, .014f) * _light;
            _streamGlow = u.Tint("lava", .20f, .026f, .003f) * _stream.Halo;
            _smokeGlow = u.Tint("lava", .95f, .150f, .024f) * (_light * 1.15f);
            _smokeDeep = u.Tint("lava", .30f, .030f, .003f) * (_light * 1.15f);
            _smokeDark = u.Tint("smoke", .0040f, .0046f, .0065f);
            _smokeSky = u.Tint("smoke", .050f, .060f, .085f) * (1 - (.35f * load));
            _skyHigh = u.Tint("sky", .0016f, .0030f, .0062f) * (1 - (.45f * load));
            _skyLow = u.Tint("sky", .010f, .018f, .034f) * (1 - (.45f * load));
            _star = u.Tint("sky", .55f, .68f, 1f) * _starGain;
            _sea = u.Tint("sky", .0040f, .0075f, .0135f) * (1 - (.4f * load));
            _rock = u.Tint("sky", .0040f, .0060f, .0105f) * (1.3f - (.6f * load));
            _flashSky = vec3(.030f, .036f, .075f) * _electric;
            _flashRock = vec3(.10f, .12f, .21f) * _electric;
            _flashSmoke = vec3(.19f, .22f, .42f) * _electric;
        }

        public V3 Shade(V2 at)
        {
            var uv = (at * (1 / PixelInputs.Res)) - .5f;
            var x = uv.x * _zoom;
            var y = (uv.y * _zoom) + .295f;
            var ax = abs(x);
            var c = y[0] < Horizon ? Sea(x, Horizon - y) : Sky(uv, x, y);

            // The mountain, where its ridge can reach.
            var side = max(ax - .060f, 0f);
            var ridge = side * ((side * .10f) - .50f);
            if (any(y < ridge + .045f))
            {
                var land = Mountain(ref c, x, y, ax, ridge);
                if (all((land > .99f) & (y < -.29f)))
                {
                    return Film(Lightning(c, x, y[0], at.y[0]));
                }
            }

            if (any(y > -.02f))
            {
                c = Smoke(c, x, y);
            }

            if (any((y < _fireTop) & (y > -.29f)))
            {
                c = Fountain(c, x, y);
            }

            return Film(Lightning(c, x, y[0], at.y[0]));
        }

        private V3 Sky(V2 uv, F x, F y)
        {
            var high = max(y - Horizon, 0f);
            var haze = noise2(vec2((uv.x * 2.6f) + _move.Sky, (uv.y * 7f) + 3f));
            var c = mix(_skyHigh, _skyLow, exp(high * -1.7f)) * (.45f + (.75f * haze));
            var up = .85f * (y - .10f);
            var glow = 1f / (1f + (22f * ((x * x) + (up * up))));
            c = c + (_skyGlow * (glow * glow)) + (_flashSky * (.25f + (.75f * haze)));
            return _load < .7f ? c + Stars(uv, high) : c;
        }

        private V3 Stars(V2 uv, F high)
        {
            var place = uv * 34f;
            var cell = floor(place);
            var h = hash22(cell + 3.7f);
            var bright = smoothstep(.86f, 1f, fract((h.x * 9.7f) + (h.y * 5.1f)));
            if (all(bright <= 0f))
            {
                return vec3(0f);
            }

            var d = place - cell - .15f - (vec2(fract(h.x * 13.7f), fract(h.y * 17.3f)) * .7f);
            return _star * (exp(dot(d, d) * -(260f / MathF.Max(1, _pixel * _pixel * .64f))) * bright * smoothstep(.05f, .8f, high));
        }

        private V3 Sea(F x, F far)
        {
            var near = 1f / (.12f + far);
            var deep = 1f / (.03f + far);
            var wave = noise2(vec2(x * 9f * near, (deep * 2.2f) - _move.SeaA)) - .5f;
            var ripple = noise2(vec2((x * 30f * near) + 7f, (deep * 7f) + _move.SeaB)) - .5f;
            var g = x / (.13f + (.55f * far) + (.10f * wave));
            var fade = exp(far * -3f);
            return (_sea * (fade * (1f + (1.1f * wave) + (.9f * ripple))))
                + (_seaGlow * (exp(-(g * g)) * fade * max(.32f + (1.5f * (wave + ripple)), 0f)))
                + (_flashSky * (.4f + wave + ripple));
        }

        /// <summary>Lays the mountain over what is behind it; returns how much of a pixel it covers.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private F Mountain(ref V3 c, F x, F y, F ax, F ridge)
        {
            var r0 = noise2(vec2((x * 9f) + 3.19f, 41.3f)) - .5f;
            var r1 = noise2(vec2((x * 33f) + 1.82f, 72.6f)) - .5f;
            var r2 = _pixel > 1.9f ? 0f : noise2(vec2(x * 107f, 91.7f)) - .5f;
            var top = ridge + (((.046f * r0) + (.018f * r1) + (.008f * r2)) * smoothstep(.03f, .30f, ax)) + (.010f * r1) - .004f;
            var out2 = min(ax * ax, 1f);
            var shore = -.485f + (.10f * out2) - (.016f * r0) - (.007f * r1);
            var land = smoothstep(_px, -_px, y - top) * smoothstep(-_px, _px, y - shore);
            if (any(land > .001f))
            {
                c = mix(c, Ground(x, y, ax, top, r1 + .5f), land);
            }

            return land;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private V3 Ground(F x, F y, F ax, F top, F edge)
        {
            var down = max(-y, 0f);
            var r = x / (.075f + (1.15f * down));
            var p = vec2(r * 3.1f, down * 10.2f);
            var s0 = noise2(p + 2.86f);
            var s1 = noise2((p * 2.58f) + (s0 * 1.9f));
            var s2 = noise2((p * 6.21f) + (s1 * 2.1f));
            var s3 = noise2((p * 15.2f) + (s2 * 2.3f));
            var rock = (.34f * s0) + (.30f * s1) + (.22f * s2) + (.14f * s3);
            var facing = s1 - s0 + (.7f * (s2 - s1)) + .35f;
            var relief = .10f + (2.2f * rock * rock * rock);
            var c = _rock * (relief * (1f + (.6f * facing)));
            c += _rockGlow * (exp((down * -4.6f) - (ax * 1.7f)) * relief * max(.25f + facing, 0f));
            if (_electric > 0)
            {
                c += _flashRock * (relief * max(facing, .1f) * exp(down * -1.2f));
            }

            var rim = (top - y) * (1 / (.007f + _px));
            c += _rimGlow * (exp(-(rim * rim) - (5.5f * ax)) * (.25f + edge));
            var run = 1f - smoothstep(.35f * _stream.Reach, 1.35f * _stream.Reach, down + (.10f * (s1 - .5f)));
            return any(run > 0f)
                ? c + Streams(r + (.44f * (s0 - .5f)) + (.21f * (s1 - .5f)) + (.09f * (s2 - .5f)) + (.035f * (s3 - .5f)), down, s2, rock, run)
                : c;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private V3 Streams(F ravine, F down, F stone, F rock, F run)
        {
            var c0 = abs(ravine + .30f + (.13f * sin(down * 9f)));
            var c1 = abs(ravine - .62f + (.15f * sin((down * 13f) + 1.3f)));
            var c2 = abs(ravine + 1.08f - (.17f * cos(down * 12f)));
            var w = _stream.Width * (1f - (.55f * smoothstep(0f, _stream.Reach, down)));
            var k = 1f / w;
            var (g0, g1, g2) = (c0 * k, c1 * k * 1.25f, c2 * k * 1.4286f);
            var molten = exp(-(g0 * g0)) + (.8f * exp(-(g1 * g1))) + (.6f * exp(-(g2 * g2)));
            var halo = exp(-min(c0, min(c1, c2)) / ((2.6f * w) + .05f));
            var crust = smoothstep(.30f, .66f, .5f * (stone + noise2(vec2(ravine * 9f, (down * 34f) - _move.Lava))));
            var warm = _stream.Warm - (down * (.50f / _stream.Reach)) + (.42f * (crust - .5f));
            return (Body(warm) * (molten * (.16f + crust) * run * _stream.Gain)) + (_streamGlow * (halo * run * (.4f + rock)));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private V3 Smoke(V3 c, F x, F y)
        {
            var h = max(y, 0f);
            var width = .13f + (.50f * h);
            var centre = (_wind * h) + (.20f * h * h / (1f + h)) + (.02f * sin(_smokeSway - (7f * h)) * smoothstep(0f, .3f, h));
            var qx = (x - centre) / width;
            var env = abs(qx);
            if (all(env > 1.6f))
            {
                return c;
            }

            var qy = (log(width) * 2f) - _move.Rise;
            var n = noise2(vec2((qx * 1.1f) + 4f, (qy * 1.1f) + _move.Smoke0));
            var edge = 1.30f - (env * env * .85f) + (.7f * (n - .5f)) - (1.25f * smoothstep(_smokeEnd, _smokeEnd + 1.05f, h));
            var near = smoothstep(.03f, .26f, h + (.10f * env));

            // Billows are 0.86 at most: never enough here.
            if (all((edge < -.59f) | (near <= 0f)))
            {
                return c;
            }

            var billows = Billows((qx * 1.05f) + (.30f * n) + (.17f * sin((qy * 2.9f) + (3f * n))), (qy * 1.05f) + (.15f * sin((qx * 3.3f) + (5f * n))), n);
            var opacity = smoothstep(0f, .55f, edge + (1.9f * (billows.x - .55f))) * near;
            if (all(opacity <= 0f))
            {
                return c;
            }

            var normal = normalize(vec3((qx * .75f) - (billows.y * .75f), billows.z * -.75f, 1.05f));
            return mix(c, Ash(x, y, centre, billows.x, normal), opacity * .95f);
        }

        /// <summary>Four octaves, each turned against the last one (no grid in the smoke): height and slope.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private V3 Billows(F x, F y, F n)
        {
            var b0 = Billow(vec2((.8f * x) - (.6f * y) + 3.1f, (.6f * x) + (.8f * y) + 3.1f));
            var (cx, cy) = ((x * 2.3f) + (.25f * n), (y * 2.3f) - (.1f * n));
            var b1 = Billow(vec2((.28f * cx) + (.96f * cy) + 7.7f + _move.Smoke1, (.28f * cy) - (.96f * cx)));
            var b2 = Billow(vec2((4.784f * x) + (2.028f * y) + 1.3f, (4.784f * y) - (2.028f * x) - _move.Smoke2));
            var b3 = _pixel > 1.9f ? vec3(.6f, 0f, 0f) : Billow(vec2((7.5f * x) - (10f * y) + 5.9f + _move.Smoke3, (10f * x) + (7.5f * y) - _move.Smoke3));
            return new(
                (.40f * b0.x) + (.28f * b1.x) + (.20f * b2.x) + (.12f * b3.x),
                (.56f * b0.y) + (.42f * b0.z) + (.1736f * b1.y) - (.5952f * b1.z) + (.46f * b2.y) - (.195f * b2.z) + (.216f * b3.y) + (.288f * b3.z),
                (.56f * b0.z) - (.42f * b0.y) + (.5952f * b1.y) + (.1736f * b1.z) + (.195f * b2.y) + (.46f * b2.z) - (.288f * b3.y) + (.216f * b3.z));
        }

        private V3 Ash(F x, F y, F centre, F billow, V3 normal)
        {
            var (tx, ty) = (centre - x, .10f - y);
            var far = sqrt((tx * tx) + (ty * ty)) + .05f;
            var under = max((((normal.x * tx) + (normal.y * ty)) * .92f / far) + (normal.z * .40f), 0f);
            var sky = max((normal.x * -.50f) + (normal.y * .74f) + (normal.z * .45f), 0f);
            var close = 1f / (1f + (4.5f * far * far));
            close *= close;
            var crevice = (1f - billow) * (1f - billow);
            var c = _smokeDark + (_smokeSky * (sky * (.10f + (1.2f * billow * billow))))
                + (_smokeGlow * (under * (.15f + (1.2f * billow * billow)) * close)) + (_smokeDeep * (crevice * close));
            return _electric > 0
                ? c + (_flashSmoke * ((.10f + (.9f * sky) + (.6f * crevice)) * exp(length(vec2(x - .05f, y - .50f)) * -3f)))
                : c;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private V3 Fountain(V3 c, F x, F y)
        {
            var n = noise2(vec2((x * 3.1f) + 3.3f, (y * 2.4f) - _move.Gust + 3.3f));
            var lift = .90f + (.24f * n);
            var fire = vec2(0f);
            if (any(y > -.03f))
            {
                var cover = Melt(x, y, n, ref fire);
                c *= 1f - (.7f * cover);
            }

            foreach (var shell in _shells)
            {
                Clots(shell, x, y, shell.Seed > 77 ? 1f : lift, ref fire);
            }

            var high = max(y - .02f, 0f) * .55f;
            var air = exp(sqrt((x * x * 1.69f) + (high * high)) * -7f) * (.4f + (1.1f * n))
                * smoothstep(-.16f, .01f, y) * smoothstep(_fireTop, .9f * _peak, y);
            c += _airGlow * air;
            return any(fire.x > .001f) ? c + (Body(fire.y / (fire.x + 1e-4f)) * (fire.x * _light)) : c;
        }

        /// <summary>The jets that haven't torn into clots yet, in flight coordinates; returns how much they cover.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private F Melt(F x, F y, F n, ref V2 fire)
        {
            var peak = max(_peak * (.95f + (.58f * n)) * (1f - (x * x * (1.1667f / (_peak * _peak)))), .02f);
            var left = 1f - (max(y, 0f) / peak);
            var s = .5f - (.5f * sqrt(max(left, 0f)));
            var isIn = (left > 0f) & (y > -.03f) & (abs(x - (.4f * _wind * s)) < (s * 1.40f) + .085f);
            if (!any(isIn))
            {
                return 0f;
            }

            var fray = noise2(vec2((x * 13f) + 9.1f, (y * 8f) - _move.Fray + 9.1f));
            var k = (x - (.4f * _wind * s) + (.10f * (fray - .5f) * s)) / ((s * .62f) + .040f);
            var tau = (s * sqrt(peak) * 15f) - _move.Jet;
            var m0 = noise2(vec2((k * 2.1f) + 3f + (.6f * fray), (tau * .55f) + (.6f * fray)));
            var m1 = noise2(vec2((k * 5f) + (1.2f * m0) + (.45f * tau) + 17f, (tau * 1.4f) - (1.3f * k) + 17f));
            var m2 = noise2(vec2((k * 11f) + (1.5f * m1) - (1.2f * tau) + 31f, (tau * 3.3f) + (3.5f * k) + 31f));
            var m3 = noise2(vec2((k * 24f) + (1.7f * m2) + (2.6f * tau) + 5f, (tau * 7.6f) - (7f * k) + 5f));
            var m = (.32f * m0) + (.28f * m1) + (.23f * m2) + (.17f * m3) - .5f;
            var melt = 1.12f - (.72f * k * k) - (2.7f * s) + ((1.7f + (4.8f * s)) * m);
            var cover = smoothstep(0f, .62f, melt) * smoothstep(-.024f, .008f, y) * smoothstep(0f, .42f, left);
            cover = iif(isIn, cover, 0f);
            var warm = _meltWarm + (.60f * melt) + ((.55f + (1.8f * s)) * ((.55f * m2) + (.6f * m3) - .575f));
            var light = cover * (.22f + (.75f * max(melt, 0f)));
            fire = vec2(light, light * warm);
            return cover;
        }

        /// <summary>One height's clots, going up and coming down: adds their light, and light × temperature.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void Clots(Shell shell, F x, F y, F lift, ref V2 fire)
        {
            if (y[0] > shell.Peak * 1.15f)
            {
                return;
            }

            var peak = lift * shell.Peak / (1f + (x * x * shell.Flat)); // a flat throw stays low
            var left = 1f - (y / peak);
            if (all(left <= 0f))
            {
                return;
            }

            var half = .5f * sqrt(max(left, 0f));
            var root = sqrt(peak);
            var fade = smoothstep(0f, .10f, left) * smoothstep(-.29f, -.02f, y) * shell.Gain;
            if (shell.Rises && y[0] >= 0)
            {
                Flight(shell, x, .5f - half, root, fade, shell.Up, shell.UpWidth, shell.Along, shell.Shift, shell.Seed - 1, ref fire);
            }

            Flight(shell, x, .5f + half, root, fade, shell.Down, shell.DownWidth, shell.Along * 1.3f, shell.Shift * 1.3f, shell.Seed + 1, ref fire);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void Flight(Shell shell, F x, F s, F root, F fade, float across, float width, float along, float shift, float seed, ref V2 fire)
        {
            var open = 1f / (s + .05f);
            var k = (x - (_wind * s * s)) * open;
            var off = k * k * shell.Narrow;
            if (all(off > 3.9f))
            {
                return;
            }

            var dense = smoothstep(3.9f, .9f, off);
            var tau = (s * root * along) - shift;
            var kx = (k * across) + shell.Seed;
            var column = floor(kx);
            var ky = tau + (fract(column * .618034f) * 7f);
            var row = floor(ky);
            var h = hash22(vec2(column + seed, row + seed));
            var big = fract((h.x * 7.13f) + (h.y * 3.7f));
            var size = .045f + (.085f * big * big);
            var w = 1f / min(max(open * width, size), .15f);
            var dx = (kx - column - .27f - (.46f * h.x)) * w;
            var dy = (ky - row - .40f - (.20f * h.y)) * 6f;
            var g = max(1f - (.25f * ((dx * dx) + (dy * dy))), 0f);
            var isLit = (g > 0f) & (big > .25f);
            if (!any(isLit))
            {
                return;
            }

            g *= g;
            var burst = .55f + (.75f * Wave((tau * (.067f * shell.Along / along)) + shell.Seed + (.8f * k)) * Wave((tau * (.043f * shell.Along / along)) - (1.1f * k)));
            var light = g * g * size * w * smoothstep(.25f, 1f, big) * max(burst, 0f) * dense * (3.6f - (2.6f * s)) * fade;
            var warm = shell.Warm - (.86f * s * (.55f + root));
            fire = vec2(fire.x + light, fire.y + (light * warm));
        }

        /// <summary>
        /// Lightning's way down, row by row, for all rows from half a screen under the picture to half a screen over it (pictures
        /// that are higher than wide): its x, the x of its two forks, and twice what its glow follows (<see cref="Soften"/>).
        /// </summary>
        private float[] Path(float side, float phase)
        {
            var rows = (int)(2 * PixelInputs.Res / _pixel);
            var path = new float[(rows + 8) * Row];
            for (var i = 0; i < rows; i += 8)
            {
                var row = new F(Vector256.Create(0f, 1, 2, 3, 4, 5, 6, 7)) + i;
                var z = (.60f - ((((((row + .5f) * _pixel) - (PixelInputs.Res / 2)) * (1 / PixelInputs.Res)) - .5f) * _zoom) - .295f) * (1 / .86f);
                var n1 = noise2(vec2((z * 16f) + phase, 31.2f * side)) - .5f;
                var n2 = noise2(vec2((z * 49f) + phase, 43.4f * side)) - .5f;
                var axis = (side * (.07f + (.40f * z) + (.09f * sin(3.42f * z)))) + (.16f * (noise2(vec2((z * 5f) + phase, 17.7f * side)) - .5f)) + (.075f * n1)
                    + (.034f * n2) + (.014f * (noise2(vec2((z * 133f) + phase, 62.8f * side)) - .5f));
                var fork1 = axis - (side * max(z - .30f, 0f) * .55f) + (.05f * n1 * step(.3f, z)) + (.03f * n2);
                var fork2 = axis + (side * max(z - .52f, 0f) * .42f) + (.04f * n2);
                for (var k = 0; k < 8; k++)
                {
                    var at = (i + k) * Row;
                    (path[at], path[at + 1], path[at + 2]) = (axis[k], fork1[k], fork2[k]);
                }
            }

            Soften(path, 3, .014f);
            Soften(path, 5, .05f);
            return path;
        }

        /// <summary>
        /// The bolt without its jags, for a glow of about that reach: x, and what makes a distance along the row one from the
        /// bolt. Beside the jagged bolt itself every row's glow would start somewhere else: horizontal streaks, no halo.
        /// </summary>
        private void Soften(float[] path, int to, float reach)
        {
            var rows = path.Length / Row;
            var around = Math.Max(1, (int)MathF.Round(reach / _px));
            var sums = new double[rows + 1];
            var soft = new float[rows];
            for (var i = 0; i < rows; i++)
            {
                soft[i] = path[i * Row];
            }

            for (var pass = 0; pass < 2; pass++)
            {
                for (var i = 0; i < rows; i++)
                {
                    sums[i + 1] = sums[i] + soft[i];
                }

                for (var i = 0; i < rows; i++)
                {
                    var (from, end) = (Math.Max(0, i - around), Math.Min(rows, i + around + 1));
                    soft[i] = (float)((sums[end] - sums[from]) / (end - from));
                }
            }

            for (var i = 0; i < rows; i++)
            {
                var (from, end) = (Math.Max(0, i - around), Math.Min(rows - 1, i + around));
                var slope = (soft[end] - soft[from]) / ((end - from) * _px);
                (path[(i * Row) + to], path[(i * Row) + to + 1]) = (soft[i], 1 / MathF.Sqrt(1 + (slope * slope)));
            }
        }

        /// <summary>Lightning in front of a picture; all eight pixels are in one row.</summary>
        private V3 Lightning(V3 c, F x, float y, float row)
        {
            var z = (.60f - y) * (1 / .86f);
            if (_electric <= 0 || z is < 0 or > 1)
            {
                return c;
            }

            var i = Row * Math.Clamp((int)((row + (PixelInputs.Res / 2)) / _pixel), 0, (int)(2 * PixelInputs.Res / _pixel) - 1);
            var light = Bolt(x, z, _rightBolt, i) * _bolt.Right;
            if (_bolt.Left > 0)
            {
                light += Bolt(x, z, _leftBolt, i) * _bolt.Left;
            }

            return c + (vec3(.62f, .72f, 1.15f) * light);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private F Bolt(F x, float z, float[] path, int i)
        {
            var d = abs(x - path[i]);
            if (all(d > .34f))
            {
                return 0f;
            }

            var w = .0026f + (.7f * _px);
            var core = d * (1 / w);
            var near = abs(x - path[i + 3]) * path[i + 4];
            var wide = abs(x - path[i + 5]) * path[i + 6];
            var o = (2.6f * exp(-(core * core))) + (.40f * exp(near * (-1 / .013f))) + (.07f * exp(wide * (-1 / .06f)));
            o += Fork(x - path[i + 1], w) * (.8f * Ease(.30f, .32f, z) * (1 - Ease(.40f, .72f, z)));
            o += Fork(x - path[i + 2], w) * (.6f * Ease(.52f, .54f, z) * (1 - Ease(.6f, .85f, z)));
            return o * (Ease(0, .10f, z) * (1 - Ease(.93f, 1, z))) * (1f - smoothstep(.27f, .34f, d));
        }

        private static F Fork(F d, float width)
        {
            var f = d * (1 / (.6f * width));
            return exp(-(f * f));
        }

        private static float Ease(float from, float to, float x)
        {
            var t = Math.Clamp((x - from) / (to - from), 0, 1);
            return t * t * (3 - (2 * t));
        }

        /// <summary>Incandescent rock: dark red, orange, gold, white.</summary>
        private V3 Body(F t)
        {
            var c = mix(_ember, _orange, smoothstep(0f, .38f, t));
            c = mix(c, _gold, smoothstep(.3f, .68f, t));
            return mix(c, _white, smoothstep(.62f, 1.05f, t));
        }

        private static F Wave(F x) => (abs(fract(x) - .5f) * 4f) - 1f;

        /// <summary>Noise folded into billows, with its slope.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static V3 Billow(V2 p)
        {
            var i = floor(p);
            var f = p - i;
            var (x0, x1) = (fract(i.x * .1031f), fract((i.x + 1f) * .1031f));
            var (y0, y1) = (fract(i.y * .1031f), fract((i.y + 1f) * .1031f));
            var a = Corner(x0, y0);
            var b = Corner(x1, y0);
            var c = Corner(x0, y1);
            var e = Corner(x1, y1);
            var sx = f.x * f.x * (3f - (2f * f.x));
            var sy = f.y * f.y * (3f - (2f * f.y));
            var low = mix(a, b, sx);
            var high = mix(c, e, sx);
            var v = (2f * mix(low, high, sy)) - 1f;
            var root = sqrt((v * v) + .02f);
            var slope = v / root * -12f;
            return new(1f - root, slope * f.x * (1f - f.x) * mix(b - a, e - c, sy), slope * f.y * (1f - f.y) * (high - low));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static F Corner(F x, F y)
        {
            var d = (x * (x + 66.66f)) + (y * (x + x + 33.33f));
            return fract((x + y + d + d) * (x + d));
        }

        /// <summary>Film: the shoulder, then x^(1/2.2) as a fit of roots (good to 2/255).</summary>
        private static V3 Film(V3 c) => vec3(Film(c.x), Film(c.y), Film(c.z));

        private static F Film(F c)
        {
            c = max(c, 0f);
            c = min(c * ((2.51f * c) + .03f) / ((c * ((2.43f * c) + .59f)) + .14f), 1f);
            var root = sqrt(c);
            return root * (1.2695f - (root * (0.5632f - (root * 0.3069f))));
        }
    }
}
