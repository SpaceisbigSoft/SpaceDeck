using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SpaceDeck.App.Controls;
using SpaceDeck.App.Services;
using SpaceDeck.App.Views;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Screens;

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
            foreach (var (state, model) in States())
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
        foreach (var design in PumpDisplays.All)
        {
            foreach (var (state, model) in States())
            {
                var visual = new DrawingVisual();
                using var context = visual.RenderOpen();
                var pen = new PumpDisplayPen(context, 1);
                design.Drawing.Draw(pen, model);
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

        var pictures = PumpDisplays.All.Select(d => Convert.ToBase64String(Pixels(CoolerScreenRenderer.RenderDisplay(d.Id, PumpDisplayModel.Example, 240, 320))));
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
        Assert.Equal([PumpDisplayState.Normal, PumpDisplayState.Normal, PumpDisplayState.NoReading], model.Others.Select(o => o.State));
        Assert.Null(PumpDisplaySource.Stopped(store));
    }

    [Fact]
    public void TheChoice_SurvivesTheSettingsFile()
    {
        var settings = new AppSettings
        {
            CoolerScreens = [new CoolerScreenSettings { HardwareId = Cooler, Enabled = true, Content = ScreenContentMode.Display, DisplayId = "grey-ring" }],
        };
        var screen = Assert.Single(AppSettings.ParseRepaired(settings.ToJson())!.CoolerScreens);
        Assert.Equal((true, ScreenContentMode.Display, "grey-ring"), (screen.Enabled, screen.Content, screen.DisplayId));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ThePicker_NamesEveryDisplay_AndChoosesIt(bool newLook) => WpfApp.Run(newLook, () =>
    {
        var choice = new Choice();
        var errors = WpfApp.Show(() => new PumpDisplayPicker { DataContext = choice }, 600, 200, view =>
        {
            var list = (ListBox)((PumpDisplayPicker)view).Content;
            Assert.Same(PumpDisplays.All[0], list.SelectedItem);
            var items = PumpDisplays.All.Select(d => (ListBoxItem)list.ItemContainerGenerator.ContainerFromItem(d)).ToList();
            Assert.Equal(PumpDisplays.All.Select(d => d.Name), items.Select(AutomationProperties.GetName));
            Assert.All(items, i => Assert.True(i.Focusable && i.ActualHeight > 120));
            items[1].IsSelected = true;
            Assert.Same(PumpDisplays.All[1], choice.Display);
        });
        BindingErrors.AssertNone(errors);
    });

    /// <summary>As much of a CoolerScreenViewModel as the picker asks for.</summary>
    private sealed class Choice
    {
        public IReadOnlyList<PumpDisplayDesign> Displays => PumpDisplays.All;

        public PumpDisplayDesign? Display { get; set; } = PumpDisplays.All[0];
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
