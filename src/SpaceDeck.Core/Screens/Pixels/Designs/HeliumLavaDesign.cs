using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using SpaceDeck.Core.Screens.Art;
using static SpaceDeck.Core.Screens.Pixels.Glsl;

namespace SpaceDeck.Core.Screens.Pixels.Designs;

/// <summary>
/// A lava lake at night seen from above: dark, wrinkled, slowly drifting crust torn by glowing seams, each plate's relief lit by
/// the seams beside it. With the load the live part widens from a small knot of dull red seams to an open lake with rafts of
/// crust, small fountains and sparks. An alarm splits the lake along a jagged fissure.
/// </summary>
internal sealed class HeliumLavaDesign : IPixelDesign
{
    public string Id => "helium-lava";

    public string Name => "Helium Lava";

    public string Group => "Helium";

    public int Order => 122;

    public IReadOnlyList<ArtColour> Colours { get; } =
    [
        new("melt", "Lava", "#FF7A1E"),
        new("core", "Hottest lava", "#FFE9B0"),
        new("crust", "Crust", "#3A393D"),
    ];

    public IPixelFrame Begin(PixelInputs u) => new Frame(u);

    private sealed class Frame : IPixelFrame
    {
        private const float Scale = 6.6f;      // plates across the screen
        private const int Side = 16;           // the table of plates: this many a side
        private const int Vents = 5;
        private const int Drops = 9;

        private readonly float _load, _load2, _load3, _alarm, _time;
        private readonly float _driftX, _driftY;
        private readonly float _hazeAmount, _reach, _width, _pools, _riftIn, _riftEnd, _riftWidth, _alarmGlow;
        private readonly float _powerScale, _skinHeat, _meltHeat, _surge, _surgeAt, _surgeLight, _dim, _air;
        private readonly V3 _low, _mid, _core, _rock, _sheen, _seamLight, _ambient, _smoke, _fissure;

        // The broad fields at both ends of eight pixels: warp, second warp, two of smoke.
        private readonly Vector256<float> _fieldScale = Vector256.Create(2.7f, 2.7f, 3.1f, 3.1f, 2.3f, 2.3f, 5.1f, 5.1f), _fieldX, _fieldY;

        // Each plate's middle in its cell and its two dice.
        private readonly float[] _siteX = new float[Side * Side], _siteY = new float[Side * Side];
        private readonly float[] _diceX = new float[Side * Side], _diceY = new float[Side * Side];
        private readonly float[] _foldX = new float[Side * Side], _foldY = new float[Side * Side]; // across the folds of its crust
        private readonly float _firstX, _firstY;

        private readonly Vent[] _vents = new Vent[Vents];
        private readonly Drop[] _drops = new Drop[Vents * Drops];
        private readonly int _ventCount;
        private readonly float _upFall;

        public Frame(PixelInputs u)
        {
            (_load, _alarm, _time) = (u.Load, u.Alarm, u.Time);
            _load2 = _load * _load;
            _load3 = _load2 * _load;
            (_driftX, _driftY) = (.30f * u.Flow, .13f * u.Flow);
            _hazeAmount = (.0006f + (.0022f * _load)) * Smooth(0, .5f, _load);
            _reach = float.Lerp(.19f, .88f, MathF.Pow(_load, .82f)) + (.16f * _alarm);
            _width = .046f + (.040f * _load) + (.030f * _load3);
            _pools = .17f * _load3;
            _riftIn = Smooth(0, .7f, _alarm);
            _riftEnd = .07f + (.13f * _alarm);
            _riftWidth = .22f + (.34f * _alarm * _alarm);
            var pulse = .5f + (.5f * MathF.Sin(_time * (2.2f + (_alarm >= .75f ? 2.6f : 0))));
            _alarmGlow = .36f * (.6f + (.4f * pulse));
            _powerScale = .55f + (.45f * u.Heat);
            _skinHeat = .8f + (.25f * u.Heat);
            _meltHeat = (.76f + (.20f * u.Heat) + (.10f * _load)) * (.86f + (.14f * Smooth(0, .25f, _load)));
            var s = (_time * .55f) - MathF.Floor(_time * .55f);
            _surge = _alarm * _alarm * 1.3f * (1 - s);
            _surgeAt = s * .75f;
            _surgeLight = _alarm * .05f * (.6f + (.6f * pulse));
            _dim = .55f * (.25f + (.75f * _load));
            _air = (_load2 * .7f) + (.4f * _alarm);

            _low = u.Tint("melt", 1.05f, .050f, .003f);
            _mid = u.Tint("melt", .95f, .46f, .012f);
            _core = u.Tint("core", .25f, .42f, .20f);
            _rock = u.Tint("crust", .0135f, .0125f, .0135f);
            _sheen = u.Tint("crust", .012f, .0145f, .019f);
            _seamLight = u.Tint("melt", 1f, .15f, .018f);
            _ambient = u.Tint("melt", 1f, .13f, .012f) * _load2;
            _smoke = u.Tint("melt", 1f, .12f, .012f);
            _fissure = u.Tint("melt", 1f, .10f, .01f);

            (_firstX, _firstY) = (MathF.Floor(-_driftX) - (Side / 2), MathF.Floor(-_driftY) - (Side / 2));
            _fieldX = Vector256.Create(
                Vector128.Create(3.1f + (_driftX * .12f), 3.1f + (_driftX * .12f), 11.3f - (_driftX * .10f), 11.3f - (_driftX * .10f)),
                Vector128.Create(_time * .05f, _time * .05f, _time * .11f, _time * .11f));
            _fieldY = Vector256.Create(
                Vector128.Create(7.7f + (_driftY * .12f), 7.7f + (_driftY * .12f), 1.9f - (_driftY * .10f), 1.9f - (_driftY * .10f)),
                Vector128.Create(_time * -.07f, _time * -.07f, _time * .04f, _time * .04f));
            LayPlates(u.Flow);
            _upFall = -(760 - (300 * _load));
            _ventCount = Smooth(.22f, .75f, _load) + _alarm > .01f ? LightVents(u) : 0;
        }

