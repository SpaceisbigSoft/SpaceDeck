using System.Buffers.Binary;
using SpaceDeck.Core.Calculated;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Protocol;

namespace SpaceDeck.Core.Tests;

public class FrameCodecTests
{
    private static SensorCatalog SampleCatalog() => new(
        Version: 3,
        Hardware:
        [
            new HardwareInfo("lhm:/motherboard", "ASUS ROG STRIX X670E-E", HardwareKind.Motherboard, null, "lhm"),
            new HardwareInfo("lhm:/lpc/nct6799d/0", "Nuvoton NCT6799D", HardwareKind.SuperIo, "lhm:/motherboard", "lhm"),
        ],
        Sensors:
        [
            new SensorInfo("lhm:/lpc/nct6799d/0/voltage/1", "lhm:/lpc/nct6799d/0", "+12V", SensorKind.Voltage, "V", "lhm", 12.0),
            new SensorInfo("lhm:/lpc/nct6799d/0/fan/0", "lhm:/lpc/nct6799d/0", "CPU Fan", SensorKind.Fan, "RPM", "lhm", null),
        ]);

    [Fact]
    public async Task Read_UnknownMessageType_IsSkippedNotADisconnect()
    {
        byte[] payload = [0x92, 0xCC, 200, 0x90]; // union key 200: a message from a newer version
        using var stream = new MemoryStream();
        var header = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(header, payload.Length);
        stream.Write(header);
        stream.Write(payload);
        await FrameCodec.WriteAsync(stream, new ResetMinMaxRequest(null));
        stream.Position = 0;

        Assert.IsType<UnknownMessage>(await FrameCodec.ReadAsync(stream));
        Assert.IsType<ResetMinMaxRequest>(await FrameCodec.ReadAsync(stream));
    }

    [Fact]
    public async Task RoundTrip_PreservesEveryMessageType()
    {
        IProtocolMessage[] messages =
        [
            new HelloMessage(ProtocolInfo.Version, "0.1.0", 1000),
            new CatalogMessage(SampleCatalog()),
            new ValuesMessage(3, 42, 1_761_177_600_000, [12.096f, null], [11.9f, null], [12.2f, 1400f]),
            new ValuesMessage(3, 43, 1_761_177_601_000, [12.096f, null], [11.9f, null], [12.2f, 1400f], Repeated: [true, false]),
            new HistoryRequest(7, ["lhm:/lpc/nct6799d/0/fan/0"], 300),
            new HistoryResponse(7, [1, 2], ["a"], [[1f, null]]),
            new SetConfigRequest(500, true, null),
            new SetConfigRequest(null, null, null, ControllersEnabled: true, Persist: true),
            new SetConfigRequest(null, null, null, Persist: true, MemoryTemperaturesEnabled: false, GpuEnabled: true),
            new CollectorStatusMessage(1000, false, true, false, 3600, IsService: true, IsElevated: true, @"C:\ProgramData\SpaceDeck\collector.json", null),
            new SourceStatusMessage([new SourceStatusEntry("lhm", SourceStatus.DriverMissing, "PawnIO is not installed.")]),
            new HistoryRequest(8, ["a", "b"], 0, 1_000, 2_000, MaxPoints: 600),
            new HistoryResponse(8, [1, 2], ["a"], [[1f, null]], [[0.5f, null]], [[2f, null]], NextFromUnixMs: 3),
            new ResetMinMaxRequest(null),
            new ResetMinMaxRequest(["a"]),
            new CollectorStatusMessage(1000, false, true, false, 3600, true, true, "x", null, StartedUnixMs: 5, MinMaxResetUnixMs: 6, DiskHistory: true),
            new CollectorStatusMessage(1000, false, true, false, 3600, true, true, "x", "refused", ChangesRefused: "refused"),
            new ScreenFrameRequest("lianli:/LianLi/0", [0xFF, 0xD8, 0xFF, 0xD9]),
            new RestartSensorsRequest(),
            new SetCalculatedRequest([new CalculatedColumn(CalcOperation.Sum, ["a", "b"], [1, 2], [0, 3])]),
            new CollectorStatusMessage(1000, false, true, false, 3600, true, true, "x", null, CanRestartSensors: true, HourlyHistory: true),
            new CollectorStatusMessage(1000, false, true, false, 3600, true, true, "x", null, MemoryTemperaturesEnabled: true, GpuEnabled: false),
            new RestartCoolerUsbRequest(),
            new RestartCoolerUsbRequest(1_766_000_000_000),
            new CoolerRestartMessage(CoolerRestartBlock.Answering),
            new CoolerRestartMessage(CoolerRestartBlock.TooSoon, CoolerRestartStage.StillNoAnswer, 1, 2910, 41, 2, CoolerPumpAlarm.Slow, 28.5f,
                new CoolerRestartRun(3, 2, 3010, 2900, 940, CoolerRestartBlock.CpuHot), "Pump Fan", "CPU Fan"),
            new CatalogMessage(new SensorCatalog(4, [new HardwareInfo("lianli:/LianLi/0", "Lian Li GA II LCD", HardwareKind.Cooler, null, "lianli", new ScreenInfo(480, 480))], [])),
            SampleStability(),
        ];

        using var stream = new MemoryStream();
        foreach (var message in messages)
        {
            await FrameCodec.WriteAsync(stream, message);
        }

        stream.Position = 0;
        foreach (var expected in messages)
        {
            var actual = await FrameCodec.ReadAsync(stream);
            Assert.NotNull(actual);
            Assert.IsType(expected.GetType(), actual);
            // Records compare arrays by reference, so compare the serialized form instead.
            Assert.Equal(FrameCodec.Serialize(expected), FrameCodec.Serialize(actual));
        }

        Assert.Null(await FrameCodec.ReadAsync(stream));
    }

