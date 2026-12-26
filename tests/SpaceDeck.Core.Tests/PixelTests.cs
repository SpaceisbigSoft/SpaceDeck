using System.Runtime.Intrinsics;
using SpaceDeck.Core.Screens.Art;
using SpaceDeck.Core.Screens.Pixels;
using SpaceDeck.PumpPreview;
using static SpaceDeck.Core.Screens.Pixels.Glsl;

namespace SpaceDeck.Core.Tests;

/// <summary>The displays computed per pixel (Screens/Pixels): the shader kit, the renderer, its budget, and every design.</summary>
public sealed class PixelTests
{
    private const int Size = 240;

    private static readonly IPixelDesign[] Designs = [new EmberDesign(), .. PixelDesigns.All];

    public static TheoryData<string> Ids => [.. Designs.Select(d => d.Id)];

    private static IPixelDesign Find(string id) => Designs.First(d => d.Id == id);

    // ---- The shader kit ---------------------------------------------------------------------------------------------

    [Fact]
    public void The_functions_give_what_the_ordinary_ones_give()
    {
        for (var x = -40f; x < 40; x += 0.37f)
        {
            F v = x;
            Assert.Equal(MathF.Sin(x), sin(v)[3], 2e-6f);
            Assert.Equal(MathF.Cos(x), cos(v)[3], 2e-6f);
            Assert.Equal(1, exp(v)[0] / MathF.Exp(x), 5e-6f);
            Assert.Equal(MathF.Atan(x), atan(v)[7], 3e-6f);
            Assert.Equal(MathF.Atan2(x, 1.7f), atan(v, 1.7f)[1], 3e-6f);
            Assert.Equal(MathF.Atan2(-3f, x), atan(-3f, v)[1], 3e-6f);
            Assert.Equal(x - MathF.Floor(x), fract(v)[2]);
        }

        for (var x = 0.001f; x < 50; x *= 1.31f)
        {
            Assert.Equal(MathF.Log(x), log(x)[0], 4e-6f);
            Assert.Equal(1, pow(x, 2.7f)[5] / MathF.Pow(x, 2.7f), 2e-5f);
        }

        Assert.Equal(0, pow(0f, 0.5f)[0]);
        Assert.Equal(0, pow(-1f, 2f)[0]);
        Assert.All([-42f, -80f, -90f, -1000f, float.NegativeInfinity], x => Assert.Equal(0, exp(x)[0])); // no denormal numbers: they are slow
        Assert.True(float.IsNormal((exp(-41f) * exp(-41f))[0]));
        Assert.Equal(0, pow(0.001f, 7f)[0]);
        Assert.True(float.IsFinite(exp(1000f)[0]));
        Assert.Equal(MathF.Sin(1e5f), sin(1e5f)[0], 1e-3f);
        Assert.Equal(1.75f, mod(-2.25f, 4f)[0]);
        Assert.Equal(0.5f, smoothstep(1f, 0f, (F)0.5f)[0]);
        Assert.Equal(1, smoothstep(1f, .5f, (F)0.2f)[0]);
    }

    /// <summary>GLSL's hash31, corner by corner: noise3 shares the work, and must still say the same.</summary>
    [Theory]
    [InlineData(0.5f)]
    [InlineData(-31.7f)]
    [InlineData(903.2f)]
    public void The_noise_is_that_of_the_shaders(float around)
    {
        var lanes = Vector256.Create(0f, 1, 2, 3, 4, 5, 6, 7);
        var differences = new List<float>();
        for (var i = 0; i < 400; i++)
        {
            var p = new V3(new F(lanes * 0.31f) + (around + (i * 0.77f)), new F(lanes * 0.13f) - (i * 0.41f), (i * 0.23f) + around);
            var q = p.xy;
            var three = noise3(p);
            var two = noise2(q);
            for (var k = 0; k < 8; k++)
            {
                differences.Add(MathF.Abs(three[k] - Noise3(p.x[k], p.y[k], p.z[k])));
                differences.Add(MathF.Abs(two[k] - Noise2(q.x[k], q.y[k])));
                Assert.InRange(three[k], 0, 1);
                Assert.InRange(two[k], 0, 1);
            }
        }

        // A hash of 0.9999 may round to the other side of 1 and give 0: rare, and the picture is as good with it.
        differences.Sort();
        Assert.True(differences[(int)(differences.Count * 0.98)] < 0.01f, $"{differences[(int)(differences.Count * 0.98)]}");
    }

    private static float Fract(float x) => x - MathF.Floor(x);

    private static float Mix(float a, float b, float s) => a + ((b - a) * s);

