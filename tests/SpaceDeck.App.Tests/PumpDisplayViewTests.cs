using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SpaceDeck.App.Controls;
using SpaceDeck.App.Services;
using SpaceDeck.App.ViewModels;
using SpaceDeck.App.Views;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Screens;
using SpaceDeck.Core.Screens.Art;
using SpaceDeck.Core.Screens.Pixels;

namespace SpaceDeck.App.Tests;

/// <summary>The ready-made cooler displays: drawn in every state, filled from live sensors, stored and chosen.</summary>
public class PumpDisplayViewTests
{
    private const string Cooler = "lianli:/LianLi/0";

    private static readonly SensorInfo[] Sensors =
    [
        new("cpu/t", "cpu", "CPU Package", SensorKind.Temperature, "°C", "lhm", null),
        new("gpu/t", "gpu", "GPU Core", SensorKind.Temperature, "°C", "lhm", null),
        new(Cooler + "/coolant", Cooler, "Coolant", SensorKind.Temperature, "°C", "lianli", null),
        new(Cooler + "/pump", Cooler, "Pump", SensorKind.Fan, "RPM", "lianli", null),
    ];

    [Fact]
    public void EveryDesign_DrawsEveryState() => WpfApp.Run(() =>
    {
        foreach (var design in PumpDisplays.All)
        {
            var pictures = new Dictionary<string, string>();
            var isWordless = design.Art is { IsWordless: true } || design.IsGrowing; // what is missing can't be seen there
            var states = design.Drawing is not null ? States().Select(s => (s.State, ArtModel.Of(s.Model)))
                : ArtModel.Examples.Where(e => e.Name != "fahrenheit" && !(isWordless && e.Name == "bare")); // °F only shows with a temperature
            foreach (var (state, model) in states)
            {
                var picture = CoolerScreenRenderer.RenderDisplay(design.Id, model, 480, 480);
                Assert.Equal((480, 480), (picture.PixelWidth, picture.PixelHeight));
                Assert.True(picture.IsFrozen); // turned and encoded on another thread
                pictures[state] = Convert.ToBase64String(Pixels(picture));
            }

            Assert.Equal(pictures.Count, pictures.Values.Distinct().Count()); // each one looks different
        }
    });

    /// <summary>Measured with the real font: nothing touches, nothing leaves the margin, nothing gets too small to read.</summary>
    [Fact]
    public void EveryText_HasItsOwnPlace() => WpfApp.Run(() =>
    {
        foreach (var design in PumpDisplays.All.Where(d => d.Drawing is not null)) // the others: ArtTests in the Core tests
        {
            foreach (var (state, model) in States())
            {
                var visual = new DrawingVisual();
                using var context = visual.RenderOpen();
                var pen = new PumpDisplayPen(context, 1);
                design.Drawing!.Draw(pen, model);
                var texts = pen.Texts.ConvertAll(t => t.Text != "—" ? t // a dash is only a line, a third of the way up
                    : t with { Box = new(t.Box.X, t.Box.Bottom - (t.Size * 0.4), t.Box.Width, t.Size * 0.2) });
                Assert.NotEmpty(texts);
                foreach (var (text, box, size) in texts)
                {
                    var where = $"{design.Name}, {state}: \"{text}\"";
                    Assert.True(size > 23.5, $"{where} is {size:0.0} high.");
                    Assert.True(box is { Left: > 15.5, Right: < 464.5, Top: > 15.5, Bottom: < 464.5 }, $"{where} is outside the margin: {box}.");
                }

                for (var i = 0; i < texts.Count; i++)
                {
                    foreach (var other in texts.Skip(i + 1))
                    {
                        if (texts[i].Text == "Peak ")
                        {
                            break; // its number belongs to it
                        }

                        var around = texts[i].Box;
                        around.Inflate(5, 2.5); // half the gap: 10 beside, 5 above and below
                        var its = other.Box;
                        its.Inflate(4.9, 2.4);
                        Assert.False(around.IntersectsWith(its), $"{design.Name}, {state}: \"{texts[i].Text}\" {texts[i].Box} touches \"{other.Text}\" {other.Box}.");
                    }
                }
            }
        }
    });