        public V3 Shade(V2 at)
        {
            var p = (at - 240f) * (1 / PixelInputs.Res);
            var (n0, n1, smoke) = Broad(ref p);
            var r = length(p);
            var act = 1f - smoothstep(_reach * .22f, _reach * 1.08f, (r * (.72f + (.56f * n0))) + (.05f * (n1 - .5f)) - .03f);
            F fissure = 9f, rift = 0f;
            if (_alarm > .01f)
            {
                fissure = Fissure(p, n1);
                rift = _riftIn * (1f - smoothstep(0f, _riftEnd, fissure));
            }

            // The plate under this pixel, how far its edge is and which way.
            var q = (p * Scale) + (vec2(n0 - .5f, n1 - .5f) * 1.15f) - vec2(_driftX, _driftY);
            var g = Slope(q * 3.1f);
            var v = q + (.040f * g.yz);
            var e = Plate(v, out var toSeam, out var dice, out var across);

            var w = (act * _width * (.50f + n1)) + (_pools * act * act * smoothstep(.50f, .80f, n1)) - (.030f * (1f - act)) + (rift * _riftWidth) - .012f;
            F up = 0f;
            var sparks = vec3(0f);
            for (var k = 0; k < _ventCount; k++)
            {
                ref readonly var vent = ref _vents[k];
                var d = p - vec2(vent.X, vent.Y);
                var d2 = dot(d, d);
                var isNear = d2 < vent.Reach2;
                if (any(isNear))
                {
                    up += iif(isNear, exp(d2 * _upFall) * vent.Strength, 0f);
                    sparks += Fountain(d, vent.First, vent.Last);
                }
            }

            w += .11f * up;
            var x = e - w;
            var far = max(x, 0f);
            var glow = exp(far * -3.2f);
            var melt = 1f - smoothstep(-.022f, .0165f, x - (.03f * (g.x - .5f)));
            var live = min(act + rift, 1f);
            var power = clamp((w * 9f) + .25f, 0f, 1.5f) * smoothstep(-.03f, .02f, w) * _powerScale;
            var bend = (dot(v, across) * 21f) + (7f * g.x) + (4f * n1);
            var fold = sin(bend);
            var folds = .25f + (.75f * smoothstep(.35f, .75f, (dice.y * .6f) + (g.x * .4f)));

            var c = vec3(0f);
            if (any(melt < .995f))
            {
                var slope = across * (cos(bend) * (1f - (.75f * fold)) * folds * .68f);
                c = Skin(q, g, dice, slope, fold * folds, toSeam, e, glow, power, live);
            }

            if (any(melt > .005f))
            {
                c = mix(c, Melt(q, g, dice.y, fold * folds, e, x, w, up, rift), melt);
            }

            // Thin smoke lit from below, and the glow in the air.
            c = c * (1f - (_dim * smoke));
            c += _smoke * (live * ((.020f * glow * glow * power) + (((.075f * smoke) + .001f) * _air)));
            c += sparks;
            if (_alarm > .01f)
            {
                var ring = (fissure - _surgeAt) * 14f;
                c = c * (1f + (_surge * exp(-(ring * ring))));
                c += _fissure * (_surgeLight * exp(fissure * -7f));
            }

            return Film(c * (1f - (.45f * smoothstep(.35f, .75f, r))));
        }