    private static StabilityMessage SampleStability() => new(
        BootUnixMs: 1_000,
        LogbookFromUnixMs: 500,
        WheaThisBoot: 1,
        WheaInLogbook: 2,
        LastWheaUnixMs: 1_500,
        LastUnexpectedShutdownUnixMs: 900,
        WheaPerDay: [new WheaDayCount("2026-12-04", 1, 1)],
        RecentWhea: [new WheaEventInfo(1_500, 19, false, "Processor Core", "Corrected Machine Check", "Cache Hierarchy Error", "APIC ID 4", 42)],
        CrashReports:
        [
            new CrashReport("20261204-211602-12345", 900, 880, "Blue screen 0x0000009F DRIVER_POWER_STATE_FAILURE", 0x9F, "DRIVER_POWER_STATE_FAILURE",
                "A driver didn't finish a power change.", [3, ulong.MaxValue, 0, 1], ["a", "", "", "d"], false, true, @"C:\Windows\Minidump\x.dmp",
                null, 1, 300, [new CrashSensorPeak("id", "CPU Package", "CPU", SensorKind.Temperature, 80f, 75f, 83f, 79f, 870)], null, 950),
        ],
        Problem: null,
        Scanning: false);

    [Fact]
    public async Task Stability_SurvivesRoundTrip_AndAnOlderReaderSkipsIt()
    {
        using var stream = new MemoryStream();
        await FrameCodec.WriteAsync(stream, SampleStability());
        stream.Position = 0;

        var result = Assert.IsType<StabilityMessage>(await FrameCodec.ReadAsync(stream));
        var report = Assert.Single(result.CrashReports);
        Assert.Equal(ulong.MaxValue, report.BugCheckParameters[1]);
        Assert.Equal(83f, Assert.Single(report.Sensors).Max);
        Assert.Equal("Cache Hierarchy Error", Assert.Single(result.RecentWhea).ErrorType);

        // Union key 10: a reader that doesn't know it (an older app) gets UnknownMessage and carries on.
        Assert.Equal(new byte[] { 0x92, 0x0A }, FrameCodec.Serialize(SampleStability())[..2]);
    }

    [Fact]
    public async Task Write_SyncFrames_ReadBackLikeAsyncOnes()
    {
        IProtocolMessage[] messages =
        [
            new SourceStatusMessage([new SourceStatusEntry("lhm", SourceStatus.Ok, null)]),
            new CatalogMessage(SampleCatalog()),
            new ValuesMessage(3, 1, 1_761_177_600_000, [61.5f, null], [40f, null], [70f, null]),
        ];

        using var sync = new MemoryStream();
        using var viaAsync = new MemoryStream();
        foreach (var message in messages)
        {
            FrameCodec.Write(sync, message);
            await FrameCodec.WriteAsync(viaAsync, message);
        }

        Assert.Equal(viaAsync.ToArray(), sync.ToArray());
        sync.Position = 0;
        foreach (var expected in messages)
        {
            var actual = await FrameCodec.ReadAsync(sync);
            Assert.NotNull(actual);
            Assert.Equal(FrameCodec.Serialize(expected), FrameCodec.Serialize(actual));
        }

        Assert.Null(await FrameCodec.ReadAsync(sync));
    }

    [Fact]
    public async Task Catalog_SurvivesRoundTripFieldByField()
    {
        using var stream = new MemoryStream();
        await FrameCodec.WriteAsync(stream, new CatalogMessage(SampleCatalog()));
        stream.Position = 0;

        var result = Assert.IsType<CatalogMessage>(await FrameCodec.ReadAsync(stream));
        Assert.Equal(3, result.Catalog.Version);
        Assert.Equal(2, result.Catalog.Sensors.Count);
        Assert.Equal(SampleCatalog().Sensors[0], result.Catalog.Sensors[0]);
        Assert.Equal(SampleCatalog().Hardware[1], result.Catalog.Hardware[1]);
    }

