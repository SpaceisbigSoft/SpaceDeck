using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using SpaceDeck.Core.Screens.Art;
using static SpaceDeck.Core.Screens.Pixels.Glsl;

namespace SpaceDeck.Core.Screens.Pixels.Designs;

/// <summary>
/// A tropical storm seen straight down from orbit at the edge of night. The load grows it from a small quiet swirl to a
/// hurricane that fills the picture, turns faster and flashes; the heat reddens its sunlight. An alarm tears the eye open,
/// which glows red while lightning runs round it.
/// </summary>
/// <remarks>
/// What changes slowly over the picture (spiral arms, broad noise, where the twisted small noise is read) is worked out on a
/// coarse grid once a frame, and only the small clouds and the light for every pixel. The cloud's shadow comes from its
/// neighbours: a row's depths are kept for the rows below it.
/// </remarks>
internal sealed class OpusCycloneDesign : IPixelDesign
{
    public string Id => "opus-cyclone";

    public string Name => "Opus Cyclone";

    public string Group => "Opus";

    public int Order => 104;

    public IReadOnlyList<ArtColour> Colours { get; } =
    [
        new("clouds", "Clouds", "#A9C0E0"),
        new("sun", "Hot clouds", "#F0D2B4"),
        new("sea", "Sea", "#16283A"),
        new("flash", "Lightning", "#D0CCFF"),
    ];

    public IPixelFrame Begin(PixelInputs u) => new Frame(u);

    /// <summary>What the grid holds.</summary>
    private static class Part
    {
        public const int Base = 0;    // f - 0.5 without the small clouds
        public const int Small = 1;   // how much the small clouds add to it
        public const int Rough = 2;   // how much f adds to the depth
        public const int Depth = 3;   // the depth without f
        public const int ArmCos = 4;
        public const int ArmSin = 5;
        public const int X1 = 6;      // where the two layers read their small noise
        public const int Y1 = 7;
        public const int X2 = 8;
        public const int Y2 = 9;
        public const int Light = 10;
        public const int Most = 11;   // no cloud can be deeper than this here
        public const int Count = 12;
    }

    private sealed class Frame : IPixelFrame
    {
        private const float SunX = -.8f;
        private const float SunY = .6f;
        private const float Edge = 1.6f;
        private const int Room = 8; // beside each row of the grid and of the depths, for reading eight at a time

        // The last buffers of this thread, used again: a frame is finished before its thread begins the third one after it.
        [ThreadStatic]
        private static Buffers[]? _buffers;

        [ThreadStatic]
        private static int _turn;

        // The grid: rows of parts of columns.
        private readonly float[] _grid;
        private readonly int _columns;
        private readonly int _rows;
        private readonly int _stride;
        private readonly float _left;
        private readonly float _bottom;
        private readonly float _step;

        // The depth and the light of every pixel, by rows, each worked out when it is first asked for. Row 0 is the lowest.
        private readonly float[] _depths;
        private readonly int[] _isDone;
        private readonly int _side;
        private readonly int _width;
        private readonly float _unit;
        private readonly int _shadowX;
        private readonly int _shadowY;
        private readonly float _shareX;
        private readonly float _shareY;

        private readonly float _alarm;
        private readonly float _size;
        private readonly float _eye;
        private readonly float _fine;
        private readonly float _turnAngle;
        private readonly float _shadow;
        private readonly float _phase1;
        private readonly float _phase2;
        private readonly float _seed1;
        private readonly float _seed2;
        private readonly float _share;
        private readonly float _contrast;
        private readonly float _slope;
        private readonly float _glow;
        private readonly V3 _sea;
        private readonly V3 _seaGlow;
        private readonly V3 _sunLow;
        private readonly V3 _sunHigh;
        private readonly V3 _sky;
        private readonly V3 _flash;
        private readonly int _flashes;
        private readonly float[] _flashX = new float[4];
        private readonly float[] _flashY = new float[4];
        private readonly float[] _flashPower = new float[4];

