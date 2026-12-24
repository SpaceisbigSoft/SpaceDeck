using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using SpaceDeck.Core.Screens.Art;
using static SpaceDeck.Core.Screens.Pixels.Glsl;

namespace SpaceDeck.Core.Screens.Pixels.Designs;

/// <summary>
/// A deep-sea jellyfish that swims by its own light: the bell pulses, and light races from its crown over the margin down the
/// arms. With the load it grows, brightens and swims harder, and more of the plankton around it lights up. Past the warning
/// limit two arms of amber light turn round the bell; critical, it jerks in red, flings its arms out and sends shocks through
/// the water.
/// </summary>
internal sealed class AstraJellyfishDesign : IPixelDesign
{
    public string Id => "astra-jellyfish";

    public string Name => "Astra Jellyfish";

    public string Group => "Astra";

    public int Order => 111;

    public IReadOnlyList<ArtColour> Colours { get; } =
    [
        new("glow", "Glow", "#35C6F2"),
        new("silk", "Silk", "#E27BC6"),
        new("deep", "Deep", "#2560C4"),
    ];

    public IPixelFrame Begin(PixelInputs u) => new Frame(u);

    private static float Fract(float x) => x - MathF.Floor(x);

    private static float Step(float from, float to, float x)
    {
        var t = Math.Clamp((x - from) / (to - from), 0, 1);
        return t * t * (3 - (2 * t));
    }

    /// <summary>A stroke of the bell: closed quickly, opened slowly.</summary>
    private static float Pulse(float phase)
    {
        var f = Fract(phase);
        return Step(0, .3f, f) * (1 - Step(.3f, 1, f));
    }

    private static F Pulse(F phase)
    {
        var f = fract(phase);
        return smoothstep(0f, .3f, f) * (1f - smoothstep(.3f, 1f, f));
    }

    private static F Bump(F x) => exp(-(x * x));

    /// <summary>
    /// What a thread keeps of the row it is at. The tentacles and the silk are functions of the height, so a row of them is
    /// drawn at once, as lines and strips, instead of asking for each at every pixel.
    /// </summary>
    private sealed class Row
    {
        public const float Left = -480;
        public const float Wide = 1440;

        public long Serial;
        public float Y = float.NaN;
        public float Offset; // where the first column is, in units from Left
        public int Count;
        public int Ready; // the parts of 64 columns the water is worked out for
        public (int From, int To) Threads; // the columns that aren't empty
        public (int From, int To) Silk;

        public bool HasThreads => Threads.To > Threads.From;

        public bool HasSilk => Silk.To > Silk.From;

        /// <summary>Red, green and blue of the tentacles, then of the silk, then how much silk lies over the pixel.</summary>
        public float[] Light = [];

        /// <summary>What is soft enough to be worked out at every eighth column only, five things one after another.</summary>
        public const int Knots = 192;

        public readonly float[] Soft = new float[5 * Knots];

        public static Vector256<float> Eighths => Vector256.Create(0f, .125f, .25f, .375f, .5f, .625f, .75f, .875f);

        public Span<float> Knot(int plane, int from) => Soft.AsSpan((plane * Knots) + from, 8);

        /// <summary>The plankton, one screen wide (a wider one sees it again) and eight more.</summary>
        public float[] Dust = [];

        public int Tile;

        public static (int From, int To) Join((int From, int To) range, int from, int to) =>
            range.To > range.From ? (Math.Min(range.From, from), Math.Max(range.To, to)) : (from, to);

        public void Clear(int plane, int last, (int From, int To) range)
        {
            for (; plane < last; plane++)
            {
                Plane(plane)[range.From..range.To].Clear();
            }
        }

        public Span<float> Plane(int plane) => Light.AsSpan(plane * Count, Count);
    }

    /// <summary>What drifts in the water: specks on two loose grids that sink through each other, listed by height once a frame.</summary>
    private sealed class Plankton
    {
        private const int Band = 16;
        private const int Bands = (int)PixelInputs.Res / Band;

        private readonly int[] _first = Enumerable.Repeat(-1, Bands).ToArray();
        private readonly List<(float X, float Y, float Spread, float Light, int Next)> _specks = new(2048);

        /// <param name="cells">How many cells of the grid are as wide as the screen.</param>
        /// <param name="along">How the grid is turned: the cosine, with <paramref name="across"/> the sine.</param>
        /// <param name="mist">Where the mist is that pushes the specks about; none for those nearer to us.</param>
        public void Fill(int cells, float along, float across, V2 fall, float radius, float seed, float light, float sway, V2? mist)
        {
            const float Seen = .52f;
            var reach = Seen * (along + MathF.Abs(across)) * cells;
            var numbers = Vector256.Create(0f, 1, 2, 3, 4, 5, 6, 7);
            var (fromX, toX) = (MathF.Floor(fall.x[0] - reach) - 1, fall.x[0] + reach + 1);
            var (fromY, toY) = (MathF.Floor(fall.y[0] - reach) - 1, fall.y[0] + reach + 1);
            for (var iy = fromY; iy <= toY; iy++)
            {
                for (var ix = fromX; ix <= toX; ix += 8)
                {
                    var column = new F(numbers + Vector256.Create(ix));
                    var h = hash22(vec2(column + seed, iy - (64 * MathF.Floor(iy / 64)) + seed));
                    var gx = (column + .2f + (.6f * h.x) - fall.x) * (1f / cells);
                    var gy = (iy + .2f + (.6f * h.y) - fall.y) * (1f / cells);
                    var y = (along * gy) - (across * gx);
                    var x = (along * gx) + (across * gy);
                    var swing = .02f * sin(sway + (y * 5f));
                    if (mist is { } at)
                    {
                        var shift = .05f * (noise2((vec2(x, y) * 3.2f) + at) - .5f);
                        (x, y) = (x - swing - shift, y - shift);
                    }
                    else
                    {
                        x += 1.6f * swing;
                    }

                    var isSeen = (abs(x) < Seen) & (abs(y) < Seen);
                    if (any(isSeen))
                    {
                        var k = fract((h.x * 37f) + (h.y * 17f));
                        k *= k;
                        k *= k;
                        var spread = cells * cells / (radius * radius * PixelInputs.Res * PixelInputs.Res) / (.25f + (1.9f * fract(h.x * 91f)));
                        Keep(isSeen, (x + .5f) * PixelInputs.Res, (y + .5f) * PixelInputs.Res, spread, light * (.05f + (1.6f * k * k)));
                    }
                }
            }
        }

