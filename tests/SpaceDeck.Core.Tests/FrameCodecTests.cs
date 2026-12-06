using System.Buffers.Binary;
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
            new HistoryRequest(7, ["lhm:/lpc/nct6799d/0/fan/0"], 300),
            new HistoryResponse(7, [1, 2], ["a"], [[1f, null]]),
            new SetConfigRequest(500, true, null),
            new SetConfigRequest(null, null, null, ControllersEnabled: true, Persist: true),
            new CollectorStatusMessage(1000, false, true, false, 3600, IsService: true, IsElevated: true, @"C:\ProgramData\SpaceDeck\collector.json", null),
            new SourceStatusMessage([new SourceStatusEntry("lhm", SourceStatus.DriverMissing, "PawnIO is not installed.")]),
            new HistoryRequest(8, ["a", "b"], 0, 1_000, 2_000, MaxPoints: 600),
            new HistoryResponse(8, [1, 2], ["a"], [[1f, null]], [[0.5f, null]], [[2f, null]], NextFromUnixMs: 3),
            new ResetMinMaxRequest(null),
            new ResetMinMaxRequest(["a"]),
            new CollectorStatusMessage(1000, false, true, false, 3600, true, true, "x", null, StartedUnixMs: 5, MinMaxResetUnixMs: 6, DiskHistory: true),
            new CollectorStatusMessage(1000, false, true, false, 3600, true, true, "x", "refused", ChangesRefused: "refused"),
            new ScreenFrameRequest("lianli:/LianLi/0", [0xFF, 0xD8, 0xFF, 0xD9]),
            new CatalogMessage(new SensorCatalog(4, [new HardwareInfo("lianli:/LianLi/0", "Lian Li GA II LCD", HardwareKind.Cooler, null, "lianli", new ScreenInfo(480, 480))], [])),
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
        // The same status as an older collector writes it: 12 fields, no ChangesRefused (key 12).
        var current = FrameCodec.Serialize(new CollectorStatusMessage(1000, false, true, false, 3600, true, true, "x", null, 5, 6, true));
        Assert.Equal(new byte[] { 0x92, 0x07, 0x9D }, current[..3]); // union [7, array of 13]
        Assert.Equal(0xC0, current[^1]); // ChangesRefused: nil
        byte[] older = [0x92, 0x07, 0x9C, .. current[3..^1]];

        var status = Assert.IsType<CollectorStatusMessage>(FrameCodec.Deserialize(older));
        Assert.Null(status.ChangesRefused);
        Assert.True(status.DiskHistory);
        Assert.Equal(6, status.MinMaxResetUnixMs);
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
