using System.Globalization;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Customization;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Readings;
using SpaceDeck.Core.Screens.Art;
using SpaceDeck.Core.Status;

namespace SpaceDeck.Core.Tests;

/// <summary>Radeon cards and AMD's graphics in the processor, with the names LibreHardwareMonitor 0.9.6 has for them (Gpu/AmdGpu.cs).</summary>
public sealed class RadeonTests
{
    private const string Card = "lhm:/gpu-amd/6";
    private const string Chip = "lhm:/gpu-amd/0";

    private static StarterSensor[] Gpu(string id, string name, params (SensorKind Kind, string[] Names)[] readings) =>
        [.. readings.SelectMany(r => r.Names.Select(n => new StarterSensor($"{id}/{r.Kind}/{n}", id, name, HardwareKind.Gpu, r.Kind, n, n)))];

    /// <summary>Little: no hot spot, no temperature of the memory.</summary>
    private static StarterSensor[] Rx580() => Gpu(Card, "Radeon RX 580 Series",
        (SensorKind.Temperature, ["GPU Core"]), (SensorKind.Load, ["GPU Core", "D3D 3D"]), (SensorKind.Power, ["GPU Package"]), (SensorKind.Fan, ["GPU Fan"]),
        (SensorKind.SmallData, ["GPU Memory Used", "GPU Memory Total"]));

    /// <summary>More than that card reports, and a temperature.</summary>
    private static StarterSensor[] Graphics(string name = "AMD Radeon(TM) Graphics") => Gpu(Chip, name,
        (SensorKind.Temperature, ["GPU VR SoC", "GPU Core"]), (SensorKind.Load, ["GPU Core", "GPU Memory Activity", "D3D 3D"]), (SensorKind.Power, ["GPU Core", "GPU SoC"]),
        (SensorKind.Clock, ["GPU Core", "GPU SoC", "GPU Memory"]), (SensorKind.SmallData, ["GPU Memory Used", "GPU Memory Total"]));

    private static ScreenSensor[] ForScreen(StarterSensor[] sensors) =>
        [.. sensors.Select(s => new ScreenSensor(s.Id, s.HardwareId, s.HardwareKind, s.Kind, s.OriginalName, s.OriginalName.StartsWith("D3D ", StringComparison.Ordinal), s.HardwareName))];

    [Theory]
    [InlineData("AMD Radeon(TM) Graphics")]
    [InlineData("AMD Radeon(TM) 8060S Graphics")]
    public void TheCardLeads_HoweverMuchTheGraphicsInTheProcessorReport(string name)
    {
        foreach (var sensors in new StarterSensor[][] { [.. Graphics(name), .. Rx580()], [.. Rx580(), .. Graphics(name)] })
        {
            Assert.Equal([Card, Chip], GpuOrder.MainFirst(sensors, s => new GpuSensor(s.HardwareId, s.HardwareName, s.Kind, s.OriginalName)).Select(g => g[0].HardwareId));
            Assert.Equal(Card, CoolerScreenLayout.Pick(ForScreen(sensors), null).Gpu?.HardwareId);
            Assert.Equal([$"{Card}/Temperature/GPU Core"], DashboardStarters.Create(DashboardStarter.SquareScreen, sensors).Document.Tiles.SelectMany(t => t.Sensors));
            Assert.Equal(Card, DashboardStarters.Create(DashboardStarter.WideScreen, sensors).Document.Tiles[0].Hardware);
        }
    }

    [Fact]
    public void BesideACard_AStarterLeavesTheGraphicsInTheProcessorOut()
    {
        var both = DashboardStarters.Create(DashboardStarter.WideScreen, [.. Graphics(), .. Rx580()]);
        Assert.Equal([Card], both.Document.Tiles.Select(t => t.Hardware));
        Assert.Contains("AMD Radeon(TM) Graphics", both.NoRoom);
        Assert.Equal([Chip], DashboardStarters.Create(DashboardStarter.WideScreen, Graphics()).Document.Tiles.Select(t => t.Hardware)); // alone they are shown
    }

