using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Readings;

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
            Assert.Equal([Card, Chip], GpuOrder.MainFirst(sensors, s => new GpuSensor(s.HardwareId, s.HardwareName, s.Kind)).Select(g => g[0].HardwareId));
            Assert.Equal(Card, CoolerScreenLayout.Pick(ForScreen(sensors), null).Gpu?.HardwareId);
            Assert.Equal([$"{Card}/Temperature/GPU Core"], DashboardStarters.Create(DashboardStarter.SquareScreen, sensors).Document.Tiles.SelectMany(t => t.Sensors));
            Assert.Equal(Card, DashboardStarters.Create(DashboardStarter.WideScreen, sensors).Document.Tiles[0].Hardware);
        }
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
}
