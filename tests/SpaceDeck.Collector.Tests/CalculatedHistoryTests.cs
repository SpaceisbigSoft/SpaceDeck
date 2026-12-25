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

    private static async Task<HistoryLine> Load(SensorHub hub, long from, long to, long now)
    {
        var source = new HistorySource("calc:1", null, new CalculatedSensor { Inputs = ["a", "b"] }, [new("a"), new("b", raw => [.. raw.Select(v => v * 2)])], Sum.StoredId());
        var data = await new HistoryRangeLoader((r, _) => Task.FromResult(HistoryQuery.Answer(hub, r, now)))
            .LoadAsync([source], from, to, 600, new HistoryReach(HistoryReach.YearMs, true), now);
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
