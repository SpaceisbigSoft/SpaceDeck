using System.Runtime.CompilerServices;
using SpaceDeck.Core.Screens.Art;
using static SpaceDeck.Core.Screens.Pixels.Glsl;

namespace SpaceDeck.Core.Screens.Pixels.Designs;

/// <summary>
/// A turning star that grows from a copper ember into a blue-white giant, with combed gas, magnetic arches and fine streamers.
/// A warning turns it amber and throws out one broad eruption; critical makes it crimson with three vents.
/// </summary>
internal sealed class AstraStarDesign : IPixelDesign
{
    public string Id => "astra-star";

    public string Name => "Astra Star";

    public string Group => "Astra";

    public int Order => 110;

    public IReadOnlyList<ArtColour> Colours { get; } =
    [
        new("calm", "Calm star", "#F0A848"),
        new("giant", "Hot star", "#8CC4FF"),
        new("flares", "Eruptions", "#FFE0B8"),
    ];

    public IPixelFrame Begin(PixelInputs u) => new Frame(u);

    /// <summary>A pair of spots with the arch between them: all that is the same for every pixel.</summary>
    private sealed class Region
    {
        public Region(Frame f, Vector anchor, Vector tangent, float phase, float size, float lean, float skew)
        {
            var c = f.Turned(anchor);
            var along = f.Turned(tangent);
            var span = .137f * size * (.62f + (.38f * f.Load));
            (X, Y, Skew) = (c.X, c.Y, skew);
            Bound = (.06f + (3.2f * span)) * (.06f + (3.2f * span));
            IsSeen = c.Z > -.74f;
            var pulse = Pulse(phase + f.Phase(1.64f + (.29f * size)));
            Power = (.17f + (1.18f * f.Load) + (f.Fury * (1.47f + (4.15f * pulse)))) * (.55f + pulse) * Smooth(-.74f, -.48f, c.Z);
            (Ux, Uy, Uz) = (along.X * span, along.Y * span, along.Z * span);
            var rise = span * (.92f + (.48f * f.Load) + (.55f * pulse));
            Vx = (c.X + (((c.Y * along.Z) - (c.Z * along.Y)) * lean)) * rise;
            Vy = (c.Y + (((c.Z * along.X) - (c.X * along.Z)) * lean)) * rise;
            Vz = (c.Z + (((c.X * along.Y) - (c.Y * along.X)) * lean)) * rise;
            var deep = MathF.Sqrt(MathF.Max(0, 1 - (span * span)));
            (Fx, Fy, Fz) = (c.X * deep, c.Y * deep, c.Z * deep);
            var det = (Ux * Vy) - (Uy * Vx);
            var aspect = MathF.Abs(det) / (span * span);
            HasArch = aspect > .06f;
            PerDet = HasArch ? 1 / det : 0;
            Arch = Power * Smooth(.06f, .33f, aspect);
            HasSpots = c.Z > -.33f;
            var visible = Smooth(-.33f, -.07f, c.Z);
            Spot = visible;
            Ring = Power * visible;
            Core = f.Fury * visible * (.5f + (4.5f * pulse));
            (AlongX, AlongY, AlongZ, PerSpan) = (along.X, along.Y, along.Z, 1 / span);
        }

        public bool IsSeen { get; }

        public bool HasArch { get; }

        public bool HasSpots { get; }

        public readonly float X, Y, Skew, Bound, Power, Ux, Uy, Uz, Vx, Vy, Vz, Fx, Fy, Fz, PerDet, Arch, Spot, Ring, Core, AlongX, AlongY, AlongZ, PerSpan;
    }

    /// <summary>An eruption: a widening fan of threads.</summary>
    private sealed class Jet
    {
        public Jet(Frame f, float angle, float seed, float root, float amount, float width, float bend)
        {
            (Sin, Cos) = MathF.SinCos(angle);
            (Start, Root, Amount, Width, Bend) = (seed + f.Phase(2.28f), root, amount, width, bend * .34f);
        }

        public readonly float Sin, Cos, Start, Root, Amount, Width, Bend;
    }

    private readonly record struct Vector(float X, float Y, float Z);

    private static float Smooth(float from, float to, float x)
    {
        var t = Math.Clamp((x - from) / (to - from), 0, 1);
        return t * t * (3 - (2 * t));
    }

