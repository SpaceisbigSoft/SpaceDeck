using System.Globalization;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Readings;
using SpaceDeck.Core.Status;

namespace SpaceDeck.Core.Tests;

public sealed class ClosestToLimitTests
{
    private static readonly CultureInfo En = CultureInfo.InvariantCulture;

    private readonly ClosestToLimit _list = new();

    private static LimitReading Temperature(string id, double value, double warning, HardwareKind hardware = HardwareKind.Gpu, string? name = null, double? peak = null, string part = "gpu") =>
        new(new ReadingFacts(id, SensorKind.Temperature, hardware, name ?? id) { Rule = new AlertRule { WarningAbove = warning, CriticalAbove = warning + 10 } }, part, value, null, peak);

    private static LimitReading Ram(double percent, SectionColours? colours = null) =>
        new(new ReadingFacts("ram", SensorKind.Load, HardwareKind.Memory, "Memory", "Generic Memory") { Colours = colours ?? SectionColours.Default }, "mem", percent);

    private static LimitReading Rail(string id, double nominal, double value, AlertRule? rule = null, double? low = null, double? high = null) =>
        new(new ReadingFacts(id, SensorKind.Voltage, HardwareKind.SuperIo, id) { Nominal = nominal, Rule = rule }, "board", value, low, high);

    private long _nowMs;

    private IReadOnlyList<ClosestEntry> Update(params LimitReading[] readings) => _list.Update(readings, _nowMs += 1000);

    private List<string> Ids(params LimitReading[] readings) => [.. Update(readings).Select(e => e.Facts.Id)];

    [Fact]
    public void EachReading_IsMeasuredAgainstItsOwnWarning_NearestFirst()
    {
        var entries = Update([Temperature("GPU Core", 45, 85), Ram(70), Temperature("GPU Hot Spot", 66, 95)]);
        Assert.Equal(["ram", "GPU Hot Spot", "GPU Core"], entries.Select(e => e.Facts.Id));
        Assert.Equal([0.875, 66 / 95d, 45 / 85d], entries.Select(e => e.Share)); // not 70, 66 and 45 % of 100
        Assert.Equal(["88 %", "69 %", "53 %"], entries.Select(e => e.ShareText(En)));
    }

    [Fact]
    public void PastTheLimit_IsSaidInWords()
    {
        var past = Assert.Single(Update([Ram(87)]));
        Assert.Equal(("past it", true, BarState.Warning), (past.ShareText(En), past.IsPast, past.State));
        Assert.Equal(BarState.Critical, Assert.Single(Update([Ram(95)])).State);
        Assert.True(Assert.Single(Update([Ram(80)])).IsPast); // at the limit counts, as everywhere

        var almost = Assert.Single(Update([Ram(79.9)]));
        Assert.Equal(("99 %", false), (almost.ShareText(En), almost.IsPast));
    }

    [Fact]
    public void WhatHasNoLimit_OrAnIgnoredOne_IsLeftOut()
    {
        var facts = new ReadingFacts("t", SensorKind.Temperature, HardwareKind.Gpu, "GPU Core");
        Assert.Empty(Update(
        [
            new(facts, "gpu", 90),
            new(facts with { Rule = new AlertRule { WarningAbove = 80, Enabled = false } }, "gpu", 90),
            new(facts with { Rule = new AlertRule { WarningAbove = 80 }, IsRuleArmed = false }, "gpu", 90),
            Ram(90, SectionColours.Default with { NearMax = SectionColours.Off }),
            new(new ReadingFacts("clock", SensorKind.Clock, HardwareKind.Cpu, "P-Core #1") { Maximum = 6000 }, "cpu", 6000),
            new(new ReadingFacts("load", SensorKind.Load, HardwareKind.Cpu, "CPU Total"), "cpu", 100),
            new(new ReadingFacts("power", SensorKind.Power, HardwareKind.Cpu, "CPU Package") { Maximum = 200 }, "cpu", 200),
            Temperature("limit", 85, 85, HardwareKind.Memory, "Thermal Sensor Critical High Limit"),
            Temperature("none", double.NaN, 85),
        ]));
    }

