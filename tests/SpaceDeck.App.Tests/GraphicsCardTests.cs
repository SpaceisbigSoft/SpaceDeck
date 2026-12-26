using System.IO;
using System.Text;
using SpaceDeck.App.Services;
using SpaceDeck.App.ViewModels;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Protocol;

namespace SpaceDeck.App.Tests;

/// <summary>What the graphics cards of a PC show on new dashboards, in sections and in the sidebar builder: names as LibreHardwareMonitor has them.</summary>
public sealed class GraphicsCardTests
{
    private const string Nvidia = "lhm:/gpu-nvidia/0";
    private const string Intel = "lhm:/gpu-intel-integrated/8086_a780";
    private const string Card = "lhm:/gpu-amd/6";
    private const string Chip = "lhm:/gpu-amd/0";

    private sealed record Gpu(string Id, string Name, (SensorKind Kind, string Name, float Value)[] Readings);

    private static Gpu Rtx3060Ti() => new(Nvidia, "NVIDIA GeForce RTX 3060 Ti",
    [
        (SensorKind.Power, "GPU Package", 172), (SensorKind.Clock, "GPU Core", 1920), (SensorKind.Clock, "GPU Memory", 9502),
        (SensorKind.Temperature, "GPU Core", 61), (SensorKind.Temperature, "GPU Hot Spot", 74), (SensorKind.Load, "GPU Core", 97), (SensorKind.Load, "GPU Memory Controller", 40),
        (SensorKind.Load, "GPU Video Engine", 0), (SensorKind.Load, "GPU Bus", 12), (SensorKind.Load, "GPU Memory", 88), (SensorKind.Load, "GPU Power", 86), (SensorKind.Load, "D3D 3D", 95),
        (SensorKind.Voltage, "GPU Core Voltage", 1.05f), (SensorKind.Fan, "GPU Fan 1", 1500), (SensorKind.Fan, "GPU Fan 2", 1500), (SensorKind.Control, "GPU Fan 1", 50),
        (SensorKind.SmallData, "GPU Memory Free", 992), (SensorKind.SmallData, "GPU Memory Used", 7200), (SensorKind.SmallData, "GPU Memory Total", 8192),
        (SensorKind.SmallData, "D3D Dedicated Memory Used", 7100), (SensorKind.SmallData, "D3D Shared Memory Used", 300),
    ]);

    /// <param name="hasTemperature">Whether Intel's driver gives one isn't the same on every PC.</param>
    private static Gpu Uhd770(bool hasTemperature) => new(Intel, "Intel(R) UHD Graphics 770",
    [
        .. hasTemperature ? new[] { (SensorKind.Temperature, "GPU Core", 45f), (SensorKind.Clock, "GPU Core", 300f), (SensorKind.Voltage, "GPU Core", 0.7f) } : [],
        (SensorKind.Power, "GPU Power", 0.2f), (SensorKind.Load, "D3D 3D", 1), (SensorKind.Load, "D3D Copy", 0),
        (SensorKind.SmallData, "D3D Dedicated Memory Used", 120), (SensorKind.SmallData, "D3D Shared Memory Used", 200), (SensorKind.SmallData, "D3D Shared Memory Total", 16000),
    ]);

    private static Gpu Rx9070Xt() => new(Card, "AMD Radeon RX 9070 XT",
    [
        (SensorKind.Power, "GPU Package", 312), (SensorKind.Clock, "GPU Core", 2990), (SensorKind.Temperature, "GPU Core", 67), (SensorKind.Temperature, "GPU Memory", 90),
        (SensorKind.Temperature, "GPU Hot Spot", 84), (SensorKind.Load, "GPU Core", 99), (SensorKind.Load, "GPU Memory Activity", 71), (SensorKind.Fan, "GPU Fan", 1720),
        (SensorKind.SmallData, "GPU Memory Used", 9100), (SensorKind.SmallData, "GPU Memory Total", 16304),
    ]);

