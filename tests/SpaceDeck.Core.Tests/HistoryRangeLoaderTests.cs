using SpaceDeck.Core.Calculated;
using SpaceDeck.Core.History;
using SpaceDeck.Core.Protocol;

namespace SpaceDeck.Core.Tests;

public sealed class HistoryRangeLoaderTests
{
    private const long Minute = 60_000;
    private const long Hour = 60 * Minute;
    private const long Day = 24 * Hour;

    /// <summary>Not on a minute, as in life.</summary>
    private static readonly long Now = new DateTimeOffset(2026, 12, 23, 15, 14, 27, 321, TimeSpan.Zero).ToUnixTimeMilliseconds();

    private static readonly HistoryReach Year = new(HistoryReach.YearMs, HasHours: true);
    private static readonly HistoryReach Week = new(HistoryReach.MinutesMs, HasHours: false);

    /// <summary>Answers as the collector does: samples for a day, minutes for a week, hours for a year, by what a point needs.</summary>
    private sealed class Collector
    {
        public Dictionary<string, Func<long, float?>> Sensors { get; } = [];

        /// <summary>Whether the PC was on.</summary>
        public Func<long, bool> IsOn { get; set; } = _ => true;

        public int MaxRows { get; set; } = int.MaxValue;

        public bool HasHours { get; set; } = true;

        public List<HistoryRequest> Requests { get; } = [];

        public Task<HistoryResponse> Ask(HistoryRequest request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            var (from, to) = (request.FromUnixMs!.Value, Math.Min(request.ToUnixMs!.Value, Now));
            var point = request.MaxPoints == 0 ? 0 : (to - from) / request.MaxPoints;
            var step = (HasHours && point >= Hour) || (HasHours && from < Now - (8 * Day)) ? Hour
                : point >= Minute || from < Now - Day - Hour ? Minute
                : 1000;
            var kept = Now - (step == Hour ? 366 * Day : step == Minute ? 8 * Day : Day + Hour);
            var table = new HistoryTable(request.SensorIds.Length, withRange: step > 1000);
            var end = request.MaxPoints > 0 || step == 1000 ? to : Math.Min(to, step == Hour ? Now - (7 * Day) : Now - Day);
            for (var t = ((Math.Max(from, kept) + step - 1) / step * step) + (step == 1000 ? 321 : 0); t <= end; t += step)
            {
                var samples = Enumerable.Range(0, step == 1000 ? 1 : 60).Select(i => t + (i * step / 60)).Where(IsOn).ToList();
                if (samples.Count == 0)
                {
                    continue;
                }

                var read = request.SensorIds.Select(id => samples.Select(s => Sensors.GetValueOrDefault(id)?.Invoke(s)).OfType<float>().ToList()).ToList();
                float[] Row(Func<List<float>, float> of) => [.. read.Select(v => v.Count == 0 ? float.NaN : of(v))];
                table.Add(t, Row(v => v.Average()), Row(v => v.Min()), Row(v => v.Max()));
            }

            table = HistoryBuckets.Bucket(table, from, to, request.MaxPoints);
            long? next = request.MaxPoints == 0 && end < to ? end - (end % step) + step : null;
            if (table.Count > MaxRows)
            {
                next = table.Times[MaxRows];
                table = table.Slice(0, MaxRows);
            }

            return Task.FromResult(new HistoryResponse(request.RequestId, [.. table.Times], request.SensorIds,
                HistoryTable.ToColumns(table.Values, table.Columns),
                table.Min is null || request.MaxPoints == 0 ? null : HistoryTable.ToColumns(table.Min, table.Columns),
                table.Max is null || request.MaxPoints == 0 ? null : HistoryTable.ToColumns(table.Max, table.Columns),
                next));
        }
    }

    private static async Task<HistoryRangeData> Load(Collector collector, long from, long to, int points = 600, HistoryReach? reach = null, params HistorySource[] sources) =>
        (await new HistoryRangeLoader(collector.Ask).LoadAsync(sources.Length > 0 ? sources : [new HistorySource("a")], from, to, points, reach ?? Year, Now))!;

