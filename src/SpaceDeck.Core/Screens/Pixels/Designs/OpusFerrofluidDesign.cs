using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using SpaceDeck.Core.Screens.Art;
using static SpaceDeck.Core.Screens.Pixels.Glsl;

namespace SpaceDeck.Core.Screens.Pixels.Designs;

/// <summary>
/// A drop of black magnetic oil under studio lights. It spreads with the load, its spikes shoot up and the lamps burn hotter;
/// an alarm lets the whole crown collapse and rise in hard beats over red light.
/// </summary>
internal sealed class OpusFerrofluidDesign : IPixelDesign
{
    public string Id => "opus-ferrofluid";

    public string Name => "Opus Ferrofluid";

    public string Group => "Opus";

    public int Order => 102;

    public IReadOnlyList<ArtColour> Colours { get; } =
    [
        new("cool", "Light when cool", "#5F9BFF"),
        new("hot", "Light when hot", "#FF8A45"),
        new("lamp", "Main lamp", "#E6EEFA"),
        new("table", "Backdrop", "#14171C"),
    ];

    public IPixelFrame Begin(PixelInputs u) => new Frame(u);

    private sealed class Frame : IPixelFrame
    {
        // The camera: at (0, High, Back), looking down on the drop. Its rows are level, so all rays of a picture's row fall
        // equally steeply: that is what makes the scan below possible.
        private const float High = 2.9f;
        private const float Back = 2.35f;

        // Frames live only as long as one call of the renderer, which has at most two (while it fades from one to the other):
        // two buffers for each calling thread, used in turn, instead of half a megabyte of garbage a frame.
        [ThreadStatic]
        private static float[]?[]? _buffers;

        [ThreadStatic]
        private static int _turn;

        private readonly float _load;
        private readonly float _alarm;
        private readonly float _beat;
        private readonly float _radius;
        private readonly float _height;
        private readonly float _density;
        private readonly float _cos;
        private readonly float _sin;
        private readonly float _top;
        private readonly float _bright;
        private readonly float _nudge;
        private readonly float _glow;
        private readonly float _ripple;
        private readonly float _phaseRing;
        private readonly float _phaseX;
        private readonly float _phaseY;
        private readonly float _phaseRipple;
        private readonly V3 _key;
        private readonly V3 _rim;
        private readonly V3 _dark;
        private readonly V3 _under;
        private readonly V3 _table;
        private readonly V3 _haze;
        private readonly V3 _red;

        // The view: direction = forward·3.45 + right·v.x + up·v.y.
        private readonly float _downAt0;
        private readonly float _downBy;
        private readonly float _awayAt0;
        private readonly float _awayBy;

        // For every row (from below) and column: how far away (along the table) the ray meets the oil; 0 = it doesn't.
        private readonly float[] _hits;
        private readonly float _unit;
        private readonly int _rows;
        private readonly int _columns;
        private readonly float _slant; // from one column to the next: x per distance

        public Frame(PixelInputs u)
        {
            var load = u.Load;
            _load = load;
            _alarm = Smooth(0, 1, u.Alarm);
            var hot = Smooth(.15f, 1, u.Heat);
            var pulse = .5f + (.5f * MathF.Sin(u.Time * 5));
            _beat = pulse * pulse * pulse;
            _radius = float.Lerp(.24f, 1.32f, MathF.Pow(load, .8f));
            _height = float.Lerp(.004f, .74f, MathF.Pow(load, .9f)) * float.Lerp(1, .35f + (1.05f * _beat), _alarm);
            _density = float.Lerp(46, 27, MathF.Sqrt(load));
            (_sin, _cos) = MathF.SinCos((.18f * MathF.Sin(u.Flow * .21f)) + (u.Flow * .05f));
            _top = (_radius * .148f) + (_height * .95f) + .004f;
            _bright = float.Lerp(1.15f, 1.7f, load);
            _nudge = float.Lerp(.0035f, .006f, load) / 2;
            _glow = (.012f * load * hot) + (_alarm * (.04f + (.20f * _beat)));
            _ripple = .016f * MathF.Exp(_height * -30);
            _phaseRing = Turn(u.Flow * 4.2f);
            _phaseX = Turn((u.Flow * 2.3f) + 1);
            _phaseY = Turn(u.Flow * 1.7f);
            _phaseRipple = Turn((u.Flow * 9) - (.6f * MathF.Sin(u.Flow * 1.3f)));

            _key = mix(u.Tint("lamp", .80f, .92f, 1.12f), u.Tint("lamp", 1.22f, .86f, .58f), hot);
            _rim = mix(u.Tint("cool", .16f, .42f, 1f), u.Tint("hot", 1f, .24f, .04f), hot);
            _dark = u.Tint("table", .004f, .005f, .008f);
            _under = mix(vec3(1f, .30f, .05f), vec3(1f, .05f, .02f), _alarm);
            _table = u.Tint("table", .0035f, .0045f, .0065f);
            _haze = mix(u.Tint("cool", .10f, .15f, .24f), u.Tint("hot", .26f, .11f, .04f), hot) * .10f;
            _red = vec3(.5f, .03f, .01f) * (_alarm * (.2f + (.8f * _beat)));

            var (fy, fz) = ((.12f * load) - High, -.02f - Back);
            var long1 = MathF.Sqrt((fy * fy) + (fz * fz));
            (fy, fz) = (fy / long1, fz / long1);
            (_downAt0, _downBy) = (-fy * 3.45f, fz);
            (_awayAt0, _awayBy) = (-fz * 3.45f, -fy);

            _unit = u.PixelSize;
            _rows = (int)MathF.Round(PixelInputs.Res / _unit);
            var widest = 1 / (_awayAt0 - _awayBy);
            _slant = 2f / _rows / _awayAt0;
            _columns = ((int)(2 * widest / _slant) + 10) / 8 * 8;
            _hits = Buffer(_rows * _columns);
            Scan();
        }