    private static Gpu Radeon890M(string name = "AMD Radeon(TM) 890M Graphics") => new(Chip, name,
    [
        (SensorKind.Power, "GPU Core", 24), (SensorKind.Power, "GPU SoC", 6), (SensorKind.Clock, "GPU SoC", 1200), (SensorKind.Clock, "GPU Core", 2880), (SensorKind.Clock, "GPU Memory", 2000),
        (SensorKind.Voltage, "GPU Core", 0.98f), (SensorKind.Voltage, "GPU SoC", 0.9f), (SensorKind.Temperature, "GPU Core", 91), (SensorKind.Temperature, "GPU VR SoC", 85),
        (SensorKind.Load, "GPU Core", 98), (SensorKind.Load, "GPU Memory Activity", 70), (SensorKind.SmallData, "GPU Memory Used", 505), (SensorKind.SmallData, "GPU Memory Total", 512),
    ]);

    private static void With(Gpu[] gpus, Action<SensorStore> look)
    {
        var folder = Path.Combine(Path.GetTempPath(), "SpaceDeck.App.Tests." + Guid.NewGuid().ToString("N"));
        var previous = AppSettings.Directory;
        AppSettings.UseDirectory(folder);
        try
        {
            using var client = new CollectorClient("SpaceDeck.App.Tests.None");
            var store = new SensorStore(client, new AppSettings(), new SensorCustomizationService());
            ReadingStates.Attach(store);
            (string Id, SensorKind Kind, string Name, float Value)[] all =
            [
                ("lhm:/cpu/0", SensorKind.Temperature, "CPU Package", 70), ("lhm:/cpu/0", SensorKind.Load, "CPU Total", 30),
                .. gpus.SelectMany(g => g.Readings.Select(r => (g.Id, r.Kind, r.Name, r.Value))),
            ];
            store.ApplyCatalog(new SensorCatalog(1,
                [new HardwareInfo("lhm:/cpu/0", "Processor", HardwareKind.Cpu, null, "lhm"), .. gpus.Select(g => new HardwareInfo(g.Id, g.Name, HardwareKind.Gpu, null, "lhm"))],
                [.. all.Select(s => new SensorInfo($"{s.Id}/{s.Kind}/{s.Name}", s.Id, s.Name, s.Kind, "", "lhm", null))]));
            foreach (var (id, kind, name, value) in all)
            {
                store.SensorsById[$"{id}/{kind}/{name}"].Update(value, value, value, DateTimeOffset.Now.ToUnixTimeMilliseconds());
            }

            look(store);
        }
        finally
        {
            AppSettings.UseDirectory(previous);
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
    }

    private static SectionPlan Section(SensorStore store) => Sections.Plan(new TileSpec { Type = WidgetType.Section, Section = "gpu", Layout = SectionLayouts.Part }, store.Sensors);

    private static string RowsOf(SectionPlan plan) => string.Join(", ", plan.Rows.Select(r => $"{r.Label} {r.Values[0]!.Value:0.#}{(r.Label == r.Key ? "" : $" [{r.Key}]")}"));

    /// <summary>Everything that goes by the order, the names or the limits of graphics cards.</summary>
    private static string Describe(SensorStore store)
    {
        var text = new StringBuilder();
        string Tiles(DashboardDocument document) => string.Join("; ", document.Tiles.Select(t => t.Type == WidgetType.Section
            ? $"{t.Section} {t.Hardware} {string.Join('+', t.Rows ?? [])}" : $"{t.Title}: {string.Join('+', t.Sensors)}"));
        text.AppendLine("main: " + Tiles(DefaultDashboard.Create(store.Sensors)));
        foreach (var starter in new[] { DashboardStarter.WideScreen, DashboardStarter.TallScreen, DashboardStarter.SquareScreen })
        {
            var made = DefaultDashboard.CreateStarter(starter, store.Sensors);
            text.AppendLine($"{starter}: {Tiles(made.Document)} {made.LeftOutText}");
        }

        text.AppendLine("cooler: " + Tiles(DefaultDashboard.CreateCoolerScreen(store.Sensors, null, 480, 480)));
        text.AppendLine("section: " + Section(store).HardwareName + ": " + RowsOf(Section(store)));
        text.AppendLine("sidebar: " + string.Join("; ", Sections.Available(store.Sensors).Select(c => $"{c.Label} {c.Recommended}")));
        var display = PumpDisplaySource.Of(store, null);
        text.AppendLine($"display: {display?.GpuLoad?.Text} {display?.GpuClock?.Text} {display?.GpuPower?.Text} {display?.VideoMemory?.OfTotal}");
        foreach (var s in store.Sensors)
        {
            var facts = ReadingStates.FactsOf(s);
            text.AppendLine($"{s.Id} \"{s.ListName}\" \"{SpaceDeck.Core.Status.StatusNames.For(s.OriginalName, s.Kind, s.HardwareKind, "")}\" {DefaultAlertRules.For(s)?.WarningAbove}/{DefaultAlertRules.For(s)?.CriticalAbove} {ReadingStates.StateOf(s, facts).State}");
        }

        return text.ToString().ReplaceLineEndings("\n");
    }

    /// <summary>The card is the main one whichever comes first, and new dashboards leave the graphics in the processor out.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BesideACard_GraphicsInTheProcessorStayInTheBackground(bool newLook) => WpfApp.Run(newLook, () =>
    {
        foreach (var gpus in new Gpu[][] { [Rx9070Xt(), Radeon890M("AMD Radeon(TM) Graphics")], [Radeon890M("AMD Radeon(TM) Graphics"), Rx9070Xt()] })
        {
            With(gpus, store =>
            {
                Assert.Equal("AMD Radeon RX 9070 XT", Section(store).HardwareName);
                Assert.Equal([true, true, false], Sections.Available(store.Sensors).Select(c => c.Recommended)); // processor, card, its graphics
                var main = DefaultDashboard.Create(store.Sensors);
                Assert.DoesNotContain(main.Tiles, t => t.Title == "GPU 2" || t.Sensors.Exists(s => s.StartsWith(Chip, StringComparison.Ordinal)));
                Assert.Equal([$"{Card}/Power/GPU Package"], main.Tiles.Single(t => t.Title == "GPU power").Sensors);
                Assert.Equal("312 W", PumpDisplaySource.Of(store, null)!.GpuPower!.Text);
                if (newLook)
                {
                    Assert.Equal(["GPU core (RX 9070 XT)", "GPU core (Radeon Graphics)", "CPU package"],
                        HistoryRangeViewModel.NamesOf([store.SensorsById[$"{Card}/Temperature/GPU Core"], store.SensorsById[$"{Chip}/Temperature/GPU Core"], store.SensorsById["lhm:/cpu/0/Temperature/CPU Package"]]));
                }
            });
        }
    });

