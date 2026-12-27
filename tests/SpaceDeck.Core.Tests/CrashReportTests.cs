using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Protocol;
using SpaceDeck.Core.Stability;

namespace SpaceDeck.Core.Tests;

public class CrashReportTests
{
    // 2026-12-04 21:10:00 UTC
    private const long T0 = 1_796_418_600_000;

    private static readonly CrashRingSensor CpuTemp = new("lhm:/cpu/0/temp/0", "CPU Package", "AMD Ryzen 9 7950X", SensorKind.Temperature);
    private static readonly CrashRingSensor GpuPower = new("lhm:/gpu/0/power/0", "GPU Power", "NVIDIA GeForce RTX 4090", SensorKind.Power);
    private static readonly CrashRingSensor Vcore = new("lhm:/lpc/0/voltage/0", "Vcore", "Nuvoton NCT6799D", SensorKind.Voltage);

    private static KernelPowerEvent Kp(long loggedUnixMs, uint code = 0, bool button = false, long recordId = 1) =>
        new(DateTimeOffset.FromUnixTimeMilliseconds(loggedUnixMs), recordId, code, [0x3, 2, 3, 4], button ? 1ul : 0ul, false, 0);

    [Fact]
    public void Ring_RoundTripsSamples_OldestFirst_AcrossTheWrap()
    {
        CrashRingSensor[] sensors = [CpuTemp, GpuPower];
        const int slots = 3;
        var header = CrashRing.Header(sensors, slots);
        var size = CrashRing.SlotSize(sensors.Length);
        var file = new byte[header.Length + (slots * size)];
        header.CopyTo(file, 0);

        // Five samples into three slots: slots hold 3, 4, 2 (4 and 3 wrapped over 0 and 1).
        for (var i = 0; i < 5; i++)
        {
            CrashRing.WriteSlot(file.AsSpan(header.Length + ((i % slots) * size), size), T0 + (i * 1000), [50f + i, float.NaN]);
        }

        var data = CrashRing.Read(new MemoryStream(file));

        Assert.Equal(sensors, data.Sensors);
        Assert.Equal(new[] { T0 + 2000, T0 + 3000, T0 + 4000 }, data.Rows.Select(r => r.TimeUnixMs));
        Assert.Equal(54f, data.Rows[^1].Values[0]);
        Assert.True(float.IsNaN(data.Rows[^1].Values[1]));
    }

    [Fact]
    public void Ring_SkipsATornSlotAndEmptySlots()
    {
        CrashRingSensor[] sensors = [CpuTemp];
        var header = CrashRing.Header(sensors, 4);
        var size = CrashRing.SlotSize(1);
        var file = new byte[header.Length + (4 * size)];
        header.CopyTo(file, 0);
        CrashRing.WriteSlot(file.AsSpan(header.Length, size), T0, [40f]);
        CrashRing.WriteSlot(file.AsSpan(header.Length + size, size), T0 + 1000, [41f]);
        file[header.Length + size + size - 1] ^= 0xFF; // the closing time of slot 1 didn't make it to the disk

        var data = CrashRing.Read(new MemoryStream(file[..^size])); // and the file is cut short too

        Assert.Equal(new[] { T0 }, data.Rows.Select(r => r.TimeUnixMs));
    }

    [Fact]
    public void Ring_RejectsOtherFiles()
    {
        Assert.Throws<InvalidDataException>(() => CrashRing.Read(new MemoryStream("SDH1xxxxxxxx"u8.ToArray())));
        Assert.Throws<InvalidDataException>(() => CrashRing.Read(new MemoryStream("SDR1"u8.ToArray())));
    }

    [Fact]
    public void Ring_RecordsHeatPowerVoltagesClocksLoadsAndCooling_Only()
    {
        Assert.True(CrashRing.IsRecorded(SensorKind.Temperature));
        Assert.True(CrashRing.IsRecorded(SensorKind.Power));
        Assert.True(CrashRing.IsRecorded(SensorKind.Voltage));
        Assert.True(CrashRing.IsRecorded(SensorKind.Clock));
        Assert.True(CrashRing.IsRecorded(SensorKind.Load));
        Assert.True(CrashRing.IsRecorded(SensorKind.Fan));
        Assert.False(CrashRing.IsRecorded(SensorKind.Throughput));
        Assert.False(CrashRing.IsRecorded(SensorKind.Data));
        Assert.False(CrashRing.IsRecorded(SensorKind.Timing));
    }

