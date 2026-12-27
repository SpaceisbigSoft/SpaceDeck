using System.Globalization;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Readings;

namespace SpaceDeck.Core.Tests;

public sealed class ReadingRulesTests
{
    [Theory]
    [InlineData("P-Core #1", true)]
    [InlineData("E-Core #16", true)]
    [InlineData("CPU Core #3", true)]
    [InlineData("Core #12", true)]
    [InlineData("CPU Package", false)]
    [InlineData("Core Max", false)]
    [InlineData("Core Average", false)]
    [InlineData("CPU Core #3 Distance to TjMax", false)]
    [InlineData("Core (Tctl/Tdie)", false)]
    public void ACoresTemperature(string name, bool expected)
    {
        Assert.Equal(expected, ReadingRules.IsCpuCore(SensorKind.Temperature, HardwareKind.Cpu, name));
        Assert.False(ReadingRules.IsCpuCore(SensorKind.Load, HardwareKind.Cpu, name));
        Assert.False(ReadingRules.IsCpuCore(SensorKind.Temperature, HardwareKind.Gpu, name));
    }

    private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");

    private static ReadingFacts Facts(SensorKind kind, HardwareKind hardware, string name = "x", string hardwareName = "", string id = "id") =>
        new(id, kind, hardware, name, hardwareName);

    private static ReadingFacts CpuTemperature(double? warning = 85, double? critical = 95) =>
        Facts(SensorKind.Temperature, HardwareKind.Cpu, "CPU Package") with { Rule = new AlertRule { WarningAbove = warning, CriticalAbove = critical } };

    private static ReadingFacts Ram() => Facts(SensorKind.Load, HardwareKind.Memory, "Memory", "Total Memory");

    private static SectionColours Mode(string mode, int warn = 80, int critical = 90) => new(mode, SectionColours.Ink, 0, warn, critical);

    [Theory]
    [InlineData(SensorKind.Load, HardwareKind.Cpu, "CPU Total", "", NearMaximum.FullLoad)]
    [InlineData(SensorKind.Load, HardwareKind.Gpu, "GPU Core", "", NearMaximum.FullLoad)]
    [InlineData(SensorKind.Power, HardwareKind.Gpu, "GPU Package", "", NearMaximum.Plain)] // only the highest seen
    [InlineData(SensorKind.Control, HardwareKind.Gpu, "GPU Fan", "", NearMaximum.FullLoad)]
    [InlineData(SensorKind.Load, HardwareKind.Memory, "Memory", "Total Memory", NearMaximum.FillingUp)]
    [InlineData(SensorKind.Load, HardwareKind.Storage, "Used Space", "", NearMaximum.FillingUp)]
    [InlineData(SensorKind.Load, HardwareKind.Memory, "Virtual Memory", "Virtual Memory", NearMaximum.Plain)]
    [InlineData(SensorKind.Load, HardwareKind.Storage, "Total Activity", "", NearMaximum.Plain)]
    [InlineData(SensorKind.Load, HardwareKind.Network, "Network Utilization", "", NearMaximum.Plain)]
    [InlineData(SensorKind.Clock, HardwareKind.Gpu, "GPU Memory", "", NearMaximum.Plain)]
    [InlineData(SensorKind.Voltage, HardwareKind.SuperIo, "Vcore", "", NearMaximum.Plain)]
    [InlineData(SensorKind.Temperature, HardwareKind.Cpu, "CPU Package", "", NearMaximum.Plain)]
    [InlineData(SensorKind.Level, HardwareKind.Battery, "Charge Level", "", NearMaximum.Plain)]
    [InlineData(SensorKind.Power, HardwareKind.Battery, "Discharge Rate", "", NearMaximum.Plain)]
    [InlineData(SensorKind.Level, HardwareKind.Storage, "Available Spare", "", NearMaximum.Plain)]
    public void WhatNearTheMaximumMeans(SensorKind kind, HardwareKind hardware, string name, string hardwareName, NearMaximum expected) =>
        Assert.Equal(expected, ReadingRules.NearMaximumOf(Facts(kind, hardware, name, hardwareName) with { Maximum = 100 }));