    private static void AssertDrawable(HistoryRangeData data)
    {
        foreach (var line in data.Lines)
        {
            Assert.All(line.Points.Zip(line.Points.Skip(1)), p => Assert.True(p.First.AtUnixMs < p.Second.AtUnixMs));
            Assert.All(line.Points, p => Assert.InRange(p.AtUnixMs, data.FromUnixMs, data.ToUnixMs));
            Assert.False(line.Points.Count > 0 && (line.Points[0].IsGap || line.Points[^1].IsGap));
        }
    }

    [Theory]
    [InlineData(5 * Minute)]
    [InlineData(Hour)]
    [InlineData(6 * Hour)]
    [InlineData(Day)]
    [InlineData(7 * Day)]
    [InlineData(10 * Day)]
    [InlineData(90 * Day)]
    [InlineData(366 * Day)]
    public async Task AnyRange_IsOneUnbrokenLine_WithItsPeak(long span)
    {
        var peak = Now - (span / 3);
        var collector = new Collector();
        collector.Sensors["a"] = t => Math.Abs(t - peak) < Math.Max(2000, span / 400) ? 90 : 50;
        var data = await Load(collector, Now - span, Now);

        AssertDrawable(data);
        var line = data.Lines[0];
        Assert.DoesNotContain(line.Points, p => p.IsGap);
        Assert.InRange(line.Points.Count, Math.Min(280, span / 1000 - 2), 603);
        Assert.Equal(90, line.Highest!.Value.High);
        Assert.InRange(Math.Abs(line.Highest.Value.AtUnixMs - peak), 0, data.PointMs + (span / 400) + Minute);
        Assert.Contains(line.Points, p => p.High == 90);
        Assert.Equal(50, line.Lowest!.Value.Low);
        Assert.InRange(line.Average, 50, 55);

        // A week is all minutes: not one hour at its start that makes every time as vague.
        Assert.Equal(Math.Max((span + 600) / 600, span > 7 * Day ? Hour : span >= 10 * Hour ? Minute : 1000), data.PointMs);

        // The ends are there too, but for what isn't stored yet.
        Assert.InRange(line.Points[0].AtUnixMs, data.FromUnixMs, data.FromUnixMs + data.PointMs + Minute);
        Assert.InRange(line.Points[^1].AtUnixMs, data.ToUnixMs - data.PointMs - (2 * Minute), data.ToUnixMs);
    }

    [Fact]
    public async Task ANightOff_BreaksTheLine_OnceANight()
    {
        // Off from midnight to 8 UTC, over ten days: hours, then minutes.
        var collector = new Collector { IsOn = t => t % Day >= 8 * Hour };
        collector.Sensors["a"] = _ => 40;
        var data = await Load(collector, Now - (10 * Day), Now);
        AssertDrawable(data);
        var gaps = data.Lines[0].Points.Where(p => p.IsGap).Select(p => p.AtUnixMs % Day).ToList();
        Assert.Equal(10, gaps.Count);
        Assert.All(gaps, g => Assert.InRange(g, 3 * Hour, 5 * Hour));
        Assert.Equal(40, data.Lines[0].Average);
    }

    [Fact]
    public async Task ASensorThatGaveNothing_HasAGap_OthersDoNot()
    {
        var collector = new Collector();
        collector.Sensors["a"] = t => t > Now - (30 * Minute) && t < Now - (20 * Minute) ? null : 40;
        collector.Sensors["b"] = _ => 50;
        var data = await Load(collector, Now - Hour, Now, sources: [new("a"), new("b"), new("gone")]);
        Assert.Equal(["a", "b", "gone"], data.Lines.Select(l => l.SensorId));
        Assert.Single(data.Lines[0].Points, p => p.IsGap);
        Assert.DoesNotContain(data.Lines[1].Points, p => p.IsGap);
        Assert.Empty(data.Lines[2].Points);
        Assert.Null(data.Lines[2].Highest);
        Assert.True(float.IsNaN(data.Lines[2].Average));
    }