        public V3 Shade(V2 at)
        {
            var v = ((at * 2f) - PixelInputs.Res) / PixelInputs.Res;
            var row = Math.Clamp((int)MathF.Round((at.y[0] / _unit) - .5f), 0, _rows - 1);
            var vy = v.y[0];
            var (down, away) = (_downAt0 + (_downBy * vy), _awayAt0 + (_awayBy * vy));
            var slant = v.x * (1 / away);
            var far = Far(row, slant);
            var isOil = far > 0f;
            V3 c;
            if (!any(isOil))
            {
                c = Table(slant, High * away / down);
            }
            else
            {
                c = Oil(far, slant, down / away, v.x, down, away);
                if (!all(isOil))
                {
                    c = iif(isOil, c, Table(slant, High * away / down));
                }
            }

            return Film(c * _bright) * (1f - (.09f * dot(v, v)));
        }

        private static float Smooth(float from, float to, float x)
        {
            var t = Math.Clamp((x - from) / (to - from), 0, 1);
            return t * t * (3 - (2 * t));
        }

        private static float Turn(float phase) => MathF.IEEERemainder(phase, MathF.Tau);

        private static float[] Buffer(int size)
        {
            _buffers ??= new float[2][];
            _turn ^= 1;
            if (_buffers[_turn] is not { } buffer || buffer.Length < size)
            {
                _buffers[_turn] = buffer = new float[size];
            }

            buffer.AsSpan(0, size).Clear();
            return buffer;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static V3 Film(V3 c)
        {
            c = c * (1f + (c * .12f)) / (1f + c);
            return vec3(Gamma(c.x), Gamma(c.y), Gamma(c.z));
        }

        /// <summary>x to the power 1 / 2.2 out of roots, less than one step of 255 off: a third of the time of pow.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static F Gamma(F x)
        {
            var a = sqrt(max(x, 0f));
            var b = sqrt(a);
            return (.875978f * a) + (.203195f * b) - (.049795f * sqrt(b)) - (.029508f * x);
        }

        /// <summary>
        /// One lamp: how much of it the direction meets. <paramref name="blur"/> is how far the direction turns from one pixel to the
        /// next: a glint thinner than a pixel gets wider and dimmer instead of breaking up into dots.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static F Strip(F azimuth, F blur, float middle, float width)
        {
            var d = abs(azimuth - middle);
            var over = 1f / (blur + width);
            var k = saturate(1f - (min(d, MathF.Tau - d) * over));
            k = k * k * (3f - (2f * k));
            return k * k * over * (1.7f * width);
        }

        /// <summary>How much an angle differs from the pixels beside it (of the eight).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static F Turning(F angle)
        {
            F left = new(Vector256.Shuffle(angle.V, Vector256.Create(0, 0, 1, 2, 3, 4, 5, 6)));
            F right = new(Vector256.Shuffle(angle.V, Vector256.Create(1, 2, 3, 4, 5, 6, 7, 7)));
            var (a, b) = (abs(angle - left), abs(right - angle));
            return max(min(a, MathF.Tau - a), min(b, MathF.Tau - b));
        }

        /// <summary>
        /// Finds what every ray meets, eight columns at once: from the near edge of the drop to the far one, each step's oil hides
        /// everything that is seen less steeply than it. So a column needs one pass for all its rows and no search.
        /// </summary>
        private void Scan()
        {
            Span<float> steep = stackalloc float[_rows + 1];
            Span<float> reach = stackalloc float[_rows];
            for (var row = 0; row < _rows; row++)
            {
                var vy = ((row + .5f) * 2 / _rows) - 1;
                var away = _awayAt0 + (_awayBy * vy);
                steep[row] = (_downAt0 + (_downBy * vy)) / away;
                reach[row] = 1 / away;
            }

            steep[_rows] = -1; // nothing is ever this flat
            var step = 2.1f * _unit / PixelInputs.Res;
            var edge = _radius * 1.06f;
            for (var first = 0; first < _columns; first += 8)
            {
                var slant = Slant(first);
                var (left, right) = (slant[0], slant[7]);
                var nearest = left > 0 ? left : right < 0 ? -right : 0;
                var c = (Back * Back) - (((nearest * nearest) + 1) * ((Back * Back) - (edge * edge)));
                if (c <= 0)
                {
                    continue;
                }

                var rows = _rows;
                while (rows > 0 && reach[rows - 1] < nearest - _slant)
                {
                    rows--;
                }

                if (rows == 0)
                {
                    continue;
                }

                c = MathF.Sqrt(c);
                var over = 1 / ((nearest * nearest) + 1);
                var from = Math.Max((Back - c) * over, (High - (_radius * .148f) - (_height * 1.1f)) / steep[0]) - step;
                var to = Math.Min(((Back + c) * over) + step, High / steep[rows - 1]);
                Column(first, slant, from, to, step, steep, rows);
            }
        }

        private F Slant(int first) => new((Vector256.Create(0f, 1, 2, 3, 4, 5, 6, 7) + Vector256.Create(first - ((_columns - 1) / 2f))) * _slant);

        private void Column(int first, F slant, float from, float to, float step, ReadOnlySpan<float> steep, int rows)
        {
            var piece = Math.Max(1, (int)(.034f / step));
            Span<int> row = stackalloc int[8];
            Span<float> next = stackalloc float[8];
            row.Clear();
            next.Fill(steep[0]);
            F wanted = steep[0];
            F before = 1e9f;
            var stretch = (slant * slant) + 1f;
            Wide(from, slant, out var x, out var y, out var high);
            var done = 0;
            for (var start = from; start < to; start += piece * step)
            {
                Wide(start + (piece * step), slant, out var x2, out var y2, out var high2);
                var share = 1f / piece;
                var (dx, dy, dh) = ((x2 - x) * share, (y2 - y) * share, (high2 - high) * share);
                for (var i = 0; i < piece; i++)
                {
                    var far = start + (i * step);
                    var r2 = (((stretch * far) - (2 * Back)) * far) + (Back * Back);
                    var height = Height(x, y, high, r2);
                    var seen = (High - height) * (1 / far);
                    var meets = (wanted >= seen).V.ExtractMostSignificantBits();
                    if (meets != 0)
                    {
                        do
                        {
                            var lane = System.Numerics.BitOperations.TrailingZeroCount(meets);
                            meets &= meets - 1;
                            var (now, last, r) = (seen[lane], before[lane], row[lane]);
                            var isOil = height[lane] > 0;
                            var slope = step / (last - now);
                            var limit = Math.Max(now, 0);
                            var at = (r * _columns) + first + lane;
                            for (; steep[r] >= limit; r++, at += _columns)
                            {
                                _hits[at] = isOil ? far - ((steep[r] - now) * slope) : 0;
                            }

                            row[lane] = r;
                            next[lane] = r >= rows ? -1 : steep[r];
                            done += r >= rows ? 1 : 0;
                        }
                        while (meets != 0);
                        if (done >= 8)
                        {
                            return;
                        }

                        wanted = new(Vector256.Create<float>(next));
                    }

                    before = seen;
                    (x, y, high) = (x + dx, y + dy, high + dh);
                }

                (x, y, high) = (x2, y2, high2);
            }
        }

        /// <summary>What changes slowly over the drop: the place in the pattern of spikes, and how high they are.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void Wide(F far, F slant, out F x, out F y, out F high)
        {
            var (px, pz) = (slant * far, Back - far);
            var (qx, qy) = ((px * _cos) - (pz * _sin), (px * _sin) + (pz * _cos));
            var r2 = (px * px) + (pz * pz);
            var scale = (1f - (.10f * r2)) * _density;
            x = (qx + (.035f * sin((qy * 4.1f) + 1.3f)) + (.010f * sin((qy * 11f) + (qx * 5f)))) * scale;
            y = (qy + (.035f * sin((qx * 3.7f) + .4f)) + (.010f * sin((qx * 12f) - (qy * 4f)))) * scale;
            high = Wave(px, pz, sqrt(r2));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private F Wave(F px, F pz, F r) =>
            _height * (1f + (.22f * sin((r * 7f) - _phaseRing)) + (.16f * sin((px * 3.3f) + _phaseX) * sin((pz * 2.9f) - _phaseY)));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private F Height(F x, F y, F high, F r2)
        {
            var a = cos(x * .5f);
            var s = (2f * a * (a + cos(y * .8660254f))) - 1f;
            var round = 1f + (.018f * s);
            var m = 1f - (r2 / (round * round * (_radius * _radius)));
            var isOn = m > 0f;
            if (!any(isOn))
            {
                return 0f;
            }

            var root = sqrt(max(m, 0f));
            var d = sqrt(max((3f - s) * .2222f, 0f) + .004f);
            var spike = max(exp(d * -3f) - .052f, 0f);
            var ripple = Ripple(m, r2);
            return iif(isOn, (root * _radius * (.13f + ripple)) + (high * Power7(root) * spike), 0f);
        }

        /// <summary>m to the power 0.7, from m's root: right to a thousandth.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static F Power7(F root) => root * ((.8f * sqrt(root)) + .2f);

        /// <summary>The rings that run over the oil while it is at rest.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private F Ripple(F m, F r2) => _ripple < 2e-5f ? 0f : _ripple * m * sin((sqrt(r2) * 46f) - _phaseRipple);

        /// <summary>The distance the scan found; between two columns, unless an edge runs between them.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private F Far(int row, F slant)
        {
            var place = clamp((slant * (1 / _slant)) + ((_columns - 1) / 2f), 0f, _columns - 1.001f);
            var whole = Vector256.ConvertToInt32Native(Vector256.Floor(place.V));
            var share = place - floor(place);
            var line = _hits.AsSpan(row * _columns, _columns);
            Span<float> two = stackalloc float[16];
            for (var i = 0; i < 8; i++)
            {
                var column = whole.GetElement(i);
                two[i] = line[column];
                two[i + 8] = line[column + 1];
            }

            F a = new(Vector256.Create<float>(two));
            F b = new(Vector256.Create<float>(two[8..]));
            var isSmooth = (abs(a - b) < _slant * 14f) & (min(a, b) > 0f);
            return iif(isSmooth, mix(a, b, share), iif(share < .5f, a, b));
        }

        private V3 Oil(F far, F slant, float steep, F vx, float down, float away)
        {
            var n = Normal((slant * far) + _nudge, (Back - far) + _nudge, High - (far * steep), out var height);
            var size = inversesqrt((vx * vx) + ((down * down) + (away * away)));
            var ray = vec3(vx, -down, -away) * size;
            var facing = max(-dot(n, ray), 0f);
            var r = ray + (n * (2f * facing));
            var k = saturate(height * (1 / _top));
            var g = 1f - facing;
            var g2 = g * g;
            var fresnel = (.125f + (.42f * g2 * g2 * g)) * smoothstep(0f, .28f, facing);
            var shade = mix(.35f, 1f, smoothstep(0f, .5f, k + (.5f * (1 - _load)))) * (.6f + (.4f * k)) * smoothstep(0f, .07f * _radius, height);
            var side = (1f - k) * (1f - n.y);
            var glow = side * side * _glow;
            return (Room(r) * (fresnel * shade * 3.4f)) + (_under * glow);
        }

        /// <summary>The oil's slope a little beside the point, as the shader's differences have it.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private V3 Normal(F px, F pz, F here, out F height)
        {
            height = here;
            var r2 = (px * px) + (pz * pz);
            var (qx, qy) = ((px * _cos) - (pz * _sin), (px * _sin) + (pz * _cos));
            var (a1, a2, a3, a4) = ((qy * 4.1f) + 1.3f, (qx * 3.7f) + .4f, (qy * 11f) + (qx * 5f), (qx * 12f) - (qy * 4f));
            var (c3, c4) = (cos(a3), cos(a4));
            var scale = (1f - (.10f * r2)) * _density;
            var x = qx + (.035f * sin(a1)) + (.010f * sin(a3));
            var y = qy + (.035f * sin(a2)) + (.010f * sin(a4));

            // How the pattern's place changes with (qx, qy).
            var xx = 1f + (.05f * c3);
            var xy = (.1435f * cos(a1)) + (.11f * c3);
            var yx = (.1295f * cos(a2)) + (.12f * c4);
            var yy = 1f - (.04f * c4);
            return Slope(px, pz, r2, x, y, scale, xx, xy, yx, yy);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private V3 Slope(F px, F pz, F r2, F x, F y, F scale, F xx, F xy, F yx, F yy)
        {
            var (u, v) = (x * scale * .5f, y * scale * .8660254f);
            var (ca, cb, sa, sb) = (cos(u), cos(v), sin(u), sin(v));
            var s = (2f * ca * (ca + cb)) - 1f;
            var su = -sa * ((2f * ca) + cb);
            var sv = -1.7320508f * ca * sb;
            var (tx, ty) = (((su * xx) + (sv * yx)) * scale, ((su * xy) + (sv * yy)) * scale);
            var shrink = ((su * x) + (sv * y)) * (-.2f * _density);
            var dsx = (tx * _cos) + (ty * _sin) + (shrink * px);
            var dsz = (ty * _cos) - (tx * _sin) + (shrink * pz);

            var round = 1f / (1f + (.018f * s));
            var part = round * round * (1 / (_radius * _radius));
            var m = max(1f - (r2 * part), .003f);
            var root = sqrt(m);
            var swell = Power7(root);
            var r = sqrt(r2);
            var high = Wave(px, pz, r);
            var d = sqrt(max((3f - s) * .2222f, 0f) + .004f);
            var e = exp(d * -3f);
            var spike = max(e - .052f, 0f);
            var ripple = Ripple(m, r2);
            var byM = (.5f * _radius * (.13f + ripple) / root) + (.7f * high * swell * spike / m);
            var byS = (byM * r2 * part * round * .036f) + iif(spike > 0f, high * swell * e * .3333f / d, 0f);
            var byP = (byM * part * -2f) + Rings(m, root, r);
            return normalize(vec3(-((byS * dsx) + (byP * px)), 1f, -((byS * dsz) + (byP * pz))));
        }

        /// <summary>The slope of the rings, for a place of length 1.</summary>
        private F Rings(F m, F root, F r) =>
            _ripple < 2e-5f ? 0f : root * m * cos((r * 46f) - _phaseRipple) / max(r, 1e-3f) * (_radius * _ripple * 46f);

        /// <summary>What a direction sees of the studio: tall strip lamps left, right and behind, and a soft panel above.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private V3 Room(V3 d)
        {
            var azimuth = atan(d.x, -d.z);
            var blur = Turning(azimuth) * .7f;
            var pool = mix(1f, .30f, smoothstep(0f, .12f, -d.y)); // what points down sees the lamps once more, in the pool
            var y = abs(d.y);
            var key = 4.2f * Strip(azimuth, blur, -1.25f, .34f) * smoothstep(.92f, .55f, y);
            key += 1.5f * Strip(azimuth, blur, 2.75f, .22f) * smoothstep(.8f, .4f, y);
            var rim = 4f * Strip(azimuth, blur, 1.35f, .26f) * smoothstep(.85f, .45f, y);
            rim += 1.1f * Strip(azimuth, blur, .15f, .55f) * smoothstep(.60f, .10f, y);
            var over = 1f / max(y, .05f);
            var bx = smoothstep(.46f, .10f, abs((d.x * over) + .10f));
            var by = smoothstep(.20f, .02f, abs((d.z * over) + .62f));
            key = (key * pool) + (3.6f * bx * bx * by * step(.05f, y));
            return _dark + (_key * key) + (_rim * (rim * pool));
        }

        /// <summary>The table around the drop, in its shadow and in the haze of the lamps.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private V3 Table(F slant, float far)
        {
            var (x, z) = (slant * far, Back - far);
            var r = sqrt((x * x) + (z * z));
            var shadow = smoothstep(_radius * .95f, _radius * 1.6f, r);
            var c = _table * ((1.2f - (.4f * min(r, 2f))) * mix(.25f, 1f, shadow));
            var beside = x - .1f;
            c += _haze * (exp(-2.2f * sqrt((beside * beside) + ((z + 1.1f) * (z + 1.1f)))) * shadow);
            return _alarm > 0 ? c + (_red * exp(-5f * max(r - _radius, 0f))) : c;
        }
    }
}