    [Fact]
    public void AFanNeedsARealMaximum()
    {
        var fan = Facts(SensorKind.Fan, HardwareKind.SuperIo, "System Fan #5") with { Maximum = 1800 };
        Assert.Null(ReadingRules.FullLoadPercentOf(fan));
        Assert.Equal(BarState.Normal, ReadingRules.Decide(fan, 1800, isFullLoad: true).State);

        var measured = fan with { MaximumIsReal = true };
        Assert.Equal(90, ReadingRules.FullLoadPercentOf(measured));
        Assert.Equal(BarState.FullLoad, ReadingRules.Decide(measured, 1800, isFullLoad: true).State);
    }

    [Theory]
    [InlineData("lhm:/gpu-nvidia/0/load/3", NearMaximum.FillingUp)]
    [InlineData("lhm:/gpu-amd/0/load/1", NearMaximum.FullLoad)]
    public void GpuMemoryLoad_IsTheShareInUseOnNvidiaOnly(string id, NearMaximum expected) =>
        Assert.Equal(expected, ReadingRules.NearMaximumOf(Facts(SensorKind.Load, HardwareKind.Gpu, "GPU Memory", id: id)));

    [Theory]
    [InlineData("GPU Memory Used", 6000, BarState.Normal)]
    [InlineData("GPU Memory Used", 6800, BarState.Warning)]
    [InlineData("GPU Memory Used", 7600, BarState.Critical)]
    [InlineData("GPU Memory Free", 7600, BarState.Normal)]
    [InlineData("D3D Shared Memory Used", 7600, BarState.Normal)]
    public void MemoryWarnsAtTheSectionsThresholds(string name, double value, BarState expected)
    {
        var vram = Facts(SensorKind.SmallData, HardwareKind.Gpu, name) with { Maximum = 8000, MaximumIsReal = true };
        Assert.Equal(expected, ReadingRules.Decide(vram, value, isFullLoad: true).State);
        Assert.Equal(BarState.Normal, ReadingRules.Decide(vram with { MaximumIsReal = false }, value, false).State); // only the highest seen
    }

    [Fact]
    public void ThresholdsAndModesOfTheSectionCount()
    {
        var ram = Ram() with { Colours = Mode(SectionColours.Whole, 60, 70) };
        Assert.Equal(new BarDecision(BarState.Warning), ReadingRules.Decide(ram, 60, false));
        Assert.Equal(new BarDecision(BarState.Critical), ReadingRules.Decide(ram, 70, false));
        Assert.Equal(new BarDecision(BarState.Critical, TopOnly: true), ReadingRules.Decide(ram with { Colours = Mode(SectionColours.Top) }, 95, false));
        Assert.Equal(default, ReadingRules.Decide(ram with { Colours = Mode(SectionColours.Off) }, 95, false));

        var load = Facts(SensorKind.Load, HardwareKind.Cpu) with { Colours = Mode(SectionColours.Whole, 60, 70) };
        Assert.Equal(70, ReadingRules.FullLoadPercentOf(load));
        Assert.Equal(new BarDecision(BarState.FullLoad, TopOnly: true), ReadingRules.Decide(load with { Colours = Mode(SectionColours.Top) }, 95, true));
        var off = load with { Colours = Mode(SectionColours.Off) };
        Assert.Null(ReadingRules.FullLoadPercentOf(off));
        Assert.Equal(default, ReadingRules.Decide(off, 95, true));
    }

    [Fact]
    public void AlertLimitsWinOverFullLoad_AndColourTheWholeBar()
    {
        var load = Facts(SensorKind.Load, HardwareKind.Cpu) with
        {
            Rule = new AlertRule { WarningAbove = 95, CriticalAbove = 99 },
            Colours = Mode(SectionColours.Top),
        };
        Assert.Equal(new BarDecision(BarState.FullLoad, TopOnly: true), ReadingRules.Decide(load, 94, true));
        Assert.Equal(new BarDecision(BarState.Warning), ReadingRules.Decide(load, 96, true));
        Assert.Equal(new BarDecision(BarState.Critical), ReadingRules.Decide(load, 99, true));
        Assert.Equal(new BarDecision(BarState.Critical), ReadingRules.Decide(load with { Colours = Mode(SectionColours.Off) }, 99, true));
    }

    [Fact]
    public void TheUsersRuleReplacesTheThresholds_AndSwitchedOffMeansNoLimit()
    {
        var own = Ram() with { Rule = new AlertRule { WarningAbove = 97 } };
        Assert.Equal(BarState.Normal, ReadingRules.Decide(own, 95, false).State);
        Assert.Equal(BarState.Warning, ReadingRules.Decide(own, 97, false).State);

        var off = CpuTemperature() with { Rule = new AlertRule { Enabled = false, WarningAbove = 85 } };
        Assert.Null(ReadingRules.LimitsOf(off));
        Assert.Equal(BarState.Normal, ReadingRules.Decide(off, 99, false).State);
    }

