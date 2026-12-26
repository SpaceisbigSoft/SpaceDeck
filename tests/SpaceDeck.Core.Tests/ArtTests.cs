using System.Globalization;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Screens;
using SpaceDeck.Core.Screens.Art;
using SpaceDeck.Core.Screens.Art.Designs;

namespace SpaceDeck.Core.Tests;

/// <summary>The drawn cooler displays (Screens/Art): every one in every state, and the parts they are made of.</summary>
public class ArtTests
{
    private static readonly IArtDesign[] Designs = [new PumpPreview.SampleDesign(), .. ArtDesigns.All];

    public static TheoryData<string> Ids => [.. Designs.Select(d => d.Id)];

    [Theory]
    [MemberData(nameof(Ids))]
    public void EveryDesign_DrawsEveryState_InsideTheScreen(string id)
    {
        var design = Designs.First(d => d.Id == id);
        foreach (var palette in new[] { new ArtPalette(design.Colours), ArtPalette.Recoloured(design.Colours) })
        {
            var pictures = new HashSet<string>(); // °F only shows on a design with a temperature
            foreach (var (state, model) in ArtModel.Examples)
            {
                var canvas = SvgArtCanvas.DrawOn(new SvgArtCanvas(), design, model, palette);
                var svg = canvas.ToSvg();
                Assert.DoesNotContain("NaN", svg, StringComparison.Ordinal);
                Assert.True(pictures.Add(svg) || state == "fahrenheit" || (design.IsWordless && state == "bare"), $"{state} looks like another state.");
                Assert.Equal(design.IsWordless, canvas.Texts.Count == 0);
                Assert.All(canvas.Texts, t => Assert.True(t.Box is { X: >= -0.5, Y: >= -0.5, Right: <= 480.5, Bottom: <= 480.5 }, $"{state}: \"{t.Text}\" goes over the edge: {t.Box}"));
            }
        }
    }

    /// <summary>What is alarming stays readable: the words of the alert and the notice are on the screen.</summary>
    [Theory]
    [MemberData(nameof(Ids))]
    public void EveryDesign_SaysWhatIsWrong(string id)
    {
        var design = Designs.First(d => d.Id == id);
        if (design.IsWordless)
        {
            return;
        }

        foreach (var model in new[] { ArtModel.Warning, ArtModel.Critical, ArtModel.NoReadings, ArtModel.HotCoolant, ArtModel.LostCoolant })
        {
            // Where there is little room the red and the octagon alone say "critical", and then "limit" stands for "from".
            var words = model.Alert?.Text ?? model.Notice;
            var shorter = words.Replace("Critical: ", "", StringComparison.Ordinal).Replace("from ", "limit ", StringComparison.Ordinal);
            var texts = SvgArtCanvas.DrawOn(new SvgArtCanvas(), design, model).Texts;
            var all = string.Join(' ', texts.Select(t => t.Text)).Replace("  ", " ", StringComparison.Ordinal);
            Assert.True(all.Contains(words, StringComparison.OrdinalIgnoreCase) || all.Contains(shorter, StringComparison.OrdinalIgnoreCase), $"\"{words}\" isn't in \"{all}\"");
        }
    }

    /// <summary>Wide times and limits: no line is left with a word alone while the other one shrinks, and a number keeps its unit.</summary>
    [Theory]
    [MemberData(nameof(Ids))]
    public void EveryDesign_BreaksWideWordsEvenly(string id)
    {
        var design = Designs.First(d => d.Id == id);
        if (design.IsWordless)
        {
            return;
        }

        foreach (var time in new[] { "12:05 AM", "10:58 PM", "23:58", "Dec 17, 10:58 PM" })
        {
            var stopped = ArtModel.NoReadings.Readings with { Notice = $"No readings since {time}" };
            Check(ArtModel.NoReadings with { Readings = stopped }, stopped.Notice, time);
            Check(ArtModel.NoReadings with { Readings = stopped with { Others = [] } }, stopped.Notice, time);
        }

        foreach (var (cpu, gpu, limit) in new[] { (88, 74, "185 °F"), (96, 74, "201.2 °F"), (72, 84, "177.8 °F"), (72, 91, "190.4 °F") })
        {
            PumpDisplayReading Of(string key, Model.HardwareKind part, double warning, double critical, double value) => new(
                new(key, Model.SensorKind.Temperature, part, key) { Rule = new Alerts.AlertRule { WarningAbove = warning, CriticalAbove = critical } }, value, value);
            var readings = PumpDisplayModel.Of(Of("cpu", Model.HardwareKind.Cpu, 85, 94, cpu), Of("gpu", Model.HardwareKind.Gpu, 81, 88, gpu), null, null,
                unit: TemperatureUnit.Fahrenheit, culture: CultureInfo.InvariantCulture)!;
            Check(ArtModel.Example with { Readings = readings }, readings.Alert!.Text, limit);
        }

        void Check(ArtModel model, string words, string whole)
        {
            var texts = SvgArtCanvas.DrawOn(new SvgArtCanvas(), design, model).Texts;
            Assert.Contains(texts, t => t.Text.Contains(whole, StringComparison.OrdinalIgnoreCase));
            foreach (var (first, second) in texts.Zip(texts.Skip(1)).Where(t => $"{t.First.Text} {t.Second.Text}".Equals(words, StringComparison.OrdinalIgnoreCase)))
            {
                Assert.True(Math.Min(first.Size, second.Size) > 0.75 * Math.Max(first.Size, second.Size), $"\"{first.Text}\" / \"{second.Text}\": {first.Size:0.0} and {second.Size:0.0}");
            }
        }
    }