        /// <summary>
        /// Heat haze (moves p), and the fields so broad that both ends of the eight pixels do: warp, second warp, and smoke.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private (F Warp, F Second, F Smoke) Broad(ref V2 p)
        {
            var (left, y) = (p.x[0], p.y[0]);
            var wide = (p.x[1] - left) * 8;
            var share = new F(Vector256.Create(0f, .125f, .25f, .375f, .5f, .625f, .75f, .875f));
            var ends = new F(Vector256.Create(left, left + wide, left, left + wide, left, left + wide, left, left + wide));
            var n = noise2(vec2((ends * new F(_fieldScale)) + new F(_fieldX), (y * new F(_fieldScale)) + new F(_fieldY))).V;
            if (_hazeAmount > 0)
            {
                // x moves with the height, y with the breadth.
                var (right, t) = (left + wide, _time);
                var inner = sin(new F(Vector256.Create(
                    (left * 23) - (t * 1.7f), (right * 23) - (t * 1.7f), (y * 31) + (t * 2.3f), 0, 0, 0, 0, 0)));
                var bent = sin((inner * 3f) + new F(Vector256.Create((y * 71) + (t * 5.1f), (y * 71) + (t * 5.1f), 0, 0, 0, 0, 0, 0)));
                var up = sin((p.x * 57f) + ((3 * inner[2]) - (t * 4.3f)));
                p += vec2(mix(bent[0], bent[1], share), up) * _hazeAmount;
            }

            var smoke = mix(n[4], n[5], share) * mix(n[6], n[7], share);
            return (mix(n[0], n[1], share), mix(n[2], n[3], share), smoke);
        }

        private static float Smooth(float from, float to, float x)
        {
            var t = Math.Clamp((x - from) / (to - from), 0, 1);
            return t * t * (3 - (2 * t));
        }

        private static float Zig(float along)
        {
            var j = (along * 7) + 3;
            return ((MathF.Abs((j * .5f) - MathF.Floor(j * .5f) - .5f) - .25f) * .16f)
                + ((MathF.Abs((j * 1.31f) + .3f - MathF.Floor((j * 1.31f) + .3f) - .5f) - .25f) * .07f);
        }

        private static V2 Dice(float x, float y) => hash22(vec2(x, y));

        /// <summary>Filmic curve and gamma.</summary>
        private static V3 Film(V3 c)
        {
            c = c * ((2.51f * c) + .03f) / ((c * ((2.43f * c) + .59f)) + .14f);
            return vec3(Gamma(c.x), Gamma(c.y), Gamma(c.z));
        }

        /// <summary>1 / √x to twelve bits.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static F Rough(F x) => Avx.IsSupported ? new F(Avx.ReciprocalSqrt(x.V)) : 1f / sqrt(x);

        /// <summary>x to the power 1 / 2.2, from roots: within half a step of 255.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static F Gamma(F x)
        {
            x = clamp(x, 1e-6f, 1f);
            var half = x * Rough(x);
            var quarter = half * Rough(half);
            return (half * 1.26251f) + (quarter * .03256f) + (x * .18485f) - (half * quarter * .47684f);
        }

        /// <summary>Value noise with its slope: x the value, y and z the gradient.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static V3 Slope(V2 p)
        {
            var i = floor(p);
            var f = p - i;
            var u = f * f * vec2(3f - (2f * f.x), 3f - (2f * f.y));
            var d = vec2(6f * f.x * (1f - f.x), 6f * f.y * (1f - f.y));
            var (x0, y0) = (fract(i.x * .1031f), fract(i.y * .1031f));
            var (x1, y1) = (fract((i.x + 1f) * .1031f), fract((i.y + 1f) * .1031f));
            var (a0, a1) = (x0 * (x0 + 66.66f), x1 * (x1 + 66.66f));
            var (b0, b1) = (x0 + x0 + 33.33f, x1 + x1 + 33.33f);
            var a = Corner(x0, y0, a0, b0);
            var b = Corner(x1, y0, a1, b1) - a;
            var c = Corner(x0, y1, a0, b0) - a;
            var k = Corner(x1, y1, a1, b1) - a - b - c;
            return vec3(a + (b * u.x) + (c * u.y) + (k * u.x * u.y), d.x * (b + (k * u.y)), d.y * (c + (k * u.x)));
        }

