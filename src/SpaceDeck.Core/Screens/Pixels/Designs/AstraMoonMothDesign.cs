using System.Runtime.CompilerServices;
using SpaceDeck.Core.Screens.Art;
using static SpaceDeck.Core.Screens.Pixels.Glsl;

namespace SpaceDeck.Core.Screens.Pixels.Designs;

/// <summary>
/// A luna moth hovering at night, filmed with a macro lens: thin bending wings with the moon behind them. With load it comes
/// closer, beats faster (at most 3.5 times a second) and whirls up more dust; an alarm bares the red eyespots of its hindwings.
/// </summary>
internal sealed class AstraMoonMothDesign : IPixelDesign
{
    public string Id => "astra-moon-moth";

    public string Name => "Astra Moon Moth";

    public string Group => "Astra";

    public int Order => 113;

    public IReadOnlyList<ArtColour> Colours { get; } =
    [
        new("wing", "Wings", "#A5CFA0"),
        new("edge", "Wing edge", "#6B2F38"),
        new("dust", "Dust and fur", "#D9C79A"),
        new("night", "Night", "#1E3634"),
    ];

    public IPixelFrame Begin(PixelInputs u) => new Frame(u);

    /// <summary>One pair of wings: a sheet that turns about the body's axis and bends as w = Bend·u² + Twist·u·v.</summary>
    private readonly record struct Sheet(F Sin, F Cos, float Bend, float Twist);

    private sealed class Frame : IPixelFrame
    {
        private const float Distance = 3.1f;
        private const float Tau = 6.28318f;
        private const int Cells = 48;
        private const int Stride = 56;
        private const float LightX = .42f;
        private const float LightY = .50f;
        private const float LightZ = -.757f;

        private readonly float _load;
        private readonly float _alarm;
        private readonly float _time;
        private readonly float _heat;
        private readonly float _flash;
        private readonly float _tailCos;
        private readonly float _tailSin;
        private readonly float _tailSwing;
        private readonly float _tailDrift;
        private readonly float _perScale;
        private readonly float _px;
        private readonly float _speed;
        private readonly float _exposure;
        private readonly V2 _centre;
        private readonly V3 _axisX;
        private readonly V3 _axisY;
        private readonly V3 _axisZ;
        private readonly V3 _eye;
        private readonly (float SinRight, float CosRight, float SinLeft, float CosLeft) _foreTurn;
        private readonly (float SinRight, float CosRight, float SinLeft, float CosLeft) _hindTurn;
        private readonly (float Bend, float Twist) _foreFlex;
        private readonly (float Bend, float Twist) _hindFlex;
        private readonly (float Sin, float Cos) _sweep;
        private readonly V2 _whirl1;
        private readonly V2 _whirl2;
        private readonly float _stir1;
        private readonly float _stir2;
        private readonly float _dustAmount;
        private readonly V2 _drift;
        private readonly float _antennaSway;
        private readonly float _combs;
        private readonly float _glint;
        private readonly (float X, float Y, float Size, float Strength)[] _discs = new (float, float, float, float)[9];

        private readonly float[] _hazes = new float[Stride * (Cells + 1)];
        private readonly float[] _leaves = new float[Stride * (Cells + 1)];

        private readonly V3 _pigmentLow;
        private readonly V3 _pigmentHigh;
        private readonly V3 _pigmentRoot;
        private readonly V3 _margin;
        private readonly V3 _through;
        private readonly V3 _fill;
        private readonly V3 _sheen;
        private readonly V3 _veinLight;
        private readonly V3 _fringe;
        private readonly V3 _wine;
        private readonly V3 _wineLight;
        private readonly V3 _stalk;
        private readonly V3 _tail;
        private readonly V3 _alarmRed;
        private readonly V3 _ringFore;
        private readonly V3 _ringHind;
        private readonly V3 _iris;
        private readonly V3 _irisLit;
        private readonly V3 _window;
        private readonly V3 _furLow;
        private readonly V3 _furHigh;
        private readonly V3 _furRim;
        private readonly V3 _antennaLow;
        private readonly V3 _antennaHigh;
        private readonly V3 _dust;
        private readonly V3 _dustNear;
        private readonly V3 _haze;
        private readonly V3 _black;
        private readonly V3 _discColour;
        private readonly V3 _aura;
        private readonly V3 _alarmAura;