    private static float Fade(float f) => f * f * f * ((f * ((f * 6) - 15)) + 10);

    private static float Noise3(float x, float y, float z)
    {
        static float Hash(float x, float y, float z)
        {
            (x, y, z) = (Fract(x * .1031f), Fract(y * .1031f), Fract(z * .1031f));
            var d = (x * (z + 31.32f)) + (y * (y + 31.32f)) + (z * (x + 31.32f));
            return Fract((x + d + (y + d)) * (z + d));
        }

        var (i, j, k) = (MathF.Floor(x), MathF.Floor(y), MathF.Floor(z));
        var (a, b, c) = (Fade(x - i), Fade(y - j), Fade(z - k));
        float Face(float k) => Mix(Mix(Hash(i, j, k), Hash(i + 1, j, k), a), Mix(Hash(i, j + 1, k), Hash(i + 1, j + 1, k), a), b);
        return Mix(Face(k), Face(k + 1), c);
    }

    private static float Noise2(float x, float y)
    {
        static float Hash(float x, float y)
        {
            (x, y) = (Fract(x * .1031f), Fract(y * .1031f));
            var d = (x * (y + 33.33f)) + (y * (x + 33.33f)) + (x * (x + 33.33f));
            return Fract((x + d + (y + d)) * (x + d));
        }

        var (i, j) = (MathF.Floor(x), MathF.Floor(y));
        var (a, b) = (Fade(x - i), Fade(y - j));
        return Mix(Mix(Hash(i, j), Hash(i + 1, j), a), Mix(Hash(i, j + 1), Hash(i + 1, j + 1), a), b);
    }

    // ---- The renderer -----------------------------------------------------------------------------------------------

    /// <summary>A slope from left to right and top to bottom.</summary>
    private sealed class Slope : IPixelDesign, IPixelFrame
    {
        public string Id => "slope";

        public string Name => "Slope";

        public string Group => "Opus";

        public int Order => 0;

        public IReadOnlyList<ArtColour> Colours { get; } = [new("a", "A", "#FFFFFF"), new("b", "B", "#000000")];

        public IPixelFrame Begin(PixelInputs u) => this;

        public V3 Shade(V2 at) => vec3(at.x / 480f, at.y / 480f, 0f);
    }

    [Theory]
    [InlineData(480, 480, 480)]
    [InlineData(480, 480, 240)]
    [InlineData(480, 480, 320)]
    [InlineData(320, 240, 240)]
    [InlineData(333, 251, 200)]
    public void A_smaller_inner_size_gives_the_same_picture(int width, int height, int size)
    {
        using var renderer = new PixelRenderer(width, height, threads: 3);
        var picture = new byte[width * height * 4];
        renderer.Render(new Slope(), new(new PixelPalette(new Slope())), size, picture);
        var unit = 480d / Math.Min(width, height);
        for (var y = 4; y < height - 4; y += 7)
        {
            for (var x = 4; x < width - 4; x += 5)
            {
                var i = ((y * width) + x) * 4;
                Assert.Equal(0, picture[i]);
                Assert.Equal(255, picture[i + 3]);
                Assert.InRange(picture[i + 2] - Math.Clamp((240 + ((x + 0.5 - (width / 2d)) * unit)) / 480 * 255, 0, 255), -2.5, 2.5);
                Assert.InRange(picture[i + 1] - Math.Clamp((240 - ((y + 0.5 - (height / 2d)) * unit)) / 480 * 255, 0, 255), -2.5, 2.5);
            }
        }
    }

    [Fact]
    public void A_picture_turns_clockwise()
    {
        byte[] Pixels(params int[] all) => [.. all.SelectMany(BitConverter.GetBytes)];
        var picture = Pixels(1, 2, 3, 4, 5, 6); // 3 wide, 2 high
        var turned = new byte[24];
        PixelPicture.Turn(picture, 3, 2, 90, turned);
        Assert.Equal(Pixels(4, 1, 5, 2, 6, 3), turned);
        PixelPicture.Turn(picture, 3, 2, 180, turned);
        Assert.Equal(Pixels(6, 5, 4, 3, 2, 1), turned);
        PixelPicture.Turn(picture, 3, 2, 270, turned);
        Assert.Equal(Pixels(3, 6, 2, 5, 1, 4), turned);
    }

    // ---- The budget -------------------------------------------------------------------------------------------------

