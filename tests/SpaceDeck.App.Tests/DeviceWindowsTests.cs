using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using SpaceDeck.App.Controls;
using SpaceDeck.App.Services;
using SpaceDeck.App.Themes;
using SpaceDeck.App.ViewModels;
using SpaceDeck.App.Views;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Protocol;
using Pc = SpaceDeck.App.Tests.SectionLookTests.Pc;

namespace SpaceDeck.App.Tests;

/// <summary>The three windows of the Devices dashboard: choose rows, colors, and one reading large.</summary>
public sealed class DeviceWindowsTests
{
    private const string Cpu = "lhm:/intelcpu/0"; // as in Pc

    private static DeviceCard CpuCard(Pc pc, TileSpec spec) =>
        DeviceCards.Build(DeviceReadings.Of(pc.Store), spec).First(c => c.KindText == "Processor");

    private static ReadingChoice Row(ChooseReadingsViewModel model, string id) => model.Groups.SelectMany(g => g.Rows).Single(r => r.Id == id);

    private static HashSet<string> Shown(DeviceCard card) => [.. card.Groups.SelectMany(g => g.SensorIds)];

    [Fact]
    public void ChoosingRows_SavesOnlyWhatDiffersFromTheStandard() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        var spec = new TileSpec { Type = WidgetType.Devices, HiddenRows = ["gone/sensor"], Rows = ["gone/other"] };
        var card = CpuCard(pc, spec);
        var standard = Shown(card);
        var on = standard.First();
        var off = card.AllSensorIds.First(id => !standard.Contains(id));
        using (var model = new ChooseReadingsViewModel(pc.Store, card, pc.Store.Sensors, spec))
        {
            Assert.Equal(card.AllSensorIds.Order(), model.Groups.SelectMany(g => g.Rows).Select(r => r.Id).Order());
            model.ApplyTo(spec);
            Assert.Equal(("gone/sensor", "gone/other"), (Assert.Single(spec.HiddenRows!), Assert.Single(spec.Rows!))); // nothing touched

            Row(model, on).IsShown = false;
            Row(model, off).IsShown = true;
            model.ApplyTo(spec);
        }

        Assert.Equal(["gone/sensor", on], spec.HiddenRows!);
        Assert.Equal(["gone/other", off], spec.Rows!);
        var changed = CpuCard(pc, spec);
        Assert.Contains(off, Shown(changed));
        Assert.DoesNotContain(on, Shown(changed));