        public Frame(PixelInputs u)
        {
            var load = u.Load;
            var hot = Smooth(.15f, 1, u.Heat);
            var critical = Smooth(.5f, 1, u.Alarm);
            _alarm = u.Alarm;
            _size = float.Lerp(.30f, 1.45f, MathF.Pow(load, .85f));
            _eye = float.Lerp(.05f, .075f, load) + (.04f * Smooth(0, .5f, u.Alarm)) + (.09f * critical);
            _fine = 11 + (17 * MathF.Pow(load, .8f));
            _turnAngle = u.Flow * .35f % MathF.Tau;
            _shadow = float.Lerp(.034f, .018f, load);

            // Two layers take turns: each is wound up by the storm, fades out and starts anew.
            var turns = u.Flow * .22f;
            var (whole1, whole2) = (MathF.Floor(turns), MathF.Floor(turns + .5f));
            (_phase1, _phase2) = (turns - whole1 - .5f, turns + .5f - whole2 - .5f);
            (_seed1, _seed2) = (whole1 % 64, (whole2 % 64) + 80);
            _share = MathF.Abs(2 * _phase1);
            _contrast = 1 + (.42f * (1 - MathF.Abs((2 * _share) - 1)));

            _slope = float.Lerp(1.8f, 1.5f, load);
            _glow = u.Alarm * (.65f + (.35f * MathF.Sin(u.Time * 4))) * 2.2f;
            var bright = float.Lerp(.6f, 1.3f, load);
            _sea = u.Tint("sea", .0008f, .0030f, .0072f);
            _seaGlow = mix(u.Tint("sea", .004f, .012f, .024f), u.Tint("sun", .020f, .012f, .012f), hot);
            _sky = mix(u.Tint("sea", .012f, .026f, .060f), u.Tint("sea", .016f, .021f, .060f), hot);
            var warm = hot * .8f;
            _sunLow = mix(u.Tint("clouds", .66f * .62f, .82f * .80f, 1.05f * 1.15f), u.Tint("sun", 1.40f * .62f, .90f * .80f, .55f * 1.15f), warm) * bright;
            _sunHigh = mix(u.Tint("clouds", .66f, .82f, 1.05f), u.Tint("sun", 1.40f, .90f, .55f), warm) * (1.12f * bright);
            _flash = u.Tint("flash", .62f, .60f, 1f);
            _flashes = Flashes(u, critical);

            // The grid covers the storm as far as it is in the picture, in steps of four pixels, two for a small storm.
            _step = (_size > .6f ? 4 : 2) * u.PixelSize * 2 / PixelInputs.Res;
            _unit = u.PixelSize * 2 / PixelInputs.Res;
            var margin = Room * _unit;
            var reach = (Edge * _size) + margin;
            _left = MathF.Max(.03f - reach, -1 - margin);
            _bottom = MathF.Max(.02f - reach, -1);
            _columns = (int)MathF.Ceiling((MathF.Min(.03f + reach, 1 + margin) - _left) / _step) + 2;
            _rows = (int)MathF.Ceiling((MathF.Min(.02f + reach, 1 + margin) - _bottom) / _step) + 2;
            _stride = ((_columns + 7) / 8 * 8) + Room;

            _side = (int)MathF.Round(2 / _unit);
            _width = Room + ((_side + 7) / 8 * 8) + Room;
            var (x, y) = (SunX * _shadow * _size / _unit, SunY * _shadow * _size / 1.06f / _unit);
            (_shadowX, _shadowY) = ((int)MathF.Floor(x), (int)MathF.Floor(y));
            (_shareX, _shareY) = (x - _shadowX, y - _shadowY);

            _buffers ??= [new(), new(), new()];
            _turn = (_turn + 1) % _buffers.Length;
            (_grid, _depths, _isDone) = _buffers[_turn].For(_rows * _stride * Part.Count, _width * 2 * (_side + Room), _side + Room);
            FillGrid();
        }

        public V3 Shade(V2 at)
        {
            var v = (at * (2 / PixelInputs.Res)) - 1f;
            var g = v - vec2(-.9f, .7f);
            var sea = _sea + (_seaGlow * exp(dot(g, g) * -1.2f));
            var q = vec2((v.x - .03f) * (1 / _size), (v.y - .02f) * (1.06f / _size));
            var r = length(q);
            var isStorm = r < Edge;
            var c = any(isStorm) ? iif(isStorm, Storm(at, v, q, r, sea), sea) : sea;
            return Film(c) * (1f - (dot(v, v) * .10f));
        }

        private static float Smooth(float from, float to, float x)
        {
            var t = Math.Clamp((x - from) / (to - from), 0, 1);
            return t * t * (3 - (2 * t));
        }