        /// <summary>hash21 with what the corners of a cell share worked out.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static F Corner(F x, F y, F a, F b)
        {
            var d = mad(y, b, a);
            return fract((x + y + d + d) * (x + d));
        }

        private static F Fissure(V2 p, F n1)
        {
            var j = (((p.x * .83f) + (p.y * .56f)) * 7f) + 3f;
            var zig = ((abs(fract(j * .5f) - .5f) - .25f) * .16f) + ((abs(fract((j * 1.31f) + .3f) - .5f) - .25f) * .07f);
            return abs((p.y * .83f) - (p.x * .56f) + zig + (.10f * (n1 - .5f)));
        }

        private static F Take(float[] table, Vector256<int> index) => index == Vector256.Create(index[0])
            ? new F(Vector256.Create(table[index[0]]))
            : new(Vector256.Create(table[index[0]], table[index[1]], table[index[2]], table[index[3]],
                table[index[4]], table[index[5]], table[index[6]], table[index[7]]));

        private void LayPlates(float flow)
        {
            for (var y = 0; y < Side; y++)
            {
                for (var x = 0; x < Side; x += 8)
                {
                    var cell = vec2(new F(Vector256.Create(0f, 1, 2, 3, 4, 5, 6, 7)) + (_firstX + x), _firstY + y);
                    var h = hash22(cell);
                    var site = (sin((h * 6.283f) + (vec2(.10f + (.12f * h.y), .10f + (.12f * h.x)) * flow)) * .36f) + .5f;
                    var dice = hash22(cell + 7.3f);
                    var at = (y * Side) + x;
                    site.x.V.CopyTo(_siteX, at);
                    site.y.V.CopyTo(_siteY, at);
                    dice.x.V.CopyTo(_diceX, at);
                    dice.y.V.CopyTo(_diceY, at);
                    cos(dice.x * 6.283f).V.CopyTo(_foldX, at);
                    sin(dice.x * 6.283f).V.CopyTo(_foldY, at);
                }
            }
        }

        private int LightVents(PixelInputs u)
        {
            var (count, drop) = (0, 0);
            for (var k = 0; k < Vents; k++)
            {
                var strength = k < 3 ? Smooth(.22f, .75f, _load) : Smooth(.1f, .5f, _alarm);
                if (strength < .01f)
                {
                    continue;
                }

                var clock = (u.Flow * (.42f + (.07f * k))) + (k * .37f);
                var slot = MathF.Floor(clock);
                var t = clock - slot;
                var h = Dice(slot, (k * 17f) + 3);
                var (hx, hy) = (h.x[0], h.y[0]);
                var (atX, atY) = ((hx - .5f) * (.16f + (.62f * _load)), (hy - .5f) * (.16f + (.62f * _load)));
                if (k >= 3)
                {
                    var s = (hx - .5f) * .9f;
                    var zig = Zig(s);
                    (atX, atY) = ((.83f * s) + (.56f * zig), (.56f * s) - (.83f * zig));
                }

                var reach = (.10f + (.13f * _load) + (.07f * _alarm)) * (.7f + (.6f * hy));
                var first = drop;
                for (var i = 0; i < Drops; i++)
                {
                    var z = Dice(i + (slot * 3.7f), (k * 5.1f) + (hx * 9));
                    var (zx, zy) = (z.x[0], z.y[0]);
                    var life = (t - (zy * .45f)) / (.35f + (.2f * zx));
                    if (life is > 0 and < 1)
                    {
                        _drops[drop++] = ThrowDrop(u, i, zx, zy, life, reach, strength);
                    }
                }

                var envelope = Smooth(0, .12f, t) * (1 - Smooth(.45f, 1, t)) * strength;
                _vents[count++] = new(atX, atY, reach * reach * 1.5f, envelope, first, drop);
            }

            return count;
        }