    [Fact]
    public async Task LongAnswers_AreFollowed()
    {
        var collector = new Collector();
        collector.Sensors["a"] = t => (t - Now + (10 * Day)) / (float)Day;
        var whole = await Load(collector, Now - (10 * Day), Now);
        collector.Requests.Clear();
        collector.MaxRows = 500;
        var paged = await Load(collector, Now - (10 * Day), Now);
        Assert.True(collector.Requests.Count > 20);
        Assert.Equal(whole.Lines[0].Points, paged.Lines[0].Points);
    }

    [Fact]
    public async Task AnAnswerThatDoesNotAdvance_Ends()
    {
        var asked = 0;
        var loader = new HistoryRangeLoader((r, _) => Task.FromResult(new HistoryResponse(1, [], [], [], NextFromUnixMs: ++asked > 5 ? throw new InvalidOperationException() : r.FromUnixMs - 5)));
        var data = await loader.LoadAsync([new("a")], Now - Hour, Now, 600, Year, Now);
        Assert.Empty(data!.Lines[0].Points);
        Assert.Equal(1, asked);
    }

    [Fact]
    public async Task AShortRangeLongAgo_GetsItsHour()
    {
        var collector = new Collector();
        collector.Sensors["a"] = _ => 40;
        var from = ((Now - (30 * Day)) / Hour * Hour) + (10 * Minute);
        var data = await Load(collector, from, from + (20 * Minute));
        AssertDrawable(data);
        Assert.Equal(40, Assert.Single(data.Lines[0].Points).Average);
        Assert.Equal(Hour, data.PointMs);
    }

    [Theory]
    [InlineData(20)] // from the hours
    [InlineData(3)] // from the minutes
    public async Task ARangeThatEndsAtMidnight_DoesNotHaveTheNextDaysPeak(int daysAgo)
    {
        var midnight = Now / Day * Day - (daysAgo * Day);
        var collector = new Collector();
        collector.Sensors["a"] = t => t >= midnight ? 90 : t >= midnight - Hour ? 60 : 40;
        var line = (await Load(collector, midnight - Day, midnight)).Lines[0];
        Assert.Equal(60, line.Highest!.Value.High);
        Assert.Equal(90, (await Load(collector, midnight - Day, midnight + 1)).Lines[0].Highest!.Value.High);
        Assert.Equal(90, Assert.Single((await Load(collector, midnight, midnight)).Lines[0].Points).High); // a moment has its hour
    }

    [Fact]
    public async Task AnHourWithOneMinute_CountsForAMinute()
    {
        var from = (Now / Hour * Hour) - (30 * Day);
        HistoryResponse Answer(int[]? minutes) => new(1, [from, from + Hour], ["a"], [[90, 30]], RowMs: Hour, RowMinutes: minutes is null ? null : [minutes]);
        async Task<float> Average(int[]? minutes) =>
            (await new HistoryRangeLoader((_, _) => Task.FromResult(Answer(minutes))).LoadAsync([new("a")], from, from + (2 * Hour), 600, Year, Now))!.Lines[0].Average;
        Assert.Equal(31, await Average([1, 59]), 0.01);
        Assert.Equal(60, await Average([0, 0])); // not known
        Assert.Equal(60, await Average(null));

        // Each sensor by its own minutes, a calculated one by the input that had the fewest.
        var sum = new HistorySource("calc:1", null, new CalculatedSensor { Inputs = ["a", "b"] }, [new("a"), new("b")]);
        var data = await new HistoryRangeLoader((_, _) => Task.FromResult(
            new HistoryResponse(1, [from, from + Hour], ["b", "a"], [[90, 30], [90, 30]], RowMs: Hour, RowMinutes: [[1, 59], [60, 60]])))
            .LoadAsync([new("b"), new("a"), sum], from, from + (2 * Hour), 600, Year, Now);
        Assert.Equal(31, data!.Lines[0].Average, 0.01);
        Assert.Equal(60, data.Lines[1].Average, 0.01);
        Assert.Equal(62, data.Lines[2].Average, 0.01);
    }