    [Fact]
    public void ATilesOwnLimitsReplaceTheRule()
    {
        var tile = CpuTemperature() with { TileWarning = 60 };
        Assert.Equal(BarState.Warning, ReadingRules.Decide(tile, 96, false).State);
        Assert.Equal("warns at 60", ReadingScale.Of(tile, culture: Us).LimitTextFor(BarState.Critical));
        Assert.Equal("warns at 60", ReadingScale.Of(tile, culture: Us).ShortLimitTextFor(BarState.Critical));
    }

    [Fact]
    public void ATemperatureWithoutARule_HasNoHiddenLimit()
    {
        var coolant = Facts(SensorKind.Temperature, HardwareKind.Cooler, "Coolant");
        Assert.Equal(BarState.Normal, ReadingRules.Decide(coolant, 99, false).State);
        var scale = ReadingScale.Of(coolant, culture: Us);
        Assert.Equal("no limit set", scale.LimitText);
        Assert.Null(scale.Mark);
        Assert.Equal(("0", "100"), (scale.MinimumText, scale.MaximumText));
        Assert.Equal("", ReadingScale.Of(Facts(SensorKind.Load, HardwareKind.Gpu), culture: Us).LimitText);
    }

    [Fact]
    public void AnEmptyFanHeader_AndAMissingReading_AreNormal()
    {
        var fan = Facts(SensorKind.Fan, HardwareKind.SuperIo, "Pump Fan") with { Rule = new AlertRule { CriticalBelow = 200 } };
        Assert.Equal(BarState.Critical, ReadingRules.Decide(fan, 0, false).State);
        Assert.Equal(BarState.Normal, ReadingRules.Decide(fan with { IsRuleArmed = false }, 0, false).State);
        Assert.Equal(BarState.Normal, ReadingRules.Decide(CpuTemperature(), null, true).State);
        Assert.Equal(BarState.Normal, ReadingRules.Decide(CpuTemperature(), double.NaN, true).State);
    }

    [Fact]
    public void TemperatureScale_InBothUnits()
    {
        var c = ReadingScale.Of(CpuTemperature(), culture: Us);
        Assert.Equal(0.85, c.Mark!.Value, 6);
        Assert.Equal(0.45, c.PositionOf(45)!.Value, 6);
        Assert.Equal(1, c.PositionOf(120));
        Assert.Equal("warns at 85", c.LimitTextFor(BarState.Warning));
        Assert.Equal("warns at 85, critical from 95", c.LimitTextFor(BarState.Critical));
        Assert.Equal(("warns at 85", "critical from 95"), (c.ShortLimitTextFor(BarState.Warning), c.ShortLimitTextFor(BarState.Critical)));

        var f = ReadingScale.Of(CpuTemperature(), TemperatureUnit.Fahrenheit, Us);
        Assert.Equal(("32", "212"), (f.MinimumText, f.MaximumText));
        Assert.Equal("warns at 185, critical from 203", f.FullLimitText);
        Assert.Equal(c.Mark, f.Mark);
        Assert.Equal(c.PositionOf(45), f.PositionOf(45));
    }

    /// <summary>The words beside a bar and in the sensor table, which no state changes, and a mark for each number in them.</summary>
    [Theory]
    [InlineData(85.0, 95.0, null, null, "warns at 85, critical from 95", "limits 85 and 95", "85 and 95", "0.85 0.95")]
    [InlineData(85.0, null, null, null, "warns at 85", "warns at 85", "warns at 85", "0.85")]
    [InlineData(null, 95.0, null, null, "critical from 95", "critical from 95", "critical from 95", "0.95")]
    [InlineData(null, null, 80.0, 60.0, "warns below 80, critical below 60", "below 80 and 60", "80 and 60", "0.6v 0.8v")]
    [InlineData(null, null, 80.0, null, "warns below 80", "warns below 80", "warns below 80", "0.8v")]
    [InlineData(85.0, null, null, 10.0, "warns at 85, critical below 10", "below 10, above 85", "10 and 85", "0.1v 0.85")]
    [InlineData(null, 95.0, 10.0, null, "warns below 10, critical from 95", "below 10, above 95", "10 and 95", "0.1v 0.95")]
    [InlineData(80.0, 90.0, 20.0, 10.0, "warns below 20 or above 80", "below 20, above 80", "20 and 80", "0.2v 0.8")]
    public void EveryWrittenLimit_HasItsMark(double? warning, double? critical, double? low, double? lowest, string text, string narrow, string shortest, string marks)
    {
        var facts = CpuTemperature() with { Rule = new AlertRule { WarningAbove = warning, CriticalAbove = critical, WarningBelow = low, CriticalBelow = lowest } };
        var scale = ReadingScale.Of(facts, culture: Us);
        Assert.Equal((text, text, narrow, shortest), (scale.BothLimitsText, scale.Words.Full, scale.Words.Narrow, scale.Words.Shortest));
        Assert.Equal(marks, string.Join(' ', scale.Marks.All.Select(m => m.At.ToString("0.##", Us) + (m.IsLow ? "v" : ""))));
    }