        public Frame(PixelInputs u)
        {
            var (load, a, t) = (Math.Clamp(u.Load, 0, 1), Math.Clamp(u.Alarm, 0, 1), u.Time);
            (_load, _alarm, _time, _heat) = (load, a, t, Math.Clamp(u.Heat, 0, 1));

            // The beat: from the flow at rest, from the clock in an alarm.
            var ph = Tau * Part(u.Flow * 2.9f);
            var pw = Tau * Part(t * 3.4f);
            var amp = .36f + (.30f * load);
            var (bent, wild) = (ph + (.35f * MathF.Sin(ph)), pw + (.4f * MathF.Sin(pw)));
            var wildBeat = MathF.Sin(wild) * (.86f + (.14f * MathF.Sin(t * 7.1f)));
            var beat = float.Lerp(MathF.Sin(bent), wildBeat, a * .8f);
            var speed = float.Lerp(MathF.Cos(bent), MathF.Cos(wild), a * .8f) * amp * 1.25f;
            _speed = MathF.Abs(speed);
            _tailCos = float.Lerp(MathF.Cos(ph), MathF.Cos(pw), a * .8f);
            _tailSin = float.Lerp(MathF.Sin(ph), MathF.Sin(pw), a * .8f);
            _tailSwing = .05f + (.05f * load) + (.05f * a);
            _tailDrift = t * .9f;
            _flash = a * (.5f + (.5f * MathF.Sin(t * 7.5f)));
            var fore = .20f + (amp * (1 + (.12f * a)) * beat);
            var hind = .10f + (amp * .72f * float.Lerp(MathF.Sin(bent - .55f), wildBeat, a * .8f));
            var uneven = .05f * MathF.Sin(t * .9f);
            _foreTurn = Turn(fore, uneven);
            _hindTurn = Turn(hind, uneven);
            _foreFlex = ((-speed * .17f) - .05f, speed * .15f);
            _hindFlex = ((-speed * .10f) - .10f, speed * .16f);
            _sweep = MathF.SinCos(.10f + (.06f * beat) - (.42f * a));

            // The body's axes as the camera sees them.
            var (sy, cy) = MathF.SinCos(.30f + (.13f * MathF.Sin(t * .37f)) + (.05f * MathF.Sin(t * .83f)) + (a * .06f * MathF.Sin(t * 9)));
            var (sp, cp) = MathF.SinCos(.34f + (.08f * MathF.Sin((t * .29f) + 1)) - (.07f * beat));
            var (sr, cr) = MathF.SinCos(-.13f + (.07f * MathF.Sin((t * .43f) + 2)) + (.03f * MathF.Sin(t * 1.1f)));
            V3 Roll(float x, float y, float z) => new((x * cr) - (y * sr), (x * sr) + (y * cr), z);
            (_axisX, _axisY, _axisZ) = (Roll(cy, sy * sp, -sy * cp), Roll(0, cp, sp), Roll(sy, -cy * sp, cy * cp));
            _eye = vec3(_axisX.z, _axisY.z, _axisZ.z) * Distance;

            var scale = .108f + (.335f * load) - (.02f * a);
            _perScale = 1 / scale;
            _px = u.PixelSize / (PixelInputs.Res * scale);
            _exposure = .85f + (.75f * load);
            var (x0, y0) = (-.004f + (.016f * MathF.Sin(t * .31f)) + (.008f * MathF.Sin(t * .77f)),
                .012f + (.10f * load * scale) + (.010f * MathF.Cos(t * .41f)) - (.060f * scale * beat));
            _centre = new(x0, y0);

            _whirl1 = new(x0 + (.62f * scale), y0 - (.35f * scale));
            _whirl2 = new(x0 - (.62f * scale), y0 - (.35f * scale));
            var stir = .25f + (.7f * load) + (.15f * a);
            _stir1 = stir * (1.05f + (.6f * MathF.Sin(u.Flow * 1.7f)));
            _stir2 = -stir * (1.05f + (.6f * MathF.Sin((u.Flow * 1.4f) + 1)));
            _dustAmount = .20f + (1.25f * load) + (.5f * a);
            _drift = new(.10f * MathF.Sin(u.Flow * .5f), -u.Flow * .22f);
            _antennaSway = t * 2.3f;
            _combs = 1 - Step(.003f, .009f, _px);
            _glint = 1 - Step(.006f, .016f, _px);
            for (var i = 0; i < _discs.Length; i++)
            {
                var h = hash22(vec2(i + 2.7f, 31.4f));
                var (hx, hy) = (h.x[0], h.y[0]);
                _discs[i] = (.17f + ((hx - .5f) * .95f) + (.006f * MathF.Sin((t * .21f) + i)),
                    .25f + ((hy - .5f) * .62f) + (.006f * MathF.Cos((t * .17f) + (2 * i))), .022f + (.036f * hx), .25f + (.75f * hy));
            }

            GrowForest();
            var warm = _heat * .30f;
            V3 Pigment(float r, float g, float b) => mix(u.Tint("wing", r, g, b), u.Tint("wing", .60f, .68f, .38f), warm);
            _pigmentLow = Pigment(.20f, .35f, .28f);
            _pigmentHigh = Pigment(.52f, .66f, .47f);
            _pigmentRoot = u.Tint("wing", .70f, .86f, .66f);
            _margin = u.Tint("wing", .52f, .50f, .33f);
            _through = vec3(.784f, .88f, .80f) * 1.25f;
            _fill = vec3(.62f, .86f, 1f);
            _sheen = u.Tint("wing", .30f, .44f, .46f) * .55f;
            _veinLight = u.Tint("wing", .50f, .62f, .46f) * .05f;
            _fringe = u.Tint("wing", .75f, .88f, .62f) * .045f;
            _wine = u.Tint("edge", .105f, .016f, .026f);
            _wineLight = u.Tint("edge", .20f, .17f, .18f) * .16f;
            _stalk = u.Tint("edge", .10f, .022f, .026f);
            _tail = u.Tint("edge", .20f, .06f, .10f) * .12f;
            _iris = u.Tint("edge", .030f, .012f, .018f);
            _irisLit = u.Tint("edge", .12f, .02f, .03f);
            _ringFore = u.Tint("dust", .50f, .34f, .12f);
            _ringHind = mix(_ringFore, vec3(.75f, .33f, .07f), a);
            _alarmRed = mix(vec3(.62f, .20f, .03f), vec3(.62f, .022f, .012f), Step(.4f, 1, a));
            _window = u.Tint("wing", .30f, .42f, .36f);
            _furLow = u.Tint("dust", .40f, .355f, .27f);
            _furHigh = u.Tint("dust", 1f, .95f, .80f);
            _furRim = u.Tint("dust", .80f, .92f, .84f) * .70f;
            _antennaLow = u.Tint("dust", .17f, .115f, .055f) * (.26f + (.22f * load));
            _antennaHigh = u.Tint("dust", .60f, .50f, .30f) * (.26f + (.22f * load));
            _dust = mix(u.Tint("dust", .80f, .72f, .45f), vec3(1f, .42f, .12f), a * .7f);
            _dustNear = _dust * vec3(.9f, 1f, 1f) * (.045f * (.25f + load + (.6f * a)));
            _haze = u.Tint("night", .0046f, .0115f, .0108f);
            _black = u.Tint("night", .00003f, .0001f, .0001f);
            _discColour = u.Tint("night", .010f, .021f, .018f);
            _aura = u.Tint("night", .0022f, .0050f, .0040f) * (.25f + load);
            _alarmAura = vec3(.024f, .003f, .001f) * (a * (.3f + (.7f * _flash)));
        }