    /// <summary>A lower limit has a share only from a nominal value on; a pump's smallest speed has none.</summary>
    [Fact]
    public void LowerLimits_CountFromTheNominalValue_OrNotAtAll()
    {
        var pump = new ReadingFacts("pump", SensorKind.Fan, HardwareKind.SuperIo, "Pump Fan") { Rule = new AlertRule { CriticalBelow = 200 } };
        Assert.Null(ClosestToLimit.ShareOf(pump, 2900));

        var battery = Rail("battery", 3, 0).Facts;
        Assert.Equal(0.5, ClosestToLimit.ShareOf(battery, 2.9)!.Value, 6);
        Assert.Equal(0, ClosestToLimit.ShareOf(battery, 3.15)); // more than new: nowhere near
        Assert.Empty(Update([Rail("battery", 3, 3.15)]));

        var twelve = Rail("+12V", 12, 0).Facts; // 11.4 to 12.6 V
        Assert.Equal(0.5, ClosestToLimit.ShareOf(twelve, 12.3)!.Value, 6);
        Assert.Equal(0.5, ClosestToLimit.ShareOf(twelve, 11.7)!.Value, 6);
        Assert.Equal(0.5, ClosestToLimit.ShareOf(Rail("-12V", -12, 0).Facts, -12.6)!.Value, 6); // 10 % there
    }

    [Fact]
    public void ALimitOnTheWrongSideOfTheNominalValue_StillCounts() =>
        Assert.Equal(1, ClosestToLimit.ShareOf(Rail("+12V", 12, 0, new AlertRule { WarningAbove = 11.9 }).Facts, 11.9));

    [Fact]
    public void WithoutAWarning_TheCriticalLimitStandsInForIt() =>
        Assert.Equal(0.5, ClosestToLimit.ShareOf(Temperature("t", 0, 1).Facts with { Rule = new AlertRule { CriticalAbove = 90 } }, 45));

    [Fact]
    public void PastALowerLimitWithoutAShare_IsStillPast()
    {
        var facts = new ReadingFacts("t", SensorKind.Temperature, HardwareKind.Gpu, "Room") { Rule = new AlertRule { WarningAbove = 40, WarningBelow = 5 } };
        var entry = Assert.Single(Update([new(facts, "x", 4)]));
        Assert.Equal((true, 1d), (entry.IsPast, entry.Share));
    }

    [Fact]
    public void OneEntry_PerPartAndKind()
    {
        LimitReading Drive(string id, double used) => new(new ReadingFacts(id, SensorKind.Load, HardwareKind.Storage, "Used Space", id), id, used);
        Assert.Equal(["core2", "d", "dimm4", "GPU Hot Spot", "GPU Core", "+5V"], Ids(
            Temperature("package", 60, 85, HardwareKind.Cpu, "CPU Package", part: "cpu"),
            Temperature("core1", 50, 85, HardwareKind.Cpu, "P-Core #1", part: "cpu"),
            Temperature("core2", 71, 85, HardwareKind.Cpu, "P-Core #2", part: "cpu"),
            Temperature("dimm2", 37, 55, HardwareKind.Memory, "DIMM #2", part: "stick2"),
            Temperature("dimm4", 41, 55, HardwareKind.Memory, "DIMM #4", part: "stick4"),
            Drive("c", 30),
            Drive("d", 60),
            Rail("+12V", 12, 12.1),
            Rail("+5V", 5, 5.1),
            Temperature("GPU Core", 45, 85),
            Temperature("GPU Hot Spot", 60, 95)));
    }