    /// <summary>A bar from 0 to 90 names only the limits it reaches; the table and the tooltip have both.</summary>
    [Fact]
    public void ATilesOwnScale_NamesOnlyWhatItReaches()
    {
        var facts = CpuTemperature() with { TileMinimum = 0, TileMaximum = 90 };
        var short90 = ReadingScale.Of(facts, culture: Us);
        Assert.Equal(("warns at 85", "warns at 85", "warns at 85, critical from 95"), (short90.Words.Full, short90.Words.Narrow, short90.BothLimitsText));
        Assert.Single(short90.Marks.All);
        var late = ReadingScale.Of(facts with { TileMinimum = 90, TileMaximum = 100 }, culture: Us);
        Assert.Equal(("critical from 95", "critical from 95", 0.5), (late.Words.Full, late.Words.Single, late.SingleMark));
        Assert.Equal(("", 0), (ReadingScale.Of(facts with { TileMaximum = 60 }, culture: Us) is var none ? none.Words.Full : null, none.Marks.All.Count()));

        // A learned end grows when a reading passes the limit: the words must not come with the state.
        var power = Facts(SensorKind.Power, HardwareKind.Cpu) with { Maximum = 180, Rule = new AlertRule { WarningAbove = 250 } };
        Assert.Equal("warns at 250", ReadingScale.Of(power, culture: Us).Words.Full);
    }

    [Fact]
    public void AGraphsLine_HasItsOwnNumber()
    {
        var scale = ReadingScale.Of(CpuTemperature() with { Rule = new AlertRule { WarningBelow = 10, CriticalAbove = 95 } }, culture: Us);
        Assert.Equal(("critical from 95", 0.95), (scale.LineText, scale.LineMark));

        // The first limit the scale reaches, with its own words; a low one where there is no other.
        scale = ReadingScale.Of(CpuTemperature() with { TileMinimum = 90, TileMaximum = 100 }, culture: Us);
        Assert.Equal(("critical from 95", 0.5), (scale.LineText, scale.LineMark));
        var fan = Facts(SensorKind.Fan, HardwareKind.SuperIo, "Pump Fan") with { Maximum = 1000, Rule = new AlertRule { WarningBelow = 800, CriticalBelow = 600 } };
        scale = ReadingScale.Of(fan, culture: Us);
        Assert.Equal(("warns below 800", 0.8), (scale.LineText, scale.LineMark));
        scale = ReadingScale.Of(fan with { Rule = new AlertRule { CriticalBelow = 200 } }, culture: Us);
        Assert.Equal(("", null), (scale.LineText, scale.LineMark));
    }

    /// <summary>Asked for with every reading: the same facts give the same scale, and whatever it is made from makes a new one.</summary>
    [Fact]
    public void AScale_IsWrittenOnce()
    {
        var rule = new AlertRule { WarningAbove = 85, CriticalAbove = 95 };
        var facts = CpuTemperature() with { Rule = rule };
        var scale = ReadingScale.Of(facts, culture: Us);
        Assert.Contains(Enumerable.Range(0, 50), _ => // other tests use the store too, and it is emptied when full
            ReferenceEquals(ReadingScale.Of(facts, culture: Us), ReadingScale.Of(facts with { Held = AlertLevel.Critical }, culture: Us)));
        Assert.NotEqual(scale, ReadingScale.Of(facts, TemperatureUnit.Fahrenheit, Us));
        Assert.Equal("0", ReadingScale.Of(facts, culture: Us).MinimumText);
        rule.WarningAbove = 82.5; // the same object, changed
        Assert.Equal("warns at 82.5, critical from 95", ReadingScale.Of(facts, culture: Us).Words.Full);
        var comma = (CultureInfo)Us.Clone(); // the same name with the user's own decimal sign
        comma.NumberFormat.NumberDecimalSeparator = ",";
        Assert.Equal("warns at 82,5, critical from 95", ReadingScale.Of(facts, culture: comma).Words.Full);
    }

