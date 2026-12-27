using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using SpaceDeck.App.Services;
using SpaceDeck.App.ViewModels;
using SpaceDeck.App.Views;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Readings;

namespace SpaceDeck.App.Tests;

/// <summary>A section as a dashboard group, over a whole PC.</summary>
public sealed class PartLookTests
{
    private const string Cpu = "lhm:/intelcpu/0";
    private const string Card = "lhm:/gpu-nvidia/0";
    private const string Ram = "lhm:/ram";
    private const string SecondStick = "lhm:/memory/dimm/3";
    private const string Board = "lhm:/lpc/nct6687d/0";
    private const string Cooler = "lianli:/LianLi/0";

    private sealed class Pc : IDisposable
    {
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "SpaceDeck.App.Tests." + Guid.NewGuid().ToString("N"));
        private readonly string _previous = AppSettings.Directory;
        private readonly CollectorClient _client = new("SpaceDeck.App.Tests.None");

        public Pc(params (string Hardware, string Name, SensorKind Kind, float? Value)[] sensors)
        {
            AppSettings.UseDirectory(_folder);
            Store = new SensorStore(_client, new AppSettings(), new SensorCustomizationService());
            ReadingStates.Attach(Store);
            HardwareInfo[] hardware =
            [
                new(Cpu, "Intel Core i9-14900K", HardwareKind.Cpu, null, "lhm"),
                new(Card, "NVIDIA GeForce RTX 3060 Ti", HardwareKind.Gpu, null, "lhm"),
                new(Ram, "Total Memory", HardwareKind.Memory, null, "lhm"),
                new(SecondStick, "Memory module #3", HardwareKind.Memory, null, "lhm"),
                new(Board, "Nuvoton NCT6687D", HardwareKind.SuperIo, null, "lhm"),
                new(Cooler, "Lian Li GA II LCD", HardwareKind.Cooler, null, "lianli"),
                new(Supply, "Corsair HX1000i", HardwareKind.Psu, null, "lhm"),
            ];
            Store.ApplyCatalog(new SensorCatalog(1, [.. hardware.Where(h => sensors.Any(s => s.Hardware == h.Id))],
                [.. sensors.Select(s => new SensorInfo(Id(s.Hardware, s.Name, s.Kind), s.Hardware, s.Name, s.Kind, "", "lhm", s.Kind == SensorKind.Voltage ? VoltageRails.InferNominal(s.Name) : null))]));
            Store.ShowSettling(false);
            foreach (var (id, name, kind, value) in sensors)
            {
                if (value is { } v)
                {
                    Set(id, name, kind, v);
                }
            }
        }

        public SensorStore Store { get; }

        public SensorItem this[string hardware, string name, SensorKind kind] => Store.SensorsById[Id(hardware, name, kind)];

        public void Set(string hardware, string name, SensorKind kind, float value, float? max = null) =>
            this[hardware, name, kind].Update(value, value, max ?? value, DateTimeOffset.Now.ToUnixTimeMilliseconds());

        private static string Id(string hardware, string name, SensorKind kind) => $"{hardware}/{kind}/{name}";