        public V3 Shade(V2 at)
        {
            var uv = (at * (1 / PixelInputs.Res)) - .5f;
            var p = (uv - _centre) * _perScale;
            var pp = dot(p, p);
            var stirred = Stirred(uv);
            F open = 1f;
            var moth = vec3(0f);
            if (any(pp < 3.2f))
            {
                moth = Moth(p, ref open);
                open = iif(pp < 3.2f, open, 1f);
                moth = iif(pp < 3.2f, moth, vec3(0f));
            }

            var near = exp(pp * -1.1f);
            var c = moth;
            if (any(open > .003f))
            {
                c += (Forest(uv) + (_aura * (near * mad(near, .5f, .5f))) + FarDust(stirred, near)) * open;
            }

            c += NearDust(stirred, near) + (_alarmAura * near);
            c = c * (1f - (.9f * dot(uv, uv)));
            c = max(1f - (c * .325f), 0f);
            c *= c;
            c *= c;
            c = 1f - (c * c);
            return vec3(Shown(c.x), Shown(c.y), Shown(c.z));
        }

        /// <summary>The air: two whirls under the wings turn the dust to and fro.</summary>
        private V2 Stirred(V2 uv)
        {
            var (a, b) = (uv - _whirl1, uv - _whirl2);
            var ka = Fall(dot(a, a) * 14f) * _stir1;
            var kb = Fall(dot(b, b) * 14f) * _stir2;
            return vec2(uv.x - (a.y * ka) - (b.y * kb), uv.y + (a.x * ka) + (b.x * kb));
        }

        private V3 Forest(V2 uv)
        {
            // Eight pixels side by side: the soft trunks and leaves come from the table at the first and the last.
            var (first, last, row) = (uv.x[0], uv.x[7], uv.y[0]);
            var ramp = (uv.x - first) * (1 / (last - first));
            var (from, to) = (Look(first, row), Look(last, row));
            var c = (_haze * mad(ramp, to.Haze - from.Haze, from.Haze)) + _black;
            F light = 0f;
            foreach (var (dx, dy, size, strength) in _discs)
            {
                var (qx, qy) = (uv.x - dx, uv.y - dy);
                var d2 = (qx * qx) + (qy * qy);
                var edge = size * 1.08f;
                if (any(d2 < edge * edge))
                {
                    var d = sqrt(d2);
                    light += (1f - smoothstep(size * .80f, edge, d)) * mad(smoothstep(size * .3f, size, d), .45f, .55f) * strength;
                }
            }

            return c + (_discColour * (light * mad(mad(ramp, to.Leaves - from.Leaves, from.Leaves), .8f, .2f)));
        }

        private (float Haze, float Leaves) Look(float x, float y)
        {
            var (fx, fy) = (Math.Clamp((x + .5f) * Cells, 0, Cells - .001f), Math.Clamp((y + .5f) * Cells, 0, Cells - .001f));
            var (ix, iy) = ((int)fx, (int)fy);
            (fx, fy) = (fx - ix, fy - iy);
            var i = (iy * Stride) + ix;
            float Blend(float[] of)
            {
                var low = of[i] + ((of[i + 1] - of[i]) * fx);
                var high = of[i + Stride] + ((of[i + Stride + 1] - of[i + Stride]) * fx);
                return low + ((high - low) * fy);
            }

            return (Blend(_hazes), Blend(_leaves));
        }

        /// <summary>The moon's haze behind blurred trunks and leaves, one value every ten units.</summary>
        private void GrowForest()
        {
            for (var row = 0; row <= Cells; row++)
            {
                for (var column = 0; column <= Cells; column += 8)
                {
                    var x = (vec2(column, 0f).x + new F(System.Runtime.Intrinsics.Vector256.Create(0f, 1, 2, 3, 4, 5, 6, 7))) * (1f / Cells) - .5f;
                    F y = ((float)row / Cells) - .5f;
                    var (dx, dy) = (x - .20f, y - .27f);
                    var r2 = (dx * dx) + (dy * dy);
                    var trunks = noise2(vec2((x * 8.3f) + (.7f * y) + 3.1f, (y * .7f) + 7f));
                    var leaves = noise2(vec2((x * 5f) + (.02f * _time), (y * 6.5f) + 9f));
                    var haze = (exp(r2 * -9f) + (.22f * exp(r2 * -2.6f))) * smoothstep(.30f, .80f, (.55f * trunks) + (.50f * leaves));
                    for (var i = 0; i < 8; i++)
                    {
                        (_hazes[(row * Stride) + column + i], _leaves[(row * Stride) + column + i]) = (haze[i], leaves[i]);
                    }
                }
            }
        }

