using SpaceDeck.Collector.Polling;
using SpaceDeck.Collector.Storage;
using SpaceDeck.Core.History;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Protocol;

namespace SpaceDeck.Collector.Tests;

/// <summary>A year of readings on disk, asked for as the app's History page does: the collector's answers through the app's loader.</summary>
public sealed class HistoryEndToEndTests : IClassFixture<HistoryEndToEndTests.Year>
{
    private const long Minute = 60_000;
    private const long Hour = 60 * Minute;
    private const long Day = 24 * Hour;

    private readonly Year _year;

    public HistoryEndToEndTests(Year year) => _year = year;

    /// <summary>
    /// The PC is off from 0 to 8 UTC and for ten days in the middle. "dimm" went away two days ago. Two readings an hour, one every
    /// half minute in the last week, one every two seconds in the last day.
    /// </summary>
    public sealed class Year : IDisposable
    {
        public static readonly string[] Ids = ["cpu", "dimm"];

        /// <summary>Not on a minute, as in life.</summary>
        public readonly long Now = new DateTimeOffset(2026, 12, 23, 15, 14, 27, 321, TimeSpan.Zero).ToUnixTimeMilliseconds();

        private readonly string _folder = Path.Combine(Path.GetTempPath(), "spacedeck-hist-" + Guid.NewGuid().ToString("N"));
        private readonly DiskHistory _disk;
        private readonly SensorHub _hub;

        public Year()
        {
            _disk = new DiskHistory(new DiskHistoryOptions { Directory = _folder });
            _hub = new SensorHub(3600, 1000, _disk);
            DimmGone = Now - (2 * Day);
            Publish(1, Ids);
            var random = new Random(1);
            var isDimmGone = false;
            for (var t = Now - (366 * Day); t <= Now; t += t < Now - (7 * Day) - Hour ? 30 * Minute : t < Now - Day - Hour ? 30_000 : 2000)
            {
                if (IsOff(t))
                {
                    continue;
                }

                if (!isDimmGone && t >= DimmGone)
                {
                    isDimmGone = true;
                    Publish(2, ["cpu"]);
                }

                // A slow wave with noise, and a short peak now and then.
                float?[] values = [Value(50, t, random), isDimmGone ? null : Value(40, t, random)];
                Samples.Add((t, values));
                float?[] sent = isDimmGone ? values[..1] : values;
                _hub.PublishValues(new ValuesMessage(isDimmGone ? 2 : 1, Samples.Count, t, sent, sent, sent));
            }
        }

        public long DimmGone { get; }

        public List<(long At, float?[] Values)> Samples { get; } = [];

        public List<HistoryResponse> Answers { get; } = [];

        public bool IsOff(long t) => t % Day < 8 * Hour || (t > Now - (200 * Day) && t < Now - (190 * Day));

        public Task<HistoryResponse> Ask(HistoryRequest request, CancellationToken cancellationToken)
        {
            var answer = HistoryQuery.Answer(_hub, request, Now);
            Answers.Add(answer);
            return Task.FromResult(answer);
        }

        public void Dispose()
        {
            _disk.Dispose();
            Directory.Delete(_folder, recursive: true);
        }

        private static float Value(float middle, long t, Random random) =>
            middle + (5 * MathF.Sin(t / (float)Hour)) + random.NextSingle() + (random.Next(3000) == 0 ? 30 * random.NextSingle() : 0);

        private void Publish(int version, string[] ids) =>
            _hub.PublishCatalog(new SensorCatalog(version, [], [.. ids.Select(id => new SensorInfo(id, "h", id, SensorKind.Temperature, "°C", "fake", null))]));
    }