    [Fact]
    public void UsedMemory_IsOneEntry_InPercent()
    {
        var gb = new LimitReading(new ReadingFacts("gb", SensorKind.SmallData, HardwareKind.Gpu, "GPU Memory Used") { Maximum = 8192, MaximumIsReal = true }, "gpu", 6000);
        var percent = new LimitReading(new ReadingFacts("lhm:/gpu-nvidia/0/load", SensorKind.Load, HardwareKind.Gpu, "GPU Memory"), "gpu", 73);
        Assert.Equal("lhm:/gpu-nvidia/0/load", Assert.Single(Update([gb, percent])).Facts.Id);
        Assert.Equal(6000 / (8192 * 0.8), Assert.Single(Update([gb])).Share, 6);
    }

    [Fact]
    public void TheOrder_DoesNotJump_UntilTheDifferenceIsClear()
    {
        LimitReading A(double v) => Temperature("GPU Core", v, 100);
        LimitReading B(double v) => Temperature("GPU Hot Spot", v, 100);
        Assert.Equal(["GPU Core", "GPU Hot Spot"], Ids(A(60), B(59)));
        Assert.Equal(["GPU Core", "GPU Hot Spot"], Ids(A(60), B(61.5)));
        Assert.Equal(["GPU Hot Spot", "GPU Core"], Lasting(A(60), B(63)));
        Assert.Equal(["GPU Hot Spot", "GPU Core"], Lasting(A(60), B(59)));
        Assert.Equal(["GPU Core", "GPU Hot Spot"], Lasting(A(60), B(57)));
        Assert.Equal(["GPU Hot Spot"], Ids(B(57)));
        Assert.Equal(["GPU Core", "GPU Hot Spot"], Ids(B(57), A(58))); // one that comes back takes its own place
    }

    /// <summary>A processor between 64 and 72 °C beside memory at 72 % of its way changed places with it every second.</summary>
    [Fact]
    public void TheOrder_DoesNotJump_UntilTheDifferenceLasts()
    {
        LimitReading[] Pair(double cpu) => [Temperature("cpu", cpu, 95), Temperature("other", 72, 100)];
        Assert.Equal(["other", "cpu"], Ids(Pair(64)));
        for (var i = 0; i < 20; i++)
        {
            Assert.Equal(["other", "cpu"], Ids(Pair(i % 2 == 0 ? 72 : 64)));
        }

        for (var i = 0; i < 10; i++)
        {
            Assert.Equal(["other", "cpu"], Ids(Pair(72)));
        }

        Assert.Equal(["cpu", "other"], Ids(Pair(72))); // ten seconds
        Assert.Equal(["cpu", "other"], Ids(Pair(64))); // and the same the other way round
        Assert.Equal(["other", "cpu"], Lasting(Pair(64)));
    }

    [Fact]
    public void OnePastItsLimit_GoesAheadAtOnce()
    {
        LimitReading[] Pair(double one, double two) => [Temperature("one", one, 100), Temperature("two", two, 100)];
        Assert.Equal(["one", "two"], Ids(Pair(99.5, 60)));
        Assert.Equal(["two", "one"], Ids(Pair(99.5, 100))); // however near the other is
        Assert.Equal(["one", "two"], Ids(Pair(101, 90)));
        Assert.Equal(["one", "two"], Ids(Pair(99, 98)));
    }

    /// <summary>"past it" stood beside 84 °C with a limit of 85.</summary>
    [Fact]
    public void WhileOnlyTheMarkStands_TheWordsGoByTheReading()
    {
        var held = Temperature("cpu", 84, 85, peak: 84);
        held = held with { Facts = held.Facts with { Held = AlertLevel.Warning } };
        var entries = Update(Temperature("near", 99.5, 100), held);
        Assert.Equal(["cpu", "near"], entries.Select(e => e.Facts.Id)); // the marked one is first
        Assert.Equal((BarState.Warning, false, "99 %", "99 %"), (entries[0].State, entries[0].IsPast, entries[0].ShareText(En), entries[0].PeakText(En)));
    }