    [Fact]
    public void TheDesigns_AreDifferent_AndAnUnknownOneIsTheFirst() => WpfApp.Run(() =>
    {
        Assert.Equal([("colour-ring", "Colour ring"), ("grey-ring", "Grey ring")], PumpDisplays.All.Take(2).Select(d => (d.Id, d.Name)));
        Assert.Equal(PumpDisplays.All.Count, PumpDisplays.All.Select(d => d.Id).Distinct().Count());
        Assert.All(PumpDisplays.All, d => Assert.Same(d, PumpDisplays.Find(d.Id)));
        Assert.Same(PumpDisplays.All[0], PumpDisplays.Find(null));
        Assert.Same(PumpDisplays.All[0], PumpDisplays.Find("from-a-newer-version"));

        var pictures = PumpDisplays.All.Select(d => Convert.ToBase64String(Pixels(CoolerScreenRenderer.RenderDisplay(d.Id, ArtModel.Example, 240, 320))));
        Assert.Equal(PumpDisplays.All.Count, pictures.Distinct().Count());
    });

    [Fact]
    public void TheLiveSensors_FillIt()
    {
        using var client = new CollectorClient("SpaceDeck.App.Tests.None");
        var store = new SensorStore(client, new AppSettings(), new SensorCustomizationService());
        Assert.Null(PumpDisplaySource.Of(store, Cooler));

        store.ApplyCatalog(new SensorCatalog(1,
        [
            new HardwareInfo("cpu", "Intel Core i9-14900K", HardwareKind.Cpu, null, "lhm"),
            new HardwareInfo("gpu", "RTX 3060 Ti", HardwareKind.Gpu, null, "lhm"),
            new HardwareInfo(Cooler, "Lian Li GA II LCD", HardwareKind.Cooler, null, "lianli"),
        ], Sensors));
        store.SensorsById["cpu/t"].Rule = new AlertRule { SensorId = "cpu/t", WarningAbove = 85, CriticalAbove = 95 };
        store.SensorsById["cpu/t"].Update(88, 30, 91, 1000);
        store.SensorsById["gpu/t"].Update(78, 30, 80, 1000);
        store.SensorsById[Cooler + "/coolant"].Update(31, 22, 31, 1000);

        var model = PumpDisplaySource.Of(store, Cooler)!;
        Assert.Equal(("CPU", "88", PumpDisplayState.Warning, 0.91), (model.Main.Name, model.Main.Number, model.Main.State, Math.Round(model.Main.Peak!.Value, 4)));
        Assert.Equal([PumpDisplayState.Normal, PumpDisplayState.Normal, PumpDisplayState.NoReading], model.Readings.Others.Select(o => o.State));
        Assert.Null(PumpDisplaySource.Stopped(store));
    }