        public void Dispose()
        {
            _client.Dispose();
            AppSettings.UseDirectory(_previous);
            if (Directory.Exists(_folder))
            {
                Directory.Delete(_folder, recursive: true);
            }
        }
    }

    private static TileSpec Part(string section) => new() { Type = WidgetType.Section, Section = section, Layout = SectionLayouts.Part };

    private static Pc Processor() => new(
        (Cpu, "P-Core #1", SensorKind.Clock, 5677), (Cpu, "P-Core #2", SensorKind.Clock, 5677), (Cpu, "E-Core #1", SensorKind.Clock, 4382), (Cpu, "E-Core #2", SensorKind.Clock, 996),
        (Cpu, "P-Core #1", SensorKind.Temperature, 27), (Cpu, "P-Core #2", SensorKind.Temperature, 29), (Cpu, "E-Core #1", SensorKind.Temperature, 28), (Cpu, "E-Core #2", SensorKind.Temperature, 28),
        (Cpu, "CPU Package", SensorKind.Temperature, 30), (Cpu, "CPU Total", SensorKind.Load, 6), (Cpu, "CPU Package", SensorKind.Power, 7),
        (Board, "Vcore", SensorKind.Voltage, 1.068f));

    [Fact]
    public void AProcessor_HasThreeBigNumbers_ItsCoresByKind_AndVcore() => WpfApp.Run(true, () =>
    {
        using var pc = Processor();
        using var tile = new SectionTile(Part("cpu"), pc.Store);
        var part = tile.Part;
        Assert.Equal(("CPU", "Core i9-14900K"), (part.PartName, part.DeviceName));
        Assert.Equal(["Temperature", "Load", "Power"], part.Big.Select(r => r.Key));
        Assert.Equal(["30 °C", "6 %", "7 W"], part.Big.Select(r => r.Bar.Text));
        Assert.All(part.Big, r => Assert.True(r is { ShowsBar: true, ShowsNumber: true, ShowsPeak: true }));
        var vcore = Assert.Single(part.Rows);
        Assert.Equal(("Vcore", false, "1.068 V"), (vcore.Key, vcore.ShowsBar, vcore.Bar.Text));

        Assert.Equal(["P-cores", "E-cores"], part.CoreGroups.Select(g => g.Title));
        var (p, e) = (part.CoreGroups[0], part.CoreGroups[1]);
        Assert.Equal(("up to 5,677 MHz", "up to 4,382 MHz"), (p.ClockText, e.ClockText));
        Assert.Equal(["1", "2"], p.Cores.Select(c => c.Number));
        Assert.Equal([false, true], p.Cores.Select(c => c.IsHottest));
        Assert.All(e.Cores, c => Assert.False(c.IsHottest)); // both the same

        pc.Set(Cpu, "P-Core #1", SensorKind.Temperature, 40, max: 50);
        Assert.Equal([true, false], p.Cores.Select(c => c.IsHottest));
        Assert.Equal("Peak 50 °C", p.PeakText);
        pc.Store.TemperatureUnit = TemperatureUnit.Fahrenheit;
        Assert.Equal(("Peak 122 °F", "86 °F"), (p.PeakText, part.Big[0].Bar.Text));
    });

    [Fact]
    public void ACorePastTheProcessorsLimit_IsTheStateOfTheGroup() => WpfApp.Run(true, () =>
    {
        using var pc = Processor();
        using var tile = new SectionTile(Part("cpu"), pc.Store);
        var part = tile.Part;
        Assert.Equal(BarState.Normal, part.State);
        pc[Cpu, "CPU Package", SensorKind.Temperature].Rule = new AlertRule { SensorId = "x", WarningAbove = 85, CriticalAbove = 95 };
        pc.Set(Cpu, "P-Core #2", SensorKind.Temperature, 97);
        Assert.Equal((BarState.Normal, BarState.Critical), (part.CoreGroups[0].Cores[0].Temperature!.State, part.CoreGroups[0].Cores[1].Temperature!.State));
        Assert.Equal(BarState.Critical, part.State);

        pc[Cpu, "CPU Package", SensorKind.Temperature].Rule = new AlertRule { SensorId = "x", Enabled = false };
        Assert.Equal(BarState.Normal, part.State);

        tile.Dispose();
        pc.Set(Cpu, "P-Core #1", SensorKind.Temperature, 99);
        Assert.False(part.CoreGroups[0].Cores[0].IsHottest); // nothing listens any more
    });

    [Fact]
    public void AnAmdProcessor_HasOneKindOfCore_WithoutTemperatures() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc([(Cpu, "Core (Tctl/Tdie)", SensorKind.Temperature, 61), .. Enumerable.Range(1, 32).Select(i => (Cpu, $"Core #{i}", SensorKind.Clock, (float?)4500))]);
        using var tile = new SectionTile(Part("cpu"), pc.Store);
        var cores = Assert.Single(tile.Part.CoreGroups);
        Assert.Equal(("Cores", 32, "up to 4,500 MHz", ""), (cores.Title, cores.Cores.Count, cores.ClockText, cores.PeakText));
        Assert.Equal("32", cores.Cores[31].Number);
        Assert.Null(cores.Cores[0].Temperature);
        Assert.Equal(["Temperature"], tile.Part.Big.Select(r => r.Key));
    });

    [Fact]
    public void TheUsersChoices_DecideAlone() => WpfApp.Run(true, () =>
    {
        using var pc = Processor();
        var spec = Part("cpu");
        (spec.BigRows, spec.RowOrder, spec.HiddenRows) = (["Load"], ["Power", "Temperature"], ["E-cores"]);
        (spec.Labels, spec.PeakRows, spec.BarRows, spec.BarNumberRows) = (new() { ["Power"] = "Watts", ["P-cores"] = "Fast ones" }, ["Power"], ["Power", "Vcore"], []);
        using var tile = new SectionTile(spec, pc.Store);
        var part = tile.Part;
        var load = Assert.Single(part.Big);
        Assert.Equal(("Load", false, true, false), (load.Key, load.ShowsBar, load.ShowsNumber, load.ShowsPeak));
        Assert.Equal(["Watts", "Temperature", "Vcore"], part.Rows.Select(r => r.Label));
        Assert.Equal((true, false, true), (part.Rows[0].ShowsBar, part.Rows[0].ShowsNumber, part.Rows[0].ShowsPeak));
        Assert.False(part.Rows[2].ShowsBar);
        var group = Assert.Single(part.CoreGroups);
        Assert.Equal(("Fast ones", ""), (group.Title, group.PeakText));
    });

    [Fact]
    public void ACard_IsInTheOrderOfItsPicture_WithItsMemoryInGb() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(
            (Card, "GPU Core", SensorKind.Temperature, 45), (Card, "GPU Hot Spot", SensorKind.Temperature, 66), (Card, "GPU Core", SensorKind.Load, 51),
            (Card, "GPU Core", SensorKind.Clock, 1155), (Card, "GPU Memory", SensorKind.Clock, 9502), (Card, "GPU Memory Used", SensorKind.SmallData, 7270), (Card, "GPU Memory Total", SensorKind.SmallData, 8192),
            (Card, "GPU Package", SensorKind.Power, 95), (Card, "GPU Fan", SensorKind.Fan, 858));
        using var tile = new SectionTile(Part("gpu"), pc.Store);
        var part = tile.Part;
        Assert.Equal(("Graphics card", "RTX 3060 Ti"), (part.PartName, part.DeviceName));
        Assert.Equal(["Temperature", "Hot spot", "Load"], part.Big.Select(r => r.Key));
        Assert.Equal(["VRAM used", "Power", "Fan", "Core clock", "Memory clock"], part.Rows.Select(r => r.Key));
        Assert.Equal([true, true, true, false, false], part.Rows.Select(r => r.ShowsBar));
        Assert.Equal([true, true, true, true, false], part.Rows.Select(r => r.ShowsPeak));
        pc.Set(Card, "GPU Memory Used", SensorKind.SmallData, 7270);
        Assert.Equal(("7.1 of 8 GB", "Peak 7.1"), (part.Rows[0].Bar.RowText, part.Rows[0].Bar.PeakText));

        var gone = Part("gpu");
        (gone.Hardware, gone.HardwareName) = ("lhm:/gpu-nvidia/7", "NVIDIA GeForce GT 1030");
        using var missing = new SectionTile(gone, pc.Store);
        Assert.Equal(("Graphics card", 0, 0, ReadingStateKind.NotFound), (missing.Part.PartName, missing.Part.Big.Count, missing.Part.Rows.Count, missing.State.Kind));
    });

    private static Pc CooledPc() => new(
        (Cooler, "Coolant", SensorKind.Temperature, 26), (Cooler, "Pump", SensorKind.Fan, 2127),
        (Board, "System Fan #1", SensorKind.Fan, 0), (Board, "System Fan #1", SensorKind.Control, 0), (Board, "System Fan #2", SensorKind.Fan, 794), (Board, "System Fan #2", SensorKind.Control, 40),
        (Board, "+5V", SensorKind.Voltage, 5.01f), (Board, "Vcore", SensorKind.Voltage, 1.1f), (Board, "CMOS Battery", SensorKind.Voltage, 3.152f), (Board, "+12V", SensorKind.Voltage, 12.264f));

    [Fact]
    public void Cooling_HasTheCoolantThePumpAndTheFansThatTurn() => WpfApp.Run(true, () =>
    {
        using var pc = CooledPc();
        using var tile = new SectionTile(Part("cooling"), pc.Store);
        var part = tile.Part;
        Assert.Equal(("Cooling", "Lian Li GA II LCD", "bars to full speed"), (part.PartName, part.DeviceName, part.ScaleNote));
        Assert.Equal(["Coolant", "Pump", "System Fan #2"], part.Rows.Select(r => r.Key));

        // Something was connected to the first header, or a quiet fan turned for the first time.
        var changes = new List<string?>();
        part.PropertyChanged += (_, e) => changes.Add(e.PropertyName);
        part.CheckHeaders();
        Assert.Empty(changes);
        pc.Set(Board, "System Fan #1", SensorKind.Fan, 600);
        part.CheckHeaders();
        Assert.Contains(nameof(PartLook.Rows), changes);
        Assert.Equal(["Coolant", "Pump", "System Fan #1", "System Fan #2"], part.Rows.Select(r => r.Key));

        // It stops again on purpose: it stays, and says so.
        pc.Set(Board, "System Fan #1", SensorKind.Fan, 0, max: 600);
        part.CheckHeaders();
        Assert.Equal("0 RPM, stopped", part.Rows[2].Bar.RowText);
    });

    /// <summary>The board's header isn't the cooler's own pump; its choices stay with the name they were saved by.</summary>
    [Fact]
    public void TheMotherboardsPumpHeader_IsNamedAsWhatItIs() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc((Cooler, "Pump", SensorKind.Fan, 2127), (Board, "Pump Fan", SensorKind.Fan, 2100), (Board, "Pump Fan", SensorKind.Control, 100));
        var header = pc[Board, "Pump Fan", SensorKind.Fan].Id;
        Assert.Equal([("Pump", "Cooler pump"), ("Pump Fan", "Board pump")], Rows(Part("cooling")));
        var choices = new ChooseRowsViewModel(pc.Store, Part("cooling"), "Cooling");
        Assert.Equal(["Cooler pump", "Board pump"], choices.Rows.Select(r => r.Name));
        choices.Rows[0].HasPeak = false;
        Assert.Null(choices.Result().Labels);

        // The user's names win: the tile's and the sensor's, but not a second "Pump".
        var own = Part("cooling");
        (own.Labels, own.HiddenRows) = (new() { ["Pump Fan"] = "Radiator" }, ["Pump"]);
        Assert.Equal([("Pump Fan", "Radiator")], Rows(own));
        pc.Store.Customizations.Set(header, new() { Name = "Loop" });
        Assert.Equal([("Pump", "Cooler pump"), ("Loop", "Loop")], Rows(Part("cooling")));
        pc.Store.Customizations.Set(header, new() { Name = "Pump" });
        Assert.Equal([("Pump", "Cooler pump"), ("Pump Fan", "Board pump")], Rows(Part("cooling"))); // keys of their own: hiding one leaves the other

        // The user's name for the cooler's pump is kept in its row too.
        pc.Store.Customizations.Set(pc[Cooler, "Pump", SensorKind.Fan].Id, new() { Name = "Loop pump" });
        Assert.Equal(("Pump", "Loop pump"), Rows(Part("cooling"))[0]);
        pc.Store.Customizations.Set(pc[Cooler, "Pump", SensorKind.Fan].Id, null);

        // The same name in a list of sensors and on a tile, also on one that 0.3.0 saved with its word for it; the user's own stay.
        var fan = pc[Board, "Pump Fan", SensorKind.Fan];
        Assert.Equal("Pump", fan.ListName);
        pc.Store.Customizations.Set(header, null);
        Assert.Equal(("Board pump", "Cooler pump"), (fan.ListName, pc[Cooler, "Pump", SensorKind.Fan].ListName));
        Assert.Equal(["Board pump", "Board pump", "Radiator"], new[] { null, "Motherboard pump", "Radiator" }.Select(TitleOf));
        SpaceDeck.App.Themes.SkinManager.Apply("MonochromeDark", newLook: false);
        Assert.Equal(("Pump Fan", "Motherboard pump"), (fan.ListName, TitleOf("Motherboard pump")));

        string TitleOf(string? saved)
        {
            using var tile = new TileViewModel(new TileSpec { Type = WidgetType.Sparkline, Title = saved, Sensors = [header] }, pc.Store, null!);
            return tile.Title;
        }

        (string, string)[] Rows(TileSpec spec)
        {
            using var tile = new SectionTile(spec, pc.Store);
            return [.. tile.Part.Rows.Select(r => (r.Key, r.Label))];
        }
    });

    [Fact]
    public void AMemoryStick_HasOneName_InTheNewLook() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc((Ram, "DIMM #1", SensorKind.Temperature, 40), (Ram, "DIMM #3", SensorKind.Temperature, 41));
        SensorItem[] sticks = [pc[Ram, "DIMM #1", SensorKind.Temperature], pc[Ram, "DIMM #3", SensorKind.Temperature]];
        MemoryModule[] slots = [new(2, "", "", "", 0), new(4, "", "", "", 0)];
        Assert.Equal(["DIMM 2", "DIMM 4"], Sections.StickLabels(sticks, slots));
        Assert.Equal([null, null], Sections.StickLabels(sticks, [])); // not known which is where
        pc.Store.Customizations.Set(sticks[0].Id, new() { Name = "Top stick" });
        Assert.Equal(["Top stick", "DIMM 4"], Sections.StickLabels(sticks, slots));
        SpaceDeck.App.Themes.SkinManager.Apply("MonochromeDark", newLook: false);
        Assert.Equal([null, null], Sections.StickLabels(sticks, slots));
    });

    [Fact]
    public void ACoolersOtherTemperature_IsNotTheCoolant() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc((Cooler, "Temperature #1", SensorKind.Temperature, 40), (Cooler, "Pump", SensorKind.Fan, null));
        using var tile = new SectionTile(Part("cooling"), pc.Store);
        var pump = Assert.Single(tile.Part.Rows);
        Assert.Equal(("Pump", "No reading", false), (pump.Key, pump.Bar.RowText, pump.Bar.IsLive));
    });

    /// <summary>The classic look keeps that row, by the sensor's own name; its choices stay with the key.</summary>
    [Theory]
    [InlineData("Temperature #1", "Temperature #1")]
    [InlineData("Coolant", "Coolant")]
    public void InTheClassicLook_ACoolersOtherTemperature_IsNotCalledCoolant(string sensor, string label) => WpfApp.Run(false, () =>
    {
        using var pc = new Pc((Cpu, "CPU Package", SensorKind.Temperature, 50), (Cooler, sensor, SensorKind.Temperature, 40));
        var spec = new TileSpec { Type = WidgetType.Section, Section = "cpu", Rows = ["coolant"] };
        using var tile = new SectionTile(spec, pc.Store);
        Assert.Equal([("Coolant", label)], tile.Rows.Select(r => (r.Key, r.Label)));
    });

    private const string Supply = "lhm:/psu/0";

    [Fact]
    public void ARailOnlyThePowerSupplyReports_Stays() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc((Board, "+12V", SensorKind.Voltage, 12.1f), (Board, "5VSB", SensorKind.Voltage, 5.1f),
            (Supply, "+12V", SensorKind.Voltage, 12.2f), (Supply, "+5V", SensorKind.Voltage, 5.02f));
        using var tile = new SectionTile(Part("voltages"), pc.Store);
        Assert.Equal(["12.100 V", "5.100 V", "5.020 V"], tile.Part.Rows.Select(r => r.Bar.Text));
    });

    [Fact]
    public void SticksWithDifferentLimits_AreNotWithoutOne() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc((Ram, "DIMM #1", SensorKind.Temperature, 40), (SecondStick, "DIMM #3", SensorKind.Temperature, 41));
        pc[Ram, "DIMM #1", SensorKind.Temperature].Rule = new AlertRule { SensorId = "a", WarningAbove = 55 };
        pc[SecondStick, "DIMM #3", SensorKind.Temperature].Rule = new AlertRule { SensorId = "b", WarningAbove = 60 };
        using var tile = new SectionTile(Part("memory"), pc.Store);
        Assert.Contains("own limits per stick", tile.Part.ScaleNote, StringComparison.Ordinal);
        Assert.DoesNotContain("no limit set", tile.Part.ScaleNote, StringComparison.Ordinal);
    });

    [Fact]
    public void Voltages_AreTheRailsAndTheBattery_WithoutVcore() => WpfApp.Run(true, () =>
    {
        using var pc = CooledPc();
        using var tile = new SectionTile(Part("voltages"), pc.Store);
        var part = tile.Part;
        Assert.Equal(["+12V", "+5V", "CMOS battery"], part.Rows.Select(r => r.Key));
        Assert.Equal([true, true, false], part.Rows.Select(r => r.ShowsBar));
        Assert.Equal([true, true, false], part.Rows.Select(r => r.Bar.IsDeviation));
        Assert.Equal(("12.264 V", "bars run from −8 to +8 %"), (part.Rows[0].Bar.Text, part.ScaleNote));
    });

    [Fact]
    public void Memory_SaysHowMuchThereIs_AndHasNoBarForWhatIsFree() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc((Ram, "Memory Used", SensorKind.Data, 33.5f), (Ram, "Memory Available", SensorKind.Data, 14.2f), (Ram, "Memory", SensorKind.Load, 70));
        using var tile = new SectionTile(Part("memory"), pc.Store);
        var part = tile.Part;
        Assert.Equal("Memory", part.PartName);
        Assert.Equal(["Used", "Available"], part.Rows.Select(r => r.Key));
        Assert.Equal(["33.5 GB", "14.2 GB"], part.Rows.Select(r => r.Bar.Text));
        Assert.Equal([true, false], part.Rows.Select(r => r.ShowsBar));
        Assert.Equal("48 GB, warns at 80 %", part.ScaleNote);

        // Also before the first reading: the note decides how the group is laid out.
        using var early = new Pc((Ram, "Memory Used", SensorKind.Data, null), (Ram, "Memory Available", SensorKind.Data, null));
        using var waiting = new SectionTile(Part("memory"), early.Store);
        Assert.EndsWith("warns at 80 %", waiting.Part.ScaleNote, StringComparison.Ordinal);

        // Nothing there yet: that isn't "no limit set", which is said once a stick without one has been read.
        using var empty = new Pc();
        using var starting = new SectionTile(Part("memory"), empty.Store);
        Assert.DoesNotContain("limit", starting.Part.ScaleNote, StringComparison.Ordinal);
        using var bare = new Pc((Ram, "DIMM #1", SensorKind.Temperature, null));
        using var stick = new SectionTile(Part("memory"), bare.Store);
        Assert.DoesNotContain("limit", stick.Part.ScaleNote, StringComparison.Ordinal);
        bare.Set(Ram, "DIMM #1", SensorKind.Temperature, 40);
        Assert.EndsWith("no limit set", stick.Part.ScaleNote, StringComparison.Ordinal);
    });

    /// <summary>Updating changes nobody's sections: the new kinds and choices are only for those who set them.</summary>
    [Fact]
    public void TheSidebar_StaysAsItWas() => WpfApp.Run(true, () =>
    {
        using var pc = Processor();
        Assert.DoesNotContain(Sections.Available(pc.Store.Sensors), c => c.Kind == Sections.Cooling || c.Kind == Sections.Voltages);
        var spec = new TileSpec { Type = WidgetType.Section, Section = "cpu" };
        using var before = new SectionTile(spec, pc.Store);
        Assert.Equal(["P-Core 1", "P-Core 2", "E-Core 1", "E-Core 2", "Temperature", "Load", "Power"], before.Rows.Select(r => r.Key));
    });

    [Fact]
    public void AGroup_IsSizedByItsGrid_AndHasItsOwnOptions() => WpfApp.Run(true, () =>
    {
        using var pc = Processor();
        var spec = Part("cpu");
        Assert.Equal(8, Sections.FitRowSpan(Sections.Plan(spec, pc.Store.Sensors), spec)); // three columns wide: two big numbers a line
        spec.ColSpan = 6;
        Assert.InRange(Sections.FitRowSpan(Sections.Plan(spec, pc.Store.Sensors), spec), 6, 7); // all three on one line
        Assert.Equal(["name", "core_clock", "core_temp", "temp", "load", "power", "vcore"], Sections.Cpu.DefaultsFor(SectionLayouts.Part));
        Assert.Equal(["used", "free", "temps"], Sections.Memory.DefaultsFor(SectionLayouts.Part));
        Assert.Equal(Sections.Cpu.Defaults, Sections.Cpu.DefaultsFor(null));
        spec.Layout = null;
        var plan = Sections.Plan(spec, pc.Store.Sensors);
        Assert.Equal(Sections.FitRowSpan(plan, showTitle: true), Sections.FitRowSpan(plan, spec));
    });

    [Fact]
    public void APC_OffersTheGroupsItHas() => WpfApp.Run(true, () =>
    {
        using var pc = CooledPc();
        Assert.Equal([Sections.Cooling, Sections.Voltages], Sections.AvailableParts(pc.Store.Sensors).Select(c => c.Kind));
        using var other = Processor();
        Assert.Equal([Sections.Cpu], Sections.AvailableParts(other.Store.Sensors).Select(c => c.Kind)); // a Vcore alone is no voltage group
    });

    /// <summary>
    /// The sensors, the store and the static events live as long as the app: what a tile leaves behind there stays for good
    /// and works on with every reading. Tiles are made again after every edit, new sensor list and skin.
    /// </summary>
    [Fact]
    public void TilesMadeAgain_LeaveNoListenersBehind() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(
            (Cpu, "P-Core #1", SensorKind.Clock, 5677), (Cpu, "P-Core #1", SensorKind.Temperature, 27), (Cpu, "E-Core #1", SensorKind.Clock, 4382), (Cpu, "E-Core #1", SensorKind.Temperature, 28),
            (Cpu, "CPU Package", SensorKind.Temperature, 30), (Cpu, "CPU Total", SensorKind.Load, 6), (Cpu, "CPU Package", SensorKind.Power, 7),
            (Ram, "Memory Used", SensorKind.Data, 20), (Ram, "Memory Available", SensorKind.Data, 27),
            (Board, "System Fan #1", SensorKind.Fan, 900), (Board, "System Fan #2", SensorKind.Fan, 0), (Cooler, "Coolant", SensorKind.Temperature, 30));
        var package = pc[Cpu, "CPU Package", SensorKind.Temperature].Id;
        var document = new DashboardDocument
        {
            Tiles =
            [
                Part("cpu"), Part("memory"), Part("cooling"), new() { Type = WidgetType.Section, Section = "cpu" },
                new() { Type = WidgetType.BigNumber, Sensors = [package] }, new() { Type = WidgetType.CoreMap, Metric = "temperature" },
                new() { Type = WidgetType.ClosestToLimit }, new() { Type = WidgetType.ActiveWarnings },
            ],
        };
        var before = Listeners();
        var dashboard = new DashboardDocumentViewModel(document, new DashboardServices(pc.Store, null!, null!, null!, null!));
        Look();
        var used = Listeners();
        Assert.True(used > before);
        for (var i = 0; i < 3; i++)
        {
            dashboard.Rebuild();
            Look();
            Assert.Equal(used, Listeners());
        }

        dashboard.Dispose();
        Assert.Equal(before, Listeners());

        // What the views ask for.
        void Look()
        {
            foreach (var tile in dashboard.Tiles)
            {
                if (tile.Section is { } section)
                {
                    Assert.NotEmpty(section.Look.Rows);
                    Assert.NotNull(section.Part);
                }

                Assert.All(tile.Readings, r => Assert.NotNull(r.Bar));
                Assert.All(tile.CoreGroups.SelectMany(g => g.Cells), c => Assert.NotNull(c.Bar));
            }
        }

        int Listeners()
        {
            static int Of(Type type, string name, object? on) =>
                ((Delegate?)type.GetField(name, BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static)!.GetValue(on))?.GetInvocationList().Length ?? 0;
            return pc.Store.Sensors.Cast<ObservableObject>().Append(pc.Store).Sum(s => Of(typeof(ObservableObject), nameof(ObservableObject.PropertyChanged), s))
                + Of(typeof(SensorStore), nameof(SensorStore.ValuesApplied), pc.Store) + Of(typeof(SensorStore), nameof(SensorStore.CatalogApplied), pc.Store)
                + Of(typeof(ReadingStates), nameof(ReadingStates.FullLoadChanged), null) + Of(typeof(HighestSeenScale), nameof(HighestSeenScale.Learned), null)
                + Of(typeof(ActiveWarningsTile), "Attached", null);
        }
    });

    /// <summary>A cooler with a pump of its own beside the motherboard's header "Pump Fan", which the rows call "Board pump" (classic: "Motherboard pump").</summary>
    private static Pc TwoPumps() => new((Cooler, "Coolant", SensorKind.Temperature, 26), (Cooler, "Pump", SensorKind.Fan, 2127), (Board, "Pump Fan", SensorKind.Fan, 2900));

    private static TileSpec CoolingList() => new() { Type = WidgetType.Section, Section = "cooling" };

    [Fact]
    public void ARename_ToTheRowsKey_IsKept_AndToItsAutomaticNameIsNone() => WpfApp.Run(true, () =>
    {
        using var pc = TwoPumps();
        var choices = new SectionRowChoices(pc.Store);
        choices.Load(CoolingList());
        choices.Show(CoolingList());
        var header = choices.Rows.First(r => r.Automatic == "Pump Fan");
        Assert.Equal("Board pump", header.AutomaticName);
        Assert.Equal(["Pump Fan"], Labels(" Pump Fan ")!.Values);

        var spec = CoolingList();
        spec.Labels = Labels("Pump Fan");
        using var tile = new SectionTile(spec, pc.Store);
        Assert.Equal(["Coolant", "Cooler pump", "Pump Fan"], tile.Rows.Select(r => r.Label));

        Assert.Null(Labels("Board pump"));
        Assert.Null(Labels(" "));

        // The same once its option is switched off and the row isn't listed.
        header.Custom = "Pump Fan";
        choices.Show(null);
        Assert.Equal(["Pump Fan"], Applied()!.Keys);

        Dictionary<string, string>? Labels(string custom)
        {
            header.Custom = custom;
            return Applied();
        }

        Dictionary<string, string>? Applied()
        {
            var saved = CoolingList();
            choices.ApplyTo(saved);
            return saved.Labels;
        }
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void HidingAndShowing_SayTheNameOnTheTile(bool newLook) => WpfApp.Run(newLook, () =>
    {
        using var pc = TwoPumps();
        var folder = Path.Combine(Path.GetTempPath(), "SpaceDeck.App.Tests." + Guid.NewGuid().ToString("N"));
        try
        {
            var spec = CoolingList();
            spec.Labels = new(StringComparer.Ordinal) { ["Coolant"] = "Water", ["Gone"] = "Old fan" };
            var document = new DashboardDocument { Tiles = [spec] };
            using var dashboard = new DashboardDocumentViewModel(document, new DashboardServices(pc.Store, null!, new DashboardRepository(folder), null!, null!));
            var steps = new List<string?>();
            dashboard.Saved += (step, _) => steps.Add(step);
            dashboard.SetRowHidden(dashboard.Tiles[0], "Pump Fan", hidden: true);
            dashboard.SetRowHidden(dashboard.Tiles[0], "Coolant", hidden: true);
            dashboard.SetRowHidden(dashboard.Tiles[0], "Gone", hidden: true);

            var menu = SectionRowMenu.Items(dashboard, dashboard.Tiles[0], null).OfType<MenuItem>().First(i => i.Header is "Show hidden row");
            var pump = newLook ? "Board pump" : "Motherboard pump";
            Assert.Equal([pump, "Water", "Old fan", "Show all"], menu.Items.OfType<MenuItem>().Select(i => (string)i.Header));

            dashboard.SetRowHidden(dashboard.Tiles[0], "Pump Fan", hidden: false);
            Assert.Equal([$"hide {pump}", "hide Water", "hide Old fan", $"show {pump}"], steps);
            Assert.Equal(["Coolant", "Gone"], document.Tiles[0].HiddenRows!); // saved by the key as before
        }
        finally
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
    });

    [Fact]
    public void TheClassicEditor_ListsTheNameOnTheTile() => WpfApp.Run(false, () =>
    {
        using var pc = TwoPumps();
        var window = new TileEditorWindow(new TileEditorViewModel(pc.Store, CoolingList()));
        var content = (FrameworkElement)window.Content!;
        window.Content = null; // only what is in it: nothing appears on the screen
        NameScope.SetNameScope(content, NameScope.GetNameScope(window)); // its buttons look for the window by name
        var errors = WpfApp.Show(() =>
        {
            content.DataContext = window.DataContext;
            return content;
        }, 940, 1400, shown =>
        {
            Assert.Contains("Motherboard pump", Texts(shown));
        });
        BindingErrors.AssertNone(errors.Where(e => !BindingErrors.IsWpfsOwn(e)));
        window.Close();

        static IEnumerable<string> Texts(DependencyObject root) => Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(root))
            .Select(i => VisualTreeHelper.GetChild(root, i))
            .SelectMany(child => child is TextBlock text ? [text.Text] : Texts(child));
    });

    /// <summary>AMD has no temperature per core: the clocks stand at the edge, not beside a hole. The classic look keeps its columns.</summary>
    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 2)]
    public void CoresWithoutTemperatures_HaveNoColumnForThem(bool newLook, int columns) => WpfApp.Run(newLook, () =>
    {
        using var pc = new Pc((Cpu, "Core (Tctl/Tdie)", SensorKind.Temperature, 61), (Cpu, "Core #1", SensorKind.Clock, 4500), (Cpu, "Core #2", SensorKind.Clock, 4400));
        var spec = new TileSpec { Type = WidgetType.Section, Section = "cpu", Rows = ["core_clock", "core_temp", "temp"] };
        var rows = Sections.Plan(spec, pc.Store.Sensors).Rows;
        Assert.Equal([columns, columns, columns], rows.Select(r => r.Values.Count));
        Assert.Equal(["Core 1", "Core 2", "Temperature"], rows.Select(r => r.Label));
        Assert.Equal("Core (Tctl/Tdie)", rows[2].Values[^1]?.OriginalName);
    });

    [Theory]
    [InlineData("Core (SVI2 TFN)")]
    [InlineData("VDDCR")]
    public void ARyzensOwnVoltage_IsTheVcore_WhereTheBoardHasNone(string name) => WpfApp.Run(true, () =>
    {
        using var pc = new Pc((Cpu, "Core (Tctl/Tdie)", SensorKind.Temperature, 61), (Cpu, "Core #1 VID", SensorKind.Voltage, 0.4f), (Cpu, "VDDCR SoC", SensorKind.Voltage, 1.05f), (Cpu, name, SensorKind.Voltage, 1.1f));
        Assert.Equal(name, Sections.Plan(Part("cpu"), pc.Store.Sensors).Rows.Single(r => r.Key == "Vcore").Values[0]?.OriginalName);
        var rails = DefaultDashboard.Create(pc.Store.Sensors).Tiles.Single(t => t.Type == WidgetType.Rails);
        Assert.Equal([pc[Cpu, name, SensorKind.Voltage].Id], rails.Sensors);
    });

    [Fact]
    public void AnotherPartsTemperature_IsNeverCalledTheProcessors() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc((Cpu, "SoC", SensorKind.Temperature, 41), (Cpu, "GFX", SensorKind.Temperature, 42), (Cpu, "IOD Hotspot", SensorKind.Temperature, 43), (Cpu, "L3 (CCD1)", SensorKind.Temperature, 44));
        Assert.DoesNotContain(DefaultDashboard.Create(pc.Store.Sensors).Tiles, t => t.Title == "CPU");
        Assert.Null(DefaultDashboard.PickForCooler(pc.Store.Sensors, null).Cpu);
        Assert.Empty(DefaultDashboard.CreateStarter(Core.Dashboards.DashboardStarter.SquareScreen, pc.Store.Sensors).Document.Tiles);
    });

    [Fact]
    public void AnUnknownTemperatureOfTheProcessor_StillStandsForIt() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc((Cpu, "SoC", SensorKind.Temperature, 41), (Cpu, "Core #1", SensorKind.Temperature, 50));
        Assert.Equal("Core #1", DefaultDashboard.PickForCooler(pc.Store.Sensors, null).Cpu?.OriginalName);
    });

    /// <summary>The columns go by the sensors there are, not by whether they read something now.</summary>
    [Fact]
    public void IntelCoresWhoseTemperaturesAreBlank_KeepTheirColumn() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc((Cpu, "CPU Package", SensorKind.Temperature, 61), (Cpu, "P-Core #1", SensorKind.Clock, 5400), (Cpu, "P-Core #1", SensorKind.Temperature, null));
        var rows = Sections.Plan(new TileSpec { Type = WidgetType.Section, Section = "cpu", Rows = ["core_clock", "core_temp"] }, pc.Store.Sensors).Rows;
        Assert.Equal(2, Assert.Single(rows).Values.Count);
    });
}
