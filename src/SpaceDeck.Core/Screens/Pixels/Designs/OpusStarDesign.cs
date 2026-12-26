using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using SpaceDeck.Core.Screens.Art;
using static SpaceDeck.Core.Screens.Pixels.Glsl;

namespace SpaceDeck.Core.Screens.Pixels.Designs;

/// <summary>
/// A star seen from a solar observatory: boiling, darker towards its limb, turning as a sphere, with a corona, prominences and
/// flares. With the load grow its radius, its heat (ember to white-gold), the boiling, the prominences and the loops that tear
/// off. A warning opens black spots and makes it throb; critical is a dark crust with glowing cracks, shock shells and two jets.
/// </summary>
/// <remarks>
/// Smooth noise is worked out once a frame on two grids: the surface's on an equal-area map of the hemisphere, the corona's by
/// angle and height. Only the granules and the prominences are noise per pixel.
/// </remarks>
internal sealed class OpusStarDesign : IPixelDesign
{
    public string Id => "opus-star";

    public string Name => "Opus Star";

    public string Group => "Opus";

    public int Order => 101;

    public IReadOnlyList<ArtColour> Colours { get; } =
    [
        new("star", "Star", "#F2A04C"),
        new("blaze", "Full load", "#FFE3C2"),
        new("corona", "Corona", "#93A7CC"),
        new("flares", "Eruptions", "#FF9670"),
    ];

    public IPixelFrame Begin(PixelInputs u) => new Frame(u);

    private sealed class Frame : IPixelFrame
    {
        private const float Tau = MathF.Tau;
        private const int MapSize = 144;
        private const int MaxColumns = 1024;
        private const int MaxRows = 40;
        private const int BendColumns = 96;
        private const int BendRows = 24;
        private const float BendPerUnit = 5;
        private const float RowsPerUnit = 12;
        private const float Far = 3; // radii above the limb where the streamers have long ended

        // A render works out at most two frames at a time (a cross-fade), on the thread that called Begin.
        [ThreadStatic]
        private static Grids[]? _grids;

        [ThreadStatic]
        private static int _turnOfGrids;

        private readonly Grids _grid;
        private readonly float _load;
        private readonly float _flow;
        private readonly float _warn;
        private readonly float _crit;
        private readonly float _hot;
        private readonly float _blaze;
        private readonly float _beat;
        private readonly float _radius;
        private readonly float _perRadius;
        private readonly float _edge; // half the width of the limb's soft edge, in radii
        private readonly float _perEdge;
        private readonly float _mapScale;
        private readonly float _mapMiddle;
        private readonly float _spotScale;
        private readonly float _spotFrom;
        private readonly float _spotDark;
        private readonly float _filamentDark;
        private readonly float _activeLight;
        private readonly float _bright;
        private readonly float _limbPower;
        private readonly float _rimWide;
        private readonly float _rimThin;
        private readonly float _fall;
        private readonly float _flame;
        private readonly float _spicules;
        private readonly (float X, float Y, float Z, float W) _film;
        private readonly float _fine;
        private readonly float _middle;
        private readonly float _pixel;

        // Rows of the sphere's turn: from the view to the star.
        private readonly (float X, float Y, float Z) _tx;
        private readonly (float X, float Y, float Z) _ty;
        private readonly (float X, float Y, float Z) _tz;

        private readonly int _map;
        private readonly int _columns;
        private readonly int _rows;
        private readonly float _phaseG1;
        private readonly float _phaseG2;
        private readonly float _phaseG3;
        private readonly float _phaseP1;
        private readonly float _phaseP2;
        private readonly float _phaseP3;

        private readonly V3 _lightA;
        private readonly V3 _lightB;
        private readonly V3 _powerA;
        private readonly V3 _powerB;
        private readonly V3 _rim;
        private readonly V3 _corona;
        private readonly V3 _coronaInner;
        private readonly V3 _flare;
        private readonly V3 _loop;
        private readonly V3 _lens;
        private readonly V3 _bloom;
        private readonly V3 _starWarm;
        private readonly V3 _starCold;

        private readonly Flare[] _flares = new Flare[3];
        private readonly Loop[] _loops = new Loop[6];
        private readonly float _loopsEnd;
        private readonly bool _isFarDark;
        private readonly float _hedgeFall;
        private readonly float _hedgeEnd;
        private readonly float _starlight;
        private readonly float _jetPhaseA;
        private readonly float _jetPhaseB;
        private readonly float _shellA;
        private readonly float _shellB;