        private Drop ThrowDrop(PixelInputs u, int i, float zx, float zy, float life, float reach, float strength)
        {
            var (sin, cos) = MathF.SinCos(6.283f * ((zx * 7.3f) + (i * .382f)));
            var way = reach * (.35f + (.75f * zy));
            var (dirX, dirY) = (cos * way, sin * way);
            var gone = life * (1.6f - (.6f * life));
            var speed = (1.6f - (1.2f * life)) * .05f;
            var (alongX, alongY) = (dirX * speed, (dirY * speed) + (.004f * (1 - (2 * life))));

            // Never thinner than a computed pixel, and dimmer in proportion.
            var drawn = .0021f + (.0036f * zy * (1 - life));
            var radius = MathF.Max(drawn, .85f * u.PixelSize / PixelInputs.Res);
            var heat = float.Lerp(1.2f, .60f, life);
            var light = .55f * strength * (1 - (life * life)) * (drawn / radius);
            var (h2, h4) = (heat * heat, heat * heat * heat * heat);
            var colour = ((_low * h2) + (_mid * h4) + (_core * (h4 * h4))) * (light * 4);
            return new((dirX * gone), (dirY * gone) + (.05f * life * (1 - life)), alongX, alongY,
                1 / ((alongX * alongX) + (alongY * alongY)), 2 / (radius * radius), colour);
        }

        /// <summary>The smooth distance to the nearest seams; the way to them, and the plate's dice.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private F Plate(V2 v, out V2 toSeam, out V2 dice, out V2 across)
        {
            var cell = floor(v);
            var f = v - cell;
            var column = Vector256.ConvertToInt32((cell.x - _firstX).V);
            var row = Vector256.ConvertToInt32((cell.y - _firstY).V);
            var index = Vector256.Min(Vector256.Max(row, Vector256<int>.One), Vector256.Create(Side - 2));
            index = (index * Side) + Vector256.Min(Vector256.Max(column, Vector256<int>.One), Vector256.Create(Side - 2));

            // Eight neighbours lie in one, two or three cells.
            Span<int> cells = stackalloc int[8];
            Span<Mask> parts = stackalloc Mask[8];
            var (count, left) = (0, 0xFFu);
            while (left != 0)
            {
                cells[count] = index[System.Numerics.BitOperations.TrailingZeroCount(left)];
                var part = Vector256.Equals(index, Vector256.Create(cells[count]));
                parts[count++] = new(part.AsSingle());
                left &= ~part.ExtractMostSignificantBits();
            }

            Span<V2> sites = stackalloc V2[9];
            F nearest = 9f;
            var own = vec2(0f);
            var ownIndex = index.AsSingle();
            for (var k = 0; k < sites.Length; k++)
            {
                var (dx, dy) = ((k % 3) - 1, (k / 3) - 1);
                var step = (dy * Side) + dx;
                var s = vec2(_siteX[cells[0] + step], _siteY[cells[0] + step]);
                for (var i = 1; i < count; i++)
                {
                    s = iif(parts[i], vec2(_siteX[cells[i] + step], _siteY[cells[i] + step]), s);
                }

                s += vec2(dx - f.x, dy - f.y);
                sites[k] = s;
                var d = dot(s, s);
                var isNearer = d < nearest;
                nearest = min(d, nearest);
                own = iif(isNearer, s, own);
                ownIndex = Vector256.ConditionalSelect(isNearer.V, (index + Vector256.Create(step)).AsSingle(), ownIndex);
            }

            F sum = 0f;
            var way = vec2(0f);
            for (var k = 0; k < sites.Length; k++)
            {
                var s = sites[k];
                var d = s - own;
                var l = dot(d, d);
                var one = Rough(max(l, 1e-4f));
                var x = max((dot(s, s) - nearest) * .5f * one, 0f) + .05f;
                x = Avx.IsSupported ? new F(Avx.Reciprocal((x * x).V)) : 1f / (x * x);
                x = iif(l > 1e-4f, x * x, 0f);
                sum += x;
                way += d * (x * one);
            }

            var share = 1f / sum;
            toSeam = way * share;
            dice = vec2(Take(_diceX, ownIndex.AsInt32()), Take(_diceY, ownIndex.AsInt32()));
            across = vec2(Take(_foldX, ownIndex.AsInt32()), Take(_foldY, ownIndex.AsInt32()));
            return sqrt(sqrt(share)) - .05f;
        }