    /// <summary>A laptop's card that is asleep, or whose driver isn't ready, stays the main one.</summary>
    [Fact]
    public void ACardWithoutATemperature_StillLeads()
    {
        StarterSensor[] sensors = [.. Graphics(), .. Gpu("lhm:/gpu-nvidia/0", "NVIDIA GeForce RTX 4060 Laptop GPU", (SensorKind.Load, ["D3D 3D"]), (SensorKind.SmallData, ["GPU Memory Used"]))];
        Assert.Equal(["lhm:/gpu-nvidia/0", Chip], GpuOrder.MainFirst(sensors, s => new GpuSensor(s.HardwareId, s.HardwareName, s.Kind, s.OriginalName)).Select(g => g[0].HardwareId));
        Assert.Null(CoolerScreenLayout.Pick(ForScreen(sensors), null).Gpu); // no temperature rather than another chip's
    }

    /// <summary>Of two cards the one that has the chip's temperature, not only that of its memory.</summary>
    [Fact]
    public void OfTwoCards_TheOneWithItsOwnTemperatureLeads()
    {
        StarterSensor[] sensors = [.. Gpu(Card, "AMD Radeon RX 7900 XTX", (SensorKind.Temperature, ["GPU Memory", "GPU VR VDDC"]), (SensorKind.Load, ["GPU Core", "GPU Memory Activity"])),
            .. Gpu("lhm:/gpu-amd/9", "AMD Radeon RX 6600", (SensorKind.Temperature, ["GPU Core"]))];
        Assert.Equal("lhm:/gpu-amd/9/Temperature/GPU Core", CoolerScreenLayout.Pick(ForScreen(sensors), null).Gpu?.Id);
    }

    [Theory]
    [InlineData("AMD Radeon(TM) 890M Graphics", 512, 505, BarState.Normal)]
    [InlineData("AMD Radeon(TM) Graphics", 512, 450, BarState.Normal)]
    [InlineData("Radeon RX 580 Series", 8192, 7900, BarState.Critical)]
    [InlineData("NVIDIA GeForce RTX 3060 Ti", 8192, 7000, BarState.Warning)]
    public void FullVideoMemory_IsAWarningOnlyOnACard(string name, double total, double used, BarState expected)
    {
        var facts = new ReadingFacts($"{Card}/smalldata/0", SensorKind.SmallData, HardwareKind.Gpu, "GPU Memory Used", name) { Maximum = total, MaximumIsReal = true };
        Assert.Equal(expected, ReadingRules.Decide(facts, used, isFullLoad: false).State);
        Assert.Equal(NearMaximum.FillingUp, ReadingRules.NearMaximumOf(facts)); // "505 of 512 MB" stays
    }

    [Theory]
    [InlineData("AMD Radeon(TM) 890M Graphics", 100, 105)]
    [InlineData("AMD Radeon(TM) Graphics", 100, 105)]
    [InlineData("AMD Radeon RX 9070 XT", 80, 88)]
    [InlineData("NVIDIA GeForce RTX 3060 Ti", 80, 88)]
    [InlineData("Intel UHD Graphics 770", 80, 88)]
    public void GraphicsInTheProcessor_GetAsHotAsIt(string name, double warning, double critical)
    {
        Assert.Equal((warning, critical), TemperatureLimits.For(HardwareKind.Gpu, name, "GPU Core", "id"));
        Assert.Equal((95, 105), TemperatureLimits.For(HardwareKind.Gpu, name, "GPU Hot Spot", "id"));
    }

    [Theory]
    [InlineData("Radeon RX 570 Series", "AMD Radeon RX 5700 XT", false)]
    [InlineData("AMD Radeon RX 7900 Series", "AMD Radeon RX 7900 XTX", true)]
    [InlineData("AMD Radeon VII", "AMD Radeon RX 9070 XT", false)]
    [InlineData("Radeon RX Vega 56", "Radeon RX Vega 64", false)]
    [InlineData("Radeon RX Vega", "Radeon RX Vega 64", true)]
    [InlineData("Radeon RX Vega 64", "AMD Radeon RX 6800", false)]
    [InlineData("AMD Radeon(TM) Vega 8 Graphics", "AMD Radeon(TM) Graphics", true)] // in the processor: neither says a model
    public void AnotherRadeon_IsTold(string before, string now, bool isSame)
    {
        Assert.Equal(isSame, TiedHardware.IsSame(before, now));
        Assert.Equal(isSame, TiedHardware.IsSame(now, before));
    }