    /// <summary>Runs so many seconds on a PC that needs <paramref name="cost"/> ms for a frame of 480 × 480; the sizes it went through.</summary>
    private static List<(int Size, int Fps)> Run(PixelGovernor governor, double seconds, Func<int, double> cost)
    {
        var steps = new List<(int, int)> { (governor.Size, governor.FramesPerSecond) };
        for (var (time, i) = (0d, 0); time < seconds; i++)
        {
            var size = governor.Size;
            var since = 1d / governor.FramesPerSecond;
            governor.Measured(cost(i) * size * size / (480 * 480), size, since);
            time += since;
            if (steps[^1] != (governor.Size, governor.FramesPerSecond))
            {
                steps.Add((governor.Size, governor.FramesPerSecond));
            }
        }

        return steps;
    }

    [Theory]
    [InlineData(4, 480, 30)]
    [InlineData(8, 360, 30)]
    [InlineData(10.5, 320, 30)]
    [InlineData(18, 240, 30)]
    [InlineData(28, 240, 20)]
    [InlineData(500, 240, 10)]
    public void It_takes_the_largest_size_the_budget_allows(double cost, int size, int fps)
    {
        var governor = new PixelGovernor();
        Run(governor, 5, _ => cost);
        Assert.Equal((size, fps), (governor.Size, governor.FramesPerSecond));
    }

    [Fact]
    public void It_goes_down_at_once_up_slowly_and_never_flickers()
    {
        var governor = new PixelGovernor();
        Run(governor, 5, _ => 3.8);
        Assert.Equal(480, governor.Size);
        Run(governor, 2, _ => 9); // a game starts
        Assert.Equal(320, governor.Size);
        Assert.Single(Run(governor, 5, _ => 3.8)); // ... and ends: not at once
        Run(governor, 60, _ => 3.8);
        Assert.Equal(480, governor.Size);

        // Single long frames mean nothing; a cost right at an edge doesn't make it go to and fro.
        Assert.Single(Run(governor, 60, i => i % 9 == 0 ? 60 : 3.8));
        var random = new Random(5);
        var steps = Run(governor, 600, _ => 5 + (random.NextDouble() * 1.2) - 0.4);
        Assert.InRange(steps.Count, 1, 6);
    }

    // ---- The readings -----------------------------------------------------------------------------------------------

    [Fact]
    public void Each_choice_grows_with_its_own_reading()
    {
        var model = ArtModel.Example; // CPU 72 °C at 46 %, GPU 74 °C at 97 %
        Assert.Equal(0.97, PixelTarget.Of(model, PixelGrowth.LoadAndTemperature).Load, 2);
        Assert.Equal(44 / 65d, PixelTarget.Of(model, PixelGrowth.LoadAndTemperature).Heat, 2);
        Assert.Equal(0.46, PixelTarget.Of(model, PixelGrowth.CpuLoad).Load, 2);
        Assert.Equal(42 / 65d, PixelTarget.Of(model, PixelGrowth.CpuLoad).Heat, 2);
        Assert.Equal(0.97, PixelTarget.Of(model, PixelGrowth.GpuLoad).Load, 2);
        Assert.Equal(42 / 65d, PixelTarget.Of(model, PixelGrowth.CpuTemperature).Load, 2);
        Assert.Equal(44 / 65d, PixelTarget.Of(model, PixelGrowth.GpuTemperature).Load, 2);
        Assert.Equal(0, PixelTarget.Of(model, PixelGrowth.CpuLoad).Alarm);
        Assert.Equal(0.5, PixelTarget.Of(ArtModel.Warning, PixelGrowth.CpuLoad).Alarm);
        Assert.Equal(1, PixelTarget.Of(ArtModel.Critical, PixelGrowth.CpuLoad).Alarm);
        Assert.False(PixelTarget.Of(ArtModel.NoReadings, PixelGrowth.LoadAndTemperature).HasReadings);
        Assert.False(PixelTarget.Of(null, PixelGrowth.LoadAndTemperature).HasReadings);
        Assert.False(PixelTarget.Of(ArtModel.Bare, PixelGrowth.GpuLoad).HasReadings);
        Assert.True(PixelTarget.Of(ArtModel.Bare, PixelGrowth.LoadAndTemperature).HasReadings); // only a temperature: that
        Assert.Equal(PixelTarget.Of(ArtModel.Example, PixelGrowth.CpuTemperature).Load, PixelTarget.Of(ArtModel.Fahrenheit, PixelGrowth.CpuTemperature).Load, 2);
    }