    /// <summary>The pulse of a number past a limit never takes it towards the ground.</summary>
    [Theory]
    [InlineData("#0B0A26")] // Silk
    [InlineData("#140705")] // Embers
    [InlineData("#FFFFFF")]
    public void APulsingNumber_StaysReadable(string background)
    {
        Rgba ground = background;
        foreach (var state in new[] { PumpDisplayState.Warning, PumpDisplayState.Critical })
        {
            var still = ArtPalette.ForState(state, Rgba.White, ground);
            Assert.True(ground.Luminance > 0.5 || still.ContrastTo(ground) >= 4.5);
            for (var t = 0d; t < 2; t += 0.05)
            {
                var now = new ArtMotion(Seconds: t).Beat(state, still, ground);
                Assert.Equal(1, now.A);
                Assert.True(now.ContrastTo(ground) >= still.ContrastTo(ground) - 0.001, $"{state} at {t:0.00} s: {now.ContrastTo(ground):0.0}");
            }
        }
    }

    /// <summary>With a 12-hour clock morning and evening must not look the same.</summary>
    [Theory]
    [InlineData("opus-embers")]
    [InlineData("opus-halo")]
    [InlineData("opus-ridges")]
    [InlineData("opus-seventies")]
    public void TheClock_HasItsHalfOfTheDay(string id)
    {
        var design = Designs.First(d => d.Id == id);
        IEnumerable<string> Texts(ArtModel m) => SvgArtCanvas.DrawOn(new SvgArtCanvas(), design, m).Texts.Select(t => t.Text);
        foreach (var model in new[] { ArtModel.Example, ArtModel.Fahrenheit, ArtModel.Bare })
        {
            Assert.Contains("8:41 PM", Texts(model));
            Assert.Contains("20:41", Texts(model with { Time = "20:41", AmPm = "" }));
        }
    }

    [Fact]
    public void TheLabsChart_SaysWhoseLimitItShows()
    {
        var design = Designs.First(d => d.Id == "helium-lab");
        IEnumerable<string> Texts(ArtModel m) => SvgArtCanvas.DrawOn(new SvgArtCanvas(), design, m).Texts.Select(t => t.Text);
        Assert.Contains("GPU NORMAL BELOW 80°C", Texts(ArtModel.Warning)); // the processor's is 85
        Assert.Contains("NORMAL BELOW 85°C", Texts(ArtModel.Bare));
    }

    /// <summary>It is read from a chair: not shrunk to a corner that is too small for it.</summary>
    [Theory]
    [InlineData("astra-return-loop")]
    [InlineData("opus-slipstream")]
    public void NoReadings_IsWrittenLarge(string id)
    {
        var texts = SvgArtCanvas.DrawOn(new SvgArtCanvas(), Designs.First(d => d.Id == id), ArtModel.NoReadings).Texts;
        Assert.All(["No readings", "since 7:30 PM"], line => Assert.True(texts.Single(t => t.Text == line).Size >= 24));
    }