    [Fact]
    public async Task ALoneHour_IsAnHour_WhenTheCollectorSaysSo()
    {
        var from = (Now / Hour * Hour) - (30 * Day);
        using var writer = new StringWriter { NewLine = "\n" };
        await HistoryCsv.WriteAsync((_, _) => Task.FromResult(new HistoryResponse(1, [from], ["a"], [[40]], RowMs: Hour)), [new("a")], from, from + 1, writer, _ => "t", _ => "v");
        Assert.Equal("t,v,1 h average\n", writer.ToString());
        Assert.Equal(HistoryPlan.MinuteMs, HistoryRangeLoader.StepOf(new HistoryResponse(1, [from], ["a"], [[40]])));
    }

    [Fact]
    public async Task TwoSamplesWithASleepBetween_AreNotJoined()
    {
        long[] times = [Now - (40 * Minute), Now - (10 * Minute)];
        var loader = new HistoryRangeLoader((_, _) => Task.FromResult(new HistoryResponse(1, times, ["a"], [[40, 50]])));
        var data = await loader.LoadAsync([new("a")], Now - Hour, Now, 600, Year, Now);
        Assert.Single(data!.Lines[0].Points, p => p.IsGap);
    }

    [Fact]
    public async Task TheAverageCountsTime_NotSamples()
    {
        // The update rate went from 5 s to half a second: as many minutes at 20 as at 80.
        var from = Now - (20 * Minute);
        var times = Enumerable.Range(0, 120).Select(i => from + (i * 5000L)).Concat(Enumerable.Range(0, 1200).Select(i => from + (10 * Minute) + (i * 500L))).ToArray();
        var loader = new HistoryRangeLoader((_, _) => Task.FromResult(new HistoryResponse(1, times, ["a"], [[.. times.Select(t => (float?)(t < from + (10 * Minute) ? 20 : 80))]])));
        var data = await loader.LoadAsync([new("a")], from, Now, 600, Year, Now);
        Assert.InRange(data!.Lines[0].Average, 49.5f, 50.5f);
        Assert.InRange(data.Lines[0].Points.Count(p => p.IsGap), 0, 1); // only where it changed (HistoryGaps)
    }

    [Fact]
    public async Task AClockSetBack_StillRunsForward()
    {
        // Half an hour comes twice, the second time after the first.
        var from = Now - Hour;
        long[] times = [.. Enumerable.Range(0, 3600).Select(i => from + (i * 1000L)), .. Enumerable.Range(0, 1800).Select(i => from + (30 * Minute) + (i * 1000L) + 100)];
        var loader = new HistoryRangeLoader((_, _) => Task.FromResult(new HistoryResponse(1, times, ["a"], [[.. times.Select((_, i) => (float?)(i < 3600 ? 40 : 60))]])));
        var data = await loader.LoadAsync([new("a")], from, Now, 600, Year, Now);
        AssertDrawable(data!);
        Assert.Equal((40, 60), (data!.Lines[0].Lowest!.Value.Low, data.Lines[0].Highest!.Value.High));
        Assert.DoesNotContain(data.Lines[0].Points, p => p.IsGap);
        Assert.InRange(data.Lines[0].Average, 44, 46);
    }

    [Fact]
    public async Task ACalculatedSensor_ComesFromItsInputs_NeverFromSomeOfThem()
    {
        var collector = new Collector();
        collector.Sensors["cpu"] = _ => 100;
        collector.Sensors["gpu"] = t => t < Now - (30 * Minute) ? null : 200;
        var sum = new CalculatedSensor { Inputs = ["cpu", "gpu"], Factor = 2 };
        float?[] MinusTen(float?[] raw) => [.. raw.Select(v => v - 10)];
        var source = new HistorySource("calc:1", null, sum, [new("cpu", MinusTen), new("gpu")]);
        var data = await Load(collector, Now - Hour, Now, sources: [source, new("cpu", MinusTen)]);

        Assert.All(collector.Requests, r => Assert.Equal(["cpu", "gpu"], r.SensorIds));
        var line = data.Lines[0];
        Assert.All(line.Points, p => Assert.Equal(580, p.Average));
        Assert.True(line.Points[0].AtUnixMs >= Now - (31 * Minute));
        Assert.False(line.FromAverages);
        Assert.Equal(90, data.Lines[1].Average);

        // Over a day it is made of minute averages, and says so.
        data = await Load(collector, Now - (2 * Day), Now, sources: [source, new("cpu")]);
        Assert.True(data.Lines[0].FromAverages);
        Assert.False(data.Lines[1].FromAverages);
    }