        public Frame(PixelInputs u)
        {
            _grids ??= [new(), new()];
            _grid = _grids[_turnOfGrids ^= 1];
            _load = Math.Clamp(u.Load, 0, 1);
            _flow = u.Flow;
            _pixel = u.PixelSize * (2 / PixelInputs.Res);
            _warn = Smooth(.1f, .5f, u.Alarm);
            _crit = Smooth(.55f, 1, u.Alarm);
            var l = _load;
            _hot = float.Lerp(Math.Clamp((l * .86f) + (.14f * u.Heat), 0, 1), .12f, (.55f * _warn) + (.4f * _crit));
            _blaze = Smooth(.70f, 1, _hot);

            // Half way to critical the pulse is gone and comes back at the other rate: a rate that glides would race through beats.
            _beat = MathF.Pow(.5f + (.5f * MathF.Sin(u.Time % 100 * Tau * (_crit > .5f ? 1.1f : .6f))), 3) * _warn * MathF.Abs((2 * _crit) - 1);
            _radius = (.19f + (.61f * l) + (.04f * l * l * l)) * (1 + (.035f * _beat)) * (1 - (.16f * _crit));
            _perRadius = 1 / _radius;
            (_edge, _perEdge) = (_pixel * _perRadius, .5f / (_pixel * _perRadius));

            // Granules smaller than two computed pixels only flicker; the finest cost too much at the sizes beside a game.
            var pixels = _radius / _pixel;
            _fine = Smooth(.2f, .55f, _radius) * (u.PixelSize < 1.4f ? Smooth(1.3f, 2.2f, pixels / 58) : Smooth(2.4f, 3.3f, pixels / 58));
            _middle = Smooth(.9f, 1.7f, pixels / 31);

            var (s1, c1) = MathF.SinCos(.35f);
            var (s2, c2) = MathF.SinCos(.25f);
            var (s3, c3) = MathF.SinCos(u.Flow * .055f % Tau);
            var y1 = (X: s1, Y: c1); // n.y after the first turn
            var z2 = (X: s2 * y1.X, Y: s2 * y1.Y, Z: c2);
            _ty = (c2 * y1.X, c2 * y1.Y, -s2);
            _tx = ((c3 * c1) - (s3 * z2.X), (-c3 * s1) - (s3 * z2.Y), -s3 * z2.Z);
            _tz = ((s3 * c1) + (c3 * z2.X), (-s3 * s1) + (c3 * z2.Y), c3 * z2.Z);

            (_phaseG1, _phaseG2, _phaseG3) = (Phase(.45f), Phase(.7f), Phase(.9f));
            (_phaseP1, _phaseP2, _phaseP3) = (64 - Phase(.5f), Phase(.2f), 64 - Phase(.8f));

            // The surface's light: colour × brightness to a power for each part. Low powers for the part that dies last.
            var (cold, coldPower) = Glow(u, "star", (1, .50f, .16f), (.85f, 1.9f, 3.6f));
            var (warm, warmPower) = Glow(u, "star", (1.12f, .88f, .62f), (.62f, 1.35f, 2.5f));
            var (white, whitePower) = Glow(u, "blaze", (1.22f, 1, .86f), (.42f, 1.22f, 2.45f));
            var gain = float.Lerp(1.25f, 1.12f, l);
            (_lightA, _lightB) = (mix(cold, white, _blaze) * gain, mix(warm, white, _blaze) * gain);
            (_powerA, _powerB) = (mix(coldPower, whitePower, _blaze), mix(warmPower, whitePower, _blaze));

            _rim = mix(u.Tint("flares", 1, .22f, .05f), u.Tint("flares", .95f, .62f, .55f), _hot);
            var k = float.Lerp(.20f, .60f, l);
            _corona = mix(u.Tint("star", 1, .30f, .10f), u.Tint("corona", .55f, .72f, 1.08f), _hot) * k;
            var inner = mix(u.Tint("star", 1, .36f, .10f), u.Tint("corona", .86f, .84f, .95f), _hot);
            _coronaInner = inner * (k * 1.1f);
            _flare = mix(u.Tint("flares", 1, .20f, .045f), u.Tint("flares", 1, .42f, .22f), _hot);
            _loop = mix(_flare, inner, .2f) * float.Lerp(1.1f, 2.4f, l);
            _lens = mix(u.Tint("star", 1, .30f, .10f), u.Tint("corona", .75f, .85f, 1), _hot) * float.Lerp(.015f, .05f, l * l);
            _bloom = u.Tint("blaze", .06f, .05f, .04f) * _blaze;
            _starWarm = u.Tint("star", 1, .75f, .5f);
            _starCold = u.Tint("corona", .65f, .8f, 1);
            _starlight = 1 - (Smooth(0, .75f, l) * .85f);

            PlaceFlares();
            _loopsEnd = PlaceLoops();
            var hedge = .05f + (.14f * l) + (.12f * l * l * l) + (.1f * _warn);
            (_hedgeFall, _hedgeEnd) = (-.62f / hedge, hedge * 2.1f);
            (_flame, _spicules) = (2.2f * float.Lerp(.5f, 1.25f, l), .7f * float.Lerp(.5f, 1, l));
            _fall = -1 / float.Lerp(1, 1.25f, l);
            _spotScale = 1 / (.32f + (.02f * _warn));
            _spotFrom = -.30f * (1 - _warn) * _spotScale;
            (_spotDark, _filamentDark, _activeLight) = (.55f + (.37f * _warn), .45f * (1 - (.5f * _blaze)), .20f + (.16f * l));
            (_bright, _limbPower) = (float.Lerp(1, 1.38f, l), float.Lerp(.7f, .85f, l));
            (_rimWide, _rimThin) = (float.Lerp(.25f, .75f, l), .9f * l * l);
            var exposure = float.Lerp(1, .92f, l);
            _film = (2.3f * exposure * exposure, .06f * exposure, 2.1f * exposure * exposure, .62f * exposure);
            (_jetPhaseA, _jetPhaseB) = (64 - (u.Time * 3 % 64), 64 - (u.Time * 5 % 64));
            _shellA = Fract(u.Time % 100 * .45f);
            _shellB = Fract((u.Time % 100 * .45f) + .5f);

            _map = Math.Clamp((int)(pixels * .95f) / 8 * 8, 40, MapSize);
            (_mapScale, _mapMiddle) = ((_map - 4) * .5f, (_map - 1) * .5f);
            _columns = Math.Clamp((int)(pixels * Tau * 1.8f) / 8 * 8, 384, MaxColumns);
            _rows = Math.Min((int)(Math.Min((1.4143f - _radius) / _radius, Far) * RowsPerUnit) + 3, MaxRows);
            _isFarDark = _crit <= 0 && _loopsEnd < Far;
            MapSurface();
            MapBend();
            MapCorona();
        }

        public V3 Shade(V2 at)
        {
            var p = Centred(at, 2 / PixelInputs.Res);
            var r = length(p);
            var h = mad(r, _perRadius, -1f);
            V3 c;
            if (all(h < -_edge))
            {
                c = Surface(p, h) + _lens;
            }
            else if (all(h > _edge))
            {
                c = Above(p, h);
            }
            else
            {
                var t = saturate(mad(h, _perEdge, .5f));
                c = mix(Surface(p, h) + _lens, Above(p, h), t * t * (3f - (2f * t)));
            }

            if (_blaze > 0)
            {
                c += _bloom * smoothstep(.25f, -1f, h);
            }

            return Film(c);
        }

        private static V2 Centred(V2 v, float scale) => new(mad(v.x, scale, -1f), mad(v.y, scale, -1f));