        public void Draw(Row row, float y, float unit)
        {
            var tile = (int)(PixelInputs.Res / unit);
            if (row.Tile != tile)
            {
                (row.Tile, row.Dust) = (tile, new float[tile + 16]);
            }

            row.Dust.AsSpan().Clear();
            y -= PixelInputs.Res * MathF.Floor(y / PixelInputs.Res);
            var offset = row.Offset - (PixelInputs.Res * MathF.Floor(row.Offset / PixelInputs.Res));
            var numbers = Vector256.Create(0f, 1, 2, 3, 4, 5, 6, 7) * unit;
            var specks = CollectionsMarshal.AsSpan(_specks);
            for (var i = _first[Math.Min((int)(y / Band), Bands - 1)]; i >= 0; i = specks[i].Next)
            {
                ref readonly var speck = ref specks[i];
                var far = (y - speck.Y) * (y - speck.Y) * speck.Spread;
                if (far > 5)
                {
                    continue;
                }

                var light = speck.Light * MathF.Exp(-far);
                var reach = MathF.Sqrt((5 - far) / speck.Spread);
                var from = Math.Max((int)MathF.Ceiling((speck.X - reach - offset) / unit), 0);
                var to = Math.Min((int)MathF.Floor((speck.X + reach - offset) / unit), tile);
                for (var x = from; x <= to; x += 8)
                {
                    var d = new F(numbers + Vector256.Create((x * unit) + offset - speck.X));
                    ref var place = ref row.Dust[x];
                    (Vector256.LoadUnsafe(ref place) + (exp(d * d * -speck.Spread) * light).V).StoreUnsafe(ref place);
                }
            }

            row.Dust.AsSpan(0, 8).CopyTo(row.Dust.AsSpan(tile));
        }

        private void Keep(Mask isSeen, F x, F y, F spread, F light)
        {
            var seen = isSeen.V.ExtractMostSignificantBits();
            for (var i = 0; i < 8; i++)
            {
                if ((seen & (1u << i)) == 0)
                {
                    continue;
                }

                var reach = MathF.Sqrt(5 / spread[i]);
                var last = Math.Min((int)((y[i] + reach) / Band), Bands - 1);
                for (var band = Math.Max((int)((y[i] - reach) / Band), 0); band <= last; band++)
                {
                    _specks.Add((x[i], y[i], spread[i], light[i], _first[band]));
                    _first[band] = _specks.Count - 1;
                }
            }
        }
    }

    private sealed class Frame : IPixelFrame
    {
        private const int Threads = 28;
        private const int Folds = 14;

        private static long _serials;

        [ThreadStatic]
        private static Row?[]? _rows;

        private static readonly float[] Hash = MakeHashes();

        private readonly long _serial = Interlocked.Increment(ref _serials);
        private readonly float _unit, _load, _warn, _crit, _wheelShare, _strokes, _sway, _time, _close, _spasm;
        private readonly float _scale, _x, _y, _px, _cos, _sin, _power, _halfWidth, _narrow, _height, _rim, _root;
        private readonly Plankton _dust = new();
        private readonly float _mistX, _mistY, _wavB, _coreLight, _wheel, _swayX, _swayY;
        private readonly (float Radius, float Strength) _shockA, _shockB;
        private readonly V2 _organA, _organB, _organC, _organD;
        private readonly V2 _organAt, _organBt, _organCt, _organDt;
        private readonly V3 _deep, _cyan, _pearl, _rose, _hot, _alarm, _water, _haze, _motes, _shockLight, _bloom, _burst;
        private readonly Vector3 _threadLow, _threadRose, _threadPearl, _threadAlarm;
        private readonly (Vector3 Front, Vector3 Back)[] _silk = new (Vector3, Vector3)[4];