        private V3 FarDust(V2 at, F near)
        {
            return _dust * (Grains((at * 17f) + (_drift * 3f), .050f, 3f) * (.42f * _dustAmount) * mad(near, 1.1f, .22f));
        }

        private V3 NearDust(V2 at, F near)
        {
            // Rings of grains far out of focus close to the lens, and a few sharp ones.
            var q = (at * 4.3f) + (_drift * 1.6f);
            var id = floor(q);
            var h = hash22(id + 21f);
            var f = q - id - .3f - (h * .4f);
            var d2 = dot(f, f);
            var c = vec3(0f);
            var seen = (d2 < .0068f) & (fract((h.x * 5.7f) + (h.y * 9.1f)) >= .62f);
            if (any(seen))
            {
                var d = sqrt(d2) * (1 / .075f);
                c = _dustNear * iif(seen, (1f - smoothstep(.8f, 1.1f, d)) * mad(d, .5f, .5f) * mad(h.y, .7f, .3f), 0f);
            }

            return c + (_dust * (Grains((at * 9f) + (_drift * 2.2f), .042f, 37f) * (near + .3f) * (.55f * _dustAmount)));
        }

        private F Grains(V2 q, float size, float seed)
        {
            var id = floor(q);
            var h = hash22(id + seed);
            var f = q - id - .2f - (h * .6f);
            var small = fract((h.x * 13.7f) + (h.y * 5.3f));
            var d = dot(f, f) * (1 / (size * size)) * mad(small, 3f, .55f);
            var seen = (d < 4f) & (fract((h.x * 7.3f) + (h.y * 3.1f)) >= .46f);
            if (!any(seen))
            {
                return 0f;
            }

            var twinkle = mad(sin((_time * mad(h.x, 3f, 1.5f)) + (h.y * 40f)), .5f, .5f);
            return iif(seen, Fall(d) * mad(small, -.8f, 1.3f) * mad(twinkle * twinkle * twinkle, .85f, .15f), 0f);
        }