    [Fact]
    public void Summarize_TakesTheWindowBeforeTheLastReading_AcrossBothFiles()
    {
        // The previous layout (before a sensor-group change) and the current one; the CPU is in both.
        var previous = new CrashRingData([CpuTemp, Vcore], [(T0, [90f, 1.0f]), (T0 + 60_000, [70f, 1.2f])]);
        var current = new CrashRingData(
            [GpuPower, CpuTemp],
            [(T0 + 400_000, [300f, 75f]), (T0 + 410_000, [412f, float.NaN]), (T0 + 420_000, [350f, 80f])]);

        var summary = CrashReports.Summarize([previous, current], TimeSpan.FromMinutes(5));

        Assert.Equal(T0 + 420_000, summary.LastReadingUnixMs);
        Assert.Equal(300, summary.WindowSeconds);
        Assert.Null(summary.Note);

        // The window starts 300 s before the last reading (T0 + 120 s): the previous file's rows are older.
        Assert.Equal(new[] { "CPU Package", "GPU Power" }, summary.Sensors.Select(s => s.Name)); // Vcore had nothing in the window
        var cpu = summary.Sensors[0];
        Assert.Equal(80f, cpu.Last);
        Assert.Equal(75f, cpu.Min);
        Assert.Equal(80f, cpu.Max);
        Assert.Equal(77.5f, cpu.Average);
        Assert.Equal("AMD Ryzen 9 7950X", cpu.Hardware);

        var gpu = summary.Sensors[1];
        Assert.Equal(350f, gpu.Last);
        Assert.Equal(412f, gpu.Max);
        Assert.Equal(T0 + 410_000, gpu.MaxAtUnixMs);
    }

    [Fact]
    public void Summarize_WithoutReadings_SaysSo()
    {
        var summary = CrashReports.Summarize([new CrashRingData([CpuTemp], [])], CrashReports.SensorWindow);

        Assert.Empty(summary.Sensors);
        Assert.Null(summary.LastReadingUnixMs);
        Assert.NotNull(summary.Note);
    }

    [Fact]
    public void RingBelongsToCrash_OnlyWithoutACleanShutdownInBetween()
    {
        var logged = T0 + 120_000;
        Assert.True(CrashReports.RingBelongsToCrash(T0, logged, []));
        Assert.True(CrashReports.RingBelongsToCrash(T0, logged, [T0 - 1000, logged + 1000]));
        Assert.False(CrashReports.RingBelongsToCrash(T0, logged, [T0 + 5000])); // shut down cleanly, then crashed at the next boot
        Assert.False(CrashReports.RingBelongsToCrash(logged + 1, logged, [])); // readings from after the crash: this start
        Assert.False(CrashReports.RingBelongsToCrash(T0, T0 + (long)TimeSpan.FromHours(25).TotalMilliseconds, []));
    }

    [Fact]
    public void Match_PicksTheEventsOfTheSameStart()
    {
        var kp = Kp(T0);
        BugCheckEvent[] bugChecks =
        [
            new(DateTimeOffset.FromUnixTimeMilliseconds(T0 - 86_400_000), 0x124, [0, 0, 0, 0], null), // a day before
            new(DateTimeOffset.FromUnixTimeMilliseconds(T0 + 90_000), 0x9F, [3, 0, 0, 0], "dump"),
        ];
        DirtyShutdownEvent[] dirty = [new(DateTimeOffset.FromUnixTimeMilliseconds(T0 + 15_000), "unexpected")];

        var (bugCheck, dirtyShutdown) = Assert.Single(CrashReports.Match([kp], bugChecks, dirty));
        Assert.Equal(0x9Fu, bugCheck?.Code);
        Assert.Equal("unexpected", dirtyShutdown?.Text);

        // The next unexpected start came first: the 1001 belongs to that one.
        var both = CrashReports.Match([kp, Kp(T0 + 60_000)], bugChecks, dirty);
        Assert.Null(both[0].BugCheck);
        Assert.Equal(0x9Fu, both[1].BugCheck?.Code);
    }

    [Fact]
    public void Match_TwoCrashesMinutesApart_DontShareAStopCode()
    {
        // A blue screen, then a power cut five minutes later: the second report must not repeat the blue screen.
        BugCheckEvent[] bugChecks = [new(DateTimeOffset.FromUnixTimeMilliseconds(T0 + 60_000), 0x124, [0, 0, 0, 0], "dump")];
        DirtyShutdownEvent[] dirty =
        [
            new(DateTimeOffset.FromUnixTimeMilliseconds(T0 + 5_000), "first"),
            new(DateTimeOffset.FromUnixTimeMilliseconds(T0 + 299_000), "second"), // logged a second before its 41
        ];

        var both = CrashReports.Match([Kp(T0), Kp(T0 + 300_000)], bugChecks, dirty);

        Assert.Equal(0x124u, both[0].BugCheck?.Code);
        Assert.Equal("first", both[0].Dirty?.Text);
        Assert.Null(both[1].BugCheck);
        Assert.Equal("second", both[1].Dirty?.Text);
    }