        public Frame(PixelInputs u)
        {
            var (load, time) = (Math.Clamp(u.Load, 0, 1), u.Time);
            (_unit, _load, _time) = (u.PixelSize, load, time);
            _warn = Step(0, .5f, u.Alarm);
            _crit = Step(.5f, 1, u.Alarm);
            _wheelShare = _warn * (1 - _crit);
            var strokes = (time * .16f) + (u.Flow * .5f);
            _strokes = Fract(strokes);
            _sway = ((time * .35f) + (u.Flow * .55f)) % (MathF.Tau * 100);
            _wheel = time * 5.5f % MathF.Tau;
            _spasm = _crit * MathF.Pow(.5f + (.5f * MathF.Sin(time * 7)), 3);
            var close = MathF.Min((Pulse(strokes) * (.55f + (.45f * load))) + (.35f * _spasm), 1.15f);
            _close = close;
            _scale = .095f + (.385f * load) + (.02f * _crit);
            var bob = Step(.02f, .45f, _strokes) - Step(.4f, 1, _strokes);
            _x = (-.045f * load) + (.02f * MathF.Sin(_sway * .5f));
            _y = .045f + (.085f * load) + (_scale * ((.10f * bob) - .03f));
            _px = _unit / (PixelInputs.Res * _scale);
            (_sin, _cos) = MathF.SinCos(.2f + (.10f * MathF.Sin(_sway * .5f)) + (.05f * MathF.Sin((_sway * .83f) + 1)));
            _power = (.55f + (1.15f * load) + (.25f * u.Heat)) * (1 + (.35f * close * load) + (.9f * _spasm));
            _halfWidth = 1 / (1.03f - (.07f * close));
            _narrow = (.17f * close) - .05f;
            _root = (1.03f - (.07f * close)) * (1 - _narrow);
            _height = 1 / (.80f + (.12f * close));
            _rim = .205f + (.03f * MathF.Sin(_sway * .37f));
            _wavB = .15f + (.9f * load * load);
            _coreLight = .30f * close * load;
            (_swayX, _swayY) = (.4f * MathF.Sin(_sway), .4f * MathF.Cos(_sway));

            var fall = ((time * .12f) + (u.Flow * .9f)) % 64;
            (_mistX, _mistY) = (.3f * _sway, -.5f * u.Flow);
            _dust.Fill(24, .8f, .6f, vec2(fall * .6f, fall * .8f), .05f, 3, 1, _sway, vec2(_mistX, _mistY));
            _dust.Fill(9, .9f, -.436f, vec2(-.436f * fall, .9f * fall), .032f, 11, 1.6f, _sway, null);
            _shockA = Shock(0);
            _shockB = Shock(.5f);

            (_organA, _organAt) = Organ(0);
            (_organB, _organBt) = Organ(1);
            (_organC, _organCt) = Organ(2);
            (_organD, _organDt) = Organ(3);

            // The alarm has its own amber and red; the rest follows the user's colours.
            var amber = vec3(1f, .36f, .03f);
            var red = vec3(1f, .035f, .02f);
            _alarm = mix(amber, red, _crit);
            _hot = mix(vec3(1f, .72f, .30f), vec3(1f, .27f, .10f), _crit);
            _deep = mix(u.Tint("deep", .012f, .13f, .62f) * (1 - (.45f * _warn)), vec3(.30f, .002f, .010f), _crit);
            _cyan = mix(u.Tint("glow", .03f, .62f, 1f) * (1 - (.60f * _warn)), _alarm * .8f, _crit);
            _pearl = mix(u.Tint("glow", .55f, .92f, 1f) * (1 - (.35f * _warn)), _hot, _crit);
            _rose = mix(u.Tint("silk", .95f, .18f, .62f) * (1 - (.35f * _warn)), vec3(1f, .10f, .03f), _crit);
            var sea = mix(_cyan, _alarm, MathF.Max(.85f * _warn, _crit));
            _water = _deep * (.030f * (.2f + (.8f * load)));
            _haze = sea * ((.003f + (.016f * load) + (.012f * _warn)) * _power);
            _motes = mix(_pearl, sea, .4f + (.5f * _warn));
            _shockLight = mix(red, amber, .3f);
            _bloom = mix(_cyan, _alarm, .6f * _warn) * (_power * (.10f + (.12f * close)));
            _burst = _hot * (_crit * (.10f + (1.3f * _spasm)));

            var (deep, cyan, rose) = (One(_deep), One(_cyan), One(_rose));
            _threadLow = Vector3.Lerp(deep * 1.6f, cyan, .55f);
            _threadRose = rose;
            _threadPearl = One(_pearl);
            _threadAlarm = One(_alarm) * 2.2f;
            var front = Vector3.Lerp(deep * 1.3f, cyan, .6f);
            for (var j = 0; j < 4; j++)
            {
                _silk[j] = (j < 2 ? front : (front * .6f) + (rose * .3f), Vector3.Lerp(rose, cyan, j == 0 ? .6f : .1f));
            }
        }

        public V3 Shade(V2 at)
        {
            var uv = (at - (PixelInputs.Res / 2)) * (1 / PixelInputs.Res);
            var q = vec2((uv.x - _x) * (1 / _scale), (uv.y - _y) * (1 / _scale));
            var p = vec2((_cos * q.x) + (_sin * q.y), (_cos * q.y) - (_sin * q.x));
            var row = RowAt(at);
            var column = Math.Clamp((int)MathF.Round((at.x[0] - Row.Left - row.Offset) / _unit), 0, row.Count - 8);
            for (var part = column >> 6; part <= (column + 8) >> 6; part++)
            {
                if ((row.Ready & (1 << part)) == 0)
                {
                    DrawWater(row, part);
                }
            }

            var dust = column - (int)(-Row.Left / _unit);
            var c = Water(row, column, dust >= 0 && dust < row.Tile ? dust : ((dust % row.Tile) + row.Tile) % row.Tile);
            if (row.HasThreads)
            {
                c += Light(row, 0, column);
            }

            var yc = max(p.y * _height, 0f);
            var open = max(1f - yc, 0f);
            var x = p.x * _halfWidth / (1f - (_narrow * (open * open)));
            var r2 = (x * x) + (yc * yc);
            var isNear = any((r2 < 2.6f) & (p.y > -.45f));
            F n0 = .5f, rim = 0f, azimuth = 0f;
            if (isNear || row.HasSilk)
            {
                n0 = _scale > .25f ? Between(row, 4, column) : noise2((p * 2.7f) + vec2(_swayX, _swayY));
            }

            var side = smoothstep(1f + _px, 1f - (2 * _px), abs(x));
            if (isNear)
            {
                var chord = sqrt(max(1f - (x * x), 0f));
                azimuth = atan(x, chord + 1e-4f);
                var ruff = (.014f * sin((azimuth * 15f) + (2f * n0) + (.6f * _swayX * 2.5f))) + (.03f * (n0 - .5f));
                rim = (_rim * chord) + (ruff * (.4f + chord));
                if (any((p.y < .4f) & (side > 0f)))
                {
                    c = Underside(c, p, side, rim, (-_rim * chord) + (.7f * ruff) - .01f, azimuth, n0);
                }
            }

            if (row.HasSilk)
            {
                c = (c * Load(row, 6, column)) + (Light(row, 3, column) * (.75f + (.5f * n0)));
            }

            if (!isNear)
            {
                return Film(c);
            }

            var r = sqrt(r2);
            var edge = smoothstep(1f + (.6f * _px), 1f - (2.6f * _px), r);
            var dome = edge * smoothstep(-.012f - _px, .012f + _px, p.y - rim);
            if (any(dome > .001f))
            {
                c = Bell(c, x, yc, r2, dome, p, n0);
            }

            if (any((side > 0f) & (p.y < .7f)))
            {
                c += Margin(p.y - rim, azimuth) * side;
            }

            return Film(c + (_bloom * ((1f - edge) * exp(max(r - 1f, 0f) * -16f) * smoothstep(-.1f, .15f, p.y))));
        }