    [Fact]
    public void It_rises_and_falls_smoothly_and_rests_without_readings()
    {
        var palette = new PixelPalette(new EmberDesign());
        var drive = new PixelDrive();
        double After(double seconds, PixelTarget target)
        {
            var last = drive.Inputs(palette);
            for (var t = 0d; t < seconds; t += 1 / 30d)
            {
                drive.Advance(1 / 30d, target);
                var next = drive.Inputs(palette);
                Assert.InRange(Math.Abs(next.Load - last.Load), 0, 0.05);
                Assert.True(next.Time >= last.Time && next.Flow >= last.Flow);
                last = next;
            }

            return last.Load;
        }

        var full = new PixelTarget(1, 0.8, 0, 0.7);
        Assert.InRange(After(0.5, full), 0.1, 0.7);
        Assert.InRange(After(1, full), 0.9, 1);
        Assert.InRange(After(1.5, full with { Load = 0 }), 0.1, 0.7);
        Assert.InRange(After(2, full with { Load = 0 }), 0, 0.1);
        After(3, full);
        After(12, PixelTarget.None);
        Assert.True(drive.IsAtRest);
        Assert.Equal(0.35f, drive.Brightness, 2);
        var still = drive.Inputs(palette);
        After(5, PixelTarget.None);
        Assert.Equal(still.Time, drive.Inputs(palette).Time, 2);
        After(5, new PixelTarget(double.NaN, double.PositiveInfinity, -3, 7));
        Assert.True(float.IsFinite(drive.Inputs(palette).Load + drive.Inputs(palette).Heat));
    }

    [Fact]
    public void After_an_hour_the_time_starts_anew_without_a_seam()
    {
        var design = new EmberDesign();
        var colours = new ArtPalette(design.Colours);
        using var picture = new PixelPicture(design, 64, 64);
        var target = new PixelTarget(0.6, 0.5, 0, 0.7);
        var now = 0d;
        for (; now < PixelDrive.LongestPhase - PixelDrive.FirstTime - 3; now++)
        {
            picture.Next(target, colours, now); // a second at a time
        }

        var last = picture.Next(target, colours, now).ToArray();
        for (var i = 0; i < 300; i++)
        {
            now += 1 / 30d;
            var next = picture.Next(target, colours, now).ToArray();
            Assert.InRange(Difference(last, next), 0, 6);
            last = next;
        }
    }

    // ---- Every design -----------------------------------------------------------------------------------------------

    private static byte[] Picture(IPixelDesign design, float load, float alarm = 0, double time = 50, double flow = 20, ArtPalette? colours = null)
    {
        using var renderer = new PixelRenderer(Size, Size);
        var picture = new byte[Size * Size * 4];
        renderer.Render(design, new(new PixelPalette(colours ?? new(design.Colours)))
        {
            Time = (float)time, Flow = (float)flow, Load = load, Heat = (load * .8f) + .1f, Alarm = alarm, Pump = .8f,
        }, Size, picture);
        return picture;
    }

    private static double Difference(byte[] a, byte[] b) => a.Zip(b, (x, y) => (double)Math.Abs(x - y)).Average() * 4 / 3;

    /// <summary>The share of the picture that shines.</summary>
    private static double Lit(byte[] picture) => Enumerable.Range(0, picture.Length / 4)
        .Count(i => Math.Max(picture[i * 4], Math.Max(picture[(i * 4) + 1], picture[(i * 4) + 2])) > 50) * 4d / picture.Length;

    [Theory]
    [MemberData(nameof(Ids))]
    public void Every_colour_of_every_pixel_is_a_number(string id)
    {
        var design = Find(id);
        var lanes = Vector256.Create(0f, 1, 2, 3, 4, 5, 6, 7);
        foreach (var load in new[] { 0, .01f, .3f, .5f, .8f, 1 })
        {
            foreach (var alarm in new[] { 0, .25f, .5f, 1 })
            {
                foreach (var (time, flow, heat, pump) in new[] { (0f, 0f, 0f, 0f), (77.3f, 31.9f, .6f, .8f), (1e5f, 1e5f, 1f, 1f) })
                {
                    var frame = design.Begin(new(new PixelPalette(design)) { Time = time, Flow = flow, Load = load, Heat = heat, Alarm = alarm, Pump = pump });
                    for (var y = 0; y <= 480; y += 24)
                    {
                        for (var x = 0; x < 480; x += 32)
                        {
                            var c = frame.Shade(new(new F(lanes * 4) + (float)x, (float)y)); // through the very middle too
                            var sum = c.x + c.y + c.z;
                            for (var k = 0; k < 8; k++)
                            {
                                Assert.True(float.IsFinite(sum[k]), $"{id}: load {load}, alarm {alarm}, time {time}, at {x + (4 * k)}, {y}");
                            }
                        }
                    }
                }
            }
        }
    }