    private static float Pulse(float phase)
    {
        var v = .5f + (.5f * MathF.Sin(phase));
        v *= v;
        return v * v * v;
    }

    private sealed class Frame : IPixelFrame
    {
        private readonly float _flow, _heat, _warning, _pixels, _sharp, _outer, _blue, _size;
        private readonly float _sinA, _cosA, _sinB, _cosB, _driftZ, _coronaA, _coronaB;
        private readonly float _warp, _extent, _coronaPower, _blaze, _rim, _rimFall, _boost, _level;
        private readonly V3 _base, _corona, _coronaLow, _flare, _cool;
        private readonly Region[] _regions;
        private readonly Jet[] _jets;

        public Frame(PixelInputs u)
        {
            (_flow, _heat, _size) = (u.Flow, u.Heat, u.PixelSize);
            Load = Math.Clamp(u.Load, 0, 1);
            Fury = Smooth(.52f, 1, Load);
            _warning = Smooth(0, .5f, u.Alarm);
            var critical = Smooth(.5f, 1, u.Alarm);
            _pixels = PixelInputs.Res * (.09792f + (.36667f * Load));
            _sharp = _pixels / _size;
            _outer = .89f + (.55f * Load) + _warning;
            _blue = Smooth(.6f, .92f, Load) * (1 - _warning);

            var spin = Phase(.127f);
            (_sinA, _cosA) = MathF.SinCos(spin);
            (_sinB, _cosB) = MathF.SinCos(Phase(.74f));
            _driftZ = MathF.Cos(Phase(.46f));
            _coronaA = Phase(.86f);
            _coronaB = Phase(3.096f);
            _warp = .117f + (.054f * Load);
            _extent = 1 / (.081f + (.08f * Load) + (.029f * Fury) + (.012f * _heat));
            _coronaPower = .052f + (.205f * Load) + (.26f * Fury);
            _blaze = Smooth(.55f, 1, Load) * (1 - (.6f * _warning));
            _rim = .13f + (.23f * Load);
            _rimFall = -MathF.Min(65, _pixels * .66f);

            var t = Math.Clamp(Load + (.055f * (_heat - Load)), 0, 1);
            var c = mix(u.Tint("calm", .9f, .12f, .014f), u.Tint("calm", 1.96f, .795f, .166f), Smooth(0, .37f, t));
            c = mix(c, u.Tint("calm", 2.81f, 1.68f, .69f), Smooth(.32f, .58f, t));
            c = mix(c, u.Tint("giant", 1.7f, 2.38f, 4.35f), Smooth(.54f, .69f, t));
            c = mix(c, u.Tint("giant", 1.49f, 2.99f, 6.44f), Smooth(.7f, 1, t));

            // Between gold and blue it is white-hot: brighter, or it would look grey.
            var white = Smooth(.5f, .61f, t) * (1 - Smooth(.63f, .8f, t));
            c *= 1 + (.9f * white);
            c = mix(c, vec3(2.85f, .77f, .075f), _warning);
            _base = mix(c, vec3(2.7f, .106f, .027f), critical);
            c = mix(u.Tint("calm", 1f, .36f, .088f), u.Tint("calm", 1f, .62f, .34f), Smooth(.44f, .6f, t));
            c = mix(c, u.Tint("giant", .25f, .5f, 1f), Smooth(.56f, .71f, t));
            c = mix(c, vec3(1f, .41f, .045f), _warning);
            _corona = mix(c, vec3(1f, .07f, .035f), critical);
            _coronaLow = _corona * (.4f + (.6f * _corona));
            c = mix(u.Tint("flares", 1f, .72f, .46f), u.Tint("flares", .8f, .91f, 1f), Smooth(.52f, .86f, t));
            c = mix(c, vec3(1f, .71f, .28f), _warning);
            _flare = mix(c, vec3(1f, .34f, .15f), critical);
            c = mix(u.Tint("calm", 1f, .72f, .42f), u.Tint("giant", .42f, .74f, 1f), Smooth(.55f, .66f, t));
            c = mix(c, vec3(1f), .7f * white);
            _cool = mix(c, vec3(1f, .72f, .42f), _warning);

            _regions =
            [
                .. new Region[]
                {
                    new(this, new(-.5312f, .22625f, .81648f), new(.72379f, .62211f, .29851f), 1.3f, 1.28f, .89172f, .15417f),
                    new(this, new(.61985f, -.43989f, .64984f), new(.52097f, -.38861f, -.75998f), 3.7f, .98f, -.50473f, -.08477f),
                    new(this, new(.92703f, .32244f, .19145f), new(-.16059f, .80271f, -.57435f), 5.1f, .95f, .60567f, -.14813f),
                    new(this, new(.3069f, -.3069f, -.9009f), new(-.77599f, -.62875f, -.05016f), 2.3f, 1.51f, -.23852f, .11931f),
                    new(this, new(-.58067f, .57066f, -.58067f), new(-.46831f, .3493f, .81159f), 9.6f, 1.09f, .21697f, -.02789f),
                    new(this, new(-.81816f, -.44899f, -.35919f), new(.09108f, -.71801f, .69005f), .1f, .78f, -.78357f, .01597f),
                }.Where(r => r.IsSeen),
            ];

            var storm = Fury * (1 - _warning);
            var (alarmSin, alarmCos) = MathF.SinCos((u.Time % (MathF.Tau / 2.84f)) * 2.84f);
            var drive = .75f + (.25f * alarmSin);
            var a = .5f + (.5f * MathF.Sin(Phase(2.31f)));
            var b = .5f + (.5f * MathF.Sin(Phase(1.85f) + .97f));
            var d = .5f + (.5f * MathF.Sin(Phase(1.56f) + 3.1f));
            _jets =
            [
                .. new Jet[]
                {
                    new(this, .7f + (.22f * MathF.Sin(Phase(.43f))), 3.4f, float.Lerp(.82f, .49f, _warning), (6.3f * _warning * drive) + (3.95f * storm * a * a * a), .87f + (.71f * _warning), 1),
                    new(this, -2.24f + (.18f * MathF.Cos(Phase(.48f))), 1.5f, float.Lerp(.84f, .36f, critical), (8.6f * critical * drive) + (4.14f * storm * b * b * b * b), .84f + (1.25f * critical), -1),
                    new(this, 2.46f + (.16f * MathF.Cos(Phase(.47f))), 6.2f, float.Lerp(.94f, .64f, critical), (5.25f * critical * (.72f + (.28f * alarmCos))) + (2.56f * storm * d * d * d), 1.13f, -1.4f),
                }.Where(j => j.Amount > .02f),
            ];
            _boost = 1 + (_warning * (.18f + (.38f * drive))) + (critical * (.3f + (.42f * drive)));
            _level = .95f + (.1f * _heat);
        }