        /// <summary>The tone curve of the shader, 1 - e^(-1.55 c), and the screen's gamma.</summary>
        private static V3 Film(V3 c) => new(Film(c.x), Film(c.y), Film(c.z));

        private static F Film(F x)
        {
            // t^0.4545 from two square roots: within a third of a level, in half the time.
            var t = 1f - exp(max(x, 0f) * -1.55f);
            var s = sqrt(t);
            return mad(s, 1.02853f, mad(sqrt(s), 0.06408f, t * -0.09935f));
        }

        private static Vector3 One(V3 c) => new(c.x[0], c.y[0], c.z[0]);

        private static float[] MakeHashes()
        {
            var hashes = new float[(Threads + 4 + 4) * 2]; // the tentacles filled up to whole groups of eight, then the arms
            for (var k = 0; k < Threads + 8; k++)
            {
                var h = k < Threads + 4 ? hash22(vec2(k + 1.7f, 19.5f)) : hash22(vec2(k - Threads - 4 + 4.3f, 7.7f));
                (hashes[k * 2], hashes[(k * 2) + 1]) = (h.x[0], h.y[0]);
            }

            return hashes;
        }

        private static F Motes(F x, F y, float radius, float seed)
        {
            var (ix, iy) = (floor(x), floor(y));
            var h = hash22(vec2(ix + seed, iy - (64f * floor(iy * (1 / 64f))) + seed));
            var fx = x - ix - .2f - (.6f * h.x);
            var fy = y - iy - .2f - (.6f * h.y);
            var k = fract((h.x * 37f) + (h.y * 17f));
            k *= k;
            k *= k;
            var size = (radius * radius) * (.25f + (1.9f * fract(h.x * 91f)));
            return exp(-((fx * fx) + (fy * fy)) / size) * (.05f + (1.6f * k * k));
        }

        private (float Radius, float Strength) Shock(float phase)
        {
            var f = Fract((_time * .55f) + phase);
            return (.75f + (1.5f * f), _crit * (1 - f) * (1 - f) * Step(0, .08f, f));
        }

        private (V2 At, V2 Direction) Organ(int j)
        {
            var (y, x) = MathF.SinCos(.75f + (1.5708f * j) + (.12f * MathF.Sin(_sway * .4f)));
            return (vec2((.40f - (.12f * y)) * x, .50f + (.19f * y)), vec2(x, y));
        }

        /// <summary>The light that runs along the animal: 0 at the crown, 1 at the margin, 1 + depth along the arms.</summary>
        private F Wave(F s)
        {
            var a = .5f + (.5f * cos(MathF.Tau * ((s * .40f) - _strokes)));
            var b = .5f + (.5f * cos((MathF.Tau * ((s * .95f) - (2 * _strokes))) + 1f));
            a *= a;
            a *= a;
            b *= b;
            b *= b;
            return (a * a * .9f) + (a * .25f) + (b * b * _wavB);
        }

        /// <summary>The warning: two arms of light turning round the bell.</summary>
        private F Wheel(F azimuth)
        {
            var a = .5f + (.5f * cos((2f * azimuth) + _wheel));
            return a * a * a * _wheelShare;
        }

        /// <summary>The open water of a row: all of it is soft, so every eighth column will do.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void DrawWater(Row row, int part)
        {
            row.Ready |= 1 << part;
            var i = part * 8;
            var y = row.Y;
            var uvy = (y / PixelInputs.Res) - .5f;
            var step = Vector256.Create(0f, 1, 2, 3, 4, 5, 6, 7) * (8 * _unit / PixelInputs.Res);
            var uvx = new F(step + Vector256.Create(((Row.Left + row.Offset + (i * 8 * _unit)) / PixelInputs.Res) - .5f));
            var q = vec2((uvx - _x) * (1 / _scale), (uvy - _y) / _scale);
            var dx = q.x * .95f;
            var dy = q.y - .2f;
            var d2 = (dx * dx) + (dy * dy);
            var mist = noise2(vec2((uvx * 3.2f) + _mistX, (uvy * 3.2f) + _mistY));
            var near = 1f / (1f + (2.2f * d2));
            var d = sqrt(d2);
            var c = (_deep * .0018f) + (_water * (near * near * mist * (.4f + mist)));
            c += _haze * (exp(-3.6f * max(d - .75f, 0f)) * (.3f + (1.3f * mist * mist)));
            var lit = (.05f + (1.5f * (.35f + (.65f * _load)) * near)) * (.5f + (.8f * _load) + (2 * _warn));
            if (_crit > 0)
            {
                var shock = ShockFront(d, mist, _shockA) + ShockFront(d, mist, _shockB);
                lit += 7f * shock;
                c += _shockLight * (shock * (.05f + (1.3f * mist * mist * mist)));
            }

            c.x.V.CopyTo(row.Knot(0, i));
            c.y.V.CopyTo(row.Knot(1, i));
            c.z.V.CopyTo(row.Knot(2, i));
            lit.V.CopyTo(row.Knot(3, i));
            if (_scale > .25f)
            {
                var p = vec2((_cos * q.x) + (_sin * q.y), (_cos * q.y) - (_sin * q.x));
                noise2((p * 2.7f) + vec2(_swayX, _swayY)).V.CopyTo(row.Knot(4, i));
            }
        }

