using System.Globalization;
using System.Text.RegularExpressions;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Readings;
using SpaceDeck.Core.Screens;
using SpaceDeck.Core.Screens.Art;
using SpaceDeck.Core.Screens.Pixels;

namespace SpaceDeck.Core.Tests;

/// <summary>
/// Every ready-made cooler display, normal, past a limit, with a hot coolant, a lost one and at full load: nobody may take an
/// alarm or a missing reading for a good day, nor full load for an alarm.
/// </summary>
public class DisplayStatesTests
{
    /// <summary>The coolant and the pump are gone: the longest words.</summary>
    private static readonly ArtModel NothingFromTheCooler = With(coolant: null, pump: null);

    public static TheoryData<string> Drawn => [.. ArtDesigns.All.Select(d => d.Id)];

    public static TheoryData<string> Growing => [.. PixelDesigns.All.Select(d => d.Id)];

    [Fact]
    public void ThereAreFortyFour() => Assert.Equal(44, ArtDesigns.All.Count + PixelDesigns.All.Count);

    [Theory]
    [MemberData(nameof(Drawn))]
    public void ADrawnDisplay_SaysItInWords_LargeEnough(string id)
    {
        var design = ArtDesigns.All.First(d => d.Id == id);
        SvgArtCanvas Draw(ArtModel m) => SvgArtCanvas.DrawOn(new SvgArtCanvas(), design, m);
        string[] calm = [.. Draw(ArtModel.Example).Texts.Select(t => t.Text), .. Draw(ArtModel.FullLoad).Texts.Select(t => t.Text)];
        Assert.DoesNotContain(calm, t => t.Contains("critical", StringComparison.OrdinalIgnoreCase) || t.Contains("warns", StringComparison.OrdinalIgnoreCase)
            || t.Contains("warning", StringComparison.OrdinalIgnoreCase) || t.Contains("reading", StringComparison.OrdinalIgnoreCase));

        foreach (var (model, words, least) in new[]
        {
            (ArtModel.Warning, "warns at 85 °C", 17.9), (ArtModel.Critical, "from 88 °C", 17.9), (With(coolant: 52, unit: TemperatureUnit.Fahrenheit), "coolant from 122 °F", 17.9), (ArtModel.HotCoolant, "coolant from 50 °C", 17.9),
            (ArtModel.LostCoolant, "No coolant reading", 17.9), (NothingFromTheCooler, "No coolant or pump reading", 15),
        })
        {
            var texts = Draw(model).Texts;
            var joined = string.Join(' ', texts.Select(t => t.Text)).Replace("  ", " ", StringComparison.Ordinal);
            var alert = model.Alert!.Text; // on one line or two
            var shorter = words.Replace("from ", "limit ", StringComparison.Ordinal); // without "Critical: "
            if (!joined.Contains(words, StringComparison.OrdinalIgnoreCase))
            {
                Assert.Contains(shorter, joined, StringComparison.OrdinalIgnoreCase);
                alert = shorter;
            }

            foreach (var text in texts.Where(t => t.Text.Length > 4 && (alert.Contains(t.Text.Trim(), StringComparison.OrdinalIgnoreCase) || t.Text.Contains(words, StringComparison.OrdinalIgnoreCase) || t.Text.Contains(shorter, StringComparison.OrdinalIgnoreCase))))
            {
                Assert.True(text.Size >= least, $"\"{text.Text}\" is only {text.Size:0.0} high");
                Assert.True(text.Box is { X: >= -0.5, Y: >= -0.5, Right: <= 480.5, Bottom: <= 480.5 }, $"\"{text.Text}\" goes over the edge: {text.Box}");
            }
        }
    }