    [Theory]
    [InlineData(Hour, 0, 0)]
    [InlineData(Day, Minute, 1)]
    [InlineData(7 * Day, Minute, 7)]
    [InlineData(30 * Day, Hour, 30)]
    [InlineData(365 * Day, Hour, 1)] // a night is shorter than a point; the ten days are not
    public async Task EveryRange_HasTheLowestHighestAndAverage_OfWhatWasRead(long span, long rowMs, int gaps)
    {
        var (from, to) = (_year.Now - span, _year.Now);
        var data = (await new HistoryRangeLoader(_year.Ask).LoadAsync(
            [new("cpu"), new("dimm")], from, to, 600, HistoryReach.Of(4, true, true, 3600), to))!;

        Assert.Equal(["cpu", "dimm"], data.Lines.Select(l => l.SensorId));
        Assert.Equal(Math.Max((span + 600) / 600, rowMs), data.PointMs);
        for (var c = 0; c < 2; c++)
        {
            var line = data.Lines[c];
            Assert.All(line.Points.Zip(line.Points.Skip(1)), p => Assert.True(p.First.AtUnixMs < p.Second.AtUnixMs));
            Assert.All(line.Points, p => Assert.InRange(p.AtUnixMs, from, to));

            // A stored minute or hour counts whole when the range begins inside it, and the running minute isn't stored yet.
            var start = rowMs == 0 ? from : from / rowMs * rowMs;
            var most = _year.Samples.Where(s => s.At >= start && s.Values[c] is not null).Select(s => (s.At, Value: s.Values[c]!.Value)).ToList();
            var least = most.Where(s => s.At >= from && (rowMs == 0 || s.At < to / Minute * Minute)).ToList();
            if (least.Count == 0)
            {
                Assert.True(c == 1 && span <= Day);
                Assert.Empty(line.Points);
                Assert.Null(line.Highest);
                continue;
            }

            Assert.InRange(line.Highest!.Value.High, least.Max(s => s.Value), most.Max(s => s.Value));
            Assert.InRange(line.Lowest!.Value.Low, most.Min(s => s.Value), least.Min(s => s.Value));
            Assert.Equal(line.Highest.Value.High, line.Points.Where(p => !p.IsGap).Max(p => p.High));
            Assert.Equal(line.Lowest.Value.Low, line.Points.Where(p => !p.IsGap).Min(p => p.Low));

            // When it was: within the stored row, whose timestamp is its start. (The old rows are hours, the last week's minutes.)
            var peak = most.First(s => s.Value == line.Highest.Value.High).At;
            Assert.InRange(Math.Abs(line.Highest.Value.AtUnixMs - peak), 0, peak < to - (7 * Day) ? rowMs / 2 : Math.Min(rowMs, Minute) / 2);

            // Every stored row weighs the same, however many readings it holds.
            Assert.InRange(line.Average - most.GroupBy(s => s.At / Math.Max(rowMs, Minute)).Average(h => h.Average(s => s.Value)), -0.3, 0.3);
        }

        Assert.Equal(gaps, data.Lines[0].Points.Count(p => p.IsGap));
        if (span > 2 * Day)
        {
            Assert.InRange(data.Lines[1].Points[^1].AtUnixMs, _year.DimmGone - (2 * data.PointMs), _year.DimmGone);
        }
    }

    [Fact]
    public async Task ZoomedInOnAPeak_ItIsStillThere()
    {
        var loader = new HistoryRangeLoader(_year.Ask);
        var reach = HistoryReach.Of(4, true, true, 3600);
        var peak = (await loader.LoadAsync([new("cpu")], _year.Now - (365 * Day), _year.Now, 600, reach, _year.Now))!.Lines[0].Highest!.Value;
        foreach (var half in new[] { 15 * Day, Day, Hour, 10 * Minute })
        {
            var data = await loader.LoadAsync([new("cpu")], peak.AtUnixMs - half, Math.Min(peak.AtUnixMs + half, _year.Now), 600, reach, _year.Now);
            Assert.Equal(peak.High, data!.Lines[0].Highest!.Value.High);
        }
    }