        /// <summary>Between two knots of the row.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static F Between(Row row, int plane, int column)
        {
            // Eight pixels from any column on lie between three knots; from an even eighth, as the renderer asks, between two.
            var (knot, rest) = (column >> 3, column & 7);
            var a = row.Soft[(plane * Row.Knots) + knot];
            var b = row.Soft[(plane * Row.Knots) + knot + 1];
            return new(Vector256.MultiplyAddEstimate(Row.Eighths + Vector256.Create(rest * .125f), Vector256.Create(b - a), Vector256.Create(a)));
        }

        private V3 Water(Row row, int column, int dust)
        {
            var specks = new F(Vector256.LoadUnsafe(ref row.Dust[dust]));
            return new V3(Between(row, 0, column), Between(row, 1, column), Between(row, 2, column)) + (_motes * (specks * Between(row, 3, column)));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static F ShockFront(F d, F mist, (float Radius, float Strength) shock)
        {
            var e = d + (.22f * (mist - .5f)) - shock.Radius;
            return exp(iif(e < 0f, e * 3.4f, e * e * -160f)) * shock.Strength;
        }

        private V3 Underside(V3 c, V2 p, F side, F rim, F back, F azimuth, F n0)
        {
            var hole = side * smoothstep(-.012f - _px, .012f + _px, p.y - back) * smoothstep(.03f + _px, -.02f - _px, p.y - rim);
            var d = p.y - back;
            var wave = Wave(.95f + (.3f * (rim - p.y)));
            if (any(hole > 0f))
            {
                var y = p.y - .30f;
                var core = exp(-2.6f * ((p.x * p.x) + (y * y)));
                var fold = .5f + (.5f * sin((azimuth * 24f) + (p.y * 9f) + (3f * n0)));
                var lit = smoothstep(-_rim * 1.2f, _rim * 1.1f, p.y);
                var inside = (_deep * (.05f + (.12f * fold * lit))) + (_rose * ((.02f + (.30f * fold * fold)) * core * lit * 1.3f))
                    + (_cyan * ((.04f + (.10f * fold)) * wave * lit));
                c = mix(c, (c * .18f) + (inside * _power), hole * .96f);
            }

            var line = (.30f * Bump(d * (1 / (.011f + _px)))) + (.07f * exp(abs(d) * -22f));
            return c + (_cyan * iif(p.y <= rim + .1f, side * _power * line * (.35f + (.9f * wave)), 0f));
        }

        private V3 Margin(F d, F azimuth)
        {
            var wave = Wave(1f)[0];
            var bead = .5f + (.5f * cos(azimuth * 16f));
            bead *= bead;
            bead *= bead * bead;
            var (cyan, pearl, more) = (_cyan, _pearl, (F)_power);
            if (_wheelShare > 0)
            {
                var wheel = Wheel(azimuth + 1.3f);
                cyan = mix(cyan, _alarm * 1.4f, wheel);
                pearl = mix(pearl, _hot * 1.2f, wheel);
                more *= 1f + (1.8f * wheel);
            }

            return ((mix(cyan, pearl, .35f + (.4f * wave)) * (Bump(d * (1 / (.010f + (.8f * _px)))) * (.35f + (.9f * wave) + (1.1f * bead)) * .8f))
                + (cyan * (exp(abs(d) * -24f) * (.12f + (.35f * wave) + (.3f * bead))))) * more;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private V3 Bell(V3 c, F x, F y, F r2, F dome, V2 p, F n0)
        {
            const float Se = .26f;
            const float Ce = .966f;
            var z = sqrt(max(1f - r2, 0f));
            var rho = 1f - ((y * Ce) - (z * Se));
            var azimuth = atan(x, (z * Ce) + (y * Se));
            var n1 = noise2(vec2((azimuth * 9f) + (n0 * 1.5f), rho * 3f));
            var n2 = noise2(vec2((azimuth * 34f) + n1, rho * 7f));
            var wave = Wave(rho + (.12f * (n0 - .5f)) + (.05f * (n1 - .5f)));
            var (deep, cyan, pearl, more) = (_deep, _cyan, _pearl, (F)1f);
            if (_wheelShare > 0)
            {
                var wheel = Wheel(azimuth + (rho * 1.3f) + (.5f * (n0 - .5f)));
                cyan = mix(cyan, _alarm * 1.5f, wheel);
                pearl = mix(pearl, _hot * 1.3f, wheel);
                deep = mix(deep, _alarm * .35f, wheel);
                more = 1f + (1.6f * wheel);
            }

            var limb = 1f - z;
            limb = limb * limb * (.4f + (.6f * limb));
            var organs = Organs(x + (.07f * (n1 - .5f)) + (.035f * (n2 - .5f)), y + (.055f * (n2 - .5f)) + (.05f * (n0 - .5f)));
            var light = Flesh(p, z, n0, n1, n2, limb, deep, cyan, pearl);
            light += Canals(x, y, z, rho, azimuth, n0, n1, n2, wave, more, cyan, pearl);
            light += _rose * (organs * (.34f + (.36f * wave) + (.3f * _close)));
            light += pearl * Surface(x, y, z, r2, p.y * _height, n1, n2, wave);
            var opaque = min(.34f + (.30f * limb) + (.12f * n0) + (.2f * organs), .9f);
            return (c * (1f - (dome * opaque))) + (light * (dome * _power));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private V3 Flesh(V2 p, F z, F n0, F n1, F n2, F limb, V3 deep, V3 cyan, V3 pearl)
        {
            var py = p.y - .30f;
            var core = exp(-5.2f * ((p.x * p.x) + (py * py)));
            var path = 1f / (z + .28f);
            var c = deep * (.03f + (.10f * n0) + (.10f * path * (.5f + (.6f * n1))));
            c += mix(cyan, pearl, .25f) * (core * (.05f + (.14f * n0) + _coreLight) * (.3f + (1.4f * n1 * n1)));
            c += cyan * ((.05f * path * n2) + (limb * (.45f + (.8f * n1))));
            c += pearl * (limb * limb * .55f);
            return _crit > 0 ? c + (_burst * (core * sqrt(core) * (.4f + (1.2f * n1)))) : c;
        }

        /// <summary>The radial canals the light runs along, near side and far side.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private V3 Canals(F x, F y, F z, F rho, F azimuth, F n0, F n1, F n2, F wave, F more, V3 cyan, V3 pearl)
        {
            var d = abs(fract((azimuth * 2.5465f) + (.35f * (n0 - .5f)) + (.10f * (n1 - .5f))) - .5f) * rho;
            var canal = Bump(d * (1 / (.028f + (.5f * _px))));
            var soft = exp(d * -9f);
            var far = abs(fract((atan(x, (y * .26f) - (z * .966f)) * 2.5465f) + (.3f * n0)) - .5f);
            var c = mix(cyan, pearl, .45f * wave) * (((canal * (.20f + (.95f * wave))) + (soft * (.05f + (.34f * wave)))) * more);
            c += mix(cyan, pearl, .3f) * (wave * (.03f + (.30f * n2 * n1)) * more);
            return c + (cyan * (exp(far * -14f) * (.3f + (.7f * z)) * (.07f + (.25f * wave))));
        }

        /// <summary>The warts of the skin and the wet light on it.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private F Surface(F x, F y, F z, F r2, F flat, F n1, F n2, F wave)
        {
            var wide = 1f + (.35f * r2);
            var sx = ((.8f * x) - (.6f * flat)) * wide;
            var sy = ((.6f * x) + (.8f * flat)) * wide;
            var warts = Motes(sx * 17f, sy * 17f, .11f, 5);
            if (_px < .005f)
            {
                warts += .6f * Motes((sy * 31f) + 3f, (sx * 31f) + 3f, .13f, 9); // finer than a pixel at the smaller sizes
            }

            var k = max((x * -.52f) + (y * .70f) + (z * .49f), 0f);
            k *= k;
            k *= k;
            k *= k;
            return (warts * (.25f + (1.1f * wave))) + (k * (.05f + (.10f * n2) + (.25f * k * k * n1)));
        }

        /// <summary>Four frilled rings deep in the bell, brighter on the outer side.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private F Organs(F x, F y)
        {
            var c = (F)0f;
            if (all(((x * x) + ((y - .5f) * (y - .5f))) > .72f))
            {
                return c;
            }

            // A pair on either side: each pixel has only its own side's to look at.
            var isRight = x > 0f;
            return Ring(x, y, iif(isRight, _organA, _organB), iif(isRight, _organAt, _organBt))
                + Ring(x, y, iif(isRight, _organD, _organC), iif(isRight, _organDt, _organCt));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static F Ring(F x, F y, V2 at, V2 direction)
        {
            var gx = x - at.x;
            var gy = (y - at.y) * 1.5f;
            var r = sqrt((gx * gx) + (gy * gy));
            return (Bump((r - .135f) * (1 / .036f)) + (.42f * Bump((r - .08f) * (1 / .09f))))
                * (.55f + (.45f * smoothstep(-.15f, .15f, (gx * direction.x) + (gy * direction.y))));
        }

        private static F Load(Row row, int plane, int column) =>
            new(Vector256.LoadUnsafe(ref MemoryMarshal.GetArrayDataReference(row.Light), (nuint)((plane * row.Count) + column)));

        private static V3 Light(Row row, int plane, int column) =>
            new(Load(row, plane, column), Load(row, plane + 1, column), Load(row, plane + 2, column));

        private Row RowAt(V2 at)
        {
            var rows = _rows ??= new Row?[2]; // two, for the pictures that fade into each other
            var row = rows[_serial & 1] ??= new Row();
            var y = at.y[0];
            if (row.Serial != _serial || row.Y != y)
            {
                Draw(row, at.x[0], y);
            }

            return row;
        }

        private void Draw(Row row, float x, float y)
        {
            var count = (int)(Row.Wide / _unit) + 8;
            if (row.Count != count)
            {
                row.Count = count;
                row.Light = new float[count * 7];
                row.Plane(6).Fill(1);
                (row.Threads, row.Silk) = (default, default);
            }

            row.Offset = (x - Row.Left) % _unit;
            (row.Serial, row.Y) = (_serial, y);
            if (row.HasThreads)
            {
                row.Clear(0, 3, row.Threads);
                row.Threads = default;
            }

            if (row.HasSilk)
            {
                row.Clear(3, 6, row.Silk);
                row.Plane(6)[row.Silk.From..row.Silk.To].Fill(1);
                row.Silk = default;
            }

            var qy = ((y / PixelInputs.Res) - .5f - _y) / _scale;
            var left = (((Row.Left + row.Offset) / PixelInputs.Res) - .5f - _x) / _scale;
            row.Ready = 0;
            _dust.Draw(row, y, _unit);
            if (qy < .5f && qy > -4f)
            {
                DrawThreads(row, qy, left);
            }

            if (qy < .22f && qy > -2.5f)
            {
                DrawSilk(row, .22f - qy, left);
            }
        }

        private void DrawThreads(Row row, float qy, float left)
        {
            Span<float> hx = stackalloc float[8];
            Span<float> hy = stackalloc float[8];
            var numbers = Vector256.Create(0f, 1, 2, 3, 4, 5, 6, 7);
            for (var group = 0; group < Threads; group += 8)
            {
                for (var i = 0; i < 8; i++)
                {
                    (hx[i], hy[i]) = (Hash[(group + i) * 2], Hash[((group + i) * 2) + 1]);
                }

                var (h, g) = (new F(Vector256.Create((ReadOnlySpan<float>)hx)), new F(Vector256.Create((ReadOnlySpan<float>)hy)));
                var k = new F(numbers + Vector256.Create((float)group));
                var a = (k + (.7f * h)) * (MathF.Tau / Threads);
                var (rx, ry) = (_root * cos(a), (_rim * sin(a)) - .03f);
                var d = (_sin * rx) + (_cos * ry) - qy;
                var length = (.9f + (2.4f * g * g) + (.3f * h)) * (1 + (.12f * _load));
                var isThere = (d >= 0f) & (d <= length) & (k < Threads);
                if (!any(isThere))
                {
                    continue;
                }

                var x = Place(k, h, g, d, (_cos * rx) - (_sin * ry));
                var width = (.0025f + (.0035f * h * h)) * (1f - (.6f * d / length));
                var s = sin(a);
                var seen = smoothstep(0f, .05f, d) * (1f - smoothstep(.45f * length, length, d)) * (.55f + (.45f * s * abs(s)));
                var wave = Wave(1f + (d * .8f) + (.15f * h));
                var bead = .55f + (.45f * sin((d * (38f + (20f * g))) + (k * 3f)));
                var light = seen * (.30f + (1.45f * wave * (.35f + (.65f * bead)))) * _power;
                var turn = Wheel(1.5708f - a - (d * .9f));
                var there = isThere.V.ExtractMostSignificantBits();
                for (var i = 0; i < 8; i++)
                {
                    if ((there & (1u << i)) == 0 || light[i] < 1e-4f)
                    {
                        continue;
                    }

                    var colour = Vector3.Lerp(_threadLow, _threadRose, .65f * hy[i] * hy[i]);
                    colour = Vector3.Lerp(colour, _threadAlarm, turn[i]);
                    colour = Vector3.Lerp(colour, _threadPearl, MathF.Min(.42f * wave[i], .6f));
                    DrawThread(row, x[i] - left, width[i], colour * light[i]);
                }
            }
        }

        /// <summary>Where the tentacles are at this height: they follow the bell, and its strokes and turns, later the deeper.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private F Place(F k, F h, F g, F d, F root)
        {
            var late = _sway - (d * 1.15f);
            var lean = .2f + (.10f * sin(late * .5f)) + (.05f * sin((late * .83f) + 1f));
            var away = 1f - exp(d * -1.5f);
            var stroke = (Pulse(_strokes - (.33f * d)) * (.55f + (.45f * _load))) - _close;
            var spread = 1f - (.30f * away) + (.22f * stroke * away);
            var whip = .035f + (.05f * _load) + (.07f * _crit);
            var bend = (whip * (1f + (.5f * d)) * sin((3.1f * d) - (_sway * 3.1f) + (h * MathF.Tau)))
                + (.02f * sin((7.3f * d) - (_sway * 5.3f) + (g * 40f)));
            if (_crit > 0)
            {
                spread += _crit * away * (1.1f + (.6f * sin((k * 2.4f) + _time)));
                bend += _crit * .05f * sin((11f * d) - (_time * 9 % MathF.Tau) + k);
            }

            return (root * spread) + (lean * d * .95f) + (away * bend);
        }

        private void DrawThread(Row row, float x, float width, Vector3 light)
        {
            var wide = width + (.55f * _px);
            var reach = MathF.Max(.062f, 2.6f * wide);
            var from = (int)MathF.Floor((x - reach) / _px);
            var to = Math.Min((int)MathF.Ceiling((x + reach) / _px), row.Count - 8);
            from = Math.Max(from, 0);
            if (from > to)
            {
                return;
            }

            row.Threads = Row.Join(row.Threads, from, to + 8);
            ref var red = ref row.Light[0];
            var (count, numbers) = ((nuint)row.Count, Vector256.Create(0f, 1, 2, 3, 4, 5, 6, 7) * _px);
            var (line, near) = (1.6f * width / wide, 1 / wide);
            for (var i = from; i <= to; i += 8)
            {
                var d = abs(new F(numbers + Vector256.Create((i * _px) - x)));
                var v = (.05f * exp(d * -55f)) + (line * Bump(d * near));
                Add(ref red, (nuint)i, v * light.X);
                Add(ref red, (nuint)i + count, v * light.Y);
                Add(ref red, (nuint)i + count + count, v * light.Z);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Add(ref float start, nuint at, F value) =>
            (Vector256.LoadUnsafe(ref start, at) + value.V).StoreUnsafe(ref start, at);

        /// <summary>The arms: sheets of silk hanging in folds. Where a fold turns, more of it lies behind one pixel and glows.</summary>
        private void DrawSilk(Row row, float d, float left)
        {
            var late = _sway - (d * 1.15f);
            var lean = .2f + (.10f * MathF.Sin(late * .5f)) + (.05f * MathF.Sin((late * .83f) + 1));
            var away = 1 - MathF.Exp(-1.3f * d);
            var wave = Wave(1f + (d * .8f))[0];
            var wide = 1 + (.25f * Pulse(_strokes - (.3f * d)));
            Span<float> x = stackalloc float[Folds + 2];
            for (var j = 0; j < 4; j++)
            {
                var (hx, hy) = (Hash[(Threads + 4 + j) * 2], Hash[((Threads + 4 + j) * 2) + 1]);
                var length = 1.75f + (.75f * hx) + (.15f * _load);
                if (d >= length)
                {
                    continue;
                }

                var z = d / length;
                var middle = (_sin * -.22f) + ((j - 1.5f) * (.14f + (.05f * away) + (.42f * _crit * away * away))) + (lean * d * .95f)
                    + (away * (((.07f + (.06f * _load)) * MathF.Sin((2.6f * d) - (_sway * 2.3f) + (j * 1.9f)))
                        + (.035f * MathF.Sin((5.3f * d) - (_sway * 3.7f) + (j * 2.7f)))));
                var width = (.17f + (.09f * hy)) * wide * MathF.Sqrt(1 - z) * (.55f + (.45f * MathF.Min(d * 2, 1))) * (1 - (.25f * z));
                Fold(x, j, d, middle - left, width);
                for (var i = 0; i < Folds; i++)
                {
                    DrawFold(row, x[i], x[i + 1], width / 7, j, wave);
                }
            }

            if (row.HasSilk)
            {
                FinishSilk(row, Step(0, .25f, d));
            }
        }

        private void Fold(Span<float> x, int j, float d, float middle, float width)
        {
            var turn = MathF.Cos(1.1f * MathF.Sin((d * 1.7f) - (_sway * 1.1f) + (j * 2.1f)));
            var a = (d * 12) - (_sway * 3.3f) + (j * 4) + (1.6f * MathF.Sin((d * 3.7f) + j));
            var b = (d * 29) - (_sway * 4.1f) + (j * 7) + (2 * MathF.Sin((d * 5.1f) - j));
            for (var i = 0; i < 16; i += 8)
            {
                var s = new F((Vector256.Create(0f, 1, 2, 3, 4, 5, 6, 7) + Vector256.Create((float)i)) * (1 / 7f)) - 1f;
                var edge = abs(s);
                var frill = (.52f * sin((s * 3f) + a)) + (.27f * sin(b - (s * 5f)));
                var at = (s * turn) + (.30f * sin((s * 5.5f) + (d * 4) - (_sway * 2) + j) * (1f - (.4f * edge)))
                    + (edge * edge * (.5f + (.5f * sin(s + (d * 4.3f) + (j * 2)))) * frill);
                (middle + (width * at)).V.CopyTo(x[i..]);
            }
        }

        private void DrawFold(Row row, float a, float b, float mass, int arm, float wave)
        {
            var low = MathF.Min(a, b) - .005f;
            var high = MathF.Max(a, b) + .005f;
            var half = .7f * _px;
            var from = Math.Max((int)MathF.Ceiling((low - half) / _px), 0);
            var to = Math.Min((int)MathF.Floor((high + half) / _px), row.Count - 8);
            if (from > to)
            {
                return;
            }

            row.Silk = Row.Join(row.Silk, from, to + 8);
            var dense = mass / (high - low);
            var colour = Vector3.Lerp(b > a ? _silk[arm].Front : _silk[arm].Back, _threadPearl, MathF.Min(.04f + (.26f * wave) + (.05f * dense), .75f));
            colour *= MathF.Min(dense * (.15f + (.27f * dense)), 1.1f) * (.30f + (.42f * wave)) * _power;
            var cover = MathF.Min(dense, 1.5f);
            ref var red = ref row.Light[row.Count * 3];
            var count = (nuint)row.Count;
            var numbers = Vector256.Create(0f, 1, 2, 3, 4, 5, 6, 7) * _px;
            var share = 1 / (2 * half);
            for (var i = from; i <= to; i += 8)
            {
                var x = new F(numbers + Vector256.Create(i * _px));
                var part = max(min(x + half, high) - max(x - half, low), 0f) * share;
                Add(ref red, (nuint)i, part * colour.X);
                Add(ref red, (nuint)i + count, part * colour.Y);
                Add(ref red, (nuint)i + (count * 2), part * colour.Z);
                Add(ref red, (nuint)i + (count * 3), part * cover);
            }
        }

        /// <summary>The silk begins inside the bell; its cover becomes the share of light that comes through.</summary>
        private static void FinishSilk(Row row, float share)
        {
            var (from, to) = (row.Silk.From, Math.Min(row.Silk.To, row.Count) - 8);
            for (var plane = 3; plane < 7; plane++)
            {
                var line = row.Plane(plane);
                for (var i = from; i <= to + 7; i += 8)
                {
                    var at = Math.Min(i, row.Count - 8);
                    var v = new F(Vector256.Create((ReadOnlySpan<float>)line[at..]));
                    (plane < 6 ? v * share : exp((v - 1f) * (share * -.28f))).V.CopyTo(line[at..]);
                }
            }
        }
    }
}