    [Theory]
    [MemberData(nameof(Growing))]
    public void AGrowingDisplay_CarriesASign(string id)
    {
        const int size = 160;
        var design = PixelDesigns.Find(id)!;
        using var picture = new PixelPicture(design, size, size);
        var colours = new ArtPalette(design.Colours);
        byte[] Still(PixelTarget target) => [.. picture.Still(target, colours, size)];
        PixelTarget Of(ArtModel m) => PixelTarget.Of(m, PixelGrowth.LoadAndTemperature);

        Assert.All([ArtModel.Example, ArtModel.FullLoad], m => Assert.Equal(PumpDisplayState.Normal, Of(m).Mark));
        var signs = new List<byte[]>();
        foreach (var model in new[] { ArtModel.Warning, ArtModel.HotCoolant, ArtModel.LostCoolant, NothingFromTheCooler, ArtModel.NoReadings })
        {
            var (with, without) = (Still(Of(model)), Still(Of(model) with { Mark = PumpDisplayState.Normal }));
            var changed = Enumerable.Range(0, size * size).Count(i => Math.Abs(with[i * 4] - without[i * 4]) + Math.Abs(with[(i * 4) + 1] - without[(i * 4) + 1]) + Math.Abs(with[(i * 4) + 2] - without[(i * 4) + 2]) > 40);
            Assert.InRange(changed / (double)(size * size), 0.008, 0.04); // to be seen, and not in the way
            signs.Add(with);
        }

        Assert.NotEqual(signs[0], signs[1]);
        Assert.NotEqual(Still(Of(ArtModel.Example)), signs[2]); // only the sign tells them apart
    }

    /// <summary>What it grows with is missing, so it rests, with a sign on it when the coolant is lost. A passed limit wakes it.</summary>
    [Fact]
    public void ARestingDisplay_StillShowsAnAlarm()
    {
        var design = PixelDesigns.All[0];
        using var picture = new PixelPicture(design, 64, 64);
        var colours = new ArtPalette(design.Colours);
        var example = ArtModel.Example;
        var noCoolant = example with { GpuLoad = null, Readings = example.Readings with { Alert = new PumpDisplayAlert("No coolant reading", PumpDisplayState.NoReading) } };
        var (calm, lost) = (PixelTarget.Of(example with { GpuLoad = null }, PixelGrowth.GpuLoad), PixelTarget.Of(noCoolant, PixelGrowth.GpuLoad));
        var hot = PixelTarget.Of(ArtModel.HotCoolant with { GpuLoad = null }, PixelGrowth.GpuLoad);
        Assert.Equal((false, PumpDisplayState.Normal), (calm.HasReadings, calm.Mark));
        Assert.Equal((false, PumpDisplayState.NoReading), (lost.HasReadings, lost.Mark));
        Assert.Equal((true, 1d, PumpDisplayState.Critical), (hot.HasReadings, hot.Alarm, hot.Mark)); // a passed limit wakes the picture itself
        var before = picture.Still(calm, colours).ToArray();
        Assert.True(picture.IsAtRest);
        Assert.NotEqual(before, picture.Next(lost, colours, 1));
        Assert.Equal((true, PumpDisplayState.NoReading), (picture.IsAtRest, picture.Mark)); // rests with its sign, until another is wanted
        picture.Next(calm, colours, 2);
        Assert.Equal((true, PumpDisplayState.Normal), (picture.IsAtRest, picture.Mark));
    }

    /// <summary>The processor's reading is gone, so the model has other words; the lost coolant still gets its sign.</summary>
    [Fact]
    public void ALostCoolant_HasItsSign_AlsoWithoutAProcessorReading()
    {
        ArtModel Without(double? coolant, double? pump, double? gpu = 74) => With(coolant, pump, cpu: null, gpu: gpu);
        PumpDisplayState Mark(ArtModel m) => PixelTarget.Of(m, PixelGrowth.LoadAndTemperature).Mark;
        Assert.Null(Without(null, 2910).Alert);
        Assert.Equal(PumpDisplayState.NoReading, Mark(Without(null, 2910)));
        Assert.Equal(PumpDisplayState.NoReading, Mark(Without(30, null)));
        Assert.Equal(PumpDisplayState.Normal, Mark(Without(30, 2910)));
        Assert.Equal(PumpDisplayState.Normal, Mark(Without(null, null, gpu: null))); // never had one
        Assert.Equal((false, PumpDisplayState.NoReading), (PixelTarget.Of(ArtModel.NoReadings, PixelGrowth.LoadAndTemperature).HasReadings, Mark(ArtModel.NoReadings))); // not an idle PC
    }

