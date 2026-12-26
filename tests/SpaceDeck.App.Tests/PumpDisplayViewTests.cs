using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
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
            var states = ArtModel.Examples.Where(e => e.Name != "fahrenheit" && !(isWordless && e.Name == "bare")); // °F only shows with a temperature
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

    [Fact]
    public void TheDesigns_AreDifferent_AndAnUnknownOneIsTheFirst() => WpfApp.Run(() =>
    {
        Assert.Equal([("colour-ring", "Color ring"), ("grey-ring", "Gray ring")], PumpDisplays.All.Take(2).Select(d => (d.Id, d.Name)));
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

    /// <summary>Idle cores run slower than an AMD PC's memory, whose clock is listed with the processor's.</summary>
    [Fact]
    public void TheProcessorsClock_IsItsFastestCores()
    {
        using var client = new CollectorClient("SpaceDeck.App.Tests.None");
        var store = new SensorStore(client, new AppSettings(), new SensorCustomizationService());
        (string Name, float Value)[] clocks = [("Bus Speed", 100), ("Core #1", 1900), ("Core #2", 2400), ("Core #2 (Effective)", 2500), ("Memory", 3000)];
        store.ApplyCatalog(new SensorCatalog(1, [new HardwareInfo("cpu", "AMD Ryzen 9 7950X", HardwareKind.Cpu, null, "lhm")],
            [new("t", "cpu", "Core (Tctl/Tdie)", SensorKind.Temperature, "°C", "lhm", null), .. clocks.Select(c => new SensorInfo(c.Name, "cpu", c.Name, SensorKind.Clock, "MHz", "lhm", null))]));
        store.SensorsById["t"].Update(45, 45, 45, 1000);
        foreach (var (name, value) in clocks)
        {
            store.SensorsById[name].Update(value, value, value, 1000);
        }

        Assert.Equal("2.4 GHz", PumpDisplaySource.Of(store, null)!.CpuClock?.Text);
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

    /// <summary>It scrolls by pixels, so also the last row of a group higher than the list can be seen. The widths are the list's in windows of 768, 960 and 1320.</summary>
    [Theory]
    [InlineData(true, 630)]
    [InlineData(true, 822)]
    [InlineData(true, 960)]
    [InlineData(false, 630)]
    public void ThePicker_ShowsEveryDisplayInFull(bool newLook, double width) => WpfApp.Run(newLook, () =>
    {
        WpfApp.Show(() => new PumpDisplayPicker { DataContext = new Choice() }, width, 460, view =>
        {
            var list = (ListBox)((PumpDisplayPicker)view).Content;
            var scroll = Under<ScrollViewer>(list)[0];
            var items = Under<ListBoxItem>(list);
            Assert.True(scroll.ScrollableHeight > view.Height); // pixels, not groups

            scroll.ScrollToEnd();
            WpfApp.Settle();
            AssertInView(items[^1], scroll);

            scroll.ScrollToTop();
            WpfApp.Settle();
            foreach (var item in Under<GroupItem>(list).Select(g => Under<ListBoxItem>(g)[^1]).Concat(items))
            {
                item.BringIntoView(); // as the arrow keys do
                WpfApp.Settle();
                AssertInView(item, scroll);
            }
        });
    });

    /// <summary>Opened with a display further down chosen, the list shows it.</summary>
    [Theory]
    [InlineData(630)]
    [InlineData(822)]
    [InlineData(960)]
    public void ThePicker_OpensAtTheChosenDisplay(double width) => WpfApp.Run(true, () =>
    {
        foreach (var chosen in PumpDisplays.All.GroupBy(d => d.Group).SelectMany(g => new[] { g.First(), g.Last() }))
        {
            var choice = new Choice();
            choice.Display = choice.Displays.First(d => d.Id == chosen.Id);
            WpfApp.Show(() => new PumpDisplayPicker { DataContext = choice }, width, 460, view =>
            {
                var item = Under<ListBoxItem>(view).Single(i => i.IsSelected);
                Assert.Equal(chosen.Name, AutomationProperties.GetName(item));
                AssertInView(item, Under<ScrollViewer>(view)[0]);
            });
        }
    });

    [Fact]
    public void AnotherDisplay_LetsTheGrowingOnesRendererGo() => WpfApp.Run(() =>
    {
        if (!SystemParameters.ClientAreaAnimation)
        {
            return; // nothing moves on this PC
        }

        var element = new PumpDisplayElement { Design = PumpDisplays.All.First(d => d.IsGrowing).Id, IsMoving = true };
        WpfApp.Show(() => element, 200, 200, _ =>
        {
            Wait(() => element.HasRenderer);
            element.Design = PumpDisplays.All[0].Id;
            Assert.False(element.HasRenderer);
        });
    });

    /// <summary>A GIF rests while nobody sees it; the cooler's offscreen copy goes on.</summary>
    [Fact]
    public void AGifNobodySees_Rests_ButNotTheCoolers() => WpfApp.Run(() =>
    {
        var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"spacedeck-test-{Guid.NewGuid():N}.gif");
        var encoder = new GifBitmapEncoder();
        foreach (var shade in new byte[] { 0, 120, 240 })
        {
            encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(4, 4, 96, 96, PixelFormats.Gray8, null, Enumerable.Repeat(shade, 16).ToArray(), 4)));
        }

        using (var file = System.IO.File.Create(path))
        {
            encoder.Save(file);
        }

        try
        {
            var hidden = new AnimatedImage { MediaPath = path, Visibility = Visibility.Hidden };
            var cooler = new AnimatedImage { MediaPath = path, Visibility = Visibility.Hidden };
            AnimatedImage.SetPlaysUnseen(cooler, true);
            var (rests, plays) = (0, 0);
            hidden.FrameShown += (_, _) => rests++;
            cooler.FrameShown += (_, _) => plays++;
            WpfApp.Show(() => new Grid { Children = { hidden, cooler } }, 100, 100, _ => Wait(() => plays >= 5));
            Assert.InRange(rests, 0, 1); // the first picture
        }
        finally
        {
            System.IO.File.Delete(path);
        }
    });

    /// <summary>In between the wheel is the list's; at its top and bottom it goes on with the page.</summary>
    [Fact]
    public void ThePicker_HandsTheWheelToThePage_AtBothEnds() => WpfApp.Run(true, () =>
    {
        var picker = new PumpDisplayPicker { DataContext = new Choice() };
        var page = new Grid { Children = { picker } };
        var forThePage = 0;
        page.MouseWheel += (_, _) => forThePage++;
        WpfApp.Show(() => page, 630, 460, _ =>
        {
            var scroll = Under<ScrollViewer>(picker)[0];
            bool GoesToThePage(int delta)
            {
                var before = forThePage;
                var wheel = new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, delta) { RoutedEvent = UIElement.PreviewMouseWheelEvent };
                scroll.RaiseEvent(wheel);
                Assert.Equal(wheel.Handled, forThePage > before);
                return wheel.Handled;
            }

            Assert.Equal((true, false), (GoesToThePage(120), GoesToThePage(-120)));
            scroll.ScrollToVerticalOffset(scroll.ScrollableHeight / 2);
            WpfApp.Settle();
            Assert.Equal((false, false), (GoesToThePage(120), GoesToThePage(-120)));
            scroll.ScrollToEnd();
            WpfApp.Settle();
            Assert.Equal((false, true), (GoesToThePage(120), GoesToThePage(-120)));
        });
    });

    private static void AssertInView(ListBoxItem item, ScrollViewer scroll)
    {
        var view = Under<ScrollContentPresenter>(scroll)[0];
        var box = item.TransformToAncestor(view).TransformBounds(new Rect(item.RenderSize));
        Assert.True(box.Top >= -0.5 && box.Bottom <= view.ActualHeight + 0.5, $"{AutomationProperties.GetName(item)}: {box.Top:0.#} to {box.Bottom:0.#} of {view.ActualHeight:0.#}");
    }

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
        var design = PumpDisplays.All[0];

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
            (jpeg, _) =>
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

    });

    private static void Wait(Func<bool> isDone, int pause = 50)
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

    [Fact]
    public void AGrowingDisplayWithoutItsReading_StandsStill_ButTakesANewColour() => WpfApp.Run(() =>
    {
        var design = PumpDisplays.All.First(d => d.IsGrowing);
        var missing = ArtModel.Example with { GpuLoad = null };
        var colour = new Dictionary<string, string> { [design.Colours[0].Id] = "#12AB34" };
        var sent = 0;
        PumpDisplayFrame? last = null;
        var player = new PumpDisplayPlayer(new(design.Id, ScreenMotion.Smooth, 0, 85, 480, 480, PixelGrowth.GpuLoad), missing, isStopped: false, colours: null,
            (_, _) =>
            {
                Interlocked.Increment(ref sent);
                return Task.CompletedTask;
            }, System.Windows.Threading.Dispatcher.CurrentDispatcher, frame => last = frame, (_, _) => { });
        player.Start();
        try
        {
            Wait(() => last is not null);
            Assert.True(last!.IsAtRest);
            player.Show(missing with { }, isStopped: false, null);
            Thread.Sleep(1500);
            Assert.Equal(1, Volatile.Read(ref sent)); // the same picture again only every 5 s

            // The coolant is lost too: its sign doesn't wait for the 5 s, and goes again as soon as it is back.
            var lost = missing with { Readings = missing.Readings with { Alert = new PumpDisplayAlert("No coolant reading", PumpDisplayState.NoReading) } };
            var since = System.Diagnostics.Stopwatch.StartNew();
            player.Show(lost, isStopped: false, null);
            Wait(() => Volatile.Read(ref sent) >= 2);
            Assert.InRange(since.ElapsedMilliseconds, 0, 2500);
            Thread.Sleep(1500);
            Assert.Equal(2, Volatile.Read(ref sent)); // and rests with it
            last = null;
            player.Show(missing, isStopped: false, null);
            Wait(() => last is { IsAtRest: true });

            var calm = Volatile.Read(ref sent);
            player.Show(missing, isStopped: false, colour);
            Wait(() => Volatile.Read(ref sent) > calm);

            player.Show(ArtModel.NoReadings, isStopped: true, colour);
            Wait(() => last is { IsStopped: true });
            Thread.Sleep(500);
            var before = Volatile.Read(ref sent);
            player.Show(ArtModel.NoReadings, isStopped: true, null); // the first colour again
            Wait(() => Volatile.Read(ref sent) > before);

            before = Volatile.Read(ref sent);
            player.Show(ArtModel.Example, isStopped: false, null);
            Wait(() => Volatile.Read(ref sent) >= before + 10);
        }
        finally
        {
            player.Stop(wait: true);
        }
    });

    [Fact]
    public void AStoppedPlayer_GivesUpAFrameThatWaitsToBeSent() => WpfApp.Run(() =>
    {
        using var isWaiting = new ManualResetEventSlim();
        using var isGivenUp = new ManualResetEventSlim();
        var player = new PumpDisplayPlayer(new(PumpDisplays.All[0].Id, ScreenMotion.Smooth, 0, 85, 480, 480), ArtModel.Example, isStopped: false, colours: null,
            async (_, stop) =>
            {
                isWaiting.Set();
                try
                {
                    await Task.Delay(Timeout.Infinite, stop).ConfigureAwait(false);
                }
                finally
                {
                    isGivenUp.Set();
                }
            }, System.Windows.Threading.Dispatcher.CurrentDispatcher, _ => { }, (_, _) => { });
        player.Start();
        Assert.True(isWaiting.Wait(TimeSpan.FromSeconds(10)));

        player.Stop(wait: false);

        Assert.True(isGivenUp.Wait(TimeSpan.FromSeconds(10)));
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

    private static byte[] Pixels(BitmapSource picture)
    {
        var pixels = new byte[picture.PixelWidth * picture.PixelHeight * 4];
        picture.CopyPixels(pixels, picture.PixelWidth * 4, 0);
        return pixels;
    }
}