    /// <summary>Asked for by two threads at once, a scale isn't written over: both get the same one.</summary>
    [Fact]
    public void AScaleAskedForTwiceAtOnce_IsOne()
    {
        var facts = CpuTemperature() with { Rule = new AlertRule { WarningAbove = 85, CriticalAbove = 95 } };
        var different = 0;
        for (var i = 0; i < 2000; i++)
        {
            var one = facts with { TileMaximum = 200 + (i / 4096.0) };
            var both = new ReadingScale[2];
            Parallel.For(0, 2, n => both[n] = ReadingScale.Of(one, culture: Us));
            different += ReferenceEquals(both[0], both[1]) ? 0 : 1;
        }

        Assert.InRange(different, 0, 20); // not none: the store is emptied when full, now and then just between the two
    }

    [Fact]
    public void ARail_AndAStoppedFan_KeepTheirWords()
    {
        var rail = ReadingScale.Of(Facts(SensorKind.Voltage, HardwareKind.SuperIo, "+12V") with { Nominal = 12 }, culture: Us);
        Assert.Equal(("warns below 11.4 or above 12.6", "warns below 11.4 or above 12.6"), (rail.BothLimitsText, rail.Words.Full));
        var fan = Facts(SensorKind.Fan, HardwareKind.SuperIo, "Pump Fan") with { Maximum = 3620, Rule = new AlertRule { CriticalBelow = 200 } };
        Assert.Equal("if it stops", ReadingScale.Of(fan, culture: Us).Words.Narrow);
        var vram = Facts(SensorKind.SmallData, HardwareKind.Gpu, "GPU Memory Used") with { Maximum = 8192, MaximumIsReal = true };
        Assert.Equal("limits 80 and 90 %", ReadingScale.Of(vram, culture: Us).Words.Narrow);
    }

    [Fact]
    public void OnlyACriticalLimit_StandsAtTheMark()
    {
        var scale = ReadingScale.Of(CpuTemperature(warning: null), culture: Us);
        Assert.Equal(0.95, scale.Mark!.Value, 6);
        Assert.Equal("critical from 95", scale.LimitText);
    }

    [Fact]
    public void VoltageScale_IsEightPercentEachWay()
    {
        var rail = Facts(SensorKind.Voltage, HardwareKind.SuperIo, "+12V") with { Nominal = 12 };
        var scale = ReadingScale.Of(rail, culture: Us);
        Assert.Equal(11.04, scale.Minimum, 6);
        Assert.Equal(12.96, scale.Maximum, 6);
        Assert.Equal(("−8 %", "0", "+8 %"), (scale.MinimumText, scale.MiddleText, scale.MaximumText));
        Assert.Equal(0.5, scale.PositionOf(12)!.Value, 6);
        Assert.Equal("warns below 11.4 or above 12.6", scale.LimitText);
        Assert.Equal(BarState.Warning, ReadingRules.Decide(rail, 11.28, false).State);

        var negative = ReadingScale.Of(rail with { Nominal = -12 }, culture: Us);
        Assert.True(negative.Minimum < negative.Maximum);
        Assert.Equal(BarState.Normal, ReadingRules.Decide(rail with { Nominal = -12 }, -11, false).State);
        Assert.Equal(BarState.Warning, ReadingRules.Decide(rail with { Nominal = -12 }, -10.5, false).State);
    }

    [Fact]
    public void CmosBattery_HasNoScale_OnlyAMinimum()
    {
        var battery = Facts(SensorKind.Voltage, HardwareKind.SuperIo, "CMOS Battery") with { Nominal = 3 };
        var scale = ReadingScale.Of(battery, culture: Us);
        Assert.False(scale.HasScale);
        Assert.Null(scale.PositionOf(3.16));
        Assert.Equal("warns below 2.8", scale.LimitText);
        Assert.Equal(BarState.Normal, ReadingRules.Decide(battery, 3.16, false).State);
        Assert.Equal(BarState.Warning, ReadingRules.Decide(battery, 2.7, false).State);
    }