    /// <summary>A graphics card that sleeps has no reading either: the words are still about the coolant.</summary>
    [Fact]
    public void ALostCoolant_IsNotTakenForASleepingGraphicsCard()
    {
        var model = With(coolant: null, gpu: null);
        Assert.Equal("No coolant reading", model.Alert!.Text);
        string[] Of(string id, ArtModel m) => [.. SvgArtCanvas.DrawOn(new SvgArtCanvas(), ArtDesigns.All.First(d => d.Id == id), m).Texts.Select(t => t.Text)];
        Assert.Contains("COOLANT", Of("astra-return-loop", model), StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("GPU", Of("astra-double-bend", model));
        foreach (var design in ArtDesigns.All)
        {
            Assert.Contains("coolant", string.Join(' ', Of(design.Id, model)), StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>Its wing with the hot coolant stays clear of the words in the middle, in °F too.</summary>
    [Theory]
    [InlineData(TemperatureUnit.Celsius)]
    [InlineData(TemperatureUnit.Fahrenheit)]
    public void TheDiagonalsCoolant_StaysClearOfThePill(TemperatureUnit unit)
    {
        // Along the sash, from the middle: the pill ends at 130, and the mark takes 25 before the text.
        var wing = SvgArtCanvas.DrawOn(new SvgArtCanvas(), ArtDesigns.All.First(d => d.Id == "helium-diagonal"), With(coolant: 52, unit: unit)).Texts.First(t => t.Text.StartsWith("COOLANT", StringComparison.Ordinal));
        var along = ((wing.Box.X - 240) + (240 - wing.Box.Bottom)) / Math.Sqrt(2);
        Assert.True(along > 155, $"{along:0}: {wing}");
    }

    /// <summary>
    /// The coolant's bar ends at 60 °C, further up only for a limit close to that, and its last zone goes on to the end. The
    /// bar is 448 wide from 16 to 464.
    /// </summary>
    [Theory]
    [InlineData(45d, 50d, "60", 352d, 389.33)]
    [InlineData(45d, 55d, "60", 352d, 426.67)]
    [InlineData(50d, 60d, "70", 336d, 400d)]
    [InlineData(50d, 80d, "90", 264.89, 414.22)]
    [InlineData(90d, 97d, "100", 419.2, 450.56)]
    [InlineData(45d, null, "60", 352d, null)]
    [InlineData(null, 65d, "70", null, 432d)]
    [InlineData(null, null, "60", null, null)]
    [InlineData(45d, 105d, "110", 199.27, 443.64)] // the scale of every other place, which already ends above the limit
    public void TheRingsCoolant_EndsSoonAfterItsLimits(double? warning, double? critical, string end, double? amber, double? red)
    {
        var (zones, _, unit) = CoolantBar(With(coolant: 30, warning: warning, critical: critical));
        Assert.Equal($"/ {end} °C", unit);
        var expected = new List<(double, double)>();
        if (amber is { } a)
        {
            expected.Add((a, red ?? 464));
        }

        if (red is { } r)
        {
            expected.Add((r, 464));
        }

        Assert.Equal(expected.Count, zones.Count);
        Assert.All(expected.Zip(zones), z => Assert.True(Math.Abs(z.First.Item1 - z.Second.From) < 0.1 && Math.Abs(z.First.Item2 - z.Second.To) < 0.1, $"{z}"));
    }

    [Theory]
    [InlineData(30, TemperatureUnit.Celsius, 224, "30", "/ 60 °C")]
    [InlineData(60, TemperatureUnit.Celsius, 448, "60", "/ 60 °C")]
    [InlineData(72, TemperatureUnit.Celsius, 448, "72", "/ 60 °C")] // full, and the number goes on
    [InlineData(30, TemperatureUnit.Fahrenheit, 224, "86", "/ 140 °F")]
    [InlineData(72, TemperatureUnit.Fahrenheit, 448, "162", "/ 140 °F")]
    public void TheRingsCoolant_FillsUpToSixty(double coolant, TemperatureUnit unit, double length, string number, string end)
    {
        var model = With(coolant: coolant, unit: unit);
        var bar = CoolantBar(model);
        Assert.Equal((length, end), (Math.Round(bar.Filled, 1), bar.End));
        Assert.Contains(number, Ring(model).Texts.Select(t => t.Text));
    }

    /// <summary>The ring and the graphics card keep their 100, and so does the coolant on the other display of SpaceDeck's own.</summary>
    [Fact]
    public void OnlyTheRingsCoolant_HasAShorterScale()
    {
        var model = With(coolant: 30);
        Assert.Equal(["100", "/ 100 °C", "/ 60 °C"], Ring(model).Texts.Select(t => t.Text).Where(t => t is "100" or "/ 100 °C" or "/ 60 °C"));
        var grey = SvgArtCanvas.DrawOn(new SvgArtCanvas(), ArtDesigns.All.First(d => d.Id == "grey-ring"), model).Texts.Select(t => t.Text).ToList();
        Assert.Equal(3, grey.Count(t => t == "100"));
        Assert.DoesNotContain("60", grey);
    }

    /// <summary>Without a processor's or graphics card's sensor the coolant is the ring itself: red from 50 of 60, not from 50 of 100.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheCoolantAsTheRing_EndsAtSixtyToo(bool hasPump)
    {
        PumpDisplayReading Of(string name, SensorKind kind, double value, AlertRule? rule) => new(new ReadingFacts(name, kind, HardwareKind.Cooler, name) { Rule = rule, Maximum = kind == SensorKind.Fan ? 3620 : null }, value, value);
        var ring = Ring(ArtModel.Example with
        {
            Readings = PumpDisplayModel.Of(null, null, Of("Coolant", SensorKind.Temperature, 30, new() { WarningAbove = 45, CriticalAbove = 50 }),
                hasPump ? Of("Pump", SensorKind.Fan, 2910, null) : null, culture: CultureInfo.GetCultureInfo("en-US"))!,
        });
        var texts = ring.Texts.Select(t => t.Text).ToList();
        Assert.Contains("30", texts);
        Assert.Contains("60", texts);
        Assert.DoesNotContain("100", texts);

        // The thin line of a zone, 157 from the middle (240, 177); the ring goes from 165° over 210°.
        var starts = Regex.Matches(ring.ToSvg(), @"d=""M([0-9.]+)[ ,]([0-9.]+)C").Select(m => (X: double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), Y: double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture)))
            .Where(p => Math.Abs(Math.Sqrt(((p.X - 240) * (p.X - 240)) + ((p.Y - 177) * (p.Y - 177))) - 157) < 0.1).ToList();
        Assert.Equal(2, starts.Count);
        foreach (var (share, start) in new[] { 45 / 60d, 50 / 60d }.Zip(starts))
        {
            var angle = (165 + (210 * share)) * Math.PI / 180;
            Assert.Equal(240 + (157 * Math.Cos(angle)), start.X, 0.1);
            Assert.Equal(177 + (157 * Math.Sin(angle)), start.Y, 0.1);
        }
    }

    private static SvgArtCanvas Ring(ArtModel m) => SvgArtCanvas.DrawOn(new SvgArtCanvas(), ArtDesigns.All.First(d => d.Id == "colour-ring"), m);

    /// <summary>What stands in the coolant's bar, the second of three: its top is at 385, a zone's edge is 5 high and the bar 14.</summary>
    private static (List<(double From, double To)> Zones, double Filled, string End) CoolantBar(ArtModel m)
    {
        var canvas = Ring(m);
        List<(double From, double To)> Pieces(int bottom) => [.. Regex.Matches(canvas.ToSvg(), $"d=\"M([0-9.]+) 385L([0-9.]+) 385L[0-9.]+ {bottom}L")
            .Select(p => (double.Parse(p.Groups[1].Value, CultureInfo.InvariantCulture), double.Parse(p.Groups[2].Value, CultureInfo.InvariantCulture)))];
        var filled = Pieces(399).Where(p => p.From == 16).ElementAt(1); // the first is the empty bar
        return ([.. Pieces(390).Where(p => p.To - p.From > 3.01)], filled.To - filled.From, canvas.Texts.Where(t => t.Text.StartsWith("/ ", StringComparison.Ordinal)).ElementAt(1).Text);
    }

    [Fact]
    public void TheLab_SaysInRange_OnlyWhenItIsKnown()
    {
        Assert.Contains("IN RANGE", Lab(ArtModel.Example));
        Assert.Contains("IN RANGE", Lab(ArtModel.FullLoad));

        // 60 °C and nobody ever set a limit.
        var unlimited = Lab(With(coolant: 60, warning: null, critical: null));
        Assert.DoesNotContain("IN RANGE", unlimited);
        Assert.Contains("NO LIMIT", unlimited);

        Assert.All([ArtModel.LostCoolant, ArtModel.HotCoolant, ArtModel.Warning, ArtModel.NoReadings, With(coolant: 30, pump: null)], m =>
        {
            Assert.DoesNotContain("IN RANGE", Lab(m));
            Assert.DoesNotContain("NO LIMIT", Lab(m));
        });
    }

    /// <summary>All of the line is above the limit: the chart still reaches down to it.</summary>
    [Fact]
    public void TheLabsLimit_StandsAtItsOwnPlace()
    {
        var texts = SvgArtCanvas.DrawOn(new SvgArtCanvas(), ArtDesigns.All.First(d => d.Id == "helium-lab"), With(coolant: 30, cpuWarning: 40)).Texts;
        Assert.True(texts.Single(t => t.Text == "40°").Box.Bottom < 372); // 379 is the bottom line, where a clamped limit stood
    }

    /// <summary>Without readings nothing is normal, and nothing is now.</summary>
    [Fact]
    public void TheLab_SaysNeitherNormalNorNow_WithoutReadings()
    {
        Assert.Contains("NOW", Lab(ArtModel.Example));
        Assert.Contains(Lab(ArtModel.Example), t => t.Contains("NORMAL BELOW", StringComparison.Ordinal));
        Assert.DoesNotContain(Lab(ArtModel.NoReadings), t => t == "NOW" || t.Contains("NORMAL BELOW", StringComparison.Ordinal));
    }

    /// <summary>Red is the colour of a critical limit: a healthy graphics card has another one.</summary>
    [Theory]
    [InlineData("helium-lab")]
    [InlineData("opus-two-tone")]
    public void AHealthyGraphicsCard_IsNotRed(string id)
    {
        var own = Oklch.Of(ArtDesigns.All.First(d => d.Id == id).Colours.First(c => c.Id == "gpu").Default);
        var red = Oklch.Of(ArtPalette.Critical(Rgba.Black));
        var turn = Math.Abs(own.H - red.H) % 360;
        Assert.True(Math.Min(turn, 360 - turn) > 45, $"{own.H:0} and {red.H:0}");
    }

    private static string[] Lab(ArtModel m) => [.. SvgArtCanvas.DrawOn(new SvgArtCanvas(), ArtDesigns.All.First(d => d.Id == "helium-lab"), m).Texts.Select(t => t.Text)];

    private static ArtModel With(double? coolant, double? pump = 2910, double? warning = 45, double? critical = 50, double cpuWarning = 85,
        double? cpu = 72, double? gpu = 74, TemperatureUnit unit = TemperatureUnit.Celsius)
    {
        PumpDisplayReading Of(string name, SensorKind kind, HardwareKind part, double? value, AlertRule? rule) =>
            new(new ReadingFacts(name, kind, part, name) { Rule = rule, Maximum = kind == SensorKind.Fan ? 3620 : null }, value, value);
        return ArtModel.Example with
        {
            Readings = PumpDisplayModel.Of(
                Of("CPU Package", SensorKind.Temperature, HardwareKind.Cpu, cpu, new() { WarningAbove = cpuWarning, CriticalAbove = 95 }),
                Of("GPU Core", SensorKind.Temperature, HardwareKind.Gpu, gpu, new() { WarningAbove = 80, CriticalAbove = 88 }),
                Of("Coolant", SensorKind.Temperature, HardwareKind.Cooler, coolant, warning is null && critical is null ? null : new() { WarningAbove = warning, CriticalAbove = critical }),
                Of("Pump", SensorKind.Fan, HardwareKind.Cooler, pump, null), unit: unit, culture: CultureInfo.GetCultureInfo("en-US"))!,
        };
    }
}