    /// <summary>The same readings for as long as an entry must be nearer.</summary>
    private List<string> Lasting(params LimitReading[] readings)
    {
        Ids(readings);
        _nowMs += (long)ClosestToLimit.Hold.TotalMilliseconds;
        return Ids(readings);
    }

    [Fact]
    public void TheHottestCore_KeepsItsPlace_WhileAnotherIsAboutAsHot()
    {
        LimitReading[] Cores(double one, double two) =>
        [
            Temperature("core1", one, 100, HardwareKind.Cpu, "P-Core #1", one, "cpu"),
            Temperature("core2", two, 100, HardwareKind.Cpu, "P-Core #2", two + 5, "cpu"),
        ];
        Assert.Equal(["core1"], Ids(Cores(70, 69)));
        var same = Assert.Single(Update(Cores(70, 71)));
        Assert.Equal(("core1", 0.76), (same.Facts.Id, same.PeakShare)); // the peak of all of them
        for (var i = 0; i < 20; i++)
        {
            Assert.Equal(["core1"], Ids(Cores(70, i % 2 == 0 ? 75 : 68))); // the hottest changed with every reading
        }

        Assert.Equal(["core1"], Ids(Cores(70, 73)));
        Assert.Equal(["core2"], Lasting(Cores(70, 73)));
    }

    [Fact]
    public void ThePeak_IsAShareToo()
    {
        var entry = Assert.Single(Update([Temperature("GPU Core", 45, 80, peak: 60)]));
        Assert.Equal((0.75, "75 %"), (entry.PeakShare, entry.PeakText(En)));
        Assert.Equal("past it", Assert.Single(Update([Temperature("GPU Core", 45, 80, peak: 81)])).PeakText(En));
        Assert.Equal("", Assert.Single(Update([Temperature("GPU Core", 45, 80)])).PeakText(En));

        var rail = Assert.Single(Update([Rail("+12V", 12, 12.06, low: 11.7, high: 12.12)]));
        Assert.Equal(0.5, rail.PeakShare!.Value, 6);
    }

    [Fact]
    public void Names_AreTheRowsOwnWords()
    {
        Assert.Equal("RAM", ClosestToLimit.NameOf(Ram(1).Facts));
        Assert.Equal("VRAM", ClosestToLimit.NameOf(new ReadingFacts("lhm:/gpu-nvidia/0/load", SensorKind.Load, HardwareKind.Gpu, "GPU Memory")));
        Assert.Equal("Hot spot", ClosestToLimit.NameOf(Temperature("x", 1, 2, name: "GPU Hot Spot").Facts));
        Assert.Equal("GPU core", ClosestToLimit.NameOf(Temperature("x", 1, 2, name: "GPU Core").Facts));
        Assert.Equal("P-Core 5", ClosestToLimit.NameOf(Temperature("x", 1, 2, HardwareKind.Cpu, "P-Core #5").Facts));
    }

    /// <summary>Both began with "Samsung SSD 990 PRO", which is where a narrow entry is cut off.</summary>
    [Fact]
    public void ADrivesTwoEntries_DifferFromTheFirstLetters()
    {
        ReadingFacts Drive(SensorKind kind, string name) => new(name, kind, HardwareKind.Storage, name, "Samsung SSD 990 PRO");
        Assert.Equal(["Drive space", "Drive temp"],
            new[] { Drive(SensorKind.Load, "Used Space"), Drive(SensorKind.Temperature, "Temperature") }.Select(ClosestToLimit.ShortNameOf));
        Assert.Equal("Samsung SSD 990 PRO temperature", ClosestToLimit.NameOf(Drive(SensorKind.Temperature, "Temperature")));
        Assert.Equal("RAM", ClosestToLimit.ShortNameOf(Ram(1).Facts));
        Assert.Equal("CPU", ClosestToLimit.ShortNameOf(Temperature("x", 1, 2, HardwareKind.Cpu, "CPU Package").Facts));
        Assert.All(new[] { "Core (Tctl/Tdie)", "Core (Tdie)", "CCDs Max (Tdie)" }, n => Assert.Equal("CPU", ClosestToLimit.ShortNameOf(Temperature("x", 1, 2, HardwareKind.Cpu, n).Facts)));
        Assert.Equal("P-Core 5", ClosestToLimit.ShortNameOf(Temperature("x", 1, 2, HardwareKind.Cpu, "P-Core #5").Facts));
    }