    /// <summary>Without readings each name on the bottom line still stands beside its own dash.</summary>
    [Fact]
    public void TheRidges_KeepTheNamesBesideTheirDashes()
    {
        var texts = SvgArtCanvas.DrawOn(new SvgArtCanvas(), Designs.First(d => d.Id == "opus-ridges"), ArtModel.NoReadings).Texts;
        foreach (var name in new[] { "GPU", "Coolant" })
        {
            var box = texts.Single(t => t.Text == name).Box;
            var gap = texts.Where(t => t.Text == "—" && t.Box.X > box.Right).Min(t => t.Box.X) - box.Right;
            Assert.True(gap is > 4 and < 16, $"{name}: {gap}");
        }
    }

    [Theory]
    [MemberData(nameof(Ids))]
    public void EveryColour_FollowsTheUser(string id)
    {
        var design = Designs.First(d => d.Id == id);
        Assert.InRange(design.Colours.Count, 2, 5);
        Assert.Equal(design.Colours.Count, design.Colours.Select(c => c.Id).Distinct().Count());
        Assert.All(design.Colours, c => Assert.False(string.IsNullOrWhiteSpace(c.Name)));

        var svg = SvgArtCanvas.Draw(design, ArtModel.Example, ArtPalette.Recoloured(design.Colours));

        // A see-through white shine or black shadow belongs to no slot, also when the numbers are white.
        Assert.All(design.Colours, c => Assert.DoesNotMatch(
            c.Default.Hex + (c.Default.Hex is "#FFFFFF" or "#000000" ? "\"(?! (fill|stroke|stop)-opacity=\"0)" : ""), svg));
    }

    /// <summary>SpaceDeck's own two: nothing touches, nothing leaves the margin, nothing gets too small to read.</summary>
    [Theory]
    [InlineData("colour-ring")]
    [InlineData("grey-ring")]
    public void OnARing_EveryText_HasItsOwnPlace(string id)
    {
        var design = Designs.First(d => d.Id == id);
        var pictures = new HashSet<string>();
        foreach (var (state, model) in RingStates())
        {
            var canvas = SvgArtCanvas.DrawOn(new SvgArtCanvas(), design, ArtModel.Of(model));
            Assert.True(pictures.Add(canvas.ToSvg()), $"{state} looks like another state.");
            var texts = canvas.Texts.Select(t => t.Text != "—" ? t // a dash is only a line, a third of the way up
                : t with { Box = new(t.Box.X, t.Box.Bottom - (t.Size * 0.4), t.Box.Width, t.Size * 0.2) }).ToList();
            Assert.NotEmpty(texts);
            Assert.All(canvas.Texts, t => Assert.True(t.Box.Height > 15.5, $"{state}: \"{t.Text}\" has capitals only {t.Box.Height:0.0} high."));
            foreach (var (text, box, _) in texts)
            {
                var where = $"{state}: \"{text}\"";
                Assert.True(box is { X: > 15.5, Right: < 464.5, Y: > 15.5, Bottom: < 464.5 }, $"{where} is outside the margin: {box}.");
            }

            for (var i = 0; i < texts.Count; i++)
            {
                foreach (var other in texts.Skip(i + 1).Where(_ => texts[i].Text != "Peak ")) // its number belongs to it
                {
                    var (a, b) = (texts[i].Box, other.Box);
                    var isClear = a.Right + 9.5 < b.X || b.Right + 9.5 < a.X || a.Bottom + 4.5 < b.Y || b.Bottom + 4.5 < a.Y;
                    Assert.True(isClear, $"{state}: \"{texts[i].Text}\" {a} touches \"{other.Text}\" {b}.");
                }
            }
        }
    }

    [Fact]
    public void TheDesigns_HaveTheirOwnIds_AndAKnownGroup()
    {
        Assert.Equal(ArtDesigns.All.Count, ArtDesigns.All.Select(d => d.Id).Distinct().Count());
        Assert.Equal(ArtDesigns.All.Count, ArtDesigns.All.Select(d => d.Name).Distinct().Count());
        Assert.All(ArtDesigns.All, d => Assert.Contains(d.Group, ArtDesigns.Groups));
        Assert.All(ArtDesigns.All, d => Assert.Matches("^[a-z0-9]+(-[a-z0-9]+)+$", d.Id));
        Assert.Equal(["colour-ring", "grey-ring"], ArtDesigns.All.Take(2).Select(d => d.Id)); // stored since 0.3; the first is the default
    }