        /// <summary>pow(1 - exp(-1.7 c), 1 / 2.2) to a quarter of a level.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static V3 Film(V3 c) => vec3(Film(c.x), Film(c.y), Film(c.z));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static F Film(F light)
        {
            // t = light to the power 1 / 2.2: a short logarithm and a short exponential ...
            var one = Vector256<float>.One;
            var bits = min(max(light, 1e-9f), 6.5f).V.AsInt32();
            var m = ((bits & Vector256.Create(0x7FFFFF)) | one.AsInt32()).AsSingle();
            var log = Vector256.MultiplyAddEstimate(Vector256.Create(-.0791582f), m, Vector256.Create(.6288736f));
            log = Vector256.MultiplyAddEstimate(log, m, Vector256.Create(-2.0812142f));
            log = Vector256.MultiplyAddEstimate(log, m, Vector256.Create(4.0285479f));
            log = Vector256.MultiplyAddEstimate(log, m, Vector256.Create(-2.4968461f - 127));
            var power = (log + Vector256.ConvertToSingle(Vector256.ShiftRightLogical(bits, 23))) * (1 / 2.2f);
            var whole = Vector256.Floor(power);
            var f = power - whole;
            var part = Vector256.MultiplyAddEstimate(Vector256.Create(.0790204f), f, Vector256.Create(.2241284f));
            part = Vector256.MultiplyAddEstimate(part, f, Vector256.Create(.6968362f));
            part = Vector256.MultiplyAddEstimate(part, f, Vector256.Create(.9998125f));
            var t = (part.AsInt32() + Vector256.ShiftLeft(Vector256.ConvertToInt32Native(whole), 23)).AsSingle();

            // ... and what is left of the curve, as a fraction.
            var above = Vector256.MultiplyAddEstimate(Vector256.Create(.3761557f), t, Vector256.Create(-.3764873f));
            above = Vector256.MultiplyAddEstimate(above, t, Vector256.Create(1.2852856f));
            var below = Vector256.MultiplyAddEstimate(Vector256.Create(.2492376f), t, Vector256.Create(.3816323f));
            below = Vector256.MultiplyAddEstimate(below, t, Vector256.Create(-.2221533f));
            return new(t * above / Vector256.MultiplyAddEstimate(below, t, one));
        }

        private int Flashes(PixelInputs u, float critical)
        {
            var count = 0;
            var odds = (load: u.Load * .55f * (u.Load >= .25f ? 1 : 0), u.Alarm);
            for (var i = 0; i < 4; i++)
            {
                // Each of the four has its own even clock. An alarm changes over at once: gliding would race through the ids.
                var beat = (u.Time * (critical > .5f ? 3 : 1.1f) * (.6f + (.2f * i))) + (i * .37f);
                var id = MathF.Floor(beat);
                var f = beat - id;
                var power = MathF.Exp(-f * 7) * (.6f + (.4f * MathF.Sin(f * 70))) * Smooth(0, .04f, f) * (.6f + u.Load);
                if (hash11((id % 997) + (i * 31f))[0] > odds.load + (.5f * odds.Alarm) || power < .004f)
                {
                    continue;
                }

                var h = hash22(vec2(id % 991, (i * 7f) + 2));
                var far = float.Lerp((_eye * 1.6f) + (.35f * h.x[0]) + .05f, _eye * 1.7f, critical);
                var (sin, cos) = MathF.SinCos(h.y[0] * 6.2832f);
                (_flashX[count], _flashY[count], _flashPower[count]) = (far * cos, far * sin, power);
                count++;
            }

            return count;
        }

        private void FillGrid()
        {
            Span<Vector256<float>> parts = stackalloc Vector256<float>[Part.Count];
            var lanes = Vector256.Create(0f, 1, 2, 3, 4, 5, 6, 7) * _step;
            for (var row = 0; row < _rows; row++)
            {
                for (var column = 0; column < _columns; column += 8)
                {
                    Work(vec2(new F(lanes + Vector256.Create(_left + (column * _step))), _bottom + (row * _step)), parts);
                    for (var part = 0; part < Part.Count; part++)
                    {
                        parts[part].CopyTo(_grid.AsSpan((((row * Part.Count) + part) * _stride) + column));
                    }
                }
            }
        }