    [Fact]
    public void AWarningsButtons_AreThoseThatExist()
    {
        var silence = new StatusAction(StatusActionKind.Silence, "Silence until it clears", "s");
        var row = new StatusAlertRow("s", AlertLevel.Critical, "", "", silence, null);
        Assert.Equal(["Show graph", "Edit limit", "Silence"], WarningTexts.ActionsOf(row, "s", "s").Select(a => a.Text));

        // Memory's limit is set at its section, and it never reminds.
        var memory = row with { Action = new(StatusActionKind.ShowGraph, "Show graph", "s") };
        Assert.Equal([memory.Action!], WarningTexts.ActionsOf(memory, "s", null));

        var fix = new StatusAction(StatusActionKind.Fix, "Fix…");
        Assert.Equal([fix], WarningTexts.ActionsOf(row with { Action = fix }, null, null));
        Assert.Empty(WarningTexts.ActionsOf(row with { Action = null }, null, null));
    }

    [Fact]
    public void TheRest_IsCounted_AndCalmIsOneSentence()
    {
        Assert.Equal("and 4 more", WarningTexts.More(5, 1));
        Assert.Null(WarningTexts.LimitsWithoutSensor([]));
        Assert.Equal("Not found: GPU Core. Its limits don’t work.", WarningTexts.LimitsWithoutSensor([("GPU Core", false)]));
        Assert.Equal("Not found: 2 sensors with limits. Those limits don’t work. Switched off: SSD. Its limits don’t work.",
            WarningTexts.LimitsWithoutSensor([("A", false), ("SSD", true), ("B", false)]));
        Assert.Equal("", WarningTexts.More(3, 3));
        Assert.Equal(WarningTexts.Nothing, WarningTexts.Calm(new(StatusSeverity.Info, "Recording since 9:14 PM.")).Text);
        Assert.Equal(StatusSeverity.Waiting, WarningTexts.Calm(new(StatusSeverity.Waiting, "Waiting for sensors.")).Severity);
        Assert.Null(WarningTexts.Calm(new(StatusSeverity.Calm, "All good.", new(StatusActionKind.ShowAll, "Show all"))).Action);
    }

    [Fact]
    public void OnePastItsLimit_IsNamedBeforeOneThatIsOnlyNear()
    {
        LimitReading[] Drives(double one, double two) =>
        [
            Temperature("one", one, 85, HardwareKind.Storage, "Temperature", part: "one"),
            Temperature("two", two, 85, HardwareKind.Storage, "Temperature", part: "two"),
        ];
        Assert.Equal(["one"], Ids(Drives(84, 83)));
        var entry = Assert.Single(Update(Drives(84, 85.5)));
        Assert.Equal(("two", BarState.Warning), (entry.Facts.Id, entry.State));
        Assert.Equal(["two"], Ids(Drives(84, 84.5))); // back, and about as near: it stays
    }

    /// <summary>Both are called "CPU" in the narrow list: never two rows of one processor, also with both past their limit.</summary>
    [Theory]
    [InlineData(96, 95)]
    [InlineData(103, 101)]
    public void ARyzensTwoTemperatures_AreOneEntry(double tctl, double ccds)
    {
        var entry = Assert.Single(new ClosestToLimit().Update(
            [Temperature("a", tctl, 100, HardwareKind.Cpu, "Core (Tctl/Tdie)", part: "cpu"), Temperature("b", ccds, 100, HardwareKind.Cpu, "CCDs Max (Tdie)", part: "cpu")], 0));
        Assert.Equal("CPU", ClosestToLimit.ShortNameOf(entry.Facts));
    }
}