        using var again = new ChooseReadingsViewModel(pc.Store, changed, pc.Store.Sensors, spec);
        Assert.False(Row(again, on).IsShown);
        again.SelectStandardCommand.Execute(null);
        Assert.True(Row(again, on).IsShown);
        Assert.False(Row(again, off).IsShown);
        again.ApplyTo(spec);
        Assert.Equal(["gone/sensor"], spec.HiddenRows!);
        Assert.Equal(["gone/other"], spec.Rows!);
    });

    [Fact]
    public void ChoosingRows_NeedsOne_AndAGroupSwitchesItsOwn() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        var spec = new TileSpec { Type = WidgetType.Devices };
        using var model = new ChooseReadingsViewModel(pc.Store, CpuCard(pc, spec), pc.Store.Sensors, spec);
        Assert.Equal("Temperature", Row(model, Pc.Id(Cpu, "CPU Package", SensorKind.Temperature)).Name); // as on the card
        model.SelectAllCommand.Execute(null);
        Assert.All(model.Groups, g => Assert.True(g.All));
        var cores = model.Groups.Single(g => g.Name == "Cores");
        Assert.Equal(["P-core 1", "E-core 1"], cores.Rows.Select(r => r.Name));
        cores.Rows[0].IsShown = false;
        Assert.Null(cores.All);
        cores.All = false;
        Assert.All(cores.Rows, r => Assert.False(r.IsShown));
        Assert.True(model.CanApply);
        foreach (var group in model.Groups)
        {
            group.All = false;
        }

        Assert.False(model.CanApply);
        Assert.StartsWith("Select at least one", model.Summary, StringComparison.Ordinal);
    });

    [Fact]
    public void TheRows_FollowASensorThatGoes_AndComesBack() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        var spec = new TileSpec { Type = WidgetType.Devices };
        using var model = new ChooseReadingsViewModel(pc.Store, CpuCard(pc, spec), pc.Store.Sensors, spec);
        var row = Row(model, Pc.Id(Cpu, "CPU Total", SensorKind.Load));
        Show(new ChooseReadingsWindow(model), window =>
        {
            var words = All<TextBlock>(window).Where(t => t.Text == "Not found").ToList();
            Assert.DoesNotContain(words, t => t.IsVisible);
            Catalog(pc, 2, S("CPU Package", SensorKind.Power)); // the others are gone
            window.UpdateLayout();
            Assert.True(row.IsGone);
            Assert.Contains(words, t => t.IsVisible);
            Assert.True(row.IsShown); // the choice stays
            Catalog(pc, 3, S("CPU Total", SensorKind.Load));
            Assert.Same(pc.Store.SensorsById[row.Id], row.Sensor);
        });
    });

    [Fact]
    public void TheRows_GetASensorThatIsFoundLater() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        Catalog(pc, 2, S("CPU Package", SensorKind.Temperature), S("CPU Total", SensorKind.Load));
        pc.Store.Sensors.ToList().ForEach(s => s.Update(50, 40, 60, 1_000));
        var spec = new TileSpec { Type = WidgetType.Devices };
        using var model = new ChooseReadingsViewModel(pc.Store, CpuCard(pc, spec), pc.Store.Sensors, spec);
        var load = Row(model, Pc.Id(Cpu, "CPU Total", SensorKind.Load));
        load.IsShown = false;
        Assert.DoesNotContain(model.Groups, g => g.Name == "Power");

        Catalog(pc, 3, S("CPU Package", SensorKind.Temperature), S("CPU Total", SensorKind.Load), S("CPU Package", SensorKind.Power), S("Something new", SensorKind.Power));
        var late = Pc.Id(Cpu, "Something new", SensorKind.Power);
        var id = Pc.Id(Cpu, "CPU Package", SensorKind.Power);
        Assert.DoesNotContain(model.Groups.SelectMany(g => g.Rows), r => r.Id == late); // it has given no reading yet
        float?[] values = [50, 5, 90, 7];
        pc.Store.OnValues(new ValuesMessage(3, 0, 3_000, values, values, values));
        WpfApp.Settle();
        var power = Row(model, id);
        Assert.Equal(["Temperatures", "Load and use", "Power"], model.Groups.Select(g => g.Name));
        Assert.True(power.IsShown); // the card shows it by itself
        Assert.False(Row(model, late).IsShown);
        Assert.Equal("2 of 4 selected", model.Summary);
        Assert.False(load.IsShown); // what was chosen before stays
        Assert.Same(load, Row(model, load.Id));
        model.ApplyTo(spec);
        Assert.Equal([load.Id], spec.HiddenRows!);
        Assert.Null(spec.Rows);
        power.IsShown = false;
        model.ApplyTo(spec);
        Assert.Equal([load.Id, id], spec.HiddenRows!.Order(StringComparer.Ordinal).OrderBy(i => i != load.Id));
    });

    /// <summary>What the user switched is saved, whatever comes and goes meanwhile; the other rows are always as on the card.</summary>
    [Fact]
    public void WhatTheUserSwitched_Stays_WhileSensorsComeAndGo() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        SensorInfo[] loads = [S("P-Core #1", SensorKind.Load), S("P-Core #2", SensorKind.Load), S("CPU Package", SensorKind.Power)];
        SensorInfo[] both = [.. loads, S("P-Core #1", SensorKind.Temperature), S("P-Core #2", SensorKind.Temperature)];
        Read(pc, 2, loads);
        var spec = new TileSpec { Type = WidgetType.Devices };
        using var model = new ChooseReadingsViewModel(pc.Store, CpuCard(pc, spec), pc.Store.Sensors, spec);
        var (one, two, power) = (Row(model, loads[0].Id), Row(model, loads[1].Id), Row(model, loads[2].Id));
        Assert.Equal([one, two], model.Groups.Single(g => g.Name == "Cores").Rows);
        var name = one.Name;
        one.IsShown = false;
        power.IsShown = false;

        Read(pc, 3, both); // the temperatures are the cores' entries now
        Assert.Equal(both[3..].Select(s => s.Id), model.Groups.Single(g => g.Name == "Cores").Rows.Select(r => r.Id));
        Assert.Equal([one, two], model.Groups.Single(g => g.Name == "Load and use").Rows);
        Assert.NotEqual(name, one.Name);
        Assert.Equal($"{one.Name}, Load and use", one.Spoken);
        Assert.False(two.IsShown); // it wasn't touched: it follows

        Read(pc, 4, loads[..2]); // and gone again, with the power
        Assert.Equal((false, true, name), (one.IsShown, two.IsShown, one.Name));
        Assert.True(power.IsGone && !power.IsShown);
        model.ApplyTo(spec);
        Assert.Equal([one.Id, power.Id], spec.HiddenRows!.OrderBy(id => id != one.Id));
        Assert.Null(spec.Rows);
    });

    [Fact]
    public void ARowChosenOnce_ThatIsGone_CanBeSwitchedOff() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        var clock = Pc.Id(Cpu, "P-Core #1", SensorKind.Clock);
        var spec = new TileSpec { Type = WidgetType.Devices, Rows = [clock] };
        using var model = new ChooseReadingsViewModel(pc.Store, CpuCard(pc, spec), pc.Store.Sensors, spec);
        Row(model, clock).IsShown = false;
        Catalog(pc, 2, S("CPU Package", SensorKind.Temperature));
        model.ApplyTo(spec);
        Assert.Null(spec.Rows);
        Assert.Null(spec.HiddenRows);
    });

    [Fact]
    public void AFanThatStartsToTurn_IsTicked_AsOnTheCard() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        const string Chip = "lhm:/lpc/0";
        SensorInfo[] sensors = [.. new[] { ("CPU", SensorKind.Temperature), ("System Fan #1", SensorKind.Fan) }.Select(s => new SensorInfo(Pc.Id(Chip, s.Item1, s.Item2), Chip, s.Item1, s.Item2, "", "lhm", null))];
        pc.Store.ApplyCatalog(new SensorCatalog(2, [new HardwareInfo(Chip, "Nuvoton", HardwareKind.SuperIo, null, "lhm")], sensors));
        Values(pc, 2, 40, 0);
        var spec = new TileSpec { Type = WidgetType.Devices };
        using var model = new ChooseReadingsViewModel(pc.Store, DeviceCards.Build(DeviceReadings.Of(pc.Store), spec).Single(), pc.Store.Sensors, spec);
        Assert.False(Row(model, sensors[1].Id).IsShown);
        Values(pc, 2, 40, 900);
        Assert.True(Row(model, sensors[1].Id).IsShown);
        model.ApplyTo(spec);
        Assert.Equal((null, null), (spec.Rows, spec.HiddenRows));
    });

    private static void Read(Pc pc, int version, params SensorInfo[] sensors)
    {
        Catalog(pc, version, sensors);
        Values(pc, version, [.. sensors.Select(_ => (float?)50)]);
    }

    private static void Values(Pc pc, int version, params float?[] values)
    {
        pc.Store.OnValues(new ValuesMessage(version, 0, DateTimeOffset.Now.ToUnixTimeMilliseconds(), values, values, values));
        WpfApp.Settle();
    }

    [Fact]
    public void ChoosingRows_NeedsOneThatIsThere() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        var spec = new TileSpec { Type = WidgetType.Devices };
        using var model = new ChooseReadingsViewModel(pc.Store, CpuCard(pc, spec), pc.Store.Sensors, spec);
        foreach (var group in model.Groups)
        {
            group.All = false;
        }

        Row(model, Pc.Id(Cpu, "CPU Total", SensorKind.Load)).IsShown = true;
        Assert.True(model.CanApply);
        Catalog(pc, 2, S("CPU Package", SensorKind.Temperature));
        Assert.False(model.CanApply);
        Assert.StartsWith("What is selected", model.Summary, StringComparison.Ordinal);
        Catalog(pc, 3, S("CPU Total", SensorKind.Load));
        Assert.True(model.CanApply);
    });

    [Fact]
    public void Colors_AreInTheTileAtOnce_AndCancelPutsThemBack() => WpfApp.Run(true, () =>
    {
        var spec = new TileSpec { Type = WidgetType.Devices, KindColours = new() { ["Later"] = "#123456", ["Fan"] = "#010203" } };
        var before = spec.KindColours;
        var previews = 0;
        Assert.All(new ReadingColoursViewModel(new TileSpec(), () => { }).Rows, r => Assert.False(r.IsOwn)); // every default is one of the swatches
        var model = new ReadingColoursViewModel(spec, () => previews++);
        Assert.Equal(Enum.GetValues<ReadingColour>().Select(k => ReadingColours.NameOf(k)), model.Rows.Select(r => r.Name));
        var fan = model.Rows.Single(r => r.Kind == ReadingColour.Fan);
        Assert.Equal(("#010203", true), (fan.Hex, fan.IsOwn));

        var temperature = model.Rows.Single(r => r.Kind == ReadingColour.Temperature);
        Assert.Equal("Orange", temperature.Swatches.Single(s => s.IsChosen).Name);
        temperature.Swatches[1].IsChosen = true;
        Assert.Equal((1, "#70baff"), (previews, ReadingColours.For(spec, SensorKind.Temperature).ToLowerInvariant()));
        temperature.Swatches.Single(s => s.Name == "Orange").IsChosen = true;
        Assert.False(spec.KindColours!.ContainsKey("Temperature")); // the default isn't saved
        Assert.Equal("#123456", spec.KindColours["Later"]);

        model.IsOne = true;
        Assert.Single(model.Rows).Own.HexText = "c02040";
        Assert.Equal("#c02040", spec.OneColour);
        Assert.Equal("#010203", spec.KindColours!["Fan"]); // kept for the way back

        model.ResetCommand.Execute(null);
        Assert.Null(spec.OneColour);
        Assert.Equal(["Later"], spec.KindColours!.Keys);
        Assert.Equal(6, previews + 1);

        model.Cancel();
        Assert.Same(before, spec.KindColours);
        Assert.Equal(6, previews);
    });

    [Fact]
    public void TheColorsWindow_HasASwatchPerColor_ThatSaysWhatItIs() => WpfApp.Run(true, () =>
    {
        var model = new ReadingColoursViewModel(new TileSpec { Type = WidgetType.Devices }, () => { });
        Show(new ReadingColoursWindow(model), window =>
        {
            var name = ReadingColours.NameOf(ReadingColour.Temperature);
            var dots = All<RadioButton>(window).Where(r => r.DataContext is ReadingSwatch s && s.Group == name).ToList();
            Assert.Equal(8, dots.Count);
            Assert.Equal($"{name}, orange", AutomationProperties.GetName(Assert.Single(dots, d => d.IsChecked == true)));
            dots[2].IsChecked = true;
            Assert.Same(dots[2], Assert.Single(dots, d => d.IsChecked == true));
            Assert.Equal("Teal", model.Rows[0].Swatches.Single(s => s.IsChosen).Name);
            model.Rows[0].Hex = "#123456";
            Assert.DoesNotContain(dots, d => d.IsChecked == true);
            All<RadioButton>(window).Single(r => Equals(r.Content, "One color")).IsChecked = true;
            Assert.True(model.IsOne);
            window.UpdateLayout();
            Assert.Equal(8, All<RadioButton>(window).Count(r => r.DataContext is ReadingSwatch));
        });
    });

    [Fact]
    public void AReading_IsShownLarge_WithItsLimits_AndPastOneInItsColour() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        var sensor = Fill(pc, last: 70);
        SensorItem? asked = null;
        using var model = new ReadingDetailViewModel(pc.Store, sensor, Brushes.Orange) { EditLimits = s => asked = s };
        Show(new ReadingDetailWindow(model, hasHistory: true), window =>
        {
            var chart = Assert.Single(All<RangeChart>(window));
            Assert.Equal(300_000, chart.ToUnixMs - chart.FromUnixMs);
            Assert.InRange(model.Lines[0].Line.Points.Count, 290, 302);
            Assert.Equal([85d, 95d], model.Limits.Select(l => l.Value));
            Assert.Same(Brushes.Orange, window.FindResource("Skin.Series.0"));
            Assert.Equal("Warns at 85, critical from 95", model.LimitText);
            All<RadioButton>(window).Single(r => Equals(r.Content, "1 hour")).IsChecked = true;
            Assert.Equal(3_600_000, chart.ToUnixMs - chart.FromUnixMs);
            Assert.InRange(model.Lines[0].Line.Points.Count, 200, 602);

            sensor.Update(97, 60, 97, sensor.History.LastTime + 1000);
            Assert.Same(SkinManager.Brush("Skin.Critical"), window.FindResource("Skin.Series.0"));
            Assert.Equal(97, model.Lines[0].Line.Highest!.Value.High);
            Assert.Equal("Critical", model.StateText);
            var number = Assert.Single(All<TextBlock>(window), t => t.Inlines.OfType<Run>().Any(r => r.Text == "97"));
            Assert.All(number.Inlines.OfType<Run>(), r => Assert.Same(SkinManager.Brush("Skin.Critical"), r.Foreground));
            sensor.Update(70, 60, 97, sensor.History.LastTime + 1000);
            WpfApp.Settle();
            Assert.Equal([SkinManager.Brush("Skin.Text"), SkinManager.Brush("Skin.TextMuted")], number.Inlines.OfType<Run>().Select(r => r.Foreground));
            Assert.False(model.Lines[0].IsStopped);
            sensor.History.HasEnded = true; // the readings of every sensor stopped
            Assert.True(model.Lines[0].IsStopped);
            Button(window, "Limits…").Command.Execute(null);
            Assert.Same(sensor, asked);
            Assert.True(Button(window, "Open in History").IsVisible);
        });
    });

    [Fact]
    public void AReadingWithoutItsSensor_KeepsTheGraph_AndGoesOnWhenItIsBack() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        var sensor = Fill(pc, last: 70);
        using var model = new ReadingDetailViewModel(pc.Store, sensor, Brushes.Orange) { EditLimits = _ => { } };
        Show(new ReadingDetailWindow(model), window =>
        {
            Assert.False(All<Button>(window).Single(b => Equals(b.Content, "Open in History")).IsVisible); // no way there: no button
            Catalog(pc, 2, S("CPU Package", SensorKind.Power)); // the others are gone
            window.UpdateLayout();
            Assert.Null(model.Sensor);
            Assert.StartsWith("Not found", model.StateText, StringComparison.Ordinal);
            Assert.False(Button(window, "Limits…").IsEnabled);
            Assert.True(model.Lines[0].IsStopped);
            Assert.NotEmpty(model.Lines[0].Line.Points);

            Catalog(pc, 3, S("CPU Package", SensorKind.Temperature));
            var back = pc.Store.SensorsById[sensor.Id];
            back.Update(71, 60, 71, back.History.LastTime + 5000);
            Assert.Same(back, model.Sensor);
            Assert.Equal("", model.StateText);
            Assert.False(model.Lines[0].IsStopped);
            Assert.Equal(71, model.Lines[0].Line.Points[^1].Average);
        });
    });

    [Fact]
    public void AReading_IsInFahrenheit() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        var sensor = Fill(pc, last: 50);
        using var model = new ReadingDetailViewModel(pc.Store, sensor, Brushes.Orange);
        Show(new ReadingDetailWindow(model), window =>
        {
            pc.Store.TemperatureUnit = TemperatureUnit.Fahrenheit;
            WpfApp.Settle();
            Assert.Equal(("122", TemperatureUnit.Fahrenheit), (model.Bar.Number, Assert.Single(All<RangeChart>(window)).TemperatureUnit));
            Assert.EndsWith("°F", model.Peak, StringComparison.Ordinal);
            Assert.Contains("185", model.LimitText, StringComparison.Ordinal);
        });
    });

    /// <summary>An hour of readings, one per second.</summary>
    private static SensorItem Fill(Pc pc, float last)
    {
        var sensor = pc[Cpu, "CPU Package", SensorKind.Temperature];
        var now = DateTimeOffset.Now.ToUnixTimeMilliseconds();
        long[] times = [.. Enumerable.Range(0, 3601).Select(i => now + 1000 - ((3600 - i) * 1000L))];
        sensor.History.Backfill(times, [.. times.Select((_, i) => (float?)(i == 3600 ? last : 60 + (8 * Math.Sin(i / 60.0))))]);
        sensor.Update(last, 52, Math.Max(68, last), now + 2000);
        return sensor;
    }

    private static SensorInfo S(string name, SensorKind kind) => new(Pc.Id(Cpu, name, kind), Cpu, name, kind, "", "lhm", null);

    private static void Catalog(Pc pc, int version, params SensorInfo[] sensors) =>
        pc.Store.ApplyCatalog(new SensorCatalog(version, [new HardwareInfo(Cpu, "Intel Core i9-14900K", HardwareKind.Cpu, null, "lhm")], sensors));

    private static void Show(Window window, Action<Window> look)
    {
        (window.Left, window.Top, window.ShowActivated, window.WindowStartupLocation) = (-10000, -10000, false, WindowStartupLocation.Manual);
        using var errors = new BindingErrors();
        window.Show();
        WpfApp.Settle();
        look(window);
        window.Close();
        BindingErrors.AssertNone(errors.Found.Where(e => !BindingErrors.IsWpfsOwn(e)));
    }

    private static Button Button(DependencyObject root, string text) => Assert.Single(All<Button>(root), b => Equals(b.Content, text));

    private static IEnumerable<T> All<T>(DependencyObject root)
        where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T found)
            {
                yield return found;
            }

            foreach (var inner in All<T>(child))
            {
                yield return inner;
            }
        }
    }
}