    [Fact]
    public void AnSvgPath_IsReadWithAllItsCommands()
    {
        var path = ArtPath.Parse("M10,10h10v10l-5-5.5.5.5H10zm2 2q4 0 4 4t4 4c1 1 2 2 3 3s2 2 3 3a5 5 0 01 5 5");
        Assert.Equal(new ArtPoint(31, 31), new ArtPoint(Math.Round(path.Now.X, 6), Math.Round(path.Now.Y, 6)));
        Assert.Equal(2, path.Segments.Count(s => s.Verb == ArtVerb.Move));

        var circle = ArtPath.Circle(100, 100, 50);
        Assert.Equal(2 * Math.PI * 50, circle.Length, 0);
        Assert.Equal((50, 100), (Math.Round(circle.Bounds.X), Math.Round(circle.Bounds.Width)));

        var arc = ArtPath.Parse("M50 100A50 50 0 0 1 150 100"); // over the top
        Assert.Equal(50, arc.Bounds.Y, 1);
        var (top, angle) = arc.At(arc.Length / 2);
        Assert.Equal((100, 50, 0), (Math.Round(top.X), Math.Round(top.Y), Math.Abs(Math.Round(angle / 10))));
        Assert.Equal(arc.Length / 4, arc.Part(0.25, 0.5).Length, 1);
        Assert.Empty(arc.Part(0, 0).Segments);
    }

    [Fact]
    public void AText_ShrinksToItsRoom_AndDigitsCanBeEqual()
    {
        var style = new ArtText(ArtFont.InterBold, 100, Rgba.White);
        Assert.NotEqual(ArtFonts.Measure("11", style), ArtFonts.Measure("88", style));
        var equal = style with { EqualDigits = true };
        Assert.Equal(ArtFonts.Measure("11", equal), ArtFonts.Measure("88", equal), 6);
        Assert.Equal(80, ArtFonts.Measure("2,910 RPM", style with { MaxWidth = 80 }), 6);
        Assert.Equal(ArtFonts.Measure("8:41 PM", style), ArtFonts.Measure("8:41\u202FPM", style), 6);
        Assert.All(Enum.GetValues<ArtFont>(), f => Assert.True(ArtFonts.CanShow(f, "0123456789 °C % · – — … × Größe é"), f.ToString()));
        Assert.True(ArtFonts.CanShow(ArtFont.InterBold, "← → ↑ ↓ ↗ ↘") && ArtFonts.CanShow(ArtFont.Mono, "← → ↑ ↓ ↗ ↘")); // Fira Sans has none

        var canvas = new SvgArtCanvas();
        canvas.Runs(400, 100, ArtAnchor.End, 200, new("72", style), new("°C", style with { Size = 40 }, Dx: 5, Dy: -30));
        Assert.Equal(400, canvas.Texts[^1].Box.Right, 1);
        Assert.Equal(70, canvas.Texts[^1].Box.Bottom, 1);
    }

    [Fact]
    public void AFade_IsWellFormed_AndRefersToItsGradient()
    {
        var canvas = new SvgArtCanvas();
        using (canvas.Fade(ArtPaint.Linear(0, 0, 480, 0, new(0, Rgba.White), new(1, Rgba.White.Alpha(0)))))
        using (canvas.Clip(ArtPath.Circle(240, 240, 200)))
        {
            canvas.Rect(0, 0, 480, 480, ArtPaint.LinearInBox(0, 0, 0, 1, new(0, "#FF0000"), new(1, "#00FF00")));
            canvas.TextOnPath("a<b", ArtPath.Arc(240, 240, 100, 180, 360), new(ArtFont.Mono, 20, ArtPaint.LinearInBox(0, 0, 0, 1, new(0, "#FF0000"), new(1, "#00FF00"))));
        }

        var svg = System.Xml.Linq.XElement.Parse(canvas.ToSvg());
        var ids = svg.Descendants().Select(e => e.Attribute("id")?.Value).OfType<string>().ToList();
        Assert.Equal(ids.Count, ids.Distinct().Count());
        var used = System.Text.RegularExpressions.Regex.Matches(svg.ToString(), @"url\(#(\w+)\)").Select(m => m.Groups[1].Value).ToList();
        Assert.All(used, u => Assert.Contains(u, ids));
        var mask = svg.Descendants().Single(e => e.Name.LocalName == "mask");
        Assert.StartsWith("url(#", mask.Elements().Single().Attribute("fill")!.Value);
    }