    [Fact]
    public async Task TheExport_GoesOnFromHoursToMinutesToSamples()
    {
        using var writer = new StringWriter { NewLine = "\n" };
        var from = _year.Now - (30 * Day);
        await HistoryCsv.WriteAsync(_year.Ask, [new("cpu")], from, _year.Now, writer,
            t => t.ToString(System.Globalization.CultureInfo.InvariantCulture), v => v is null ? "" : "x");
        var rows = writer.ToString().TrimEnd('\n').Split('\n').Select(l => l.Split(',')).ToList();
        Assert.Equal(["1 h average", "1 min average", "sample"], rows.Select(r => r[2]).Distinct());
        Assert.All(rows, r => Assert.Equal("x", r[1]));
        var times = rows.Select(r => long.Parse(r[0], System.Globalization.CultureInfo.InvariantCulture)).ToList();
        Assert.All(times.Zip(times.Skip(1)), p => Assert.True(p.First < p.Second));

        // Every hour with a reading is there.
        Assert.Equal(_year.Samples.Where(s => s.At >= (from / Hour * Hour) + Hour).Select(s => s.At / Hour).Distinct(), times.Select(t => t / Hour).Distinct());
    }

    /// <summary>What somebody sends in to have a fault looked at: no reading may be missing, twice or changed.</summary>
    [Fact]
    public async Task TheExport_HasEveryReading_WithItsValue()
    {
        using var writer = new StringWriter { NewLine = "\n" };
        var invariant = System.Globalization.CultureInfo.InvariantCulture;
        var count = await HistoryCsv.WriteAsync(_year.Ask, [new("cpu"), new("dimm")], _year.Now - (30 * Day), _year.Now, writer,
            t => t.ToString(invariant), v => v is { } n && !float.IsNaN(n) ? n.ToString("R", invariant) : "");
        var rows = writer.ToString().TrimEnd('\n').Split('\n').Select(l => l.Split(',')).Select(r =>
            (At: long.Parse(r[0], invariant), Values: r[1..3].Select(v => v.Length == 0 ? (float?)null : float.Parse(v, invariant)).ToArray(), Row: r[3])).ToList();
        Assert.Equal(rows.Count, count);

        // Every sample, exactly, from the first one on.
        var samples = rows.Where(r => r.Row == "sample").ToList();
        var expected = _year.Samples.Where(s => s.At >= samples[0].At).ToList();
        Assert.True(samples[0].At <= _year.Now - Day);
        Assert.Equal(expected.Select(s => s.At), samples.Select(s => s.At));
        Assert.Equal(expected.SelectMany(s => s.Values), samples.SelectMany(s => s.Values)); // empty once "dimm" was gone

        // Before that every minute, and before that every hour, with the average of what was read in it.
        var minutes = Averages("1 min average", Minute, samples[0].At / Minute * Minute, s => s.At / Minute);
        Averages("1 h average", Hour, minutes / Hour * Hour, s => s.At / Minute); // minutes weigh the same in an hour

        long Averages(string row, long step, long until, Func<(long At, float?[] Values), long> weight)
        {
            var read = rows.Where(r => r.Row == row).ToList();
            var stored = _year.Samples.Where(s => s.At >= read[0].At && s.At < until).GroupBy(s => s.At / step * step).ToList();
            Assert.Equal(stored.Select(g => g.Key), read.Select(r => r.At));
            foreach (var (group, found) in stored.Zip(read))
            {
                for (var c = 0; c < 2; c++)
                {
                    var values = group.Where(s => s.Values[c] is not null).GroupBy(weight).Select(m => m.Average(s => s.Values[c]!.Value)).ToList();
                    Assert.Equal(values.Count > 0, found.Values[c] is not null);
                    if (values.Count > 0)
                    {
                        Assert.InRange(found.Values[c]!.Value - values.Average(), -0.001, 0.001);
                    }
                }
            }

            return read[0].At;
        }
    }
}