    [Fact]
    public void ACalculatedSensor_IsAsRecorded_AndWorkedOutOnlyWhereItWasnt()
    {
        var column = new CalculatedColumn(CalcOperation.Sum, ["a", "b"], [1, 1], [0, 0]);
        var id = column.StoredId();
        var source = new HistorySource("calc:1", null, new CalculatedSensor { Inputs = ["a", "b"], Factor = -2, Offset = 1 }, [new("a"), new("b")], id);
        var sources = new HistorySources([source]);
        Assert.Equal(["a", "b", id, CalculatedColumn.RecordedIdOf(id)], sources.Ids);

        // Not recorded yet; recorded; recorded, and the inputs were never there together.
        var answer = new HistoryResponse(1, [0, Hour, 2 * Hour], sources.Ids,
            [[10, 10, 10], [20, 20, 20], [null, 33, null], [null, 0.5f, 0]],
            [[5, 5, 5], [5, 5, 5], [null, 31, null], [null, 0, 0]],
            [[50, 50, 50], [50, 50, 50], [null, 40, null], [null, 1, 0]],
            RowMs: Hour, RowMinutes: [[60, 60, 60], [50, 50, 50], [60, 7, 60], [60, 60, 60]]);
        var table = sources.Read(answer);
        Assert.Equal([-59, -65, float.NaN], table.Values.Select(v => v[0]));
        Assert.Equal((-59f, -59f), (table.Min![0][0], table.Max![0][0]));
        Assert.Equal((-79f, -61f), (table.Min[1][0], table.Max[1][0]));
        Assert.Equal([false, true, true], sources.ReadRecorded(answer).Select(r => r[0]));
        Assert.Equal([50, 7], sources.ReadMinutes(answer)!.Take(2).Select(r => r[0]));

        HistoryLine Line(int row)
        {
            var lines = new HistoryLines();
            lines.Add(table.Slice(row, 1), Hour, true, null, [sources.ReadRecorded(answer)[row]]);
            return lines.Build(sources, ["calc:1"], 0, 3 * Hour, 100).Lines[0];
        }

        Assert.True(Line(0).FromAverages);
        Assert.False(Line(1).FromAverages);
        Assert.Empty(Line(2).Points);
    }

    [Fact]
    public void AnHourRecordedInPart_IsWorkedOutWhole_KeepsTheRecordedPeak_AndSaysSo()
    {
        var id = new CalculatedColumn(CalcOperation.Sum, ["a", "b"], [1, 1], [0, 0]).StoredId();
        var source = new HistorySource("calc:1", raw => [.. raw.Select(v => -v)], new CalculatedSensor { Inputs = ["a", "b"], Factor = 2 }, [new("a"), new("b")], id);
        var sources = new HistorySources([source]);

        // The recording began after 40 minutes; whole; the inputs' minutes not known, so 60; in part, without a result.
        var answer = new HistoryResponse(1, [0, Hour, 2 * Hour, 3 * Hour], sources.Ids,
            [[10, 10, 10, 10], [20, 20, 20, 20], [50, 50, 50, null], [1, 1, 1, 0]],
            [[1, 1, 1, 1], [1, 1, 1, 1], [40, 40, 40, null], [1, 1, 1, 0]],
            [[99, 99, 99, 99], [99, 99, 99, 99], [70, 70, 70, null], [1, 1, 1, 0]],
            RowMs: Hour, RowMinutes: [[60, 30, 0, 60], [60, 30, 0, 60], [20, 30, 20, 60], [20, 30, 20, 20]]);
        var table = sources.Read(answer);
        Assert.Equal([-60, -100, -60, -60], table.Values.Select(v => v[0]));
        Assert.Equal([-140, -140, -140, -60], table.Min!.Select(v => v[0]));
        Assert.Equal([-60, -80, -60, -60], table.Max!.Select(v => v[0]));
        Assert.Equal([false, true, false, false], sources.ReadRecorded(answer).Select(r => r[0]));
        Assert.Equal([60, 30, 60, 60], sources.ReadMinutes(answer)!.Select(r => r[0]));
    }