    [Fact]
    public void AColour_FollowsItsSlot()
    {
        ArtColour[] slots = [new("background", "Background", "#0B1220"), new("cpu", "CPU", "#22D3EE")];
        var original = new ArtPalette(slots, new Dictionary<string, string> { ["cpu"] = "nonsense", ["other"] = "#FF0000" });
        Assert.True(original.IsOriginal);
        Assert.Equal("#A5F3FC", original.Follow("#A5F3FC", "cpu").Hex);

        var changed = new ArtPalette(slots, new Dictionary<string, string> { ["background"] = "#FFFFFF", ["cpu"] = "#FF3B30" });
        Assert.Equal("#FF3B30", changed["cpu"].Hex);
        Assert.Equal("#FF3B30", changed.Follow("#22D3EE", "cpu").Hex);
        var tip = changed.Follow("#A5F3FC", "cpu");
        Assert.True(tip.R > tip.B && tip.Luminance > changed["cpu"].Luminance); // a lighter red
        Assert.True(changed.Follow("#16303D", "cpu").Luminance < 0.05); // a dim track stays dim
        var panel = changed.Follow("#16233B", "background");
        Assert.True(panel.Luminance is > 0.5 and < 0.99); // still told from the ground
        Assert.True(ArtPalette.Warning("#FFFFFF").ContrastTo("#FFFFFF") >= 3);
        Assert.Equal("#F5A623", ArtPalette.Warning("#0B1220").Hex);
        Assert.True(changed.Readable("#EEEEEE", "#FFFFFF", 4.5).ContrastTo("#FFFFFF") >= 4.5);
    }

    [Theory]
    [InlineData("#000000")]
    [InlineData("#FFFFFF")]
    [InlineData("#22D3EE")]
    [InlineData("#7A3B12")]
    public void AColour_SurvivesTheOtherWaysToWriteIt(string hex)
    {
        Assert.Equal(hex, Oklch.Of(hex).ToRgba().Hex);
        Assert.Equal(hex, Hsv.Of(hex).ToRgba().Hex);
    }

    [Fact]
    public void TheExamples_AreWhatTheyAreCalled()
    {
        var m = ArtModel.Example;
        Assert.Equal(("72", "74", "30", "2,910"), (m.Cpu!.Number, m.Gpu!.Number, m.Coolant!.Number, m.Pump!.Number));
        Assert.Equal(("8:41", "PM", "8:41 PM", "Wed, Dec 23"), (m.Time, m.AmPm, m.FullTime, m.Date));
        Assert.Equal(("1,980 MHz", "6.1/8 GB", "46%"), (m.GpuClock!.Text, m.VideoMemory!.OfTotal, m.CpuLoad!.Text));
        Assert.Equal([58, 60, 63], ArtModel.Resample(m.CpuHistory, 18).Take(3).Select(p => Math.Round(p.Value, 6)));
        Assert.Equal((PumpDisplayState.Warning, "Warns at 85 °C"), (ArtModel.Warning.Cpu!.State, ArtModel.Warning.Alert!.Text));
        Assert.Equal(PumpDisplayState.Critical, ArtModel.Critical.Gpu!.State);
        Assert.Equal("No readings since 7:30 PM", ArtModel.NoReadings.Notice);
        Assert.Equal((null, null, "72"), (ArtModel.Bare.Gpu, ArtModel.Bare.Memory, ArtModel.Bare.Main.Number));
        Assert.Equal("°F", ArtModel.Fahrenheit.Cpu!.Unit);
    }

    [Fact]
    public void TheClock_IsWrittenAsTheUserHasIt()
    {
        var at = new DateTime(2026, 12, 23, 20, 41, 0);
        ArtModel In(string culture, int? hours = null) => ArtModel.Example.At(at, CultureInfo.GetCultureInfo(culture), hours);
        Assert.Equal(("20:41", ""), (In("de-DE").Time, In("de-DE").AmPm));
        Assert.Equal("8:41 PM", In("de-DE", 12).FullTime);
        Assert.Equal("20:41", In("en-US", 24).FullTime);
        Assert.Equal("Wed, Dec 23", In("ja-JP").Date); // no such letters in the fonts
    }

    [Fact]
    public void TheHistory_IsAtMostNinetyPoints_OfTheLastFiveMinutes()
    {
        const long now = 1_766_000_000_000;
        var readings = Enumerable.Range(0, 3600).Select(i => (now - ((3599 - i) * 1000L), i < 3000 ? 40d : 70d));
        var past = ArtModel.Past(readings, now, TemperatureUnit.Fahrenheit);
        Assert.InRange(past.Count, 89, 90);
        Assert.Equal((0.7, 158), (past[^1].Share, past[^1].Value));
        Assert.Empty(ArtModel.Past([], now, TemperatureUnit.Celsius));
    }