        public float Load { get; }

        public float Fury { get; }

        public float Phase(float rate) => (_flow % (MathF.Tau / rate)) * rate;

        /// <summary>From the star's own directions to the screen's.</summary>
        public Vector Turned(Vector v) => new(
            (.93589682f * ((_cosA * v.X) + (_sinA * v.Z))) + (.35227423f * v.Y),
            (-.35227423f * ((_cosA * v.X) + (_sinA * v.Z))) + (.93589682f * v.Y),
            (_cosA * v.Z) - (_sinA * v.X));

        public V3 Shade(V2 at)
        {
            var p = (at - (.5f * PixelInputs.Res)) / _pixels;
            var radius = length(p);
            var h = radius - 1f;
            var isOut = h > 0f;
            var sky = any(isOut) ? iif(isOut, Sky(at), vec3(0f)) : vec3(0f);
            var isFar = h >= _outer;
            if (all(isFar))
            {
                return sky;
            }

            var detail = IsPlain(p, h) ? vec3(0f) : Detail(p);
            var glow = Rim(h, isOut, detail);
            F flare = 0f;
            var c = vec3(0f);
            if (any(radius < 1.84f))
            {
                c = Disc(p, radius, !isOut, detail, ref flare);
            }

            if (any(isOut))
            {
                glow += iif(isOut, Corona(p / max(radius, .001f), h, detail), 0f);
            }

            foreach (var jet in _jets)
            {
                Erupt(jet, p, detail, ref glow, ref flare);
            }

            c = Develop(c, glow * _boost, flare, h, sky);
            return any(isFar) ? iif(isFar, sky, c) : c;
        }

        /// <summary>Adds up the light and brings it to what the screen can show.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private V3 Develop(V3 c, F glow, F flare, F h, V3 sky)
        {
            c += (_corona * glow) + (mix(_coronaLow, _flare, flare / (flare + .9f)) * flare);
            c *= _level * (1f - smoothstep(_outer - .31f, _outer, h));
            return Film(c) + (sky * (1f - smoothstep(0f, .25f, glow)));
        }