    [Theory]
    [InlineData(CalcOperation.Sum, 10)]
    [InlineData(CalcOperation.Average, 60)]
    public void MinutesNotKnown_CountAsTheWholeHour(CalcOperation operation, int expected)
    {
        var sources = new HistorySources([new HistorySource("calc:1", null, new CalculatedSensor { Operation = operation, Inputs = ["a", "b"] }, [new("a"), new("b")])]);
        Assert.Equal(expected, sources.ReadMinutes(new HistoryResponse(1, [0], ["a", "b"], [[1], [2]], RowMs: Hour, RowMinutes: [[0], [10]]))![0][0]);
    }

    [Theory]
    [InlineData(CalcOperation.Sum, null, 0)]
    [InlineData(CalcOperation.Difference, null, 0)]
    [InlineData(CalcOperation.Average, 10f, 12)]
    [InlineData(CalcOperation.Min, 10f, 12)]
    [InlineData(CalcOperation.Max, 10f, 12)]
    public void AMissingInput_IsTreatedAsLive(CalcOperation operation, float? expected, int minutes)
    {
        var calculation = new CalculatedSensor { Operation = operation, Inputs = ["a", "b"] };
        var sources = new HistorySources([new HistorySource("calc:1", null, calculation, [new("a"), new("b")])]);
        var answer = new HistoryResponse(1, [0], ["a", "b"], [[10], [null]], RowMs: Hour, RowMinutes: [[12], [60]]);
        Assert.Equal(expected ?? float.NaN, sources.Read(answer).Values[0][0]);
        Assert.Equal(expected, (float?)calculation.Evaluate([10, null]));
        if (expected is not null)
        {
            Assert.Equal(minutes, sources.ReadMinutes(answer)![0][0]);
        }
    }

    [Fact]
    public async Task ANegativeCorrection_KeepsLowBelowHigh()
    {
        var collector = new Collector();
        collector.Sensors["a"] = t => t % Minute < 1000 ? 10 : 20;
        var data = await Load(collector, Now - Day, Now, sources: new HistorySource("a", raw => [.. raw.Select(v => -v)]));
        Assert.Equal((-20, -10), (data.Lines[0].Lowest!.Value.Low, data.Lines[0].Highest!.Value.High));
    }