    [Fact]
    public async Task HardwareScreen_SurvivesRoundTrip_AndIsNullWhenAbsent()
    {
        var withScreen = new HardwareInfo("lianli:/LianLi/0", "Lian Li GA II LCD", HardwareKind.Cooler, null, "lianli", new ScreenInfo(480, 480));
        using var stream = new MemoryStream();
        await FrameCodec.WriteAsync(stream, new CatalogMessage(new SensorCatalog(1, [withScreen, SampleCatalog().Hardware[0]], [])));
        stream.Position = 0;

        var result = Assert.IsType<CatalogMessage>(await FrameCodec.ReadAsync(stream));
        Assert.Equal(withScreen, result.Catalog.Hardware[0]);
        Assert.Equal(new ScreenInfo(480, 480), result.Catalog.Hardware[0].Screen);
        Assert.Null(result.Catalog.Hardware[1].Screen);
    }

    [Fact]
    public void CollectorStatus_FromAnOlderCollector_WithoutChangesRefused_ReadsAsAllowed()
    {
        // The same status as an older collector writes it: 12 fields, no ChangesRefused (key 12), no CanRestartSensors (13),
        // no HourlyHistory (14), no MemoryTemperaturesEnabled (15), no GpuEnabled (16) and no CalculatedHistory (17).
        var current = FrameCodec.Serialize(new CollectorStatusMessage(1000, false, true, false, 3600, true, true, "x", null, 5, 6, true));
        Assert.Equal(new byte[] { 0x92, 0x07, 0xDC, 0, 18 }, current[..5]); // union [7, array of 18]
        Assert.Equal(0xC0, current[^6]); // ChangesRefused: nil
        Assert.Equal(new byte[] { 0xC2, 0xC2, 0xC0, 0xC0, 0xC2 }, current[^5..]); // CanRestartSensors, HourlyHistory: false; the next two: nil; CalculatedHistory: false
        byte[] older = [0x92, 0x07, 0x9C, .. current[5..^6]];

        var status = Assert.IsType<CollectorStatusMessage>(FrameCodec.Deserialize(older));
        Assert.Null(status.ChangesRefused);
        Assert.False(status.CanRestartSensors); // the app hides "Restart sensors"
        Assert.False(status.HourlyHistory); // History says it only has 7 days
        Assert.False(status.CalculatedHistory); // the app sends no calculated sensors
        Assert.True(status.DiskHistory);
        Assert.Equal(6, status.MinMaxResetUnixMs);
        Assert.Null(status.MemoryTemperaturesEnabled); // the app shows no switch
        Assert.Null(status.GpuEnabled);
    }

    [Fact]
    public void SetConfig_FromAnOlderApp_LeavesMemoryAndGraphicsAlone()
    {
        var current = FrameCodec.Serialize(new SetConfigRequest(null, true, null, Persist: true));
        Assert.Equal(new byte[] { 0x92, 0x05, 0x97 }, current[..3]); // union [5, array of 7]
        byte[] older = [0x92, 0x05, 0x95, .. current[3..^2]];

        Assert.Equal(new SetConfigRequest(null, true, null, Persist: true), FrameCodec.Deserialize(older));
    }

    [Fact]
    public void FieldsAppendedLater_AreSkipped()
    {
        // As a 0.3.0 collector or app meets the appended fields: here one more than this version knows.
        var current = FrameCodec.Serialize(new SetConfigRequest(500, null, null, GpuEnabled: false));
        byte[] newer = [0x92, 0x05, 0x98, .. current[3..], 0xC3];

        Assert.Equal(new SetConfigRequest(500, null, null, GpuEnabled: false), FrameCodec.Deserialize(newer));
    }

    [Fact]
    public async Task ScreenFrame_CarriesTheJpegBytes()
    {
        byte[] jpeg = [0xFF, 0xD8, 1, 2, 3, 0xFF, 0xD9];
        using var stream = new MemoryStream();
        await FrameCodec.WriteAsync(stream, new ScreenFrameRequest("lianli:/LianLi/0", jpeg));
        stream.Position = 0;

        var result = Assert.IsType<ScreenFrameRequest>(await FrameCodec.ReadAsync(stream));
        Assert.Equal("lianli:/LianLi/0", result.HardwareId);
        Assert.Equal(jpeg, result.Jpeg);
    }

    [Fact]
    public async Task Read_RejectsOversizedLength()
    {
        var header = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(header, FrameCodec.MaxFrameBytes + 1);
        using var stream = new MemoryStream(header);

        await Assert.ThrowsAsync<InvalidDataException>(async () => await FrameCodec.ReadAsync(stream));
    }

    [Fact]
    public async Task Read_RejectsFrameOverCallersLimit()
    {
        using var stream = new MemoryStream();
        await FrameCodec.WriteAsync(stream, new HistoryRequest(1, [new string('x', 2000)], 60));
        stream.Position = 0;

        await Assert.ThrowsAsync<InvalidDataException>(async () => await FrameCodec.ReadAsync(stream, 1000));
    }

    [Fact]
    public async Task Read_ThrowsOnTruncatedFrame()
    {
        using var full = new MemoryStream();
        await FrameCodec.WriteAsync(full, new HelloMessage(1, "x", 1000));
        var truncated = full.ToArray()[..^2];
        using var stream = new MemoryStream(truncated);

        await Assert.ThrowsAsync<EndOfStreamException>(async () => await FrameCodec.ReadAsync(stream));
    }
}