        /// <summary>The moth's light; <paramref name="open"/> becomes how much of what is behind it can be seen.</summary>
        private V3 Moth(V2 p, ref F open)
        {
            var d = vec3(Along(p, _axisX), Along(p, _axisY), Along(p, _axisZ));
            var across = (d.x * _eye.z) - (d.z * _eye.x);
            var isRight = across > 0f;
            var side = iif(isRight, 1f, -1f);
            var ray = vec3(d.x * side, d.y, d.z);
            var from = vec3(_eye.x * side, _eye.y, _eye.z);
            var c = vec3(0f);
            Wings(from, ray, side, isRight, ref c, ref open);
            Antennae(from, ray, side, ref c, ref open);
            Body(d, across, side, ref c, ref open);
            return c;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static F Along(V2 p, V3 axis) => mad(p.x, axis.x, mad(p.y, axis.y, axis.z * -Distance));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Sheet SheetOf((float SinRight, float CosRight, float SinLeft, float CosLeft) turn, (float Bend, float Twist) flex, Mask isRight)
        {
            return new(iif(isRight, turn.SinRight, turn.SinLeft), iif(isRight, turn.CosRight, turn.CosLeft), flex.Bend, flex.Twist);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void Wings(V3 from, V3 ray, F side, Mask isRight, ref V3 c, ref F open)
        {
            // About where the ray passes the body: the hindwings never reach high, the forewings never low.
            var level = from.y + ray.y;
            if (all(level < -.75f))
            {
                HindOnly(from, ray, side, isRight, ref c, ref open);
                return;
            }

            var sheet = SheetOf(_hindTurn, _hindFlex, isRight);
            var (hq, hindEdge, tail, hindBlur, hindMask) = (vec2(0f), (F)(-1f), (F)0f, (F)0f, (F)0f);
            if (any(level < .45f))
            {
                hindMask = Hind(from, ray, sheet, side, out hq, out hindEdge, out tail, out hindBlur);
            }

            var foreSheet = SheetOf(_foreTurn, _foreFlex, isRight);
            var foreOk = Hit(from, ray, foreSheet, out var fuv, out var ft);
            var (fx, fy) = (fuv.x, fuv.y - .07f);
            var fq = vec2((fx * _sweep.Cos) - (fy * _sweep.Sin), (fy * _sweep.Cos) + (fx * _sweep.Sin));
            var foreEdge = ForeShape(fq, out var lead);
            var foreBlur = (_px * .8f) + (abs((Distance * (1f - ft)) - .10f) * .012f) + (saturate(fq.x) * (_speed * .018f));
            var foreMask = iif(foreOk, smoothstep(-foreBlur, foreBlur, foreEdge), 0f);
            if (any((hindMask > .002f) & (foreMask < .998f)))
            {
                var shadow = 1f - (.55f * exp(min(foreEdge, 0f) * 16f));
                var hind = (Wing(hq, hindEdge, 0f, Normal(hq, sheet, side), hindBlur, side, true, 0f) * shadow) + (_tail * tail);
                c = hind * (hindMask * _exposure);
                open = 1f - hindMask;
            }

            if (any(foreMask > .002f))
            {
                var fore = Wing(fq, foreEdge, lead, Normal(fuv, foreSheet, side), foreBlur, side, false, smoothstep(-.02f, .03f, hindEdge));
                c = mix(c, fore * _exposure, foreMask);
                open *= 1f - foreMask;
            }
        }

        private F Hind(V3 from, V3 ray, Sheet sheet, F side, out V2 at, out F edge, out F tail, out F blur)
        {
            var hits = Hit(from, ray, sheet, out at, out var t);
            edge = HindShape(at, side, out tail);
            blur = (_px * .8f) + (abs((Distance * (1f - t)) - .10f) * .012f) + (saturate(at.x) * (_speed * .010f));
            return iif(hits, smoothstep(-blur, blur, edge), 0f);
        }

        /// <summary>Low on the screen there are only the tails.</summary>
        private void HindOnly(V3 from, V3 ray, F side, Mask isRight, ref V3 c, ref F open)
        {
            var sheet = SheetOf(_hindTurn, _hindFlex, isRight);
            var mask = Hind(from, ray, sheet, side, out var q, out var edge, out var tail, out var blur);
            if (any(mask > .002f))
            {
                c = (Wing(q, edge, 0f, Normal(q, sheet, side), blur, side, true, 0f) + (_tail * tail)) * (mask * _exposure);
                open = 1f - mask;
            }
        }

        /// <summary>Where the ray meets the bent sheet: Newton's method from the flat one.</summary>
        private static Mask Hit(V3 o, V3 d, Sheet s, out V2 uv, out F t)
        {
            var (ou, ow) = ((o.x * s.Cos) + (o.z * s.Sin), (o.z * s.Cos) - (o.x * s.Sin));
            var (du, dw) = ((d.x * s.Cos) + (d.z * s.Sin), min((d.z * s.Cos) - (d.x * s.Sin), -.35f));
            t = -ow / dw;
            F u, v;
            for (var i = 0; i < 3; i++)
            {
                u = clamp(mad(t, du, ou), -.3f, 1.5f);
                v = mad(t, d.y, o.y);
                var bend = mad(u, s.Bend, v * s.Twist);
                var f = mad(t, dw, ow) - (u * bend);
                var slope = dw - (mad(u, s.Bend, bend) * du) - (u * d.y * s.Twist);
                t -= f / min(slope, -.3f);
            }

            u = mad(t, du, ou);
            v = mad(t, d.y, o.y);
            uv = vec2(u, v);
            return (abs(mad(t, dw, ow) - (u * mad(u, s.Bend, v * s.Twist))) < .02f) & (u < 1.4f);
        }

        /// <summary>The sheet's normal as the camera sees it.</summary>
        private V3 Normal(V2 at, Sheet s, F side)
        {
            var hu = (at.x * (2 * s.Bend)) + (at.y * s.Twist);
            var hv = at.x * s.Twist;
            var (x, y, z) = (-s.Sin - (hu * s.Cos), -hv, s.Cos - (hu * s.Sin));
            var k = inversesqrt((x * x) + (y * y) + (z * z));
            return ((_axisX * (x * side)) + (_axisY * y) + (_axisZ * z)) * k;
        }

        private static F Near(F a, F b, float k)
        {
            var h = max(k - abs(a - b), 0f);
            return min(a, b) - (h * h * (.25f / k));
        }

        /// <summary>x^(1/2.2) within 2 %, in half the time.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static F Shown(F x)
        {
            var s = sqrt(x);
            var q = sqrt(s);
            return s * mad(mad(q, .489f, -1.0013f), q, 1.5123f);
        }

        /// <summary>exp(−x²), nearly.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static F Bell(F x) => Fall(x * x);

        /// <summary>exp(−x), nearly, and exactly 0 from 4 on.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static F Fall(F x)
        {
            var k = max(1f - (x * .25f), 0f);
            k *= k;
            return k * k;
        }

        private static F ForeShape(V2 q, out F lead)
        {
            var u = max(q.x, 0f);
            lead = (mad(u * mad(mad(u, .235f, -.80f), u, 1f), .98f, .085f) - q.y) * .86f;
            var outer = ((.97f - q.x) * .936f) + (q.y * .352f) + .115f - (.045f * sin((q.y * 6f) + .9f)) + (.0035f * sin(q.y * 62f));
            var trail = (q.y + .045f + (u * mad(u, -.18f, .30f))) * .97f;
            return Near(Near(lead, outer, .05f), trail, .09f);
        }

        private F HindShape(V2 q, F side, out F lag)
        {
            var down = max(-q.y - .42f, 0f);
            lag = 0f;
            var x = q.x;
            if (any(down > 0f))
            {
                lag = smoothstep(0f, .55f, down);
                var wave = (down * 5.2f) + (side * .9f);
                x -= lag * (((sin(wave) * _tailCos) - (cos(wave) * _tailSin)) * _tailSwing);
                x -= lag * .07f * sin(_tailDrift + (side * 1.3f) + (down * 3f));
            }

            var (cx, cy) = (x - .285f, (q.y + .235f) * mad(x, .12f, 1f));
            var disc = .315f - sqrt((cx * cx) + (cy * cy));
            disc += .004f * sin((q.y * 58f) + (x * 31f)) * smoothstep(-.1f, .1f, down);
            var axis = mad(down, .20f, .335f) - (.10f * sin(down * 4.2f));
            var width = (.12f * exp(down * -12f)) + (.021f * Bell((down - .60f) * (1 / .13f))) + .021f;
            var tail = min(Near(width - abs(x - axis), (q.y + 1.14f) * .7f, .07f), -q.y - .30f);
            var h = max(.09f - abs(disc - tail), 0f);
            return min(max(disc, tail) + (h * h * (1 / .36f)), x + .02f);
        }

        /// <summary>What both the pigment and the light of a wing need.</summary>
        private struct Skin
        {
            public F Broad;
            public F Streak;
            public F Powder;
            public F Grain;
            public F Vein;
            public F Pleat;
            public F R;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private Skin Veins(V2 q, F blur, F side, bool isRear)
        {
            var (x, y) = (q.x + .10f, q.y + (isRear ? -.02f : .03f));
            Skin k;
            k.R = sqrt((x * x) + (y * y));
            var s = y / max(x, .03f);
            k.Broad = noise2(vec2((q.x * 5f) + (side * 3.7f) + 9f, (q.y * 5f) + (isRear ? 8f : 0f)));
            var fan = isRear ? (s * 4.6f / mad(abs(s), .40f, 1f)) + (k.R * .8f) : (s * 6.4f / mad(abs(s), .30f, 1f)) + (k.R * k.R * .5f);
            fan += (.20f * sin((fan * 1.7f) + (side * .3f))) + (.10f * (k.Broad - .5f));
            var n = floor(fan + .5f);
            var odd = abs(mod(n, 2f));
            var w = (.020f / (k.R + .02f)) + (blur * 1.7f / (k.R + .05f));
            var late = mix(1f, smoothstep(.36f, .50f, k.R + (.05f * sin(n * 4f))), odd);
            k.Vein = Bell((fan - n) / w) * late * min(1f, .028f / (w * k.R));
            if (!isRear)
            {
                var cell = Bell((k.R - .50f - (.05f * cos(fan * 1.1f))) / (blur + .008f)) * (1f - smoothstep(2f, 2.6f, abs(fan - 1.4f)));
                k.Vein = max(k.Vein, cell * .7f);
            }

            k.Pleat = sin(fan * Tau);
            k.Streak = noise2(vec2((fan * 17f) + (side * 5f), (k.R * 24f) + (side * 5f)));
            var fine = 1f - smoothstep(.004f, .016f, blur);
            k.Powder = 0f;
            k.Grain = .5f;
            if (any(fine > .02f))
            {
                var powder = noise2(vec2((q.x * 150f) + (k.Streak * 2f), (q.y * 140f) + (k.Streak * 2f)));
                k.Powder = (powder - .5f) * fine;
                k.Grain = mix(.5f, (k.Streak * .45f) + (powder * .55f), fine);
            }

            return k;
        }

        private V3 Wing(V2 q, F edge, F lead, V3 n, F blur, F side, bool isRear, F twofold)
        {
            var k = Veins(q, blur, side, isRear);
            var pig = Pigment(k, edge, blur, isRear);

            // The moon is behind: the sheet lets it through; a weak cold fill comes from the front.
            var (ny, nz) = (mad(k.Pleat, .16f, n.y), mad(k.Pleat, .05f, n.z));
            var scale = inversesqrt((n.x * n.x) + (ny * ny) + (nz * nz));
            nz *= scale;
            var nl = (((n.x * LightX) + (ny * LightY)) * scale) + (nz * LightZ);
            var back = saturate(-nl);
            var through = mad(back * sqrt(sqrt(back)), 1.09f, .16f);
            var open = mad(smoothstep(0f, .62f, q.x + (.25f * max(-q.y, 0f))), .90f, .10f);
            var thick = mad(twofold, -.74f, 1f) * mad(k.Vein, -.66f, 1f) * mad(k.Grain, 1.05f, .45f) * mad(k.Broad, .55f, .66f);
            var graze = 1f - abs(nz);
            var c = Lit(k, pig, through, thick, open, saturate(nl), nz, graze);
            c += (_veinLight * (k.Vein * (1f - twofold))) + (_fringe * (Bell(edge / (blur + .005f)) * mad(k.Grain, 1.2f, .4f)));
            c = Spots(c, k, q, blur, through, thick, open, isRear);
            if (!isRear)
            {
                var near = 1f - smoothstep(.008f, blur + .030f, lead + ((k.Streak - .5f) * .010f));
                if (any(near > 0f))
                {
                    var wine = _wine * (mad(through, .60f, .10f + (graze * .5f)) * mad(k.Grain, 1.3f, .35f));
                    c = mix(c, wine + (_wineLight * (Bell(lead / (blur + .004f)) * k.Grain)), near * .95f);
                }
            }

            return c;
        }

        private V3 Lit(in Skin k, V3 pig, F through, F thick, F open, F front, F nz, F graze)
        {
            var c = pig * pig * _through * (through * thick * open * .8f);
            c += pig * _fill * (mad(saturate(nz), .030f, mad(front, .7f, .012f)) * mad(k.Grain, .9f, .55f));
            return c + (_sheen * (graze * graze * graze * mad(k.Grain * k.Grain, 1.2f, .35f) * mad(open, .6f, .4f)));
        }

        private V3 Pigment(in Skin k, F edge, F blur, bool isRear)
        {
            var zone = k.R + (.035f * k.Pleat) + (.05f * (k.Broad - .5f)) - (isRear ? .52f : .83f);
            var line = Bell(zone / (blur + .016f)) * mad(k.Broad, .4f, .6f);
            var pig = mix(_pigmentLow, _pigmentHigh, saturate((k.Broad * .9f) + (k.Streak * .5f) - .20f));
            pig = mix(pig, _pigmentRoot, (1f - smoothstep(.05f, .34f, k.R)) * .6f) * mad(line, -.32f, 1f);
            return mix(pig, _margin, Bell((edge - .008f) * (1 / .012f)) * .40f);
        }

        private V3 Spots(V3 c, in Skin k, V2 q, F blur, F through, F thick, F open, bool isRear)
        {
            var (x, y) = isRear ? (q.x - .27f, q.y + .20f) : (q.x - .50f, q.y - .235f);
            var grow = isRear ? _alarm : 0;
            if (isRear && _alarm > .001f)
            {
                var d = length(vec2(x * .92f, y * 1.03f)) + (.10f * (k.Streak - .5f)) + (.025f * k.Pleat);
                var field = (1f - smoothstep(.12f, .60f, d)) * smoothstep(.09f, .18f, k.R) * (MathF.Min(1, _alarm * 1.7f) * .94f);
                var glow = (through * thick * mad(open, .5225f, .4275f)) + (mad(k.Broad, .6f, .4f) * (.55f * _flash)) + .05f;
                c = mix(c, _alarmRed * (glow * mad(k.Grain, 1.2f, .35f) * mad(k.Vein, -.45f, 1f)), field);
            }

            var per = 1 / float.Lerp(isRear ? .034f : .038f, .100f, grow);
            var (ex, ey) = (x * (.92f * per), y * (1.12f * per));
            if (!isRear)
            {
                // The wine-red stalk that ties the spot to the front edge.
                var stalk = Bell(((x * .92f) + (y * .28f)) / (blur + .010f)) * smoothstep(0f, .03f, y) * .7f;
                c = mix(c, _stalk * ((through + .3f) * (k.Grain + .5f)), stalk);
            }

            var r2 = (ex * ex) + (ey * ey);
            return any(r2 < 3.5f) ? iif(r2 < 3.5f, Eyespot(c, k, ex, ey, sqrt(r2), (blur * per) + .10f, through, grow, isRear), c) : c;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private V3 Eyespot(V3 c, in Skin k, F ex, F ey, F r, F soft, F through, float grow, bool isRear)
        {
            r += (.16f * (k.Streak - .5f)) + (.12f * k.Powder);
            var ring = 1f - smoothstep(1f - soft, soft + 1f, r);
            var yellow = (isRear ? _ringHind : _ringFore) * (mad(through, .8f, .08f) * mad(k.Grain, .7f, .6f));
            var pupil = _window * (mad(through, .9f, .06f) * mad(1f - smoothstep(-.5f, .4f, ey), .8f, .6f));
            if (grow > 0)
            {
                var gleam = Bell((ey - .12f) * (1 / .22f)) * Bell(ex * (1 / .42f)) * mad(through, .6f, .25f);
                pupil = mix(pupil, vec3(.010f, .010f, .020f) + (vec3(.10f, .16f, .30f) * gleam), grow);
            }

            var i = mix(_iris + (_irisLit * through), yellow, smoothstep(.70f - soft, soft + .80f, r));
            i = mix(pupil, i, smoothstep(.46f - soft, soft + .56f, r + (ey * .10f)));
            return mix(c, i, ring);
        }

        private void Antennae(V3 o, V3 d, F side, ref V3 c, ref F open)
        {
            var t = (.06f - o.z) / d.z;
            var (x, y) = (mad(t, d.x, o.x) - .030f, mad(t, d.y, o.y) - .265f);
            var inside = (x > -.05f) & (x < .32f) & (y > -.03f) & (y < .34f);
            if (any(inside))
            {
                Feather(x, y, side, inside, ref c, ref open);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void Feather(F x, F y, F side, Mask inside, ref V3 c, ref F open)
        {
            var along = (x * .55f) + (y * .83f);
            var s = saturate(along * (1 / .33f));
            var b = (x * .83f) - (y * .55f) - (.055f * sin(s * 3.1f)) + (s * s * .05f) + (.012f * s * sin(_antennaSway + side + (s * 3f)));
            var bow = max(sin(3.1416f * min(1f, mad(s, .93f, .06f))), 0f);
            var width = .040f * mix(bow, sqrt(bow), .6f);
            var away = abs(b);
            var ends = smoothstep(0f, .03f, along) * (1f - smoothstep(.315f, .335f, along));
            var tooth = abs(fract((s * 25f) - (away * 16f)) - .5f) * 2f;
            var comb = mix(.42f, smoothstep(.35f, .95f, tooth), _combs) * (1f - smoothstep(width * .55f, width + _px, away));
            var m = iif(inside, saturate((comb * .75f) + Bell(b * (1 / (.0045f + (_px * .7f))))) * ends * .9f, 0f);
            c = mix(c, mix(_antennaLow, _antennaHigh, mad(away, 17.5f, .15f)) * _exposure, m);
            open *= 1f - m;
        }

        /// <summary>A solid of revolution round the long axis, all fur.</summary>
        private void Body(V3 d, F across, F side, ref V3 c, ref F open)
        {
            var dd = (d.x * d.x) + (d.z * d.z);
            var y = _eye.y - ((((_eye.x * d.x) + (_eye.z * d.z)) / dd) * d.y);
            var x = across * inversesqrt(dd);
            var ax = abs(x);
            var inside = (ax < .21f) & (y < .38f) & (y > -.52f);
            if (!any(inside))
            {
                return;
            }

            var (yt, ya, yh) = (y - .070f, y + .15f, y - .222f);
            var (e1, e2, e3, e4) = (ax * 7.41f, yt * 6.09f, ax * 10.53f, ya * 3.78f);
            var thorax = .135f * (1f - sqrt((e1 * e1) + (e2 * e2)));
            var abdomen = .095f * (1f - sqrt((e3 * e3) + (e4 * e4)));
            var h = _eye - vec3(0f, .222f, .005f);
            h -= d * (dot(h, d) / dot(d, d));
            var dist = max(max(thorax, abdomen), .066f - length(h));
            inside &= dist > -.16f;
            if (!any(inside))
            {
                return;
            }

            var r = max(max(.135f * sqrt(max(1f - (yt * yt * (1 / .027f)), 0f)), .095f * sqrt(max(1f - (ya * ya * (1 / .070f)), 0f))),
                sqrt(max(.0044f - (yh * yh), 0f)));
            var shade = 1f - (.45f * exp(min(dist, 0f) * 24f) * smoothstep(0f, .05f, r));
            var tuft = noise2(vec2((x * 62f) + 4f, (y * 15f) + (ax * 24f) + 8f));
            var hair = noise2(vec2((x * 165f) + (tuft * 5f), (y * 27f) + (ax * 62f)));
            var fur = (tuft * .42f) + (hair * .58f);
            var m = iif(inside, smoothstep(-.036f - _px, .030f + _px, dist + ((fur - .52f) * .055f)), 0f);
            c *= iif(inside, mix(shade, 1f, m), 1f);
            var rr = 1f / max(r, .02f);
            c = mix(c, Eyes(Fur(x * rr, y, tuft, hair, fur, dist), x, ax, y, fur, side) * _exposure, m);
            open *= 1f - m;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private V3 Fur(F across, F y, F tuft, F hair, F fur, F dist)
        {
            var z = sqrt(max(1f - (across * across), 0f));
            var n = (_axisX * across) + (_axisZ * z) + (_axisY * (y - .05f));
            var k = inversesqrt(dot(n, n));
            var nl = ((n.x * LightX) + (n.y * LightY) + (n.z * LightZ)) * k;
            var rings = iif(y < -.02f, mad(sin((y * 92f) + (tuft * 1.5f) - (z * 3f)), .5f, .5f), .6f);
            var light = ((1f - (z * .45f)) * mad(n.y * k, .5f, .75f) * .12f) + (saturate(nl + .40f) * mad(fur, .75f, .25f) * .55f) + .050f;
            var c = mix(_furLow, _furHigh, smoothstep(.15f, .85f, fur)) * (light * mad(rings, .38f, .62f));
            c += _furRim * (exp(abs(dist) * -40f) * mad(saturate(mad(nl, .6f, .55f)), .75f, .12f) * mad(hair, .75f, .45f));
            var collar = Bell((y - .185f) * (1 / .018f)) * .55f;
            c = c * vec3(mad(collar, -.38f, 1f), mad(collar, -.70f, 1f), mad(collar, -.70f, 1f));
            return c * (1f - (.35f * Bell((y + .045f) * (1 / .03f))));
        }

        /// <summary>Small and dark, low at the sides of the head, half in the fur.</summary>
        private V3 Eyes(V3 c, F x, F ax, F y, F fur, F side)
        {
            var (ex, ey) = ((ax - .056f) * (1 / .0165f), (y - .240f) * (1 / .0215f));
            var r2 = (ex * ex) + (ey * ey);
            if (!any(r2 < 4f))
            {
                return c;
            }

            var r = sqrt(r2);
            var m = 1f - smoothstep(.75f - (8 * _px), 1.05f + (8 * _px), r + (.9f * (fur - .45f)) + (.35f * saturate(-ey)));
            var (gx, gy) = (ex - (side * .10f), ey - .42f);
            var glint = Bell(sqrt((gx * gx) + (gy * gy)) * (1 / .24f)) * _glint;
            var rim = smoothstep(.4f, 1.1f, r) * saturate(mad(x, 6f, .4f));
            return mix(c, vec3(.006f, .007f, .008f) + (vec3(.05f, .065f, .07f) * rim) + (vec3(.16f, .20f, .20f) * glint), m);
        }

        private static (float SinRight, float CosRight, float SinLeft, float CosLeft) Turn(float angle, float uneven)
        {
            var ((s1, c1), (s2, c2)) = (MathF.SinCos(angle * (1 + uneven)), MathF.SinCos(angle * (1 - uneven)));
            return (s1, c1, s2, c2);
        }

        private static float Part(float x) => x - MathF.Floor(x);

        private static float Step(float from, float to, float x)
        {
            var s = Math.Clamp((x - from) / (to - from), 0, 1);
            return s * s * (3 - (2 * s));
        }
    }
}