    [Fact]
    public void ThePicture_GlidesToANewReading_WithoutAJump()
    {
        var animator = new ArtAnimator();
        var before = animator.Next(ArtModel.Example, 10);
        Assert.Equal((0.72, default(ArtMotion)), (before.Cpu!.Fraction, before.Motion));
        var time = 10d;
        var last = before;
        for (var i = 1; i <= 30 * 700; i++)
        {
            time += 1 / 30d;
            var target = i % 300 < 150 ? ArtModel.Warning : ArtModel.Example; // a big change every 5 s
            var now = animator.Next(target, time);
            Assert.InRange(Math.Abs(now.Cpu!.Fraction - last.Cpu!.Fraction), 0, 0.02);
            Assert.InRange(now.Cpu.Fraction, 0.7199, 0.8801);
            var (m, l) = (now.Motion, last.Motion);
            Assert.True(m.Seconds >= l.Seconds && m.PumpTurns >= l.PumpTurns && m.GpuFlow >= l.GpuFlow);
            Assert.InRange(m.PumpTurns - l.PumpTurns, 0, 0.011);
            if (i > 1)
            {
                var (a, b) = (now.Trace(now.CpuHistory, 40), last.Trace(last.CpuHistory, 40));
                Assert.All(a.Zip(b), p => Assert.InRange(Math.Abs(p.First.Share - p.Second.Share), 0, 0.02));
            }

            last = now;
        }

        Assert.Equal(90, last.CpuHistory.Count);
        Assert.InRange(last.Motion.Seconds, 690, 701);
        for (var i = 0; i < 30; i++)
        {
            last = animator.Next(ArtModel.Warning, time += 1 / 30d);
        }

        Assert.InRange(last.Cpu!.Fraction, 0.875, 0.88); // about there after a second
    }

    [Fact]
    public void WithoutReadings_EverythingComesToRest_AndALongPauseStartsAgain()
    {
        var animator = new ArtAnimator();
        var time = 0d;
        ArtModel Run(ArtModel model, double seconds)
        {
            var shown = model;
            for (var end = time + seconds; time < end; time += 1 / 30d)
            {
                shown = animator.Next(model, time);
            }

            return shown;
        }

        Assert.True(Run(ArtModel.Example, 5).Motion.Seconds > 3);
        Assert.False(animator.IsAtRest);
        var stopped = Run(ArtModel.NoReadings, 5);
        Assert.True(animator.IsAtRest);
        Assert.Empty(stopped.CpuHistory);
        Assert.Equal(stopped.Motion, Run(ArtModel.NoReadings, 1).Motion);

        Run(ArtModel.Example, 3);
        time += 3600;
        Assert.Equal(0.88, animator.Next(ArtModel.Warning, time).Cpu!.Fraction, 6); // at once, not a sweep from an hour ago
        Assert.Equal(1, new ArtMotion(Seconds: 0.6).Pulse(PumpDisplayState.Warning), 6);
        Assert.Equal(0, default(ArtMotion).Pulse(PumpDisplayState.Critical));
    }

    [Theory]
    [MemberData(nameof(Ids))]
    public void EveryDesign_Moves_AndStaysInsideTheScreen(string id)
    {
        var design = Designs.First(d => d.Id == id);
        var palette = new ArtPalette(design.Colours);
        foreach (var model in new[] { ArtModel.Example, ArtModel.Wide })
        {
            var animator = new ArtAnimator();
            var pictures = new HashSet<string>();
            for (var i = 0; i < 40; i++)
            {
                var canvas = SvgArtCanvas.DrawOn(new SvgArtCanvas(), design, animator.Next(model, i * 0.31), palette);
                pictures.Add(canvas.ToSvg());
                Assert.All(canvas.Texts, t => Assert.True(t.Box is { X: >= -0.5, Y: >= -0.5, Right: <= 480.5, Bottom: <= 480.5 }, $"\"{t.Text}\" goes over the edge: {t.Box}"));
                Assert.DoesNotContain("NaN", canvas.ToSvg(), StringComparison.Ordinal);
            }

            Assert.True(pictures.Count > 30, "It hardly moves.");
        }
    }