        /// <summary>Folded, grainy crust: the night sky on its glassy skin, the light of the seams raking over the folds, thin places glowing.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private V3 Skin(V2 q, V3 g, V2 dice, V2 slope, F fold, V2 toSeam, F e, F glow, F power, F live)
        {
            var grain = Slope((q * 13f) + (dice * 9f));
            var near = glow * glow * glow;
            slope += (g.yz * .40f) + (grain.yz * .30f) - (toSeam * (near * .55f)) + ((dice - .5f) * .30f);
            var nz = inversesqrt(1f + dot(slope, slope));
            var n = vec3(-slope, 1f) * nz;
            var hollow = .55f + (.45f * fold);
            var pale = (.55f + (.9f * grain.x)) * (.6f + (.7f * dice.y)) * (.6f + (.4f * hollow));

            var sky = max(dot(n, vec3(-.42f, .55f, .72f)), 0f);
            var shine = max(dot(n, vec3(-.24f, .32f, .917f)), 0f);
            shine *= shine;
            shine *= shine;
            shine *= shine;
            shine *= shine;
            var joint = .12f + (.88f * smoothstep(-.005f, .055f, e - (.02f * (g.x - .5f))));
            var c = ((_rock * (pale * (.35f + (1.3f * sky * sky)))) + (_sheen * (shine * (.3f + (.7f * grain.x))))) * joint;

            var face = max(dot(n, vec3(toSeam * .93f, .22f)), 0f);
            var fall = (near * .9f) + (.22f * glow);
            c += _seamLight * (face * fall * power * pale * (.66f + (.50f * fold)) * 1.42f);
            c += _ambient * (live * pale * (.003f + (.05f * n.y * n.y)));
            var t = (.36f + (.40f * g.x)) * (near * near * near * near) * min(power * 1.1f, 1f);
            t += live * (_load * .34f) * smoothstep(.52f, .95f, (.55f * (grain.x + g.x)) - (.34f * hollow) + (.10f * near) + (.06f * _load));
            return c + Glow(t * _skinHeat);
        }

        /// <summary>Open melt: quicker than the crust, with streaks of scum and thin new skin where a plate has sunk.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private V3 Melt(V2 q, V3 g, F dice, F fold, F e, F x, F w, F up, F rift)
        {
            var a = noise2(vec2((q.x * 2.08f) - (q.y * 1.56f) - (_driftX * 1.3f) + (.22f * g.y), (q.x * 1.56f) + (q.y * 2.08f) - (_driftY * 1.3f) + (.22f * g.z)));
            var b = noise2(vec2((a * 2.5f) + (q.x * 3.5f) - (q.y * 6.09f) + (_driftX * 2.1f), (a * -1.7f) + (q.x * 6.09f) + (q.y * 3.5f) + (_driftY * 2.1f)));
            var t = .62f + (.13f * smoothstep(0f, .22f, -x)) + (.42f * (a - .5f)) + (.26f * (b - .5f));
            t *= 1f - (.40f * smoothstep(.30f, .85f, (b * .55f) + ((1f - a) * .45f)) * smoothstep(0f, .09f, -x));
            var young = smoothstep(.07f, .17f, e + (.10f * (b - .5f))) * (1f - (.75f * rift)) * (1f - up);
            t *= 1f - (young * (.36f + (.20f * fold) + (.25f * (dice - .5f))));
            t += (.35f * up) + (_alarmGlow * rift) - (.16f * _alarm * (1f - rift));
            t *= _meltHeat * (.50f + (.50f * smoothstep(0f, .05f, w)));
            return Glow(max(t, 0f)) * 1.25f;
        }

        /// <summary>Drops of melt in the air above one vent, drawn along their way.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private V3 Fountain(V2 d, int first, int last)
        {
            var c = vec3(0f);
            for (var i = first; i < last; i++)
            {
                ref readonly var drop = ref _drops[i];
                var (rx, ry) = (d.x - drop.X, d.y - drop.Y);
                var x = clamp(((rx * drop.AlongX) + (ry * drop.AlongY)) * drop.PerLength2, -1f, 0f);
                rx -= x * drop.AlongX;
                ry -= x * drop.AlongY;
                var g = 1f / ((((rx * rx) + (ry * ry)) * drop.PerRadius2) + 1f);
                c += drop.Colour * (g * g * (1f + (.8f * x)));
            }

            return c;
        }

        /// <summary>The light of melt: 0 cold, 1 orange, 1.4 nearly white.</summary>
        private V3 Glow(F t)
        {
            var a = t * t;
            var b = a * a;
            return (_low * a) + (_mid * b) + (_core * (b * b));
        }

        private readonly record struct Vent(float X, float Y, float Reach2, float Strength, int First, int Last);

        private readonly record struct Drop(float X, float Y, float AlongX, float AlongY, float PerLength2, float PerRadius2, V3 Colour);
    }
}