    [Fact]
    public void RingBelongsToCrash_NotWhenItEndedBeforeTheCrashBefore()
    {
        Assert.True(CrashReports.RingBelongsToCrash(T0 - 10_000, T0, [], T0 - 60_000));
        Assert.False(CrashReports.RingBelongsToCrash(T0 - 90_000, T0, [], T0 - 60_000));
    }

    [Fact]
    public void Build_BlueScreen_TakesTheCodeFrom1001WhenKernelPowerHasNone()
    {
        var bugCheck = new BugCheckEvent(DateTimeOffset.FromUnixTimeMilliseconds(T0 + 60_000), 0x124, [0, 0xffff, 0xbe000000, 0x800400], "dump");
        var report = CrashReports.Build(Kp(T0, recordId: 77), bugCheck, null, CrashSensorSummary.None("none"), new DumpInfo(true, "dump"), 3, T0 + 61_000);

        Assert.Equal(0x124u, report.BugCheckCode);
        Assert.Equal("WHEA_UNCORRECTABLE_ERROR", report.BugCheckName);
        Assert.Equal("Blue screen 0x00000124 WHEA_UNCORRECTABLE_ERROR", report.Cause);
        Assert.Equal(new ulong[] { 0, 0xffff, 0xbe000000, 0x800400 }, report.BugCheckParameters);
        Assert.Equal("Error source: Machine Check Exception", report.ParameterNotes[0]);
        Assert.True(report.DumpWritten);
        Assert.Equal(3, report.WheaNearby);
        Assert.Equal("none", report.SensorNote);
        Assert.EndsWith("-77", report.Id, StringComparison.Ordinal);
        Assert.Equal(T0 + 61_000, report.CreatedUnixMs);
    }

    [Fact]
    public void Build_KernelPowerCodeWins_AndPowerLossIsSaidPlainly()
    {
        var bsod = CrashReports.Build(Kp(T0, code: 0x9F), null, null, CrashSensorSummary.None("x"), new DumpInfo(null, null), 0, T0);
        Assert.Equal("DRIVER_POWER_STATE_FAILURE", bsod.BugCheckName);
        Assert.Null(bsod.DumpWritten);

        var button = CrashReports.Build(Kp(T0, button: true), null, null, CrashSensorSummary.None("x"), new DumpInfo(false, null), 0, T0);
        Assert.True(button.PowerButtonHeld);
        Assert.StartsWith("The power button was held", button.Cause, StringComparison.Ordinal);
        Assert.Null(button.BugCheckName);
        Assert.Equal(new[] { "", "", "", "" }, button.ParameterNotes);

        var power = CrashReports.Build(Kp(T0), null, null, CrashSensorSummary.None("x"), new DumpInfo(false, null), 0, T0);
        Assert.StartsWith("Sudden loss of power or a hard reset", power.Cause, StringComparison.Ordinal);
    }

    [Fact]
    public void Id_IsTheUtcTimeAndRecordNumber()
    {
        Assert.Equal("20261204-211000-12345", CrashReports.Id(Kp(T0, recordId: 12345)));
    }