    [Fact]
    public void TwoCardsOfOneModel_AreNumberedInHistory() => WpfApp.Run(true, () => With([Rx9070Xt(), Rx9070Xt() with { Id = "lhm:/gpu-amd/9" }], store =>
        Assert.Equal(["GPU core (RX 9070 XT #2)", "GPU core (RX 9070 XT #1)", "GPU power"], HistoryRangeViewModel.NamesOf(
            [store.SensorsById["lhm:/gpu-amd/9/Temperature/GPU Core"], store.SensorsById[$"{Card}/Temperature/GPU Core"], store.SensorsById[$"{Card}/Power/GPU Package"]]))));

    /// <summary>A laptop with nothing but the processor's graphics: they are shown, in honest words and without false warnings.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AloneInALaptop_TheyAreShown(bool newLook) => WpfApp.Run(newLook, () => With([Radeon890M()], store =>
    {
        Assert.Equal("Temperature 91, Load 98, VRAM used 505, Core power 24 [Power], Core clock 2880, Memory clock 2000", RowsOf(Section(store)));
        Assert.True(Sections.Available(store.Sensors)[1].Recommended);
        var main = DefaultDashboard.Create(store.Sensors);
        Assert.Equal([$"{Chip}/Power/GPU Core"], main.Tiles.Single(t => t.Title == "GPU core power").Sensors);
        Assert.DoesNotContain(main.Tiles, t => t.Title == "GPU power");
        var display = PumpDisplaySource.Of(store, null)!;
        Assert.Null(display.GpuPower); // no room there to say it is only the core's
        Assert.Equal("0.5/0.5 GB", display.VideoMemory!.OfTotal);

        foreach (var s in store.Sensors)
        {
            s.Rule = DefaultAlertRules.For(s);
        }

        var spec = new TileSpec { Type = WidgetType.Section, Section = "gpu", Bars = [SectionBars.MemoryKey] };
        using var tile = new SectionTile(spec, store);
        Assert.All(tile.Rows.SelectMany(r => r.Values).OfType<SectionValue>(), v => Assert.Equal(ValueLevel.Normal, v.BarLevel));
        foreach (var s in store.Sensors)
        {
            Assert.Equal(SpaceDeck.Core.Readings.BarState.Normal, ReadingStates.StateOf(s, ReadingStates.FactsOf(s)).State);
        }
    }));

    /// <summary>What is missing isn't filled with the reading of another part under the same words.</summary>
    [Fact]
    public void ASectionNeverShowsAnotherPartsReading() => WpfApp.Run(true, () => With(
        [new(Card, "Radeon", [(SensorKind.Temperature, "GPU Memory", 90), (SensorKind.Temperature, "GPU Hot Spot", 95), (SensorKind.Load, "GPU Memory Activity", 70), (SensorKind.Clock, "GPU SoC", 1200), (SensorKind.Power, "GPU SoC", 9)])],
        store =>
        {
            Assert.Equal("Hot spot 95", RowsOf(Section(store)));
            Assert.DoesNotContain(DefaultDashboard.Create(store.Sensors).Tiles, t => t.Title is "GPU power" or "GPU core" or "GPU load");
        }));

    /// <summary>
    /// The PC SpaceDeck is made on (Core i9-14900K, RTX 3060 Ti, the processor's UHD Graphics 770): the fixes for Radeon change
    /// nothing there. The expected text was written by the version before them.
    /// </summary>
    [Fact]
    public void WithoutARadeon_NothingChanges() => WpfApp.Run(true, () => With([Rtx3060Ti(), Uhd770(hasTemperature: false)], store =>
        Assert.Equal(BeforeTheFixes.ReplaceLineEndings("\n"), string.Join('\n', Describe(store).Split('\n', StringSplitOptions.RemoveEmptyEntries).Where(l => !l.StartsWith("lhm:/cpu", StringComparison.Ordinal))))));

    private const string BeforeTheFixes = """
        main: CPU package: lhm:/cpu/0/Temperature/CPU Package; GPU core: lhm:/gpu-nvidia/0/Temperature/GPU Core; CPU load: lhm:/cpu/0/Load/CPU Total; GPU load: lhm:/gpu-nvidia/0/Load/GPU Core; GPU power: lhm:/gpu-nvidia/0/Power/GPU Package; GPU hot spot: lhm:/gpu-nvidia/0/Temperature/GPU Hot Spot; : lhm:/gpu-nvidia/0/Fan/GPU Fan 1+lhm:/gpu-nvidia/0/Fan/GPU Fan 2; Temperatures: lhm:/cpu/0/Temperature/CPU Package+lhm:/gpu-nvidia/0/Temperature/GPU Core
        WideScreen: cpu  temp+load+power; gpu lhm:/gpu-nvidia/0 hotspot+load No readings on this PC for: cooling, memory. Left out: Intel(R) UHD Graphics 770, graphics card power, graphics memory.
        TallScreen: cpu  temp+load+power; gpu lhm:/gpu-nvidia/0 hotspot+load+power+vram No readings on this PC for: cooling, memory. Left out: Intel(R) UHD Graphics 770.
        SquareScreen: CPU: lhm:/cpu/0/Temperature/CPU Package; GPU hot spot: lhm:/gpu-nvidia/0/Temperature/GPU Hot Spot No readings on this PC for: coolant, pump.
        cooler: CPU package: lhm:/cpu/0/Temperature/CPU Package; GPU core: lhm:/gpu-nvidia/0/Temperature/GPU Core
        section: NVIDIA GeForce RTX 3060 Ti: Temperature 61, Hot spot 74, Load 97, VRAM used 7200, Power 172, Fan 1500, Core clock 1920, Memory clock 9502
        sidebar: CPU · Processor True; GPU · NVIDIA GeForce RTX 3060 Ti True; GPU · Intel(R) UHD Graphics 770 False
        display: 97% 1,920 MHz 172 W 7.0/8 GB
        lhm:/gpu-nvidia/0/Power/GPU Package "GPU power" "GPU power" / Normal
        lhm:/gpu-nvidia/0/Clock/GPU Core "GPU core clock" "GPU core clock" / Normal
        lhm:/gpu-nvidia/0/Clock/GPU Memory "GPU Memory" "GPU memory clock" / Normal
        lhm:/gpu-nvidia/0/Temperature/GPU Core "GPU core" "GPU core" 80/88 Normal
        lhm:/gpu-nvidia/0/Temperature/GPU Hot Spot "GPU hot spot" "GPU hot spot" 95/105 Normal
        lhm:/gpu-nvidia/0/Load/GPU Core "GPU load" "GPU load" / Normal
        lhm:/gpu-nvidia/0/Load/GPU Memory Controller "GPU Memory Controller" "GPU Memory Controller" / Normal
        lhm:/gpu-nvidia/0/Load/GPU Video Engine "GPU Video Engine" "GPU Video Engine" / Normal
        lhm:/gpu-nvidia/0/Load/GPU Bus "GPU Bus" "GPU Bus" / Normal
        lhm:/gpu-nvidia/0/Load/GPU Memory "GPU Memory" "GPU memory" / Warning
        lhm:/gpu-nvidia/0/Load/GPU Power "GPU power load" "GPU power load" / Normal
        lhm:/gpu-nvidia/0/Load/D3D 3D "D3D 3D" "D3D 3D" / Normal
        lhm:/gpu-nvidia/0/Voltage/GPU Core Voltage "GPU Core Voltage" "GPU Core Voltage" / Normal
        lhm:/gpu-nvidia/0/Fan/GPU Fan 1 "GPU Fan 1" "GPU Fan 1" / Normal
        lhm:/gpu-nvidia/0/Fan/GPU Fan 2 "GPU Fan 2" "GPU Fan 2" / Normal
        lhm:/gpu-nvidia/0/Control/GPU Fan 1 "GPU Fan 1" "GPU Fan 1" / Normal
        lhm:/gpu-nvidia/0/SmallData/GPU Memory Free "GPU Memory Free" "GPU Memory Free" / Normal
        lhm:/gpu-nvidia/0/SmallData/GPU Memory Used "GPU Memory Used" "VRAM used" / Warning
        lhm:/gpu-nvidia/0/SmallData/GPU Memory Total "GPU Memory Total" "GPU Memory Total" / Normal
        lhm:/gpu-nvidia/0/SmallData/D3D Dedicated Memory Used "D3D Dedicated Memory Used" "VRAM used" / Normal
        lhm:/gpu-nvidia/0/SmallData/D3D Shared Memory Used "D3D Shared Memory Used" "D3D Shared Memory Used" / Normal
        lhm:/gpu-intel-integrated/8086_a780/Power/GPU Power "GPU Power" "GPU Power" / Normal
        lhm:/gpu-intel-integrated/8086_a780/Load/D3D 3D "D3D 3D" "D3D 3D" / Normal
        lhm:/gpu-intel-integrated/8086_a780/Load/D3D Copy "D3D Copy" "D3D Copy" / Normal
        lhm:/gpu-intel-integrated/8086_a780/SmallData/D3D Dedicated Memory Used "D3D Dedicated Memory Used" "VRAM used" / Normal
        lhm:/gpu-intel-integrated/8086_a780/SmallData/D3D Shared Memory Used "D3D Shared Memory Used" "D3D Shared Memory Used" / Normal
        lhm:/gpu-intel-integrated/8086_a780/SmallData/D3D Shared Memory Total "D3D Shared Memory Total" "D3D Shared Memory Total" / Normal
        """;
}