    [Fact]
    public void OtherScales()
    {
        var pump = Facts(SensorKind.Fan, HardwareKind.SuperIo, "Pump Fan") with { Maximum = 3620, Rule = new AlertRule { CriticalBelow = 200 } };
        var scale = ReadingScale.Of(pump, culture: Us);
        Assert.Equal(("0", "3,620", "if it stops"), (scale.MinimumText, scale.MaximumText, scale.LimitText));
        Assert.Null(scale.Mark);
        Assert.Equal("critical below 800", ReadingScale.Of(pump with { Rule = new AlertRule { CriticalBelow = 800 } }, culture: Us).LimitText);

        var power = Facts(SensorKind.Power, HardwareKind.Cpu);
        Assert.False(ReadingScale.Of(power, culture: Us).HasScale); // nothing learned yet
        Assert.Equal("172", ReadingScale.Of(power with { Maximum = 171.6 }, culture: Us).MaximumText);

        var vram = Facts(SensorKind.SmallData, HardwareKind.Gpu, "GPU Memory Used") with { Maximum = 8192, MaximumIsReal = true };
        Assert.Equal("warns at 80 %, critical from 90 %", ReadingScale.Of(vram, culture: Us).FullLimitText);
        Assert.Equal(0.8, ReadingScale.Of(vram, culture: Us).Mark!.Value, 6);

        var own = ReadingScale.Of(CpuTemperature() with { TileMinimum = 20, TileMaximum = 90 }, culture: Us);
        Assert.Equal(("20", "90"), (own.MinimumText, own.MaximumText));
    }

    [Fact]
    public void PowerIsAtFullLoad_OnlyWithALearnedMaximum_WhileTheDeviceIsBusy()
    {
        var idle = Facts(SensorKind.Power, HardwareKind.Gpu, "GPU Package") with { Maximum = 20 };
        Assert.Equal(BarState.Normal, ReadingRules.Decide(idle, 20, isFullLoad: true).State);

        var card = idle with { Maximum = 200, MaximumIsReal = true };
        Assert.Equal(90, ReadingRules.FullLoadPercentOf(card));
        Assert.Equal(BarState.FullLoad, ReadingRules.Decide(card, 190, isFullLoad: true).State);
        Assert.Equal(0.95, ReadingRules.FullLoadShareOf(card, 190, 99)!.Value, 6);
        Assert.Equal(0.03, ReadingRules.FullLoadShareOf(card, 190, 3)!.Value, 6); // near its highest, but idle
        Assert.Null(ReadingRules.FullLoadShareOf(card, 190, null));
        Assert.Null(ReadingRules.FullLoadShareOf(card, null, 99));
        Assert.Equal(0.95, ReadingRules.FullLoadShareOf(Facts(SensorKind.Load, HardwareKind.Gpu), 95, null)!.Value, 6);
    }

    [Fact]
    public void AStoppedFan_IsNeverAtFullSpeed_AndADutyIsNoSpeed()
    {
        var fan = Facts(SensorKind.Fan, HardwareKind.SuperIo) with { Maximum = 1800, MaximumIsReal = true };
        Assert.Equal(BarState.Normal, ReadingRules.Decide(fan, 0, isFullLoad: true).State);
        Assert.Equal("Full speed", ReadingRules.TextOf(BarState.FullLoad, SensorKind.Fan));
        Assert.Equal("Full duty", ReadingRules.TextOf(BarState.FullLoad, SensorKind.Control));
    }

    [Theory]
    [InlineData(85, 95.0, 100)]
    [InlineData(95, 99.5, 100)]
    [InlineData(97, 100.0, 110)]
    [InlineData(95, 105.0, 110)]
    [InlineData(105, null, 110)]
    [InlineData(105, 110.0, 120)]
    public void ATemperatureBar_EndsAboveItsLimits(double warning, double? critical, double end)
    {
        var scale = ReadingScale.Of(CpuTemperature(warning, critical), culture: Us);
        Assert.Equal(end, scale.Maximum);
        Assert.Equal(warning / end, scale.Mark!.Value, 6);
        Assert.Equal(critical / end, scale.CriticalMark);

        var off = CpuTemperature() with { Rule = new AlertRule { Enabled = false, WarningAbove = 105 } };
        Assert.Equal(100, ReadingScale.Of(off, culture: Us).Maximum);
    }
}