    [Fact]
    public void ChangedColours_AreKeptPerDisplay()
    {
        var screen = new CoolerScreenSettings { HardwareId = "x" };
        screen.SetColour("opus-one", "cpu", "#FF0000");
        screen.SetColour("astra-two", "cpu", "#00FF00");
        screen.SetColour("astra-two", "from-later", "#0000ff");
        screen.DisplayColours!["astra-two"]["gpu"] = "red?";
        screen.Normalize();
        Assert.Equal("#FF0000", screen.ColoursOf("opus-one")!["cpu"]);
        Assert.Equal(["cpu", "from-later"], screen.ColoursOf("astra-two")!.Keys);
        screen.SetColour("opus-one", "cpu", null);
        Assert.Null(screen.ColoursOf("opus-one"));
        screen.SetColour("unknown", "cpu", null);
        Assert.Single(screen.DisplayColours);
    }

    [Fact]
    public void AFanAtFullDuty_HasAFullBar()
    {
        var facts = new Readings.ReadingFacts("pump", Model.SensorKind.Fan, Model.HardwareKind.Cooler, "Pump") { Maximum = 3676 };
        Assert.Equal(1, PumpDisplayModel.Of(null, null, null, new(facts, 3529) { IsFull = true })!.Main.Fraction);
        Assert.Equal(0.96, PumpDisplayModel.Of(null, null, null, new(facts, 3529))!.Main.Fraction, 2);
    }

    private static IEnumerable<(string State, PumpDisplayModel Model)> RingStates()
    {
        var calm = PumpDisplayModel.Example;
        var warning = calm with { Main = calm.Main with { Number = "88", Fraction = 0.88, State = PumpDisplayState.Warning }, Alert = new("Warns at 85 °C", PumpDisplayState.Warning) };
        PumpDisplayValue Full(PumpDisplayValue value, string number) => value with { Number = number, Fraction = 1, Peak = 1, State = PumpDisplayState.Critical };
        PumpDisplayValue Lost(PumpDisplayValue value) => value with { Number = "—", Fraction = 0, Peak = null, PeakText = "", State = PumpDisplayState.NoReading };
        var stopped = calm with { Main = Lost(calm.Main), Others = [.. calm.Others.Select(Lost)], Notice = "No readings since 7:30 PM" };
        yield return ("normal", calm);
        yield return ("warning", warning);
        yield return ("widest", new()
        {
            Main = Full(calm.Main, "100"),
            Others = [Full(calm.Others[0], "100"), Full(calm.Others[1], "100"), Full(calm.Others[2], "3,620")],
            Alert = new("Critical: from 95 °C", PumpDisplayState.Critical),
        });
        yield return ("widest in °F", new()
        {
            Main = Full(calm.Main, "212") with { Unit = "°F", MinimumText = "32", MaximumText = "212", PeakText = "212°" },
            Others = [.. calm.Others.Take(2).Select(o => Full(o, "212") with { Unit = "°F", MinimumText = "32", MaximumText = "212" }), Full(calm.Others[2], "3,620")],
            Alert = new("Critical: GPU from 190.4 °F", PumpDisplayState.Critical),
        });
        yield return ("without limits", calm with { Main = calm.Main with { Warning = null, Critical = null, Peak = null, PeakText = "" } });
        yield return ("without a maximum", calm with { Others = [calm.Others[0], calm.Others[1], calm.Others[2] with { HasScale = false, MinimumText = "", MaximumText = "" }] });
        yield return ("one sensor", calm with { Others = [] });
        yield return ("two sensors", calm with { Others = [calm.Others[2]] });
        yield return ("one lost", calm with { Main = Lost(calm.Main), Notice = "No reading since 7:12 PM" });
        yield return ("stopped", stopped);
        yield return ("stopped another day", stopped with { Notice = "No readings since Dec 17, 7:30 PM" });
    }

    [Theory]
    [InlineData("Critical: CPU from 95 °C", "CPU limit 95 °C")]
    [InlineData("Critical: from 95 °C", "Limit 95 °C")]
    [InlineData("Critical: pump below 500 RPM", "Pump below 500 RPM")]
    public void WordsThatLoseCritical_StillSayWhatTheNumberIs(string words, string expected) =>
        Assert.Equal(expected, AlertWords.Fitting(words, new ArtText(ArtFont.InterBold, 18, Rgba.White) { MaxWidth = 1 }));
}