    [Fact]
    public void TheChoice_SurvivesTheSettingsFile()
    {
        var settings = new AppSettings
        {
            CoolerScreens = [new CoolerScreenSettings { HardwareId = Cooler, Enabled = true, Content = ScreenContentMode.Display, DisplayId = "grey-ring", GrowsWith = PixelGrowth.GpuTemperature }],
        };
        var screen = Assert.Single(AppSettings.ParseRepaired(settings.ToJson())!.CoolerScreens);
        Assert.Equal((true, ScreenContentMode.Display, "grey-ring"), (screen.Enabled, screen.Content, screen.DisplayId));
        Assert.Equal(PixelGrowth.GpuTemperature, screen.GrowsWith);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ThePicker_NamesEveryDisplay_AndChoosesIt(bool newLook) => WpfApp.Run(newLook, () =>
    {
        var choice = new Choice();
        var errors = WpfApp.Show(() => new PumpDisplayPicker { DataContext = choice }, 600, 460, view =>
        {
            var list = (ListBox)((PumpDisplayPicker)view).Content;
            Assert.Same(choice.Displays[0], list.SelectedItem);
            var items = Under<ListBoxItem>(list);
            Assert.Equal(PumpDisplays.All.Select(d => d.Name), items.Select(AutomationProperties.GetName));
            Assert.All(items, i => Assert.True(i.Focusable && i.ActualHeight > 120));
            Assert.Equal(PumpDisplays.All.Select(d => d.Group).Distinct(), Under<GroupItem>(list).Select(AutomationProperties.GetName));
            items[1].IsSelected = true;
            Assert.Same(choice.Displays[1], choice.Display);
        });
        BindingErrors.AssertNone(errors);
    });

    /// <summary>Every font comes from the program itself: none fell back to Windows' own.</summary>
    [Fact]
    public void TheFonts_AreInTheProgram_AsWideAsCoreThinks() => WpfApp.Run(() =>
    {
        foreach (var font in Enum.GetValues<ArtFont>())
        {
            var face = WpfArtCanvas.FaceOf(font);
            Assert.Contains(ArtFonts.FamilyOf(font), face.FamilyNames.Values);
            foreach (var sign in "0123456789AMgk°%·—\uE000\uE001")
            {
                Assert.True(face.CharacterToGlyphMap.TryGetValue(sign, out var index), $"{font}: no '{sign}'");
                if (sign < '\uE000')
                {
                    Assert.Equal(ArtFonts.Measure(sign.ToString(), new ArtText(font, 1000, Rgba.White)), face.AdvanceWidths[index] * 1000, 0);
                }
            }
        }
    });

    [Fact]
    public void TheCanvas_DrawsWhatItIsTold() => WpfApp.Run(() =>
    {
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            var canvas = new WpfArtCanvas(context, 1);
            canvas.Rect(0, 0, 100, 100, (Rgba)"#102030");
            using (canvas.Translate(50, 0))
            using (canvas.Opacity(0.5))
            {
                canvas.Rect(0, 0, 50, 50, ArtPaint.LinearInBox(0, 0, 1, 0, new(0, "#FFFFFF"), new(1, "#FFFFFF")));
            }

            using (canvas.Fade(ArtPaint.Linear(0, 0, 100, 0, new(0, Rgba.White), new(0.5, Rgba.White), new(0.5, Rgba.White.Alpha(0)), new(1, Rgba.White.Alpha(0)))))
            using (canvas.Clip(ArtPath.Rect(0, 60, 100, 40)))
            {
                canvas.Rect(0, 0, 100, 100, (Rgba)"#FF0000");
            }
        }

        var bitmap = new RenderTargetBitmap(100, 100, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var pixels = Pixels(bitmap);
        (byte R, byte G, byte B) At(int x, int y) => (pixels[(((y * 100) + x) * 4) + 2], pixels[(((y * 100) + x) * 4) + 1], pixels[((y * 100) + x) * 4]);
        Assert.Equal((0x10, 0x20, 0x30), At(20, 20));
        Assert.InRange(At(75, 20).R, 0x85, 0x8A);
        Assert.Equal((0xFF, 0, 0), At(20, 80));
        Assert.Equal((0x10, 0x20, 0x30), At(80, 80)); // faded away
        Assert.Equal((0x10, 0x20, 0x30), At(20, 55)); // clipped away
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheColors_ChangeOneByOneAndTogether_AndGoBack(bool newLook) => WpfApp.Run(newLook, () =>
    {
        if (PumpDisplays.All.FirstOrDefault(d => d.Colours.Count > 0) is not { } design)
        {
            return;
        }

        var stored = new CoolerScreenSettings { HardwareId = Cooler };
        var choice = new PumpDisplayChoice(design, null);
        var colours = new PumpColoursViewModel(choice, (id, hex) => stored.SetColour(design.Id, id, hex));
        var errors = WpfApp.Show(() => new PumpColoursView { DataContext = colours }, 600, 400, view =>
        {
            var swatches = Under<Button>(view).Where(b => (string)b.ToolTip == "Change this color").ToList();
            Assert.Equal(design.Colours.Select(c => $"{c.Name} color, {c.Default.Hex}"), swatches.Select(AutomationProperties.GetName));
        });
        BindingErrors.AssertNone(errors);

        var first = colours.Slots[0];
        Assert.False(first.BackCommand.CanExecute(null));
        first.HexText = "nonsense";
        Assert.False(first.IsChanged);
        first.HexText = "c02040";
        Assert.Equal("#C02040", stored.ColoursOf(design.Id)![first.Id]);
        Assert.Equal("#C02040", choice.Colours![first.Id]);
        first.Saturation = 0;
        first.Saturation = 100;
        Assert.Equal(348, first.Hue, 0); // a grey on the way doesn't lose the hue

        var before = colours.Slots.Select(s => s.Hex).ToList();
        colours.Shift = 90;
        Assert.NotEqual(before[0], first.Hex);
        colours.Shift = 0;
        Assert.Equal(before, colours.Slots.Select(s => s.Hex));

        colours.BackAllCommand.Execute(null);
        Assert.Null(stored.ColoursOf(design.Id));
        Assert.Null(choice.Colours);
        Assert.False(colours.IsChanged);
    });

    /// <summary>The player sends frames that move, says how many, and stops when the readings do.</summary>
    [Fact]
    public void AMovingDisplay_IsSentAgainAndAgain_UntilTheReadingsStop() => MovesUntilTheReadingsStop(d => d.IsMoving && !d.IsGrowing);

    [Fact]
    public void AGrowingDisplay_IsSentAgainAndAgain_UntilTheReadingsStop() => MovesUntilTheReadingsStop(d => d.IsGrowing);

    /// <summary>Its pictures are upright in the app, turned for the cooler, and say what the chosen reading says.</summary>
    [Fact]
    public void AGrowingDisplay_TurnsAndGrows() => WpfApp.Run(() =>
    {
        if (PumpDisplays.All.FirstOrDefault(d => d.IsGrowing)?.Pixel is not { } pixel)
        {
            return;
        }

        using var bitmap = new PixelBitmap(pixel, 160, 120);
        var palette = new ArtPalette(pixel.Colours);
        var upright = bitmap.Still(ArtModel.Example, PixelGrowth.GpuLoad, palette);
        var turned = bitmap.Still(ArtModel.Example, PixelGrowth.GpuLoad, palette, 90);
        Assert.Equal((160, 120, 120, 160), (upright.PixelWidth, upright.PixelHeight, turned.PixelWidth, turned.PixelHeight));
        Assert.True(upright.IsFrozen);
        Assert.Equal(Pixels(upright), Pixels(CoolerScreenRenderer.Rotate(turned, 270)).ToArray());
        Assert.True(Pixels(upright).Sum(b => (long)b) > Pixels(bitmap.Still(ArtModel.Example, PixelGrowth.CpuLoad, palette)).Sum(b => (long)b)); // 97 % against 46 %
    });

    private static void MovesUntilTheReadingsStop(Func<PumpDisplayDesign, bool> kind) => WpfApp.Run(() =>
    {
        if (PumpDisplays.All.FirstOrDefault(kind) is not { } design)
        {
            return;
        }

        var sent = new System.Collections.Concurrent.ConcurrentQueue<byte[]>();
        var problems = new List<string>();
        var player = new PumpDisplayPlayer(new(design.Id, ScreenMotion.Smooth, 90, 85, 480, 480), ArtModel.Example, isStopped: false, colours: null,
            jpeg =>
            {
                sent.Enqueue(jpeg);
                return Task.CompletedTask;
            }, System.Windows.Threading.Dispatcher.CurrentDispatcher, _ => { }, (text, _) => problems.Add(text));
        player.Start();
        try
        {
            Wait(() => sent.Count >= 10);
            Assert.Empty(problems);
            Assert.True(sent.Distinct(new SameBytes()).Count() > 5);
            Assert.All(sent, j => Assert.True(j.Length <= ScreenFrameBudget.ForAnimation(30)));

            player.Show(ArtModel.NoReadings, isStopped: true, null);
            var count = -1;
            Wait(() =>
            {
                var isDone = count == sent.Count;
                count = sent.Count;
                return isDone;
            }, pause: 700);
        }
        finally
        {
            player.Stop(wait: true);
        }

        static void Wait(Func<bool> isDone, int pause = 50)
        {
            for (var i = 0; i < 200; i++)
            {
                if (isDone())
                {
                    return;
                }

                Thread.Sleep(pause);
                WpfApp.Settle();
            }

            Assert.Fail("It took too long.");
        }
    });

    private sealed class SameBytes : IEqualityComparer<byte[]>
    {
        public bool Equals(byte[]? x, byte[]? y) => x.AsSpan().SequenceEqual(y);

        public int GetHashCode(byte[] obj) => obj.Length;
    }

    private static List<T> Under<T>(System.Windows.DependencyObject top)
        where T : System.Windows.DependencyObject
    {
        var found = new List<T>();
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(top); i++)
        {
            var child = VisualTreeHelper.GetChild(top, i);
            if (child is T one)
            {
                found.Add(one);
            }

            found.AddRange(Under<T>(child));
        }

        return found;
    }

    /// <summary>As much of a CoolerScreenViewModel as the picker asks for.</summary>
    private sealed class Choice
    {
        public Choice() => Display = Displays[0];

        public IReadOnlyList<PumpDisplayChoice> Displays { get; } = [.. PumpDisplays.All.Select(d => new PumpDisplayChoice(d, null))];

        public PumpDisplayChoice? Display { get; set; }
    }

    private static IEnumerable<(string State, PumpDisplayModel Model)> States()
    {
        var calm = PumpDisplayModel.Example;
        var warning = calm with { Main = calm.Main with { Number = "88", Fraction = 0.88, State = PumpDisplayState.Warning }, Alert = new("Above 85 °C limit", PumpDisplayState.Warning) };
        PumpDisplayValue Full(PumpDisplayValue value, string number) => value with { Number = number, Fraction = 1, Peak = 1, State = PumpDisplayState.Critical };
        PumpDisplayValue Lost(PumpDisplayValue value) => value with { Number = "—", Fraction = 0, Peak = null, PeakText = "", State = PumpDisplayState.NoReading };
        var stopped = calm with { Main = Lost(calm.Main), Others = [.. calm.Others.Select(Lost)], Notice = "No readings since 7:30 PM" };
        yield return ("normal", calm);
        yield return ("warning", warning);
        yield return ("widest", new()
        {
            Main = Full(calm.Main, "100"),
            Others = [Full(calm.Others[0], "100"), Full(calm.Others[1], "100"), Full(calm.Others[2], "3,620")],
            Alert = new("Critical: above 95 °C", PumpDisplayState.Critical),
        });
        yield return ("widest in °F", new()
        {
            Main = Full(calm.Main, "212") with { Unit = "°F", MinimumText = "32", MaximumText = "212", PeakText = "212°" },
            Others = [.. calm.Others.Take(2).Select(o => Full(o, "212") with { Unit = "°F", MinimumText = "32", MaximumText = "212" }), Full(calm.Others[2], "3,620")],
            Alert = new("Critical: GPU above 190.4 °F", PumpDisplayState.Critical),
        });
        yield return ("without limits", calm with { Main = calm.Main with { Warning = null, Critical = null, Peak = null, PeakText = "" } });
        yield return ("without a maximum", calm with { Others = [calm.Others[0], calm.Others[1], calm.Others[2] with { HasScale = false, MinimumText = "", MaximumText = "" }] });
        yield return ("one sensor", calm with { Others = [] });
        yield return ("two sensors", calm with { Others = [calm.Others[2]] });
        yield return ("one lost", calm with { Main = Lost(calm.Main), Notice = "No reading since 7:12 PM" });
        yield return ("stopped", stopped);
        yield return ("stopped another day", stopped with { Notice = "No readings since Dec 17, 7:30 PM" });
    }

    private static byte[] Pixels(BitmapSource picture)
    {
        var pixels = new byte[picture.PixelWidth * picture.PixelHeight * 4];
        picture.CopyPixels(pixels, picture.PixelWidth * 4, 0);
        return pixels;
    }
}
