using System.Globalization;
using System.IO.Pipes;
using Microsoft.Extensions.Logging.Abstractions;
using SpaceDeck.Collector.Pipe;
using SpaceDeck.Collector.Polling;
using SpaceDeck.Collector.Storage;
using SpaceDeck.Core.Calculated;
using SpaceDeck.Core.History;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Protocol;

namespace SpaceDeck.Collector.Tests;

/// <summary>Calculated sensors recorded with the history, from the request to the app's loader.</summary>
public sealed class CalculatedHistoryTests : IDisposable
{
    private const long Minute = 60_000;
    private const long Hour = 60 * Minute;
    private static readonly long Start = new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
    private static readonly CalculatedColumn Sum = new(CalcOperation.Sum, ["a", "b"], [1, 2], [0, 0]);

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "spacedeck-calc-" + Guid.NewGuid().ToString("N"));
    private DiskHistory? _disk;

    public void Dispose()
    {
        _disk?.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    /// <summary>A collector's start on the same folder. Little memory, so answers come from the disk.</summary>
    private SensorHub Open()
    {
        _disk?.Dispose();
        _disk = new DiskHistory(new DiskHistoryOptions { Directory = _folder, RunningMs = t => t });
        var hub = new SensorHub(10, 1000, _disk);
        hub.PublishCatalog(new SensorCatalog(1, [], [.. new[] { "a", "b" }.Select(id => new SensorInfo(id, "hw", id, SensorKind.Power, "W", "test", null))]));
        return hub;
    }

    /// <summary>A reading a second.</summary>
    private static void Run(SensorHub hub, long from, long to, Func<long, (float? A, float? B)> read)
    {
        for (var t = from; t < to; t += 1000)
        {
            var (a, b) = read(t);
            float?[] values = [a, b];
            hub.PublishValues(new ValuesMessage(1, t, t, values, values, values));
        }
    }

    private static HistorySource Source =>
        new("calc:1", null, new CalculatedSensor { Inputs = ["a", "b"] }, [new("a"), new("b", raw => [.. raw.Select(v => v * 2)])], Sum.StoredId());

    private static async Task<HistoryLine> Load(SensorHub hub, long from, long to, long now)
    {
        var data = await new HistoryRangeLoader((r, _) => Task.FromResult(HistoryQuery.Answer(hub, r, now)))
            .LoadAsync([Source], from, to, 600, new HistoryReach(HistoryReach.YearMs, true), now);
        return data!.Lines[0];
    }

    [Fact]
    public async Task Recorded_FromTheRequestOn_AlsoAfterARestart()
    {
        // The peaks never come together: 100 + 2·10 or 10 + 2·100.
        (float?, float?) Peaks(long t) => t / 1000 % 2 == 0 ? (100, 10) : (10, 100);

        // In turns: never a sum, though both have an average in every minute.
        (float?, float?) InTurns(long t) => t / 1000 % 2 == 0 ? (100, null) : (null, 100);

        var hub = Open();
        Run(hub, Start, Start + (2 * Hour), Peaks);
        hub.RequestCalculated([Sum, Sum with { Inputs = [] }]);
        Run(hub, Start + (2 * Hour), Start + (4 * Hour), Peaks);
        hub = Open(); // the app isn't there yet
        Run(hub, Start + (4 * Hour), Start + (6 * Hour), InTurns);
        Run(hub, Start + (6 * Hour), Start + (7 * Hour), Peaks);

        // From the minutes a day later, and from the hours two weeks later.
        foreach (var now in new[] { Start + (30 * Hour), Start + (14 * 24 * Hour) })
        {
            var before = await Load(hub, Start, Start + (2 * Hour), now);
            Assert.True(before.FromAverages);
            Assert.Equal(165, before.Average, 0.5);
            Assert.Equal(165, before.Highest!.Value.High, 0.5);

            var recorded = await Load(hub, Start + (2 * Hour), Start + (4 * Hour), now);
            Assert.False(recorded.FromAverages);
            Assert.Equal(165, recorded.Average, 0.5);
            Assert.Equal((120, 210), (recorded.Lowest!.Value.Low, recorded.Highest!.Value.High));

            Assert.Empty((await Load(hub, Start + (4 * Hour), Start + (6 * Hour), now)).Points);
        }
    }

    [Fact]
    public async Task AnHourTheRecordingBeganIn_ShowsAllOfIt()
    {
        // The highest sum is before the recording began, in a part that is only there as averages.
        var hub = Open();
        Run(hub, Start, Start + (40 * Minute), _ => (300, 100));
        hub.RequestCalculated([Sum]);
        Run(hub, Start + (40 * Minute), Start + (3 * Hour), t => t / 1000 % 2 == 0 ? (100, 10) : (10, 100));
        var now = Start + (14 * 24 * Hour);

        var line = await Load(hub, Start, Start + Hour, now);
        Assert.True(line.FromAverages);
        Assert.Equal(((40 * 500) + (20 * 165)) / 60f, line.Average, 0.5);
        Assert.Equal(120, line.Lowest!.Value.Low);
        Assert.False((await Load(hub, Start + Hour, Start + (2 * Hour), now)).FromAverages);

        // The CSV file says "1 h average", so it must be the hour's too, not that of its last 20 minutes. By then only hours are left.
        _disk!.Dispose();
        foreach (var file in Directory.GetFiles(_folder, "*.sdh").Where(f => !Path.GetFileName(f).StartsWith("hour-", StringComparison.Ordinal)))
        {
            File.Delete(file);
        }

        hub = Open();
        using var csv = new StringWriter();
        var rows = await HistoryCsv.WriteAsync((r, _) => Task.FromResult(HistoryQuery.Answer(hub, r, now)), [Source], Start, Start + (2 * Hour) - 1, csv,
            t => ((t - Start) / Hour).ToString(CultureInfo.InvariantCulture), v => Math.Round(v ?? 0).ToString(CultureInfo.InvariantCulture));
        Assert.Equal(2, rows);
        Assert.Equal(["0,388,1 h average", "1,165,1 h average"], csv.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("refused by the test", true)]
    public async Task OnlyAClientThatMayChangeThings_ChangesWhatIsRecorded_AndNoneIsAnswered(string? refusal, bool isStillRecorded)
    {
        var hub = Open();
        hub.PublishCollectorStatus(new CollectorStatusMessage(1000, false, false, false, 60, false, false, "", null));
        hub.RequestCalculated([Sum]);
        Run(hub, Start, Start + 1000, _ => (1, 2));

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var name = $"SpaceDeckCalculatedTest-{Guid.NewGuid():N}";
        var server = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
        await Task.WhenAll(server.WaitForConnectionAsync(timeout.Token), client.ConnectAsync(timeout.Token));
        var session = new ClientSession(1, server, hub, NullLogger.Instance, new ClientAccess(refusal, "test")).RunAsync(timeout.Token);

        // The history answer comes after whatever the request before it was answered with.
        await FrameCodec.WriteAsync(client, new SetCalculatedRequest([]), timeout.Token);
        await FrameCodec.WriteAsync(client, new HistoryRequest(7, ["a"], 60), timeout.Token);
        IProtocolMessage? message;
        do
        {
            message = await FrameCodec.ReadAsync(client, timeout.Token);
            Assert.NotNull(message);
            Assert.False(message is CollectorStatusMessage { ConfigError: not null });
        }
        while (message is not HistoryResponse);

        Run(hub, Start + 1000, Start + 2000, _ => (1, 2));
        var recorded = hub.History.Query([Sum.StoredId()], Start, Start + 2000).Values[0];
        Assert.Equal([5f, isStillRecorded ? 5f : null], recorded);
        await client.DisposeAsync();
        await session;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AListThatCouldntBeSaved_IsSavedLater(bool isAskedAgain)
    {
        var clock = new Clock();
        var columns = new CalculatedColumns(Directory.CreateDirectory(_folder).FullName, clock);
        var file = Path.Combine(_folder, "calculated.json");
        Directory.CreateDirectory(file); // a folder where the file should go
        columns.Request([Sum]);
        Assert.True(columns.TakeChange());
        Directory.Delete(file);
        Assert.False(columns.TakeChange());
        Assert.False(File.Exists(file)); // not at every reading

        if (isAskedAgain)
        {
            columns.Request([Sum]); // the app connects again
        }
        else
        {
            clock.Now += (long)CalculatedColumns.SaveAgainAfter.TotalMilliseconds;
        }

        Assert.False(columns.TakeChange()); // the same columns
        Assert.Equal(3, new CalculatedColumns(_folder).SetSensors(["a"]).Length);
    }

    private sealed class Clock : TimeProvider
    {
        public long Now { get; set; }

        public override long TimestampFrequency => 1000;

        public override long GetTimestamp() => Now;
    }

    [Fact]
    public void ARequest_ReplacesTheLastOne_AndADamagedFileIsNone()
    {
        var columns = new CalculatedColumns(Directory.CreateDirectory(_folder).FullName);
        columns.Request([Sum]);
        Assert.True(columns.TakeChange());
        Assert.False(columns.TakeChange());
        columns.Request([Sum]);
        Assert.False(columns.TakeChange()); // the same: no new files
        Assert.Equal(["b", "a", Sum.StoredId(), CalculatedColumn.RecordedIdOf(Sum.StoredId())], columns.SetSensors(["b", "a"]));
        Assert.Equal([1, 5, 7, 1], columns.With([1, 5]));
        Assert.Equal([null, 5, null, 0], columns.With([null, 5]));

        // The highest of what was read isn't the highest while the other input is only shown again and higher.
        columns.Request([Sum with { Operation = CalcOperation.Max, Scales = [1, 1] }]);
        Assert.True(columns.TakeChange());
        columns.SetSensors(["a", "b"]);
        Assert.Equal([null, 5, null, 0], columns.With([null, 5], new ValuesMessage(1, 1, 1, [7, 5], [], [], [7, null])));
        Assert.Equal([null, 9, 9, 1], columns.With([null, 9], new ValuesMessage(1, 1, 1, [7, 9], [], [], [7, null])));
        columns.Request([Sum]);
        Assert.True(columns.TakeChange());

        Assert.Equal(4, new CalculatedColumns(_folder).SetSensors(["b", "a"]).Length);
        columns.Request(null);
        Assert.True(columns.TakeChange());
        Assert.Equal(["a"], new CalculatedColumns(_folder).SetSensors(["a"]));

        File.WriteAllText(Path.Combine(_folder, "calculated.json"), "[{\"Inputs\":");
        Assert.Equal(["a"], new CalculatedColumns(_folder).SetSensors(["a"]));
        File.WriteAllText(Path.Combine(_folder, "calculated.json"), "[null, {\"Operation\":\"Sum\"}]");
        Assert.Equal(["a"], new CalculatedColumns(_folder).SetSensors(["a"]));

        columns.Request([.. Enumerable.Range(0, 50).Select(i => Sum with { Offsets = [i, 0] })]);
        Assert.True(columns.TakeChange());
        Assert.Equal(1 + (2 * CalculatedColumn.MaxColumns), columns.SetSensors(["a"]).Length);
    }
}