        /// <summary>Inside the disc and away from every region and eruption: the small irregularities are not used there.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private bool IsPlain(V2 p, F h)
        {
            if (any(h > -.09f))
            {
                return false;
            }

            foreach (var r in _regions)
            {
                var (x, y) = (p.x - r.X, p.y - r.Y);
                if (any(((x * x) + (y * y)) <= r.Bound))
                {
                    return false;
                }
            }

            foreach (var j in _jets)
            {
                if (any((p.x * j.Cos) + (p.y * j.Sin) >= j.Root - .26f))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>Small irregularities, ±0.5: two noises from one lattice, and their mix.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private V3 Detail(V2 p)
        {
            var q = (p * 31f) + vec2(_cosB, _sinB);
            var i = floor(q);
            var f = q - i;
            f = f * f * (vec2(3f) - (f * 2f));
            var (h00, h10) = (hash21(i), hash21(i + vec2(1f, 0f)));
            var (h01, h11) = (hash21(i + vec2(0f, 1f)), hash21(i + vec2(1f, 1f)));
            var a = mix(mix(h00, h10, f.x), mix(h01, h11, f.x), f.y) - .5f;
            var b = mix(mix(fract(h00 * 57.31f), fract(h10 * 57.31f), f.x), mix(fract(h01 * 57.31f), fract(h11 * 57.31f), f.x), f.y) - .5f;
            return vec3(a, b, .7f * (a - b));
        }

        /// <summary>Two independent noises for little more than the price of one: every lattice point gives both.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static F Twins(V3 p, out F second)
        {
            var i = floor(p);
            var f = p - i;
            f = f * f * f * ((f * ((f * 6f) - 15f)) + 10f);
            var (near, far) = (i * .1031f, (i + 1f) * .1031f);
            (near, far) = (fract(near), fract(far));
            var a0 = Edge(near.x, far.x, near.y, near.z, f.x);
            var a1 = Edge(near.x, far.x, far.y, near.z, f.x);
            var b0 = Edge(near.x, far.x, near.y, far.z, f.x);
            var b1 = Edge(near.x, far.x, far.y, far.z, f.x);
            var both = mix(mix(a0, a1, f.y), mix(b0, b1, f.y), f.z);
            second = both.y;
            return both.x;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static V2 Edge(F x0, F x1, F y, F z, F share)
        {
            var shared = y * (y + 31.32f);
            var (d0, d1) = (shared + (x0 * (z + z + 31.32f)) + (z * 31.32f), shared + (x1 * (z + z + 31.32f)) + (z * 31.32f));
            var h0 = fract((x0 + y + d0 + d0) * (z + d0));
            var h1 = fract((x1 + y + d1 + d1) * (z + d1));
            return vec2(mix(h0, h1, share), mix(fract(h0 * 57.31f), fract(h1 * 57.31f), share));
        }

        private static F Bell(F x) => exp(-(x * x));

        private static V3 Turn(V3 p) => vec3(
            (.8f * p.y) + (.6f * p.z),
            (-.8f * p.x) + (.36f * p.y) - (.48f * p.z),
            (-.6f * p.x) - (.48f * p.y) + (.64f * p.z));

        private static V3 Film(V3 c)
        {
            var y = min(c, 800f);
            y *= 1f + (.16f * y);
            return vec3(sqrt(y.x / (1f + y.x)), sqrt(y.y / (1f + y.y)), sqrt(y.z / (1f + y.z))) * .996f;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private V3 Sky(V2 at)
        {
            var q = at / 25f;
            var id = floor(q);
            var seed = hash21(id + vec2(43.71f, 17.62f));
            var isStar = seed >= .906f;
            if (!any(isStar))
            {
                return vec3(0f);
            }

            var d = (fract(q) - ((.74f * hash22(id + vec2(7.31f, 83.15f))) + .13f)) * 25f;
            var r2 = dot(d, d);
            isStar &= r2 <= 10f;
            if (!any(isStar))
            {
                return vec3(0f);
            }

            // Never thinner than a computed pixel, and dimmer in proportion.
            r2 *= 1 / (_size * _size);
            var mag = (seed - .906f) * (1 / .094f);
            var light = (.085f + (.34f * mag * mag)) * (exp(-r2 * (2.45f - (1.35f * mag))) + (.065f * exp(-r2 * .37f))) / _size;
            var tint = mix(vec3(.68f, .79f, 1f), vec3(1f, .87f, .7f), hash21(id + vec2(19.87f, 4.53f)));
            return tint * iif(isStar, light, 0f);
        }

        /// <summary>The light round the limb.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private F Rim(F h, Mask isOut, V3 detail)
        {
            var far = abs(h);
            var glow = _rim * exp(far * _rimFall) * max(.08f, 1.06f + detail.x + (.45f * detail.z));
            return _blaze > 0
                ? glow + (_blaze * ((.5f * exp(far * -11f)) + (.16f * exp(far * -3.4f))) * iif(isOut, 1f, .55f))
                : glow;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private V3 Disc(V2 p, F radius, Mask isOn, V3 detail, ref F flare)
        {
            var mu = sqrt(max(1f - (radius * radius), 0f));
            var at = vec3(p, mu);
            var jitter = vec2(detail.x + (.45f * detail.z), detail.y + (.31f * detail.x));
            F spot = 0f, light = 0f, plage = 0f;
            foreach (var r in _regions)
            {
                var (x, y) = (p.x - r.X, p.y - r.Y);
                var isNear = ((x * x) + (y * y)) <= r.Bound;
                if (!any(isNear))
                {
                    continue;
                }

                if (r.HasArch)
                {
                    flare += Arch(r, at, radius, jitter, detail, isNear);
                }

                if (r.HasSpots && any(isNear & isOn))
                {
                    Spots(r, at, jitter, isNear, ref spot, ref light, ref plage);
                }
            }

            return any(isOn) ? iif(isOn, Surface(at, radius, spot, light, plage, isOn, ref flare), vec3(0f)) : vec3(0f);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static F Arch(Region r, V3 at, F radius, V2 jitter, V3 detail, Mask isNear)
        {
            var x = at.x - r.Fx + (jitter.x * .029f);
            var y = at.y - r.Fy + (jitter.y * .018f);
            var u = ((x * r.Vy) - (y * r.Vx)) * r.PerDet;
            var v = ((y * r.Ux) - (x * r.Uy)) * r.PerDet;
            isNear = isNear & (v > -.18f) & (v < 1.75f) & (abs(u) < 1.85f);
            if (!any(isNear))
            {
                return 0f;
            }

            var depth = r.Fz + (u * r.Uz) + (v * r.Vz);
            var visible = mix(smoothstep(-.04f, .03f, depth - at.z), 1f, smoothstep(.997f, 1.007f, radius))
                * smoothstep(-.16f, .31f, v);
            var s = length(vec2(u + (r.Skew * v * v), v)) - 1f;
            var thread = Bell(s * 16f) + (.55f * Bell((s + .23f + (.12f * u)) * 21f)) + (.19f * Bell(s * 3.8f));
            var knots = max(.08f, 1.1f + (1.1f * detail.y) + (.3f * detail.z));
            return iif(isNear, visible * thread * knots * r.Arch, 0f);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Spots(Region r, V3 at, V2 jitter, Mask isNear, ref F spot, ref F light, ref F plage)
        {
            var f = vec3(at.x - r.Fx + (jitter.x * .028f), at.y - r.Fy + (jitter.y * .035f), at.z - r.Fz);
            var isLeft = ((f.x * r.AlongX) + (f.y * r.AlongY) + (f.z * r.AlongZ)) < 0f;
            var side = iif(isLeft, 1f, -1f);
            var r1 = length(vec3(f.x + (side * r.Ux), f.y + (side * r.Uy), f.z + (side * r.Uz))) * r.PerSpan;
            var rr = r1 * iif(isLeft, .97f, 1.57f);
            var dark = 1f - (.62f * smoothstep(.14f, .34f, rr)) - (.38f * smoothstep(.24f, .68f, rr));
            spot = max(spot, iif(isNear, dark * r.Spot, 0f));
            var rings = (.018f * Bell(.58f * r1)) + (.63f * Bell(5.9f * (rr - .51f)));
            light += iif(isNear, rings * r.Ring, 0f);
            plage += iif(isNear, (Bell((.79f * r.PerSpan) * length(f)) * r.Ring) + (Bell(r1 * 2.85f) * (r.Core * .9f)), 0f);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private V3 Surface(V3 at, F radius, F spot, F light, F plage, Mask isOn, ref F flare)
        {
            var mu = at.z;
            var tilt = (.93589682f * at.x) - (.35227423f * at.y);
            var n = vec3((_cosA * tilt) - (_sinA * mu), (.35227423f * at.x) + (.93589682f * at.y), (_sinA * tilt) + (_cosA * mu));
            var (coarse, cells, fissures, lace) = Gas(n, _sharp * min(1f, .1f + (1.25f * mu)));

            var granules = smoothstep(-.42f, .34f, cells);
            var heat = exp((1.1f * coarse) + (2.35f * cells)) * (1f - (.42f * fissures));
            var limb = float.Lerp(.1f, .36f, _blue) + (mu * (float.Lerp(.43f, .4f, _blue) + (mu * float.Lerp(.5f, .28f, _blue))));
            var energy = heat * limb * (1 + (.36f * _blue)) * (1f - (.9f * spot * (1f - (.3f * granules))));

            var edge = smoothstep(-.9f, .8f, (1f - radius) * _pixels);
            flare += iif(isOn, Bright(granules * granules, spot, light, plage, lace) * edge, 0f);

            // Cool gas is deeper in colour, hot gas goes towards white.
            return _base * (energy * edge) * mix(_cool, vec3(1f), smoothstep(0f, 1.3f, energy));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private F Bright(F flux, F spot, F light, F plage, F lace) =>
            max(0f, (((light * (.35f + (1.1f * flux))) + (plage * (.05f + (.6f * flux)))) * (1f - (.75f * spot)))
                + (lace * flux * (.1f + (.55f * Load) + (.35f * _blue))));

        /// <summary>The gas at a place of the sphere: coarse clouds, then the fine grain combed along their flow.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private (F Coarse, F Cells, F Fissures, F Lace) Gas(V3 n, F resolution)
        {
            var drift = vec3(_cosB, _sinB, _driftZ);
            var q = (n * 3.65f) + (drift * .39f);
            var a = Twins(q, out var b) - .5f;
            b -= .5f;
            var w = n + (vec3(a, b, .6f * (a - b)) * _warp);
            var g = noise3((w * 4.4f) + (drift * .48f)) - .5f;
            var m = noise3((Turn(w) * 9.1f) - (drift * .48f)) - .5f;
            var k = noise3((w * 18.4f) + (drift * .52f)) - .5f;

            var fissures = smoothstep(-.22f, .2f, m - (.6f * g));
            var cells = Grain(w + (vec3(m, k, g) * .045f), k, drift, resolution, ref fissures);
            return (
                a + (.875f * b) + (1.35f * g) + (1.05f * m) + (.8f * k),
                cells,
                fissures,
                smoothstep(.08f, .42f, (.6f * g) + (.7f * m) + (.5f * k)));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static F Grain(V3 u, F k, V3 drift, F resolution, ref F fissures)
        {
            var turned = Turn(u);
            var l = (noise3((turned * 37f) - (drift * .68f)) - .5f) * smoothstep(8f, 45f, resolution);
            var o = (noise3((u * vec3(82f, 61f, 82f)) + (drift * .93f)) - .5f) * (.3f + (.7f * smoothstep(24f, 108f, resolution)));
            F i = 0f;
            if (any(resolution > 112f))
            {
                i = (noise3((turned * vec3(118f, 150f, 118f)) - (drift * .76f)) - .5f) * smoothstep(112f, 200f, resolution);
            }

            fissures *= Bell(8.5f * ((.5f * k) + l + (.55f * o) + (.4f * i)));
            return (.42f * k) + (.8f * l) + (.95f * o) + (.8f * i);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private F Corona(V2 dir, F h, V3 detail)
        {
            var turn = (3.35f * h) - _coronaA;
            var orbit = vec2(cos(turn), sin(turn));
            var side = vec2(-dir.y, dir.x);
            var other = vec2((-.12884f * orbit.x) - (.99166f * orbit.y), (.99166f * orbit.x) - (.12884f * orbit.y));
            var a = noise2((dir * 3.8f) + (orbit * .67f)) - .5f;
            var b = noise2((dir * 9.4f) + (other * .81f)) - .5f;
            var bend = ((.042f + (.25f * min(h, .85f))) * a) + ((.018f + (.081f * min(h, 1f))) * b)
                + (.004f * detail.x) + (.003f * detail.y);
            var ray = dir + (side * bend);
            var c = noise2((ray * 7.1f) + (orbit * .58f)) - .5f;
            var m = noise2((ray * 23f) - (orbit * .82f)) - .5f;
            var gas = (.98f * c) + (.72f * m) + Threads(ray, ray + (side * ((.029f * m) + (.02f * b))), orbit, h);
            return Fall(h, gas, c + (.48f * m) + (.53f * a));
        }

        /// <summary>How the corona's light falls off with the height.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private F Fall(F h, F gas, F reach)
        {
            var dist = h * _extent;
            var cover = .4f + (1.01f * smoothstep(-.43f, .54f, reach));
            var light = _coronaPower * ((.39f * exp(dist * -5f)) + (.235f * exp(dist * -2.17f))
                + exp((4.17f * gas) - 1.13f - (dist / cover)));
            light += .011f * Load * exp(dist * -.74f);
            return light * smoothstep(-.7f, 1f, h * _pixels);
        }

        /// <summary>The finest of the streamers.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private F Threads(V2 ray, V2 fine, V2 orbit, F h)
        {
            var scale = _sharp * (1f + h);
            var j = noise2((fine * 51f) + (orbit * .64f)) - .5f;
            var k = (noise2((fine * 108f) + (orbit * 1.25f)) - .5f) * smoothstep(50f, 150f, scale);
            var turn = (12.06f * h) - _coronaB;
            var wind = noise2((ray * 77f) + (vec2(cos(turn), sin(turn)) * 2.3f)) - .5f;
            var gas = (.74f * j) + (.66f * k) + (.35f * wind);
            if (any(scale > 130f))
            {
                gas += .58f * (noise2((fine * 190f) - (orbit * 1.6f)) - .5f) * smoothstep(130f, 290f, scale);
            }

            return gas;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Erupt(Jet jet, V2 p, V3 detail, ref F glow, ref F flare)
        {
            var s = (p.x * jet.Cos) + (p.y * jet.Sin) - jet.Root;
            var a = max(s, 0f);
            var u = ((p.y * jet.Cos) - (p.x * jet.Sin) - (jet.Bend * a * a)) / (jet.Width * (.086f + (.26f * a)));
            var isIn = (s >= -.26f) & (s <= 1.95f) & (abs(u) <= 3f);
            if (!any(isIn))
            {
                return;
            }

            var turn = jet.Start - (8f * a);
            var flow = vec2(cos(turn), sin(turn));
            var j = noise2(vec2(u * 1.2f, s * 3.4f) + (flow * vec2(.57f, .62f))) - .5f;
            var m = u + (1.05f * j) + (.1f * detail.x);
            var g = noise2(vec2(m * 3.6f, s * 2.6f) + (flow * vec2(.56f, 1f))) - .5f;
            var k = noise2(vec2(m * 8.2f, s * 3.8f) + (flow * vec2(.55f, -.85f))) - .5f;
            var threads = exp((4.2f * ((.55f * j) + g + (.95f * k) + (.2f * detail.y) + (.14f * detail.z))) - .68f);
            Burn(jet, isIn, vec3(u, s, a), m, vec3(threads, flow), g, ref glow, ref flare);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Burn(Jet jet, Mask isIn, V3 at, F m, V3 gas, F g, ref F glow, ref F flare)
        {
            var (u, s, a) = (at.x, at.y, at.z);
            var (threads, flow) = (gas.x, gas.yz);
            var body = Bell(m * .85f) * (.067f + (.87f * threads)) * (.72f + (.4f * flow.x));
            var folds = Bell((abs(m) - 1.04f - (.26f * flow.y)) * 5f) * (.66f + g);
            var low = min(s, 0f) * (1 / .089f);
            var fade = exp((a * -2.28f) - (low * low)) * smoothstep(0f, .9f, 1.95f - s);
            var spark = exp(-((s * s * 100f) + (u * u * .8649f)));
            var plasma = iif(isIn, jet.Amount * fade * (body + (.7f * folds) + (.59f * spark)) * smoothstep(0f, .8f, 3f - abs(u)), 0f);
            glow += plasma * 1.19f;
            flare += plasma * (.28f + (1.41f * spark));
        }
    }
}