    [Fact]
    public async Task TheLatestRequestWins()
    {
        var answers = new List<TaskCompletionSource<HistoryResponse>>();
        var loader = new HistoryRangeLoader((_, _) =>
        {
            answers.Add(new TaskCompletionSource<HistoryResponse>());
            return answers[^1].Task;
        });
        Task<HistoryRangeData?> Start(CancellationToken token = default) => loader.LoadAsync([new("a")], Now - Hour, Now, 600, Year, Now, token);

        var first = Start();
        var second = Start();
        answers[0].SetException(new InvalidOperationException("its connection broke")); // nobody is waiting for it any more
        answers[1].SetResult(new HistoryResponse(1, [Now - 1000], ["a"], [[5f]]));
        Assert.Null(await first);
        Assert.Equal(5, (await second)!.Lines[0].Average);

        using var cancel = new CancellationTokenSource();
        var third = Start(cancel.Token);
        await cancel.CancelAsync();
        answers[2].SetResult(new HistoryResponse(1, [], ["a"], [[]]));
        Assert.Null(await third);

        var fourth = Start();
        answers[3].SetException(new InvalidOperationException("Not connected"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => fourth);
    }

    /// <summary>The user moved on while the service still read the old range: its answer, or the next part of it, comes late.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ALateAnswerToAnOlderRequest_IsNotShown(bool inParts)
    {
        var answers = new List<(HistoryRequest Request, TaskCompletionSource<HistoryResponse> Answer)>();
        var loader = new HistoryRangeLoader((request, _) =>
        {
            answers.Add((request, new TaskCompletionSource<HistoryResponse>()));
            return answers[^1].Answer.Task;
        });
        var older = loader.LoadAsync([new("a")], Now - Day, Now, 600, Year, Now);
        if (inParts)
        {
            answers[0].Answer.SetResult(new HistoryResponse(0, [Now - (2 * Hour)], ["a"], [[99f]], NextFromUnixMs: Now - Hour));
            Assert.True(SpinWait.SpinUntil(() => answers.Count == 2, TimeSpan.FromSeconds(10)));
        }

        var newer = loader.LoadAsync([new("b")], Now - Hour, Now, 600, Year, Now);
        answers[^1].Answer.SetResult(new HistoryResponse(0, [Now - 1000], ["b"], [[5f]]));
        answers[^2].Answer.SetResult(new HistoryResponse(0, [Now - 1000], ["a"], [[99f]]));

        Assert.Null(await older.WaitAsync(TimeSpan.FromSeconds(10)));
        var line = Assert.Single((await newer.WaitAsync(TimeSpan.FromSeconds(10)))!.Lines);
        Assert.Equal(("b", 5f), (line.SensorId, line.Average));
    }

    [Fact]
    public async Task AnOlderCollector_GivesItsWeek_AndSaysSo()
    {
        var collector = new Collector { HasHours = false };
        collector.Sensors["a"] = _ => 40;
        var data = await Load(collector, Now - (30 * Day), Now, reach: Week);
        AssertDrawable(data);
        Assert.All(collector.Requests, r => Assert.True(r.FromUnixMs >= Now - (8 * Day)));
        Assert.InRange(data.Lines[0].Points[0].AtUnixMs, Now - (7 * Day) - Hour, Now - (7 * Day) + (2 * Hour));

        Assert.Equal(Week, HistoryReach.Of(4, true, false, 3600));
        Assert.Equal(Year, HistoryReach.Of(4, true, true, 3600));
        Assert.Equal(new HistoryReach(Hour, false), HistoryReach.Of(2, false, false, 3600));
        Assert.Equal("This collector only shows the last 7 days. Update the collector to see up to a year.", Week.Limit(Now - (8 * Day), Now));
        Assert.Null(Week.Limit(Now - (7 * Day), Now));
        Assert.Null(Year.Limit(Now - (300 * Day), Now));
        Assert.Equal("Only the last hour can be shown: this collector keeps no history on disk.", new HistoryReach(Hour, false).Limit(Now - Day, Now));
    }

    [Fact]
    public async Task MalformedAnswers_AreNoReadings()
    {
        var loader = new HistoryRangeLoader((_, _) => Task.FromResult(new HistoryResponse(1, [Now - 2000, Now - 1000], ["a"], [[1f], null!], [[]], null)));
        var data = await loader.LoadAsync([new("a"), new("b"), new("c")], Now - Hour, Now, 600, Year, Now);
        Assert.Single(data!.Lines[0].Points);
        Assert.Empty(data.Lines[1].Points);
        Assert.Empty(data.Lines[2].Points);
    }

    [Fact]
    public async Task Csv_SaysOnEveryRowWhatItIs()
    {
        var collector = new Collector();
        collector.Sensors["a"] = _ => 40;
        using var writer = new StringWriter { NewLine = "\n" };
        var rows = await HistoryCsv.WriteAsync(
            collector.Ask, [new("a")], Now - (10 * Day), Now, writer, t => t.ToString(System.Globalization.CultureInfo.InvariantCulture), v => v is null ? "" : "x");
        var lines = writer.ToString().TrimEnd('\n').Split('\n').Select(l => l.Split(',')).ToList();
        Assert.Equal(rows, lines.Count);
        Assert.Equal(["1 h average", "1 min average", "sample"], lines.Select(l => l[2]).Distinct());
        Assert.All(lines, l => Assert.Equal("x", l[1]));
        Assert.All(lines.Zip(lines.Skip(1)), p => Assert.True(long.Parse(p.First[0]) < long.Parse(p.Second[0])));
    }
}