    [Fact]
    public void Highlights_NameTheHottestTemperatureAndHighestPower()
    {
        var summary = CrashReports.Summarize(
            [new CrashRingData([CpuTemp, GpuPower], [(T0, [83f, 412f])])], CrashReports.SensorWindow);
        var report = CrashReports.Build(Kp(T0 + 60_000), null, null, summary, new DumpInfo(false, null), 0, T0);

        Assert.Equal("CPU Package max 83.0 °C · GPU Power max 412.0 W",
            CrashReports.Highlights(report, TemperatureUnit.Celsius, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Null(CrashReports.Highlights(report with { Sensors = [] }, TemperatureUnit.Celsius));

        // The hardware calls the processor's heat and its watts the same.
        var both = CrashReports.Summarize([new CrashRingData([CpuTemp, CpuTemp with { Id = "cpu/power", Kind = SensorKind.Power }], [(T0, [83f, 253f])])], CrashReports.SensorWindow);
        Assert.Equal("CPU Package temperature max 83.0 °C · CPU Package power max 253.0 W",
            CrashReports.Highlights(report with { Sensors = both.Sensors }, TemperatureUnit.Celsius, System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void Highlights_AndTable_LeaveOutLimitsAndHeadroom()
    {
        var limit = CpuTemp with { Id = "dimm/limit", Name = "Thermal Sensor Critical High Limit" };
        var headroom = CpuTemp with { Id = "cpu/tjmax", Name = "P-Core #1 Distance to TjMax" };
        var summary = CrashReports.Summarize(
            [new CrashRingData([limit, headroom, CpuTemp, GpuPower], [(T0, [85f, 62f, 48f, 60f])])], CrashReports.SensorWindow);
        var report = CrashReports.Build(Kp(T0 + 60_000), null, null, summary, new DumpInfo(false, null), 0, T0);

        Assert.Equal("CPU Package max 48.0 °C · GPU Power max 60.0 W",
            CrashReports.Highlights(report, TemperatureUnit.Celsius, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(new[] { "CPU Package", "GPU Power" }, CrashReports.MeasuredSensors(report).Select(s => s.Name));
        Assert.Equal(4, report.Sensors.Length); // the saved report keeps everything
    }

    [Fact]
    public void EndedInCrash_MatchesTheLastReading()
    {
        var summary = CrashReports.Summarize([new CrashRingData([CpuTemp], [(T0, [83f])])], CrashReports.SensorWindow);
        var report = CrashReports.Build(Kp(T0 + 60_000), null, null, summary, new DumpInfo(false, null), 0, T0);

        Assert.True(CrashReports.EndedInCrash([report], T0 - 30_000)); // saved up to 30 s before
        Assert.False(CrashReports.EndedInCrash([report], T0 - 600_000)); // the app was closed long before
        Assert.False(CrashReports.EndedInCrash([report], T0 + 600_000));
        Assert.False(CrashReports.EndedInCrash([], T0));
    }

    [Fact]
    public void Json_RoundTripsAReport()
    {
        var summary = CrashReports.Summarize([new CrashRingData([CpuTemp], [(T0, [83f])])], CrashReports.SensorWindow);
        var report = CrashReports.Build(Kp(T0 + 60_000, code: 0x101), null, null, summary, new DumpInfo(true, @"C:\Windows\Minidump\x.dmp"), 1, T0);

        var json = CrashReportJson.Serialize(report);
        var back = CrashReportJson.Deserialize(json);

        Assert.Contains("\"Temperature\"", json, StringComparison.Ordinal); // enums by name
        Assert.NotNull(back);
        Assert.Equal(report.Id, back.Id);
        Assert.Equal(report.Cause, back.Cause);
        Assert.Equal(report.BugCheckParameters, back.BugCheckParameters);
        Assert.Equal(report.DumpPath, back.DumpPath);
        Assert.Equal(report.Sensors, back.Sensors);
        Assert.Equal("crash-" + report.Id + ".json", CrashReportJson.FileName(report.Id));
    }

    [Fact]
    public void Json_EmptyPlacesInADamagedFile_AreRepaired()
    {
        var report = CrashReportJson.Deserialize(
            """{"Id":"x","ParameterNotes":[null,"note"],"Sensors":[null,{"Id":"cpu","Kind":"Temperature","Max":83}]}""");

        Assert.NotNull(report);
        Assert.Equal(["", "note"], report.ParameterNotes);
        var sensor = Assert.Single(report.Sensors);
        Assert.Equal(("cpu", ""), (sensor.Name, sensor.Hardware));
        Assert.StartsWith("cpu max", CrashReports.Highlights(report, TemperatureUnit.Celsius), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("[]")]
    [InlineData("{\"Cause\":\"x\"}")]
    public void Json_DamagedFile_IsNoReport(string json)
    {
        Assert.Null(CrashReportJson.Deserialize(json));
    }

    [Theory]
    [InlineData("Package", 111f, "Core (Tctl/Tdie)", 96f, "Core (Tctl/Tdie) max 96.0 °C")] // tester's 7950X
    [InlineData("Core (Tctl)", 95f, "Core (Tdie)", 68f, "Core (Tdie) max 68.0 °C")] // Threadripper 1950X
    [InlineData("Package", 111f, "Core Max", 96f, "Package max 111.0 °C")] // nothing better there: it stays
    public void Highlights_NameHowHotTheProcessorWas(string wrong, float wrongMax, string real, float realMax, string expected)
    {
        var summary = CrashReports.Summarize([new CrashRingData([CpuTemp with { Id = "a", Name = wrong }, CpuTemp with { Id = "b", Name = real }], [(T0, [wrongMax, realMax])])], CrashReports.SensorWindow);
        var report = CrashReports.Build(Kp(T0 + 60_000), null, null, summary, new DumpInfo(false, null), 0, T0);
        Assert.Equal(expected, CrashReports.Highlights(report, TemperatureUnit.Celsius, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(2, CrashReports.MeasuredSensors(report).Count()); // the table still has both
    }
}