    [Theory]
    [MemberData(nameof(Ids))]
    public void It_grows_with_the_load_and_is_never_empty(string id)
    {
        var design = Find(id);
        var before = 0d;
        var areas = new List<double>();
        foreach (var load in new[] { 0, .15f, .3f, .5f, .65f, .8f, 1 })
        {
            // Two moments: flares come and go.
            var area = (Lit(Picture(design, load)) + Lit(Picture(design, load, time: 63, flow: 27))) / 2;
            areas.Add(area);
            Assert.True(area >= before * 0.97, $"{id}: smaller at load {load}: {string.Join(", ", areas.Select(a => $"{a:0.000}"))}");
            before = area;
            Assert.True(Picture(design, load).Where((_, i) => i % 4 != 3).Distinct().Count() > 30, $"{id}: hardly anything to see at load {load}");
        }

        Assert.True(areas[^1] > (areas[0] * 2) + 0.1, $"{id}: {areas[0]:0.000} to {areas[^1]:0.000}");
        Assert.True(areas[0] > 0.003, $"{id}: empty at rest");
    }

    [Theory]
    [MemberData(nameof(Ids))]
    public void An_alarm_is_unmistakable_and_the_days_leave_no_mark(string id)
    {
        var design = Find(id);
        var normal = Picture(design, .8f);
        Assert.True(Difference(normal, Picture(design, .8f, alarm: 1)) > 6, $"{id}: critical looks like normal");
        Assert.True(Difference(normal, Picture(design, .8f, alarm: .5f)) > 2, $"{id}: a warning looks like normal");

        // A frame later than days: still a moving picture, not a jump, nor frozen.
        var late = Picture(design, .8f, time: 1e5, flow: 1e5);
        var next = Picture(design, .8f, time: 1e5 + (1 / 30d), flow: 1e5 + (1 / 30d));
        var usual = Difference(normal, Picture(design, .8f, time: 50 + (1 / 30d), flow: 20 + (1 / 30d)));
        Assert.InRange(Difference(late, next), 0, (usual * 3) + 3);
        Assert.InRange(Lit(late) / Lit(normal), 0.6, 1.7);
    }

    /// <summary>The pulse of a star changes its rate at once: while it glided, a dozen beats raced by in a second.</summary>
    [Theory]
    [InlineData("opus-star")]
    [InlineData("helium-star")]
    public void The_pulse_doesnt_race_on_the_way_to_critical(string id)
    {
        var design = Find(id);
        foreach (var (from, to) in new[] { (.5f, 1f), (1f, .5f) })
        {
            // One glide late in both cycles, where a gliding rate was off by most.
            var light = Enumerable.Range(0, 36).Select(i =>
                (double)Picture(design, .6f, from + ((to - from) * i / 35), time: 98 + (i / 30d)).Sum(b => (long)b)).ToArray();
            var steps = light.Zip(light.Skip(1), (a, b) => b - a).ToArray();
            var turns = steps.Zip(steps.Skip(1), (a, b) => a * b < 0).Count(t => t);
            Assert.True(turns <= 7, $"{id}: {turns} turns between brighter and darker in 1.2 s");
        }
    }

    [Theory]
    [MemberData(nameof(Ids))]
    public void Its_colours_can_be_changed(string id)
    {
        var design = Find(id);
        Assert.InRange(design.Colours.Count, 2, 4);
        Assert.Equal(design.Colours.Count, design.Colours.Select(c => c.Id).Distinct().Count());
        var own = Picture(design, .7f);
        var brightness = Difference(own, new byte[own.Length]) - (255 / 3d); // without the opacity
        var changed = Difference(own, Picture(design, .7f, colours: ArtPalette.Recoloured(design.Colours)));
        Assert.True(changed > brightness * 0.08, $"{id}: {changed:0.0} of {brightness:0.0}"); // a black liquid only shines here and there

        // Each colour does something, be it only at rest or in the heat.
        float[] loads = [.1f, 1];
        var before = loads.Select(l => Picture(design, l)).ToArray();
        foreach (var slot in design.Colours)
        {
            var one = new ArtPalette(design.Colours, new Dictionary<string, string> { [slot.Id] = ArtPalette.Recoloured(design.Colours)[slot.Id].Hex });
            Assert.True(loads.Select((l, i) => Difference(before[i], Picture(design, l, colours: one))).Max() > 0.05, $"{id}: \"{slot.Name}\" changes nothing");
        }

        Assert.Contains(design.Group, ArtDesigns.Groups);
        Assert.Equal(1, Designs.Count(d => d.Id == id));
        Assert.DoesNotContain(ArtDesigns.All, d => d.Id == id);
    }
}