        /// <summary>Everything of <see cref="Part"/> at one place.</summary>
        private void Work(V2 v, Span<Vector256<float>> parts)
        {
            var q = vec2((v.x - .03f) * (1 / _size), (v.y - .02f) * (1.06f / _size));
            var most = Cloud(q, parts);
            parts[Part.Most] = most.V;

            var r = length(q);
            var turn = atan(q.y, q.x) - (2.6f * log(r + .10f)) + _turnAngle;
            parts[Part.Light] = (.80f + (.20f * cos((2f * turn) + .9f)) + (.13f * cos((3f * turn) + 2.9f - (4f * r)))
                + (.24f * ((q.x * SunX) + (q.y * SunY)))).V;
        }

        private F Cloud(V2 q, Span<Vector256<float>> parts)
        {
            var r = length(q);
            var turn = atan(q.y, q.x) - (2.6f * log(r + .10f)) + _turnAngle;
            var low = mix(Layer(q, r, _phase1, _seed1, parts, Part.X1), Layer(q, r, _phase2, _seed2, parts, Part.X2), _share);
            var small = mix(.62f, 1f, smoothstep(.15f, .8f, r)) * _contrast;
            var f = (small * (low - .47f)) - (.03f * _contrast);

            var outer = smoothstep(.22f, .60f, r);
            var fade = 1.25f * smoothstep(1.45f, .35f, r);
            var arms = .5f + (.17f * cos(turn + 1f + (3f * r))) + (.12f * cos((3f * turn) + 2f - (4f * r)));
            var depth = (fade * mix(.95f, arms, outer)) - .36f;
            var rough = mix(.70f, 2f, smoothstep(.12f, .75f, r));
            var arm = .27f * fade * outer;
            parts[Part.Base] = f.V;
            parts[Part.Small] = small.V;
            parts[Part.Rough] = rough.V;
            parts[Part.Depth] = depth.V;
            parts[Part.ArmCos] = (arm * cos(2f * turn)).V;
            parts[Part.ArmSin] = (arm * sin(2f * turn)).V;
            return depth + arm + ((f + (small * .325f)) * rough);
        }

