using SpaceDeck.Core.Customization;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Tests;

/// <summary>A new graphics card or board: which of its sensors takes which old one's place.</summary>
public class SensorCounterpartsTests
{
    private const string Old = "lhm:/gpu-nvidia/0";
    private const string New = "lhm:/gpu-amd/0";

    private static GoneSensor Gone(string tail, string name, SensorKind kind) => new($"{Old}/{tail}", name, kind);

    private static SensorCandidate There(string tail, string name, SensorKind kind, HardwareKind hardware = HardwareKind.Gpu) => new($"{New}/{tail}", name, kind, "RX 7800 XT", hardware);

    private static Dictionary<string, string> Match(GoneSensor[] gone, params SensorCandidate[] there) =>
        SensorCounterparts.Match(gone, there).ToDictionary(p => p.Key[(Old.Length + 1)..], p => p.Value.Id[(New.Length + 1)..]);

    [Fact]
    public void TheSameNameAndKind_WhateverTheNumber()
    {
        var found = Match(
            [Gone("temperature/0", "GPU Core", SensorKind.Temperature), Gone("temperature/2", "GPU Hot Spot", SensorKind.Temperature), Gone("load/0", "GPU Core", SensorKind.Load)],
            There("temperature/0", "GPU Hot Spot", SensorKind.Temperature), There("temperature/7", "gpu core", SensorKind.Temperature), There("load/3", "GPU Core", SensorKind.Load));
        Assert.Equal(new() { ["temperature/0"] = "temperature/7", ["temperature/2"] = "temperature/0", ["load/0"] = "load/3" }, found);
    }

    [Fact]
    public void AnotherMakersName_IsTheSameReading()
    {
        var found = Match(
            [Gone("temperature/3", "GPU Memory Junction", SensorKind.Temperature), Gone("fan/1", "GPU Fan 1", SensorKind.Fan), Gone("fan/2", "GPU Fan 2", SensorKind.Fan), Gone("load/0", "GPU Core", SensorKind.Load)],
            There("temperature/2", "GPU Memory", SensorKind.Temperature), There("fan/0", "GPU Fan", SensorKind.Fan), There("load/9", "D3D 3D", SensorKind.Load));
        Assert.Equal(new() { ["temperature/3"] = "temperature/2", ["fan/1"] = "fan/0", ["load/0"] = "load/9" }, found); // no second fan
    }

    [Fact]
    public void AnExactMatchIsNeverTakenByAnotherName()
    {
        var found = Match(
            [Gone("power/1", "GPU Core", SensorKind.Power), Gone("power/0", "GPU Package", SensorKind.Power)],
            There("power/3", "GPU Package", SensorKind.Power));
        Assert.Equal(new() { ["power/0"] = "power/3" }, found);
    }

    [Fact]
    public void WhatOnlyLooksAlike_IsNoCounterpart()
    {
        Assert.Empty(Match([Gone("temperature/2", "GPU Hot Spot", SensorKind.Temperature)], There("temperature/2", "GPU Core", SensorKind.Temperature)));
        Assert.Empty(Match([Gone("load/0", "GPU Core", SensorKind.Load)], There("clock/0", "GPU Core", SensorKind.Clock)));
        Assert.Empty(Match([Gone("fan/0", "GPU Fan", SensorKind.Fan)], There("fan/0", "GPU Fan 1", SensorKind.Fan, HardwareKind.SuperIo))); // a header somebody named so
    }

    [Fact]
    public void SensorsOfOneName_EachGetTheirOwn()
    {
        var found = Match(
            [Gone("load/1", "D3D Copy", SensorKind.Load), Gone("load/2", "D3D Copy", SensorKind.Load), Gone("load/3", "D3D Copy", SensorKind.Load)],
            There("load/2", "D3D Copy", SensorKind.Load), There("load/5", "D3D Copy", SensorKind.Load));
        Assert.Equal(new() { ["load/2"] = "load/2", ["load/1"] = "load/5" }, found); // the same number first
    }

    /// <summary>One was replaced by hand: its new sensor is no other's, unless that one has the very same name.</summary>
    [Fact]
    public void WhatTheUserPicked_IsKept()
    {
        GoneSensor[] gone = [Gone("power/1", "GPU Core", SensorKind.Power), Gone("power/2", "GPU Power", SensorKind.Power), Gone("temperature/0", "GPU Core", SensorKind.Temperature), Gone("temperature/2", "GPU Hot Spot", SensorKind.Temperature)];
        SensorCandidate[] there = [There("power/3", "GPU Package", SensorKind.Power), There("temperature/0", "GPU Core", SensorKind.Temperature)];
        Dictionary<string, string> chosen = new() { [Old + "/power/1"] = New + "/power/3", [Old + "/temperature/2"] = New + "/temperature/0" };
        var found = SensorCounterparts.Match(gone, there, chosen).ToDictionary(p => p.Key[(Old.Length + 1)..], p => p.Value.Id[(New.Length + 1)..]);
        Assert.Equal(new() { ["power/1"] = "power/3", ["temperature/2"] = "temperature/0", ["temperature/0"] = "temperature/0" }, found);
    }

    [Theory]
    [InlineData("lhm:/gpu-nvidia/0/temperature/0", "lhm:/gpu-nvidia/0")]
    [InlineData("lhm:/lpc/nct6687d/0/fan/3", "lhm:/lpc/nct6687d/0")]
    [InlineData("lhm:/ram/data/0", "lhm:/ram")]
    [InlineData("lianli:/LianLi/0/coolant/temp", null)]
    [InlineData("lhm:/temperature/0", null)]
    [InlineData("temperature/0", null)]
    [InlineData("calc:x", null)]
    [InlineData("", null)]
    public void TheHardwareIsInTheId(string sensorId, string? hardwareId) => Assert.Equal(hardwareId, SensorCounterparts.HardwareIdOf(sensorId));

    [Fact]
    public void WhatUsesASensor_IsCountedInWords()
    {
        Assert.True(new SensorUses(HasOwnLimits: true).IsEmpty);
        Assert.Equal("1 tile", new SensorUses(1).Text);
        Assert.Equal("2 tiles, alert limits, 1 switching rule, 3 calculated sensors, History", new SensorUses(2, Limits: true, Rules: 1, Calculated: 3, History: true).Text);
        Assert.Equal("alert limits (the new sensor keeps its own)", new SensorUses(Limits: true, HasOwnLimits: true).Text);
    }

    [Fact]
    public void TheStepForUndo_NamesBothCards()
    {
        Assert.Equal("replace RTX 3060 Ti with RX 7800 XT", LayoutStepNames.ReplaceDevice("RTX 3060 Ti", "RX 7800 XT"));
        Assert.Equal("replace missing sensors of RX 7800 XT", LayoutStepNames.ReplaceDevice("RX 7800 XT", "RX 7800 XT"));
    }
}