    [Fact]
    public void FramesPerSecond_AreNeverBelowZero()
    {
        var filter = new ImpossibleReadingFilter();
        filter.SetSensors([new HardwareInfo(Card, "Radeon", HardwareKind.Gpu, null, "lhm")], [new(Card + "/factor/0", Card, "Fullscreen FPS", SensorKind.Factor, "", "lhm", null)]);
        Assert.Equal([null, 0f, 143f, null], new float?[] { -1, 0, 143, -1 }.Select(v => filter.Filter(0, v)));
    }

    [Fact]
    public void HalfAGigabyte_IsNotRoundedToAWhole()
    {
        Assert.Equal("0.5/0.5 GB", ArtReading.Memory(0.49, 0.5, CultureInfo.InvariantCulture).OfTotal);
        Assert.Equal("7.0/8 GB", ArtReading.Memory(7, 7.99, CultureInfo.InvariantCulture).OfTotal);
    }

    [Fact]
    public void WhatACardDoesNotReport_IsNotReplacedByAnother()
    {
        var parts = Gpu(Card, "Radeon", (SensorKind.Temperature, ["GPU Memory", "GPU VR SoC"]), (SensorKind.Load, ["GPU Memory Activity"]), (SensorKind.Power, ["GPU SoC"]));
        Assert.Null(CoolerScreenLayout.Pick(ForScreen(parts), null).Gpu); // the memory's temperature isn't "GPU core"
        Assert.Empty(DashboardStarters.Create(DashboardStarter.SquareScreen, parts).Document.Tiles);
        var wide = DashboardStarters.Create(DashboardStarter.WideScreen, parts); // nor is there a section without rows
        Assert.Empty(wide.Document.Tiles);
        Assert.Contains("graphics card", wide.Missing);
    }

    [Theory]
    [InlineData("GPU Core", SensorKind.Power, "GPU core power")]
    [InlineData("GPU Core", SensorKind.Temperature, "GPU core")]
    [InlineData("GPU Core", SensorKind.Voltage, "GPU core")]
    [InlineData("GPU Package", SensorKind.Power, "GPU power")]
    public void WattsAndTemperature_HaveTwoNames(string original, SensorKind kind, string expected)
    {
        Assert.Equal(expected, StatusNames.For(original, kind, HardwareKind.Gpu, ""));
        Assert.Equal(expected, StatusNames.InList(original, kind, HardwareKind.Gpu));
    }

    /// <summary>How busy a Radeon's memory is has a name of its own; on other cards the same name means how full it is.</summary>
    [Fact]
    public void MemoryActivity_IsNeverTheMemoryInUse()
    {
        SensorInfo Load(string hardware, string name) => new(hardware + "/load/1", hardware, name, SensorKind.Load, "%", "lhm", null);
        const string Nvidia = "lhm:/gpu-nvidia/0", Arc = "lhm:/gpu-intel/56a0";
        Assert.Equal(["GPU Memory Activity", "GPU Memory", "GPU Memory"],
            SensorNameFixes.Apply([Load(Card, "GPU Memory"), Load(Nvidia, "GPU Memory"), Load(Arc, "GPU Memory")]).Select(s => s.Name));
        Assert.Equal("GPU memory activity", StatusNames.For("GPU Memory Activity", SensorKind.Load, HardwareKind.Gpu, ""));
        Assert.Equal("GPU memory activity", StatusNames.InList("GPU Memory Activity", SensorKind.Load, HardwareKind.Gpu));

        static IReadOnlyDictionary<string, SensorCandidate> Match(string from, string to, SensorKind kind, string old, string now) =>
            SensorCounterparts.Match([new($"{from}/x/1", old, kind)], [new($"{to}/x/2", now, kind, "New", HardwareKind.Gpu)]);
        foreach (var name in new[] { "GPU Memory", "GPU Memory Activity" }) // as 0.3.0 saved it, and now
        {
            Assert.Empty(Match(Nvidia, Card, SensorKind.Load, "GPU Memory", name));
            Assert.Empty(Match(Card, Nvidia, SensorKind.Load, name, "GPU Memory"));
            Assert.Single(Match(Card, Chip, SensorKind.Load, name, "GPU Memory Activity"));
        }

        Assert.Single(Match(Nvidia, Card, SensorKind.Temperature, "GPU Memory Junction", "GPU Memory"));
        Assert.Single(Match(Nvidia, Card, SensorKind.SmallData, "GPU Memory Used", "D3D Dedicated Memory Used"));
        Assert.Single(Match(Card, Nvidia, SensorKind.SmallData, "D3D Dedicated Memory Used", "GPU Memory Used"));
    }
}
