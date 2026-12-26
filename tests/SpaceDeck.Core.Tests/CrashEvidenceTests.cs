using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Stability;

namespace SpaceDeck.Core.Tests;

/// <summary>Crash reports when the evidence is in two files, contradicts itself or is damaged.</summary>
public sealed class CrashEvidenceTests
{
    // 2026-12-04 21:10:00 UTC
    private const long T0 = 1_796_418_600_000;

    private static readonly CrashRingSensor CpuTemp = new("cpu", "CPU Package", "CPU", SensorKind.Temperature);
    private static readonly CrashRingSensor GpuTemp = new("gpu", "GPU Core", "GPU", SensorKind.Temperature);
    private static readonly CrashRingSensor CpuPower = new("cpu/power", "CPU Package", "CPU", SensorKind.Power);
    private static readonly CrashRingSensor GpuPower = new("gpu/power", "GPU Power", "GPU", SensorKind.Power);
    private static readonly CrashRingSensor Rail = new("rail", "+12V", "Board", SensorKind.Voltage);

    private static DateTimeOffset At(long unixMs) => DateTimeOffset.FromUnixTimeMilliseconds(unixMs);

    /// <summary>The list of sensors changed two minutes before the crash: what came before it counts as much.</summary>
    [Fact]
    public void ThePeakBeforeAChangeOfSensors_IsInTheReport()
    {
        var previous = new CrashRingData([Rail, CpuTemp], [(T0, [12.1f, 99f]), (T0 + 200_000, [10.9f, 96f]), (T0 + 210_000, [12f, 70f])]);
        var current = new CrashRingData([CpuTemp, GpuPower], [(T0 + 400_000, [72f, 300f]), (T0 + 420_000, [74f, 310f])]);

        foreach (var files in new[] { new[] { previous, current }, [current, previous] })
        {
            var summary = CrashReports.Summarize(files, TimeSpan.FromMinutes(5));
            Assert.Equal(T0 + 420_000, summary.LastReadingUnixMs);
            var cpu = Assert.Single(summary.Sensors, s => s.Id == "cpu");
            Assert.Equal((96f, T0 + 200_000, 70f, 78f), (cpu.Max, cpu.MaxAtUnixMs, cpu.Min, cpu.Average)); // 99 was before the five minutes
            var rail = Assert.Single(summary.Sensors, s => s.Id == "rail"); // no longer there at the crash
            Assert.Equal((10.9f, 12f), (rail.Min, rail.Max));
        }
    }

    [Fact]
    public void WhenTheTwoEventsDisagree_TheCodeAndItsParametersComeFromTheSameOne()
    {
        var kernelPower = new KernelPowerEvent(At(T0), 1, 0x9F, [3, 5, 6, 7], 0, false, 0);
        var other = new BugCheckEvent(At(T0 + 60_000), 0x124, [0, 0xffff, 0xbe000000, 0x800400], null);

        var report = CrashReports.Build(kernelPower, other, null, CrashSensorSummary.None(""), new DumpInfo(null, null), 0, T0);
        Assert.Equal((0x9Fu, "DRIVER_POWER_STATE_FAILURE"), (report.BugCheckCode, report.BugCheckName));
        Assert.Equal([3, 5, 6, 7], report.BugCheckParameters);

        // Windows left no code, and the power button was held after the blue screen: the blue screen is the cause.
        report = CrashReports.Build(kernelPower with { BugCheckCode = 0, PowerButtonTimestamp = 1 }, other, null, CrashSensorSummary.None(""), new DumpInfo(null, null), 0, T0);
        Assert.Equal("Blue screen 0x00000124 WHEA_UNCORRECTABLE_ERROR", report.Cause);
        Assert.Equal(other.Parameters, report.BugCheckParameters);
    }

