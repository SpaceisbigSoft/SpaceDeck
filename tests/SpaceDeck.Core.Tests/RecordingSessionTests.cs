using System.Globalization;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Calculated;
using SpaceDeck.Core.Customization;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Protocol;
using SpaceDeck.Core.Replay;

namespace SpaceDeck.Core.Tests;

public sealed class RecordingSessionTests
{
    private static SensorCatalog Catalog(int version, params string[] ids) =>
        new(version, [], [.. ids.Select(id => new SensorInfo(id, "h", id, SensorKind.Power, "W", "lhm", null))]);

    private static ValuesMessage Values(int version, long time, params float?[] values) => new(version, 0, time, values, values, values);

    private static string Line(long time, IReadOnlyList<float?> values) =>
        string.Join(',', values.Select(v => v?.ToString(CultureInfo.InvariantCulture) ?? "-").Prepend(time.ToString(CultureInfo.InvariantCulture)));

    private static RecordingSession Start(TextWriter writer, RecordingRules? rules = null, Action<RecordingProgress>? save = null, TimeSpan? every = null, params string[] ids) =>
        new(ids, rules ?? RecordingRules.None, writer, Line, () => { }, save ?? (_ => { }), every ?? TimeSpan.FromHours(1));

    private static string[] Rows(StringWriter writer) => writer.ToString().Split(writer.NewLine, StringSplitOptions.RemoveEmptyEntries);

    [Fact]
    public void NoReadingIsLost_AndTheOrderStays_WhileTheDiskIsSlow()
    {
        using var writer = new StringWriter();
        using var disk = new ManualResetEventSlim();
        var session = Start(writer, save: _ => disk.Wait(), ids: ["a"]); // the thread hangs in its first save
        session.Add(Catalog(1, "a"));
        for (var i = 1; i <= 500; i++)
        {
            session.Add(Values(1, i * 1000, i));
        }

        disk.Set();
        var result = session.Finish();
        Assert.Equal(Enumerable.Range(1, 500).Select(i => FormattableString.Invariant($"{i * 1000},{i}")), Rows(writer));
        Assert.Equal((500, null), (result.Samples, result.Problem));
        Assert.Equal(new RecordedRange(1, 250.5, 500, 0, 0), result.Sensors[0]);
    }

    [Fact]
    public void ANewCatalog_MovesTheColumns_AndReadingsOfAnotherAreLeftOut()
    {
        using var writer = new StringWriter();
        var session = Start(writer, ids: ["a", "b"]);
        session.Add(Values(1, 500, 9, 9)); // before any catalog
        session.Add(Catalog(1, "a", "b"));
        session.Add(Values(1, 1000, 1, 2));
        session.Add(Catalog(2, "x", "b"));
        session.Add(Values(1, 1500, 9, 9));
        session.Add(Values(2, 2000, 7, 3));
        session.Add(Catalog(3)); // a collector that just started
        session.Add(Values(3, 3000));
        session.Finish();
        Assert.Equal(["1000,1,2", "2000,-,3"], Rows(writer));
    }

    [Fact]
    public void Corrections_Calculations_AndLimits_AreApplied()
    {
        using var writer = new StringWriter();
        var rules = new RecordingRules(
            new Dictionary<string, SensorOverride> { ["a"] = new() { Scale = 2 }, ["calc:s"] = new() { Offset = 1 } },
            new Dictionary<string, CalculatedSensor> { ["calc:s"] = new() { Id = "s", Inputs = ["a", "b"] } },
            new Dictionary<string, Func<float?, AlertLevel>> { ["a"] = v => v >= 40 ? AlertLevel.Critical : v >= 20 ? AlertLevel.Warning : AlertLevel.Normal });
        var session = Start(writer, rules, ids: ["a", "calc:s"]);
        session.Add(Catalog(1, "a", "b"));
        session.Add(Values(1, 1000, 5, 1));
        session.Add(Values(1, 2000, 10, 1));
        session.Add(Values(1, 5000, 20, 1));
        session.Add(Values(1, 60_000, 20, null)); // too long a pause to count
        var result = session.Finish();
        Assert.Equal(["1000,10,12", "2000,20,22", "5000,40,42", "60000,40,-"], Rows(writer));
        Assert.Equal((1d, 3d), (result.Sensors[0].WarningSeconds, result.Sensors[0].CriticalSeconds));
    }

    [Fact]
    public void AFullDisk_EndsIt_AndTheLostRowIsNotCounted()
    {
        using var writer = new FullDisk(rows: 2);
        var session = Start(writer, ids: ["a"]);
        session.Add(Catalog(1, "a"));
        session.Add(Values(1, 1000, 1));
        session.Add(Values(1, 2000, 2));
        session.Add(Values(1, 3000, 99));
        session.Add(Values(1, 4000, 99));
        var result = session.Finish();
        Assert.Equal((2, "disk full", 2d), (result.Samples, result.Problem, result.Sensors[0].Max));
        Assert.Equal("disk full", session.Problem);
    }

    [Fact]
    public void TheSummary_IsSavedAtOnce_AndWhileItRuns()
    {
        using var writer = new StringWriter();
        var saved = new List<int>();
        var session = Start(writer, save: p => saved.Add(p.Samples), every: TimeSpan.Zero, ids: ["a"]);
        session.Add(Catalog(1, "a"));
        session.Add(Values(1, 1000, 1));
        session.Add(Values(1, 2000, 2));
        session.Finish();
        Assert.Equal([0, 1, 2], saved);
    }

    private sealed class FullDisk(int rows) : StringWriter(CultureInfo.InvariantCulture)
    {
        private int _rows;

        public override void WriteLine(string? value)
        {
            if (_rows++ >= rows)
            {
                throw new IOException("disk full");
            }
        }
    }
}