        /// <summary>A layer's two broad octaves; notes where its small ones are read.</summary>
        private F Layer(V2 q, F r, float phase, float seed, Span<Vector256<float>> parts, int place)
        {
            var wind = log(r + .12f);
            var turn = (phase * .50f / ((r * r * 1.5f) + .14f)) - _turnAngle;
            var (ox, oy) = (seed * 17.7f, seed * 9.3f);
            var w = (Turned(q, (1.05f * wind) + turn) * _fine) + vec2(oy, ox);
            parts[place] = w.x.V;
            parts[place + 1] = w.y.V;
            w = (Turned(q, (1.9f * wind) + turn) * 3.2f) + vec2(ox, oy);
            return (noise2(w) * .44f) + (noise2(vec2((1.7f * w.x) - (1.2f * w.y) + 3f, (1.2f * w.x) + (1.7f * w.y) + 3f)) * .25f) + .075f;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static V2 Turned(V2 q, F angle)
        {
            var (c, s) = (cos(angle), sin(angle));
            return vec2((c * q.x) + (s * q.y), (c * q.y) - (s * q.x));
        }

        private V3 Storm(V2 at, V2 v, V2 q, F r, V3 sea)
        {
            var (d, d2, light) = Depths(at, v);
            F lit = 0f;
            var c = all(d + d2 <= 0f) ? sea : Lit(d, d2, light, sea, out lit); // open water needs less
            if (_flashes > 0)
            {
                c += _flash * (Lightning(q) * (.15f + d));
            }

            return _alarm > 0 ? c + (vec3(1f, .13f, .03f) * Glow(r, d, lit)) : c;
        }

        /// <summary>The cloud's depth here and a little towards the sun, and the light on the spiral arms.</summary>
        private (F Here, F Towards, F Light) Depths(V2 at, V2 v)
        {
            var x = ((at.x[0] * (2 / PixelInputs.Res)) / _unit) - .5f;
            var y = ((at.y[0] * (2 / PixelInputs.Res)) / _unit) - .5f;
            var (column, row) = ((int)MathF.Round(x), (int)MathF.Round(y));
            if (column < 0 || row < 0 || column >= _side || row >= _side || MathF.Abs(x - column) + MathF.Abs(y - row) > .02f)
            {
                // A picture that isn't square: its sides are beyond the kept rows.
                Span<Vector256<float>> parts = stackalloc Vector256<float>[Part.Count];
                var towards = v + vec2(SunX * _shadow * _size, SunY * _shadow * _size / 1.06f);
                Work(towards, parts);
                var shadow = Deep(parts, Far(towards));
                Work(v, parts);
                return (Deep(parts, Far(v)), shadow, new F(parts[Part.Light]));
            }

            Prepare(row);
            for (var i = 0; i < 2; i++)
            {
                Prepare(row + _shadowY + i);
            }

            ref var here = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(_depths), (row * 2 * _width) + Room + column);
            ref var there = ref Unsafe.Add(ref here, (_shadowY * 2 * _width) + _shadowX);
            var above = (nuint)(2 * _width);
            var low = mix(new F(Vector256.LoadUnsafe(ref there)), new F(Vector256.LoadUnsafe(ref there, 1)), _shareX);
            var high = mix(new F(Vector256.LoadUnsafe(ref there, above)), new F(Vector256.LoadUnsafe(ref there, above + 1)), _shareX);
            return (new F(Vector256.LoadUnsafe(ref here)), mix(low, high, _shareY), new F(Vector256.LoadUnsafe(ref here, (nuint)_width)));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private F Far(V2 v) => length(vec2((v.x - .03f) * (1 / _size), (v.y - .02f) * (1.06f / _size)));

        /// <summary>Works a row of depths out unless it is there. Two threads that meet here write the same numbers.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void Prepare(int row)
        {
            if (Volatile.Read(ref _isDone[row]) == 0)
            {
                FillRow(row);
                Volatile.Write(ref _isDone[row], 1);
            }
        }

        private void FillRow(int row)
        {
            var depths = _depths.AsSpan(row * 2 * _width, _width);
            var lights = _depths.AsSpan(((row * 2) + 1) * _width, _width);
            Span<Vector256<float>> parts = stackalloc Vector256<float>[Part.Count];
            var lanes = Vector256.Create(0f, 1, 2, 3, 4, 5, 6, 7) * _unit;
            F y = ((row + .5f) * _unit) - 1;
            for (var column = 0; column < _width; column += 8)
            {
                var v = vec2(new F(lanes + Vector256.Create(((column - Room + .5f) * _unit) - 1)), y);
                var isCloud = Read(v, parts);
                (isCloud ? Deep(parts, Far(v)) : 0f).V.CopyTo(depths[column..]);
                (isCloud ? parts[Part.Light] : Vector256<float>.One).CopyTo(lights[column..]);
            }
        }

        /// <summary>The grid between its points; false where no cloud can be.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool Read(V2 v, Span<Vector256<float>> parts)
        {
            var x = (v.x - _left) * (1 / _step);
            var y = (v.y[0] - _bottom) / _step;
            var (column, row) = ((int)MathF.Floor(x[0]), (int)MathF.Floor(y));
            if (row < 0 || row > _rows - 2 || x[7] < 0 || column > _columns - 2)
            {
                return false;
            }

            if (column < 0 || x[7] > _columns - 1)
            {
                Work(v, parts); // across the grid's edge
                return true;
            }

            var whole = Vector256.Floor(x.V);
            var index = Vector256.ConvertToInt32Native(whole) - Vector256.Create(column);
            var next = index + Vector256<int>.One;
            var across = x.V - whole;
            var up = Vector256.Create(y - row);
            ref var near = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(_grid), (row * Part.Count * _stride) + column);
            for (var part = Part.Count - 1; part >= 0; part--)
            {
                ref var low = ref Unsafe.Add(ref near, part * _stride);
                var a = Vector256.LoadUnsafe(ref low);
                a = Vector256.MultiplyAddEstimate(Vector256.LoadUnsafe(ref low, (nuint)(Part.Count * _stride)) - a, up, a);
                var from = Vector256.ShuffleNative(a, index);
                parts[part] = Vector256.MultiplyAddEstimate(Vector256.ShuffleNative(a, next) - from, across, from);
                if (part == Part.Most && Vector256.LessThanAll(parts[part], Vector256.Create(-.03f)))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>How deep the cloud is.</summary>
        private F Deep(ReadOnlySpan<Vector256<float>> parts, F r)
        {
            var small = mix(
                Puffs(new F(parts[Part.X1]), new F(parts[Part.Y1])),
                Puffs(new F(parts[Part.X2]), new F(parts[Part.Y2])), _share);
            var f = mad(small, new F(parts[Part.Small]), new F(parts[Part.Base]));

            // cos and sin of 2.5 f, which is never far from 0
            var e = f * 2.5f;
            var t = e * e;
            var cosine = 1f + (t * (-.5f + (t * ((1 / 24f) - (t * (1 / 720f))))));
            var sine = e * (1f + (t * ((-1 / 6f) + (t * ((1 / 120f) - (t * (1 / 5040f)))))));
            var d = new F(parts[Part.Depth]) + (new F(parts[Part.ArmCos]) * cosine) - (new F(parts[Part.ArmSin]) * sine) + (f * new F(parts[Part.Rough]));
            d = max(d, 0f);
            if (all(r > _eye * 4))
            {
                return d;
            }

            var eye = smoothstep(_eye * .5f, _eye * 2.1f, r + (f * (_eye * 2.2f)));
            return (d * eye * (.5f + (.5f * eye))) + (.10f * max(f - .02f, 0f) * (1f - eye));
        }

        /// <summary>The small clouds of a layer: three octaves.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static F Puffs(F x, F y)
        {
            var sum = abs(Puff(x, y) - .5f) * .28f;
            (x, y) = ((1.7f * x) - (1.4f * y) + 7f, (1.4f * x) + (1.7f * y) + 7f);
            sum += abs(Puff(x, y) - .5f) * .21f;
            (x, y) = ((1.8f * x) - (1.5f * y) + 5f, (1.5f * x) + (1.8f * y) + 5f);
            return sum + (Puff(x, y) * .08f);
        }

        /// <summary>noise2 with a shorter hash and fade, in half the time.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static F Puff(F x, F y)
        {
            var (ix, iy) = (floor(x), floor(y));
            var (fx, fy) = (x - ix, y - iy);
            fx = fx * fx * (3f - (fx + fx));
            fy = fy * fy * (3f - (fy + fy));
            var (a0, a1) = (fract(ix * .1031f), fract((ix * .1031f) + .1031f));
            var (b0, b1) = (fract(iy * .1131f), fract((iy * .1131f) + .1131f));
            (a0, a1) = (mad(a0, a0 + 33.33f, 1.7f), mad(a1, a1 + 33.33f, 1.7f));
            (b0, b1) = (mad(b0, b0 + 41.71f, 1.3f), mad(b1, b1 + 41.71f, 1.3f));
            return mix(mix(fract(a0 * b0), fract(a1 * b0), fx), mix(fract(a0 * b1), fract(a1 * b1), fx), fy);
        }

        private V3 Lit(F d, F d2, F light, V3 sea, out F lit)
        {
            var slope = (d - d2) * _slope;
            lit = max((.56f + (.62f * slope / (.5f + abs(slope)))) * light, .05f);
            var sun = mix(_sunLow, _sunHigh, smoothstep(.30f, .95f, min(d, 1f) * lit * 1.5f));
            var cloud = _sky + (sun * (lit * lit * (.25f + (.75f * min(d, 1.2f)))));
            return mix(sea * (1f - (.6f * smoothstep(0f, .3f, d2))), cloud, 1f - exp(d * -3.2f));
        }

        private F Lightning(V2 q)
        {
            F sum = 0f;
            for (var i = 0; i < _flashes; i++)
            {
                var away = q - vec2(_flashX[i], _flashY[i]);
                var far = dot(away, away) * (_size * _size);
                if (any(far < .3f))
                {
                    sum += ((exp(far * -30f) * .7f) + (exp(far * -260f) * 1.8f)) * _flashPower[i];
                }
            }

            return sum;
        }

        private F Glow(F r, F d, F lit)
        {
            var far = max(r - (_eye * .8f), 0f) * (1 / (_eye * 1.5f));
            return exp(-(far * far)) * smoothstep(0f, _eye, r) * (.06f + (min(d, 1f) * (1f - (.6f * lit)))) * _glow;
        }
    }
    private sealed class Buffers
    {
        private float[] _grid = [];
        private float[] _depths = [];
        private int[] _isDone = [];

        public (float[] Grid, float[] Depths, int[] IsDone) For(int grid, int depths, int rows)
        {
            _grid = _grid.Length < grid ? new float[grid] : _grid;
            _depths = _depths.Length < depths ? new float[depths] : _depths;
            _isDone = _isDone.Length < rows ? new int[rows] : _isDone;
            Array.Clear(_isDone);
            return (_grid, _depths, _isDone);
        }
    }
}