    [Fact]
    public void TheHottestAndTheHighest_AreFoundInAnyOrder()
    {
        CrashRingSensor[] sensors = [CpuTemp, CpuPower, GpuTemp, GpuPower];
        float[] values = [71f, 120f, 88f, 410f];
        for (var turn = 0; turn < sensors.Length; turn++)
        {
            CrashRingSensor[] order = [.. sensors[turn..], .. sensors[..turn]];
            var summary = CrashReports.Summarize([new CrashRingData(order, [(T0, [.. values[turn..], .. values[..turn]])])], CrashReports.SensorWindow);
            var report = CrashReports.Build(new KernelPowerEvent(At(T0 + 60_000), 1, 0, [], 0, false, 0), null, null, summary, new DumpInfo(null, null), 0, T0);
            Assert.Equal("GPU Core max 88.0 °C · GPU Power max 410.0 W",
                CrashReports.Highlights(report, TemperatureUnit.Celsius, System.Globalization.CultureInfo.InvariantCulture));
        }
    }

    [Theory]
    [InlineData("")] // no fields at all
    [InlineData("""<Data Name="BugcheckCode"></Data><Data Name="PowerButtonTimestamp">soon</Data>""")]
    [InlineData("""<Data Name="BugcheckCode">-1</Data><Data Name="BugcheckParameter1">0x</Data><Data Name="SleepInProgress">x</Data>""")]
    [InlineData("""<Data Name="BugcheckCode">0x10000000000000000</Data><Data Name="BugcheckParameter1">0x10000000000000000</Data>""")]
    public void ADamagedKernelPowerEvent_IsAShutdownWithoutACode(string data)
    {
        var read = StabilityEvents.KernelPower(Event(StabilityEvents.KernelPowerProvider, 41, data));
        Assert.NotNull(read); // the PC did stop: the report must not go missing
        Assert.Equal((0u, false, 0), (read.BugCheckCode, read.PowerButtonHeld, read.SleepInProgress));
        Assert.Equal([0, 0, 0, 0], read.Parameters);
    }

    [Theory]
    [InlineData("", null)]
    [InlineData("<Data>no number (0x1, 0x2)</Data>", null)]
    [InlineData("<Data>0x100000000 (0x1)</Data>", null)] // no stop code is that long
    [InlineData("<Data>0x0000009f</Data>", 0x9Fu)]
    [InlineData("<Data>0x0000009f (0x3, junk</Data>", 0x9Fu)]
    [InlineData("<Data>0x0000009f )0x3(</Data>", null)]
    public void ADamagedBugCheckEvent_GivesItsCodeOrNothing(string data, uint? code) =>
        Assert.Equal(code, StabilityEvents.BugCheck(Event(StabilityEvents.BugCheckProvider, 1001, data))?.Code);

    /// <summary>Hundreds of hardware errors a minute (a failing PCIe link): the counts stay right and the list stays short.</summary>
    [Fact]
    public void AStormOfHardwareErrors_IsCounted_AndTheListKeepsTheNewest()
    {
        var log = new WheaLogbook(T0, TimeZoneInfo.Utc);
        for (var i = 0; i < 5000; i++)
        {
            Assert.True(log.Add(new(T0 + (i * 10), 17, false, "PCI Express", "x", null, null, i + 1), T0 + 60_000));
        }

        Assert.Equal((5000, 5000, T0 + 49_990), (log.ThisBoot, log.Total, log.LastUnixMs));
        Assert.Equal(Enumerable.Range(0, WheaLogbook.MaxRecent).Select(i => 5000L - i), log.Recent().Select(e => e.RecordId));

        log.Prune(T0 + (WheaLogbook.DaysKept * 86_400_000L) + 49_000); // exactly 30 days old is still in
        Assert.Equal((100, 100, 100), (log.ThisBoot, log.Total, Assert.Single(log.PerDay()).Corrected));
        Assert.Equal(100, log.Recent().Length);
    }

    private static SystemEvent? Event(string provider, int id, string data) => SystemEvent.Parse($"""
        <Event xmlns="http://schemas.microsoft.com/win/2004/08/events/event">
          <System>
            <Provider Name="{provider}" /><EventID>{id}</EventID><Level>1</Level>
            <TimeCreated SystemTime="2026-12-04T21:16:02.0000000Z" /><EventRecordID>5</EventRecordID>
          </System>
          <EventData>{data}</EventData>
        </Event>
        """);
}