        /// <summary>The film curve and sRGB: x to the power 1/2.2 as a polynomial of its fourth root, right to a tenth of a level.</summary>
        private V3 Film(V3 c) => new(Film(c.x), Film(c.y), Film(c.z));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private F Film(F c)
        {
            var v = c * mad(c, _film.X, _film.Y) * Reciprocal(mad(c, mad(c, _film.Z, _film.W), .16f));
            var q = InverseRoot(InverseRoot(v));
            return q * mad(q, mad(q, mad(q, .13526439f, -.4057634f), 1.23665607f), .03398908f);
        }

        // ---------- the surface

        [MethodImpl(MethodImplOptions.NoInlining)]
        private V3 Surface(V2 p, F h)
        {
            var s = p * _perRadius;
            var mu = sqrt(max(1f - dot(s, s), 0f));
            // The equal-area map of the hemisphere.
            var spread = inversesqrt(1f + mu) * _mapScale;
            Sample(_grid.Surface, _map, mad(s.x, spread, _mapMiddle), mad(s.y, spread, _mapMiddle), out var a, out var b, out var c, out var d);
            var n = Turn(s, mu);
            var q = vec3(n.x + mad(a, .10f, c * .035f), n.y + mad(b, .10f, d * .035f), n.z + mad(a - b, .10f, c * -.035f));
            var g1 = Grain(q.z * 17f, q.x * 17f, mad(q.y, 17f, _phaseG1));
            var g2 = _middle > 0 ? Grain(mad(q.y, 31f, 4f), mad(q.x, 31f, 8f), mad(q.z, 31f, _phaseG2)) : 0f;
            var granules = Granules(q, mu, g1, g2, out var g3);
            var i = Brightness(a, b, c, d, g1, g3, granules);
            i += Flares(s, mu, abs(d + g1));
            return Glowing(i, mu, h);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private V3 Turn(V2 s, F z) => new(
            mad(s.x, _tx.X, mad(s.y, _tx.Y, z * _tx.Z)), mad(s.x, _ty.X, mad(s.y, _ty.Y, z * _ty.Z)), mad(s.x, _tz.X, mad(s.y, _tz.Y, z * _tz.Z)));

        /// <summary>Bright tops, narrow dark lanes; <paramref name="g3"/> is the finest grain, already faded towards the limb.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private F Granules(V3 q, F mu, F g1, F g2, out F g3)
        {
            g3 = 0f;
            if (_fine > 0)
            {
                g3 = Grain(mad(q.x, 58f, 1f), mad(q.y, 58f, 2f), mad(q.z, 58f, _phaseG3)) * (smoothstep(0f, .45f, mu) * _fine);
            }

            var large = 1f - (.045f / mad(g1, g1, .045f));
            var small = mix(.33f, 1f - (.05f / mad(g2, g2, .05f)), _middle);
            var lane = mad(large, .62f, mad(small, .38f, g1 * .28f));
            return mad(g3, .30f, mix(.55f, lane, smoothstep(0f, .35f, mu)));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private F Brightness(F a, F b, F c, F d, F g1, F g3, F granules)
        {
            var active = smoothstep(.02f, .6f, mad(a, .7f, mad(c, .55f, .12f)));
            var filament = 1f - smoothstep(0f, .075f, mad(smoothstep(-.1f, .5f, a), .05f, abs(b + mad(c, .35f, d * .12f))));
            var spot = smoothstep(0f, 1f, mad(mad(c, .35f, (d * .12f) - a), _spotScale, _spotFrom));
            var i = .46f + mad(granules - .5f, .62f, mad(c, .22f, d * .17f));
            i = mix(i, .68f + mad(i - .5f, 1.15f, mad(c, .10f, g3 * .24f)), _blaze);
            i += active * _activeLight * mad(granules, 1.3f, .3f);
            i *= 1f - (filament * _filamentDark);
            i *= 1f - (spot * _spotDark);
            if (_crit > 0)
            {
                var crack = Exp(abs(mad(d, .35f, c)) * -13f) + (.6f * Exp(abs(mad(g1, .3f, d)) * -11f));
                i = mix(i, .10f + mad(granules, .12f, crack * (1.1f + (.9f * _beat))), .93f * _crit);
            }

            return i;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private F Flares(V2 s, F z, F ragged)
        {
            F sum = 0f;
            foreach (ref readonly var flare in _flares.AsSpan())
            {
                if (flare.Strength <= 0)
                {
                    continue;
                }

                // The square of the distance between two points of a unit sphere.
                var far = 2f - (2f * mad(s.x, flare.X, mad(s.y, flare.Y, z * flare.Z)));
                if (any(far < .14f))
                {
                    sum += Exp(far * -55f) * mad(ragged, .9f, .5f) * flare.Strength;
                }
            }

            return sum;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private V3 Glowing(F i, F mu, F h)
        {
            var edge = 1f - mu;
            var limb = mix(.30f, 1f, Exp2(Log2(mu) * _limbPower));
            var heat = saturate(_hot + mad(i - .75f, .16f, edge * -.10f));
            var g = smoothstep(0f, .68f, heat);
            var light = Log2(max(i, .015f) * _bright * limb);
            var power = mix(_powerA, _powerB, g);
            var c = mix(_lightA, _lightB, g) * vec3(Exp2(light * power.x), Exp2(light * power.y), Exp2(light * power.z));

            // The chromosphere, seen edge-on.
            var e2 = edge * edge;
            var rim = mad(e2 * edge * sqrt(edge), _rimWide, Exp(h * 22f) * _rimThin);
            return c + (_rim * rim);
        }

        // ---------- above the limb

        [MethodImpl(MethodImplOptions.NoInlining)]
        private V3 Above(V2 p, F h)
        {
            var hh = max(h, 0f);
            if (_isFarDark && all(hh > Far))
            {
                return Starlight(p, hh, (_lens * Exp(hh * -2f)) + (_corona * (.07f / mad(hh * hh, 14f, 1f))));
            }

            var turn = atan(p.y, p.x) * (1 / Tau);
            Sample(_grid.Bend, BendColumns + 1, fract(turn) * BendColumns, min(hh * BendPerUnit, BendRows - 1.01f), out var bend, out _, out _, out _);
            turn += bend * hh * (.55f / Tau);
            Sample(_grid.Corona, _columns + 1, fract(turn) * _columns, min(hh * RowsPerUnit, _rows - 1.01f), out var s, out var ray, out _, out _);
            var st = smoothstep(-.35f, .65f, s);
            var c = Corona(hh, st, ray);
            if (any(hh < _hedgeEnd))
            {
                c += _flare * Hedge(turn, hh, s);
            }

            if (any(h < _loopsEnd))
            {
                c += _loop * Loops(p, bend);
            }

            if (_crit > 0)
            {
                c += Critical(p, hh, s, st, ray, bend);
            }

            return Starlight(p, hh, c);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private V3 Corona(F hh, F st, F ray)
        {
            var fall = mix(7.5f, 1.9f, st * st) * _fall;
            var streamers = Exp(hh * fall) * mix(1f, ray, smoothstep(0f, .35f, hh)) * mad(st, .9f, .25f) * smoothstep(Far, 2f, hh);
            var glow = _lens * Exp(hh * -2f);
            return glow + (_corona * (streamers + (.07f / mad(hh * hh, 14f, 1f)))) + (_coronaInner * Exp(hh * -13f));
        }

        /// <summary>Spicules and hedgerow prominences.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private F Hedge(F turn, F hh, F s)
        {
            var isNear = hh < .16f;
            var ground = mad(smoothstep(0f, .6f, s + .25f), .42f, mad(hh, _hedgeFall, -.05f));
            if (all(!isNear & (ground < -.75f)))
            {
                return 0f;
            }

            var angle = turn * Tau;
            var d = vec2(cos(angle), sin(angle));
            var z = mad(hh, 7f, _phaseP1);
            var n1 = Grain(d.x * 7.5f, d.y * 7.5f, z);
            ground = mad(n1, .42f, ground);
            if (all(!isNear & (ground < -.42f)))
            {
                return 0f;
            }

            var n2 = Gradient(mad(d.x, 17.25f, n1 * 1.4f), mad(d.y, 17.25f, n1 * 1.4f), mad(z, 1.7f, _phaseP2));
            var n3 = Grain(mad(d.x, 44f, n2), mad(d.y, 44f, n2), mad(hh, 9f, _phaseP3));
            var flame = smoothstep(0f, .55f, ground + mad(n2, .33f, n3 * .20f));
            var c = flame * flame * _flame;
            return any(isNear) ? mad(Exp(-hh / mad(n3, .012f, .024f)), _spicules, c) : c;
        }

        /// <summary>Magnetic loops; every third one tears off and leaves.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private F Loops(V2 p, F bend)
        {
            F sum = 0f;
            foreach (ref readonly var loop in _loops.AsSpan())
            {
                if (loop.Strength <= 0)
                {
                    continue;
                }

                var up = mad(p.x, loop.X, p.y * loop.Y);
                var y = up - loop.Foot;
                var x = mad(p.x, loop.Y, p.y * -loop.X) + mad(y, loop.Lean, bend * .05f);
                (x, y) = (x * loop.PerWidth, y * loop.PerHeight);
                var e2 = mad(x, x, y * y);
                var isOn = (up > .6f) & (e2 < 2.56f) & (e2 > .01f);
                if (any(isOn))
                {
                    sum += iif(isOn, Strands(loop, x, y, sqrt(e2) - 1f), 0f);
                }
            }

            return sum;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private F Strands(in Loop loop, F x, F y, F e)
        {
            var high = y * loop.Height;
            var s = Grain(mad(e, 5f, loop.Seed), mad(x, 1.1f, loop.SeedA), mad(high, 5f, _phaseP1));
            var s2 = Grain(mad(e, 12f, s * 1.6f), mad(x, 2.6f, loop.SeedB), mad(high, 9f, _phaseP3));
            e += mad(s, .13f, s2 * .05f);
            var band = Exp(e * e * iif(e > 0f, -30f, -14f));
            var threads = clamp(.48f + mad(s, .70f, s2 * .55f), 0f, 1.5f);
            return band * mad(Exp2(Log2(threads) * 2.2f), 1.4f, .16f) * mix(1.25f, .7f, saturate(y)) * loop.Strength;
        }

        /// <summary>Shock shells and two jets from the poles.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private V3 Critical(V2 p, F hh, F s, F st, F ray, F bend)
        {
            var ragged = (ray - .6f) * .0625f; // the fine rays' noise again
            var glow = ray * ray * (.3f + st) * 1.1f + .10f;
            var front = 1f + mad(s, .30f, bend * .12f);
            var shell = (Shell(_shellA, hh, front, ragged) + Shell(_shellB, hh, front, ragged)) * glow;
            const float sin = -.34289781f;
            const float cos = .93937271f;
            var jx = (p.x * cos) - (p.y * sin);
            var jy = (p.x * sin) + (p.y * cos);
            var along = abs(jy);
            var width = 1f / (.02f + (along * mad(along, .05f, ragged * .6f)));
            var c = vec3(1f, .30f, .12f) * shell;
            var beside = Exp(abs(jx) * width * (-1 / 2.2f)) * smoothstep(.8f, 1.2f, along * _perRadius) * .28f;
            c += vec3(1f, .2f, .07f) * beside;
            var core = Exp(-(jx * jx * width * width)) * smoothstep(.9f, 1.1f, along * _perRadius) * Exp(along * -.7f);
            if (any(core > .002f))
            {
                var side = sign(jy);
                var knots = 1.2f + (1.5f * Gradient(mad(jx, 11f, bend), mad(side, 4f, 3f), mad(along, 5f, _jetPhaseA)))
                    + (.9f * Gradient(jx * 30f, side * 5f, mad(along, 11f, _jetPhaseB)));
                c += vec3(1f, .62f, .40f) * (core * max(knots, .25f));
            }

            return c * _crit;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static F Shell(float t, F hh, F front, F ragged)
        {
            var q = (hh - (front * (t * 1.3f)) - ragged) * (1 / (.04f + (.13f * t)));
            return Exp(q * q * iif(q > 0f, -1f, -.28f)) * ((1 - t) * (1 - t));
        }

        /// <summary>A few faint stars, drowned by the exposure as it brightens. Eight pixels touch at most two cells of them.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private V3 Starlight(V2 p, F hh, V3 c)
        {
            var row = Math.Clamp((int)((p.y[0] * 4.5f) + 5), 0, 9) * 10;
            var from = Math.Clamp((int)((p.x[0] * 4.5f) + 5), 0, 9);
            var to = Math.Clamp((int)((p.x[7] * 4.5f) + 5), 0, 9);
            for (var i = from; i <= to; i++)
            {
                ref readonly var star = ref Stars[row + i];
                if (star.Light > 0 && MathF.Abs(p.y[0] - star.Y) < .02f)
                {
                    c = AddStar(star, p, hh, c);
                }
            }

            return c;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private V3 AddStar(in Star star, V2 p, F hh, V3 c)
        {
            var size = Math.Max(star.Size, _pixel * .75f);
            var light = star.Light * star.Size * star.Size / (size * size) * _starlight;
            var (x, y) = (p.x - star.X, p.y - star.Y);
            return c + (mix(_starWarm, _starCold, star.Cold) * (Exp(mad(x, x, y * y) * (-1 / (size * size))) * smoothstep(.05f, .8f, hh) * light));
        }

        // ---------- once a frame

        private void PlaceFlares()
        {
            for (var i = 0; i < _flares.Length; i++)
            {
                var f = (_flow * (.21f + (.05f * i))) + (i * .37f);
                var id = MathF.Floor(f);
                var t = f - id;
                var y = (Hash((id * 2.11f) + (i * 17.1f)) * 1.2f) - .6f;
                var (sin, cos) = MathF.SinCos(Tau * Hash((id * 1.37f) + (i * 31.7f)));
                var flat = MathF.Sqrt(1 - (y * y));
                var (x, z) = (cos * flat, sin * flat);
                _flares[i] = new(
                    (x * _tx.X) + (y * _ty.X) + (z * _tz.X), (x * _tx.Y) + (y * _ty.Y) + (z * _tz.Y), (x * _tx.Z) + (y * _ty.Z) + (z * _tz.Z),
                    Smooth(0, .12f, t) * MathF.Exp(-t * 4.5f) * (1 - Smooth(.8f, 1, t)) * Smooth(.25f, .9f, _load) * 3);
            }
        }

        /// <returns>The height above the limb, in radii, that no loop passes.</returns>
        private float PlaceLoops()
        {
            var end = 0f;
            for (var i = 0; i < _loops.Length; i++)
            {
                var isLeaving = i % 3 == 2;
                var f = (_flow * (isLeaving ? .13f : .085f + (.011f * i))) + (i * .273f);
                var id = MathF.Floor(f);
                var t = f - id;
                var on = Smooth((i * .13f) - .02f, (i * .13f) + .22f, _load + .14f);
                var (h1, h2) = (Hash((id * 3.3f) + (i * 7.7f)), Hash((id * 5.9f) + (i * 3.1f)));
                var (sin, cos) = MathF.SinCos(Tau * Hash((id * 1.71f) + (i * 23.9f)));
                var width = float.Lerp(.09f, .21f, h1) * (.85f + (.45f * _load));
                var height = width * float.Lerp(.8f, 1.7f, h2) * Smooth(-.15f, .5f, t);
                if (isLeaving)
                {
                    height += t * t * 1.3f;
                    width *= 1 + (t * 1.1f);
                }

                var strength = on * Smooth(0, .15f, t) * (1 - Smooth(isLeaving ? .45f : .65f, 1, t)) * (isLeaving ? 1 / (1 + (t * 2)) : 1);
                var foot = MathF.Sqrt(1 - (width * width)) - .015f;
                _loops[i] = new(cos / _radius, sin / _radius, foot, (h2 - .5f) * .7f, 1 / width, 1 / height, height, i * 5, h1 * 20, h2 * 20, strength);
                if (strength > 0)
                {
                    var (top, side) = (foot + (1.6f * height), (1.6f * width) + (.56f * height) + .06f);
                    end = Math.Max(end, MathF.Sqrt((top * top) + (side * side)) - 1);
                }
            }

            return end;
        }

        /// <summary>The four coarse layers of the surface: broad fields, filaments, and two of clouds.</summary>
        private void MapSurface()
        {
            var (size, target) = (_map, _grid.Surface);
            var scale = 2f / (size - 4);
            var middle = (size - 1) * .5f;
            var (pa, pb, pc, pd) = (Phase(.05f), Phase(.06f), Phase(.11f), Phase(.21f));
            for (var row = 0; row < size; row++)
            {
                F v = (row - middle) * scale;
                for (var column = 0; column < size; column += 8)
                {
                    var x = (new F(Lanes) + (column - middle)) * scale;
                    var r2 = mad(x, x, v * v);
                    if (all(r2 > 1.17f))
                    {
                        continue;
                    }

                    var spread = sqrt(max(2f - r2, 0f));
                    var n = Turn(vec2(x * spread, v * spread), 1f - r2);
                    Clouds(n, pa, pb, pc, pd, out var a, out var b, out var c, out var d);
                    Store(target, (row * size) + column, a, b, c, d);
                }
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Clouds(V3 n, float pa, float pb, float pc, float pd, out F a, out F b, out F c, out F d)
        {
            a = Gradient(mad(n.x, 1.9f, 3.1f), mad(n.y, 1.9f, 7.7f), mad(n.z, 1.9f, pa));
            b = Gradient(mad(n.z, 2.3f, 9.2f), mad(n.x, 2.3f, 1.3f), mad(n.y, 2.3f, pb));
            var w = a - b;
            c = Gradient(mad(n.y, 4.3f, a * 1.1f), mad(n.z, 4.3f, mad(b, 1.1f, 4f)), mad(n.x, 4.3f, mad(w, 1.1f, pc)));
            d = Gradient(mad(n.x, 8.5f, mad(a, 1.3f, mad(c, .7f, 5f))), mad(n.y, 8.5f, mad(b, 1.3f, c * .7f)), mad(n.z, 8.5f, mad(w, 1.3f, mad(c, .7f, pd))));
        }

        /// <summary>How far the streamers lean, by angle and height.</summary>
        private void MapBend()
        {
            var phase = 64 - Phase(.10f);
            for (var row = 0; row < BendRows; row++)
            {
                for (var column = 0; column <= BendColumns; column += 8)
                {
                    var angle = (new F(Lanes) + column) * (Tau / BendColumns);
                    var bend = Gradient(mad(cos(angle), 1.7f, 4f), mad(sin(angle), 1.7f, 4f), (row * (.9f / BendPerUnit)) + phase);
                    Store(_grid.Bend, (row * (BendColumns + 1)) + column, bend, 0f, 0f, 0f);
                }
            }
        }

        /// <summary>Streamers and rays, by the angle they started from and height.</summary>
        private void MapCorona()
        {
            var width = _columns + 1;
            for (var row = 0; row < _rows; row++)
            {
                var hh = row / RowsPerUnit;
                for (var column = 0; column <= _columns; column += 8)
                {
                    var angle = (new F(Lanes) + column) * (Tau / _columns);
                    Streamers(vec2(cos(angle), sin(angle)), hh, out var s, out var ray);
                    Store(_grid.Corona, (row * width) + column, s, ray, 0f, 0f);
                }
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void Streamers(V2 d, float hh, out F s, out F ray)
        {
            s = (Gradient(mad(d.x, 1.55f, 11f), mad(d.y, 1.55f, 11f), Phase(.045f)) * .75f)
                + (Gradient(mad(d.x, 3.7f, 2f), mad(d.y, 3.7f, 2f), Phase(.07f) + (hh * .3f)) * .45f);
            var bend = Gradient(mad(d.x, 1.7f, 4f), mad(d.y, 1.7f, 4f), (hh * .9f) + 64 - Phase(.10f)) * .6f;
            var f1 = Gradient(mad(d.x, 10f, bend), mad(d.y, 10f, bend), 64 + (hh * 1.1f) - Phase(.35f));
            var f2 = Gradient(d.x * 27f, d.y * 27f, 64 + (hh * 1.7f) - Phase(.55f));
            ray = clamp(.60f + mad(f1, .80f, f2 * .50f), .04f, 2f);
        }

        /// <summary>
        /// A shader's colour × brightness^power, recoloured: the same curve through the user's versions of the colour at full and
        /// at quarter brightness.
        /// </summary>
        private static (V3 Light, V3 Power) Glow(PixelInputs u, string slot, (float R, float G, float B) c, (float R, float G, float B) power)
        {
            var full = u.Tint(slot, c.R, c.G, c.B);
            var dim = u.Tint(slot, c.R * MathF.Pow(.25f, power.R), c.G * MathF.Pow(.25f, power.G), c.B * MathF.Pow(.25f, power.B));
            F Of(F a, F b) => clamp(log2(max(a, .01f) / max(b, 1e-4f)) * .5f, .4f, 3.7f);
            return (max(full, .01f), new(Of(full.x, dim.x), Of(full.y, dim.y), Of(full.z, dim.z)));
        }

        private float Phase(float speed) => _flow * speed % 64;

        private static float Fract(float x) => x - MathF.Floor(x);

        private static float Hash(float x) => hash11(x)[0];

        private static float Smooth(float from, float to, float x)
        {
            var t = Math.Clamp((x - from) / (to - from), 0, 1);
            return t * t * (3 - (2 * t));
        }
    }

    // ---------- tools

    private static readonly Vector256<float> Lanes = Vector256.Create(0f, 1, 2, 3, 4, 5, 6, 7);

    private static readonly Star[] Stars = MakeStars();

    private readonly record struct Flare(float X, float Y, float Z, float Strength);

    /// <summary>X and Y: the direction it stands in, divided by the star's radius.</summary>
    private readonly record struct Loop(float X, float Y, float Foot, float Lean, float PerWidth, float PerHeight, float Height, float Seed, float SeedA,
        float SeedB, float Strength);

    private readonly record struct Star(float X, float Y, float Size, float Light, float Cold);

    /// <summary>Four numbers for each node; kept from frame to frame.</summary>
    private sealed class Grids
    {
        public readonly Vector128<float>[] Surface = new Vector128<float>[(144 * 144) + 8];
        public readonly Vector128<float>[] Bend = new Vector128<float>[(97 * 24) + 8];
        public readonly Vector128<float>[] Corona = new Vector128<float>[(1025 * 40) + 8];
    }

    /// <summary>One star at most in each of 10 × 10 cells.</summary>
    private static Star[] MakeStars()
    {
        var stars = new Star[100];
        for (var i = 0; i < stars.Length; i++)
        {
            var cell = vec2(15f + (i % 10), 15f + (i / 10));
            var m = hash21(cell + 3.7f)[0];
            var o = (hash22(cell) * .7f) + .15f;
            var (x, y) = ((cell.x + o.x - 20f) / 4.5f, (cell.y + o.y - 20f) / 4.5f);
            stars[i] = new(x[0], y[0], float.Lerp(.0032f, .0048f, m), m > .45f ? MathF.Pow(m, 5) * .9f : 0, hash21(cell + 9.1f)[0]);
        }

        return stars;
    }

    /// <summary>
    /// Gradient noise, about -1 to 1, that repeats every 64 in z: the shader's gn, the same values. What the eight corners share
    /// is computed once.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static F Gradient(F x, F y, F z)
    {
        var one = Vector256<float>.One;
        var (ix, iy, iz) = (Vector256.Floor(x.V), Vector256.Floor(y.V), Vector256.Floor(z.V));
        var (fx, fy, fz) = (x.V - ix, y.V - iy, z.V - iz);
        iz -= Vector256.Floor(iz * (1 / 64f)) * 64f;
        var jz = iz + one;
        jz &= Vector256.LessThan(jz, Vector256.Create(64f));
        var (ux, uy, uz) = (Fade(fx), Fade(fy), Fade(fz));
        var (x0, x1) = (Frac(ix * .1031f), Frac((ix + one) * .1031f));
        var (y0, y1) = (Frac(iy * .1030f), Frac((iy + one) * .1030f));
        var (z0, z1) = (Frac(iz * .0973f), Frac(jz * .0973f));
        var c = Vector256.Create(33.33f);
        var (cz0, cz1) = (z0 * (z0 + c), z1 * (z1 + c));
        var (gx, gy, gz) = (fx - one, fy - one, fz - one);
        var d00 = Mad(x0 + x0, y0, c * (x0 + y0));
        var d10 = Mad(x1 + x1, y0, c * (x1 + y0));
        var d01 = Mad(x0 + x0, y1, c * (x0 + y1));
        var d11 = Mad(x1 + x1, y1, c * (x1 + y1));
        var near = Lerp(
            Lerp(Corner(x0, y0, z0, d00 + cz0, fx, fy, fz), Corner(x1, y0, z0, d10 + cz0, gx, fy, fz), ux),
            Lerp(Corner(x0, y1, z0, d01 + cz0, fx, gy, fz), Corner(x1, y1, z0, d11 + cz0, gx, gy, fz), ux), uy);
        var far = Lerp(
            Lerp(Corner(x0, y0, z1, d00 + cz1, fx, fy, gz), Corner(x1, y0, z1, d10 + cz1, gx, fy, gz), ux),
            Lerp(Corner(x0, y1, z1, d01 + cz1, fx, gy, gz), Corner(x1, y1, z1, d11 + cz1, gx, gy, gz), ux), uy);

        // The gradients are 2·hash - 1: the -1 is the same sum for every corner.
        return new((Lerp(near, far, uz) * 2.5f) - ((fx + fy + fz - ux - uy - uz) * 1.25f));
    }

    /// <summary>
    /// The same kind of noise for the small grains, where nobody can tell which grain is where: directions from a whole
    /// number's hash, in about two thirds of the time.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static F Grain(F x, F y, F z)
    {
        var one = Vector256<float>.One;
        var (ix, iy, iz) = (Vector256.Floor(x.V), Vector256.Floor(y.V), Vector256.Floor(z.V));
        var (fx, fy, fz) = (x.V - ix, y.V - iy, z.V - iz);
        var (ux, uy, uz) = (Fade(fx), Fade(fy), Fade(fz));
        var (hx0, hy0) = (Vector256.ConvertToInt32Native(ix) * 0x1B873593, Vector256.ConvertToInt32Native(iy) * 0x4F1BBCDD);
        var wz = Vector256.ConvertToInt32Native(iz);
        var hz0 = (wz & Vector256.Create(63)) * 0x2545F491;
        var hz1 = ((wz + Vector256<int>.One) & Vector256.Create(63)) * 0x2545F491;
        var (hx1, hy1) = (hx0 + Vector256.Create(0x1B873593), hy0 + Vector256.Create(0x4F1BBCDD));
        var (gx, gy, gz) = (fx - one, fy - one, fz - one);
        var (h00, h10, h01, h11) = (hx0 ^ hy0, hx1 ^ hy0, hx0 ^ hy1, hx1 ^ hy1);
        var near = Lerp(Lerp(Slope(h00 ^ hz0, fx, fy, fz), Slope(h10 ^ hz0, gx, fy, fz), ux), Lerp(Slope(h01 ^ hz0, fx, gy, fz), Slope(h11 ^ hz0, gx, gy, fz), ux), uy);
        var far = Lerp(Lerp(Slope(h00 ^ hz1, fx, fy, gz), Slope(h10 ^ hz1, gx, fy, gz), ux), Lerp(Slope(h01 ^ hz1, fx, gy, gz), Slope(h11 ^ hz1, gx, gy, gz), ux), uy);
        return new(Lerp(near, far, uz) * 1.25f);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<float> Slope(Vector256<int> hash, Vector256<float> x, Vector256<float> y, Vector256<float> z)
    {
        hash *= 0x5BD1E995;

        // Three numbers from -1 to 1 by three bits each; the shuffle looks at no others.
        var steps = Vector256.Create(-.875f, -.625f, -.375f, -.125f, .125f, .375f, .625f, .875f);
        return Mad(Vector256.ShuffleNative(steps, Vector256.ShiftRightLogical(hash, 29)), x,
            Mad(Vector256.ShuffleNative(steps, Vector256.ShiftRightLogical(hash, 26)), y, Vector256.ShuffleNative(steps, Vector256.ShiftRightLogical(hash, 23)) * z));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<float> Corner(Vector256<float> x, Vector256<float> y, Vector256<float> z, Vector256<float> d,
        Vector256<float> fx, Vector256<float> fy, Vector256<float> fz)
    {
        (x, y, z) = (x + d, y + d, z + d);
        var sum = x + y;
        return Mad(Frac(sum * z), fx, Mad(Frac((x + x) * y), fy, Frac(sum * x) * fz));
    }

    /// <summary>Between the four nodes around each pixel's place: four numbers for eight pixels.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Sample(Vector128<float>[] nodes, int width, F x, F y, out F a, out F b, out F c, out F d)
    {
        var (ix, iy) = (Vector256.Floor(x.V), Vector256.Floor(y.V));
        var (tx, ty) = (x.V - ix, y.V - iy);
        var last = Vector256.Create((float)(nodes.Length - width - 2));
        var place = Vector256.ConvertToInt32Native(Vector256.MinNative(Vector256.MaxNative(Mad(iy, Vector256.Create((float)width), ix), Vector256<float>.Zero), last));
        ref var at = ref Unsafe.As<Vector256<int>, int>(ref place);
        ref var from = ref MemoryMarshal.GetArrayDataReference(nodes);
        var r0 = Two(ref from, width, at, Unsafe.Add(ref at, 4),
            Vector256.Shuffle(tx, Vector256.Create(0, 0, 0, 0, 4, 4, 4, 4)), Vector256.Shuffle(ty, Vector256.Create(0, 0, 0, 0, 4, 4, 4, 4)));
        var r1 = Two(ref from, width, Unsafe.Add(ref at, 1), Unsafe.Add(ref at, 5),
            Vector256.Shuffle(tx, Vector256.Create(1, 1, 1, 1, 5, 5, 5, 5)), Vector256.Shuffle(ty, Vector256.Create(1, 1, 1, 1, 5, 5, 5, 5)));
        var r2 = Two(ref from, width, Unsafe.Add(ref at, 2), Unsafe.Add(ref at, 6),
            Vector256.Shuffle(tx, Vector256.Create(2, 2, 2, 2, 6, 6, 6, 6)), Vector256.Shuffle(ty, Vector256.Create(2, 2, 2, 2, 6, 6, 6, 6)));
        var r3 = Two(ref from, width, Unsafe.Add(ref at, 3), Unsafe.Add(ref at, 7),
            Vector256.Shuffle(tx, Vector256.Create(3, 3, 3, 3, 7, 7, 7, 7)), Vector256.Shuffle(ty, Vector256.Create(3, 3, 3, 3, 7, 7, 7, 7)));
        Transpose(ref r0, ref r1, ref r2, ref r3);
        (a, b, c, d) = (new(r0), new(r1), new(r2), new(r3));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<float> Two(ref Vector128<float> from, int width, int i, int k, Vector256<float> tx, Vector256<float> ty)
    {
        ref var p = ref Unsafe.Add(ref from, i);
        ref var q = ref Unsafe.Add(ref from, k);
        var low = Lerp(Vector256.Create(p, q), Vector256.Create(Unsafe.Add(ref p, 1), Unsafe.Add(ref q, 1)), tx);
        var high = Lerp(Vector256.Create(Unsafe.Add(ref p, width), Unsafe.Add(ref q, width)), Vector256.Create(Unsafe.Add(ref p, width + 1), Unsafe.Add(ref q, width + 1)), tx);
        return Lerp(low, high, ty);
    }

    /// <summary>Eight nodes side by side; those past the end of a row are written again by the next one.</summary>
    private static void Store(Vector128<float>[] nodes, int at, F a, F b, F c, F d)
    {
        var (r0, r1, r2, r3) = (a.V, b.V, c.V, d.V);
        Transpose(ref r0, ref r1, ref r2, ref r3);
        var to = nodes.AsSpan(at, 8);
        (to[0], to[1], to[2], to[3]) = (r0.GetLower(), r1.GetLower(), r2.GetLower(), r3.GetLower());
        (to[4], to[5], to[6], to[7]) = (r0.GetUpper(), r1.GetUpper(), r2.GetUpper(), r3.GetUpper());
    }

    /// <summary>Rows to columns in each half.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Transpose(ref Vector256<float> a, ref Vector256<float> b, ref Vector256<float> c, ref Vector256<float> d)
    {
        if (Avx.IsSupported)
        {
            var (ab, cd) = (Avx.UnpackLow(a, b).AsDouble(), Avx.UnpackLow(c, d).AsDouble());
            var (ef, gh) = (Avx.UnpackHigh(a, b).AsDouble(), Avx.UnpackHigh(c, d).AsDouble());
            (a, b) = (Avx.UnpackLow(ab, cd).AsSingle(), Avx.UnpackHigh(ab, cd).AsSingle());
            (c, d) = (Avx.UnpackLow(ef, gh).AsSingle(), Avx.UnpackHigh(ef, gh).AsSingle());
            return;
        }

        var (p, q, r, s) = (a, b, c, d);
        Vector256<float> Column(int i) => Vector256.Create(p[i], q[i], r[i], s[i], p[i + 4], q[i + 4], r[i + 4], s[i + 4]);
        (a, b, c, d) = (Column(0), Column(1), Column(2), Column(3));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<float> Mad(Vector256<float> a, Vector256<float> b, Vector256<float> c) => Vector256.MultiplyAddEstimate(a, b, c);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<float> Lerp(Vector256<float> a, Vector256<float> b, Vector256<float> share) => Vector256.MultiplyAddEstimate(b - a, share, a);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<float> Frac(Vector256<float> x) => x - Vector256.Floor(x);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<float> Fade(Vector256<float> f) => Mad(Mad(Vector256.Create(6f), f, Vector256.Create(-15f)), f, Vector256.Create(10f)) * f * f * f;

    /// <summary>1 / x to about 4e-4.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static F Reciprocal(F x) => Avx.IsSupported ? new(Avx.Reciprocal(x.V)) : 1f / x;

    /// <summary>1 / √x to about 4e-4; infinity for 0, and 0 for that.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static F InverseRoot(F x) => Avx.IsSupported ? new(Avx.ReciprocalSqrt(x.V)) : 1f / sqrt(x);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static F Exp(F x) => Exp2(x * 1.44269504f);

    /// <summary>exp2 to about 3e-6; never under 2^-60, because products with still smaller numbers take the processor a hundred times as long.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static F Exp2(F x)
    {
        var v = Vector256.MinNative(Vector256.MaxNative(x.V, Vector256.Create(-60f)), Vector256.Create(127f));
        var whole = Vector256.Round(v);
        var f = v - whole;
        var p = Mad(Mad(Mad(Mad(Vector256.Create(0.00967604f), f, Vector256.Create(0.05592208f)), f, Vector256.Create(0.24022107f)), f, Vector256.Create(0.69312103f)), f, Vector256<float>.One);
        return new((p.AsInt32() + Vector256.ShiftLeft(Vector256.ConvertToInt32Native(whole), 23)).AsSingle());
    }

    /// <summary>log2 to about 1e-4, without a division; -126 for 0 and less.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static F Log2(F x)
    {
        var bits = Vector256.MaxNative(x.V, Vector256.Create(1.17549435e-38f)).AsInt32();
        var e = Vector256.ShiftRightArithmetic(bits - Vector256.Create(0x3F3504F3), 23);
        var t = (bits - Vector256.ShiftLeft(e, 23)).AsSingle() - Vector256<float>.One;
        var p = Mad(Mad(Mad(Mad(Vector256.Create(0.25569868f), t, Vector256.Create(-0.39115276f)), t, Vector256.Create(0.48521576f)), t, Vector256.Create(-0.72053975f)), t, Vector256.Create(1.44264752f));
        return new(Mad(p, t, Vector256.ConvertToSingle(e)));
    }
}
