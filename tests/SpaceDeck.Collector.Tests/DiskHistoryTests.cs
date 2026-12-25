using SpaceDeck.Collector.Polling;
using SpaceDeck.Collector.Storage;
using SpaceDeck.Core.Protocol;

namespace SpaceDeck.Collector.Tests;

public sealed class DiskHistoryTests : IDisposable
{
    // 2026-10-22 10:00:00 UTC
    private const long T0 = 1_792_663_200_000;

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "spacedeck-hist-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    private const long Minute = 60_000;
    private const long Hour = 3_600_000;
    private const long Day = 86_400_000;

    /// <param name="running">Milliseconds that only run forward, by the sample's time; null = a clock that is right and never stops.</param>
    private DiskHistory Create(int rawHours = 24, int minuteDays = 7, long maxBytes = 1L << 30, int hourDays = 366, Func<long, long>? running = null) =>
        new(new DiskHistoryOptions
        {
            Directory = _dir, RawHours = rawHours, MinuteDays = minuteDays, MaxBytes = maxBytes, HourDays = hourDays, RunningMs = running ?? (t => t),
        });

    /// <summary>A folder as 0.2.2 left it: no hour files.</summary>
    private void DeleteHourFiles()
    {
        foreach (var file in Directory.GetFiles(_dir, "hour-*.sdh"))
        {
            File.Delete(file);
        }
    }

    private void FakeFile(string name, int bytes) => File.WriteAllBytes(Path.Combine(_dir, name), new byte[bytes]);

    [Fact]
    public void Raw_RoundTripsEverySample()
    {
        using var disk = Create();
        disk.SetSensors(["a", "b"]);
        for (var i = 0; i < 10; i++)
        {
            disk.Append(T0 + (i * 1000), [i, i % 2 == 0 ? null : 100f + i]);
        }

        var table = disk.Read(HistoryTier.Raw, ["b", "missing", "a"], T0 + 2000, T0 + 5000);
        Assert.Equal(new[] { T0 + 2000, T0 + 3000, T0 + 4000, T0 + 5000 }, table.Times);
        Assert.True(float.IsNaN(table.Values[0][0])); // b at i=2 was null
        Assert.Equal(103f, table.Values[1][0]);
        Assert.True(float.IsNaN(table.Values[1][1])); // unknown id
        Assert.Equal(5f, table.Values[3][2]);
    }

    [Fact]
    public void Minute_KeepsMinAvgMax()
    {
        using var disk = Create();
        disk.SetSensors(["a"]);
        for (var i = 0; i < 120; i++)
        {
            disk.Append(T0 + (i * 1000), [i]);
        }

        disk.Append(T0 + 130_000, [0]); // closes the second minute

        var table = disk.Read(HistoryTier.Minute, ["a"], T0, T0 + 200_000);
        Assert.Equal(new[] { T0, T0 + 60_000 }, table.Times);
        Assert.Equal(0f, table.Min![0][0]);
        Assert.Equal(29.5f, table.Values[0][0]);
        Assert.Equal(59f, table.Max![0][0]);
        Assert.Equal(119f, table.Max![1][0]);
    }

    [Fact]
    public void SurvivesReopen_AndCatalogChanges()
    {
        using (var disk = Create())
        {
            disk.SetSensors(["a"]);
            disk.Append(T0, [1]);
        }

        using (var disk = Create())
        {
            disk.SetSensors(["a"]);
            disk.Append(T0 + 1000, [2]);
            disk.SetSensors(["b", "a"]);
            disk.Append(T0 + 2000, [9, 3]);
            var table = disk.Read(HistoryTier.Raw, ["a"], T0, T0 + 10_000);
            Assert.Equal(new[] { 1f, 2f, 3f }, table.Values.Select(r => r[0]));
        }
    }

    [Fact]
    public void Retention_DeletesOldRawFiles()
    {
        using var disk = Create(rawHours: 2);
        disk.SetSensors(["a"]);
        for (var h = 0; h < 5; h++)
        {
            disk.Append(T0 + (h * 3_600_000L), [h]);
        }

        var table = disk.Read(HistoryTier.Raw, ["a"], T0, T0 + (10 * 3_600_000L));
        Assert.Equal(new[] { 2f, 3f, 4f }, table.Values.Select(r => r[0]));
    }

    [Fact]
    public void Query_UsesDiskForOlderRanges_AndAveragesPoints()
    {
        var disk = Create();
        var hub = new SensorHub(10, 1000, disk);
        hub.PublishCatalog(new Core.Model.SensorCatalog(1, [], [new Core.Model.SensorInfo("a", "h", "A", Core.Model.SensorKind.Load, "%", "fake", null)]));
        for (var i = 0; i < 100; i++)
        {
            hub.PublishValues(new ValuesMessage(1, i, T0 + (i * 1000), [i], [i], [i]));
        }

        // Memory keeps only the last 10 samples; this range is older, so it comes from disk.
        var response = HistoryQuery.Answer(hub, new HistoryRequest(7, ["a"], 0, T0, T0 + 49_000, MaxPoints: 5), T0 + 100_000);
        Assert.Equal(7, response.RequestId);
        Assert.Equal(5, response.TimestampsUnixMs.Length);
        Assert.Equal(4.5f, response.Values[0][0]);
        Assert.Equal(0f, response.Min![0][0]);
        Assert.Equal(9f, response.Max![0][0]);
        disk.Dispose();
    }

    [Fact]
    public void Query_PagesLargeAnswers()
    {
        var disk = Create();
        var hub = new SensorHub(10, 1000, disk);
        string[] ids = [.. Enumerable.Range(0, 400).Select(i => $"s{i}")];
        hub.PublishCatalog(new Core.Model.SensorCatalog(1, [], [.. ids.Select(id => new Core.Model.SensorInfo(id, "h", id, Core.Model.SensorKind.Load, "%", "fake", null))]));
        var row = new float?[ids.Length];
        for (var i = 0; i < 3000; i++)
        {
            hub.PublishValues(new ValuesMessage(1, i, T0 + (i * 1000), row, row, row));
        }

        var first = HistoryQuery.Answer(hub, new HistoryRequest(1, ids, 0, T0, T0 + 3_000_000), T0 + 3_000_000);
        Assert.Equal(2500, first.TimestampsUnixMs.Length); // 1,000,000 values / 400 sensors
        Assert.Equal(T0 + 2_500_000, first.NextFromUnixMs);

        var rest = HistoryQuery.Answer(hub, new HistoryRequest(2, ids, 0, first.NextFromUnixMs, T0 + 3_000_000), T0 + 3_000_000);
        Assert.Equal(500, rest.TimestampsUnixMs.Length);
        Assert.Null(rest.NextFromUnixMs);
        disk.Dispose();
    }

    [Fact]
    public void Query_ExtremeRange_DoesNotOverflow()
    {
        var disk = Create();
        var hub = new SensorHub(10, 1000, disk);
        hub.PublishCatalog(new Core.Model.SensorCatalog(1, [], [new Core.Model.SensorInfo("a", "h", "A", Core.Model.SensorKind.Load, "%", "fake", null)]));
        hub.PublishValues(new ValuesMessage(1, 0, T0, [1], [1], [1]));

        var chart = HistoryQuery.Answer(hub, new HistoryRequest(3, ["a"], 0, long.MinValue, long.MaxValue, MaxPoints: HistoryQuery.MaxPoints), T0 + 1000);
        var export = HistoryQuery.Answer(hub, new HistoryRequest(4, ["a"], 0, long.MinValue, long.MinValue), T0 + 1000);
        Assert.Equal(3, chart.RequestId);
        Assert.Empty(export.TimestampsUnixMs);
        disk.Dispose();
    }

    [Fact]
    public void Query_ExportAtRawHorizon_ReadsEverySample()
    {
        // A 24 h export starts a few milliseconds before the raw horizon (the collector's clock is a little later than
        // the app's); it must read raw rows, not a few milliseconds of per-minute rows and a continuation.
        var disk = Create(rawHours: 24);
        var hub = new SensorHub(10, 1000, disk);
        hub.PublishCatalog(new Core.Model.SensorCatalog(1, [], [new Core.Model.SensorInfo("a", "h", "A", Core.Model.SensorKind.Load, "%", "fake", null)]));
        for (var i = 0; i <= 120; i++)
        {
            hub.PublishValues(new ValuesMessage(1, i, T0 + (i * 1000), [i], [i], [i]));
        }

        var response = HistoryQuery.Answer(hub, new HistoryRequest(5, ["a"], 0, T0, T0 + 120_000), T0 + 86_400_000 + 3_000);
        Assert.Equal(121, response.TimestampsUnixMs.Length);
        Assert.Null(response.NextFromUnixMs);
        disk.Dispose();
    }

    [Fact]
    public void Hour_RollsUpFinishedHours_AndLeavesOtherTiersAlone()
    {
        using var disk = Create();
        disk.SetSensors(["a"]);
        for (var m = 0; m <= 120; m++)
        {
            disk.Append(T0 + (m * Minute), [m]);
        }

        var hours = disk.Read(HistoryTier.Hour, ["a", "missing"], T0, T0 + (5 * Hour));
        Assert.Equal(new[] { T0, T0 + Hour }, hours.Times); // the third hour isn't over yet
        Assert.Equal(0f, hours.Min![0][0]);
        Assert.Equal(29.5f, hours.Values[0][0]);
        Assert.Equal(59f, hours.Max![0][0]);
        Assert.Equal(60f, hours.Min![1][0]);
        Assert.Equal(119f, hours.Max![1][0]);
        Assert.True(float.IsNaN(hours.Values[0][1]));

        // The existing tiers read as before (hour files don't mix in).
        Assert.Equal(120, disk.Read(HistoryTier.Minute, ["a"], T0, T0 + (5 * Hour)).Count);
        Assert.Equal(121, disk.Read(HistoryTier.Raw, ["a"], T0, T0 + (5 * Hour)).Count);
        Assert.Single(disk.Files(HistoryTier.Hour), f => f.Start == 1_790_812_800_000 && f.End == 1_793_491_200_000); // October 2026
    }

    [Fact]
    public void Hour_BackfillsFromMinuteFilesOfAnOlderCollector()
    {
        using (var disk = Create())
        {
            disk.SetSensors(["a"]);
            for (var m = 0; m < 180; m++)
            {
                disk.Append(T0 + (m * Minute), [m]);
            }
        }

        DeleteHourFiles();

        using (var disk = Create())
        {
            disk.SetSensors(["a"]);
            disk.Append(T0 + (3 * Hour), [0]);
            var hours = disk.Read(HistoryTier.Hour, ["a"], 0, T0 + Day);
            Assert.Equal(new[] { T0, T0 + Hour, T0 + (2 * Hour) }, hours.Times);
            Assert.Equal(149.5f, hours.Values[2][0]);
        }
    }

    [Fact]
    public void Hour_BackfillReadsOneDayPerMinute()
    {
        using (var disk = Create())
        {
            disk.SetSensors(["a"]);
            disk.Append(T0 - (2 * Day), [1]);
            disk.Append(T0 - (2 * Day) + Minute, [1]);
            disk.Append(T0 - Day, [2]);
            disk.Append(T0 - Day + Minute, [2]);
        }

        DeleteHourFiles();

        using (var disk = Create())
        {
            disk.SetSensors(["a"]);
            disk.Append(T0, [3]);
            Assert.Equal(new[] { 1f }, disk.Read(HistoryTier.Hour, ["a"], 0, T0 + Day).Values.Select(r => r[0]));
            Assert.Contains("backfill", disk.TakeNotice(), StringComparison.Ordinal); // slow polls meanwhile are explained
            Assert.Null(disk.TakeNotice());
            disk.Append(T0 + Minute, [3]);
            Assert.Equal(new[] { 1f, 2f }, disk.Read(HistoryTier.Hour, ["a"], 0, T0 + Day).Values.Select(r => r[0]));
            Assert.Contains("backfill", disk.TakeNotice(), StringComparison.Ordinal);
            disk.Append(T0 + (2 * Minute), [3]);
            Assert.Equal("Hour history: backfill done.", disk.TakeNotice());
            disk.Append(T0 + (3 * Minute), [3]);
            Assert.Null(disk.TakeNotice());
        }
    }

    [Fact]
    public void Hour_ReopenAndCatalogChange_DoNotRepeatHours()
    {
        using (var disk = Create())
        {
            disk.SetSensors(["a"]);
            for (var m = 0; m <= 120; m++)
            {
                disk.Append(T0 + (m * Minute), [m]);
            }
        }

        using (var disk = Create())
        {
            disk.SetSensors(["a"]);
            disk.Append(T0 + (2 * Hour) + Minute, [5]);
            disk.SetSensors(["b", "a"]);
            disk.Append(T0 + (3 * Hour), [9, 5]);
            var hours = disk.Read(HistoryTier.Hour, ["a", "b"], 0, T0 + Day);
            Assert.Null(disk.TakeNotice()); // the hour that just ended: no backfill
            Assert.Equal(new[] { T0, T0 + Hour, T0 + (2 * Hour) }, hours.Times);
            Assert.Equal(new[] { 5f, 120f }, new[] { hours.Min![2][0], hours.Max![2][0] }); // both catalogs' minutes
        }
    }

    [Fact]
    public void Hour_Retention_DeletesFilesPastHourDays()
    {
        using var disk = Create(hourDays: 30);
        disk.SetSensors(["a"]);
        disk.Append(T0 - (70 * Day), [1]);
        disk.Append(T0 - (70 * Day) + Hour, [1]);
        Assert.Single(disk.Files(HistoryTier.Hour));

        // After such a pause the date has to prove itself: not at once, but on the third day with readings.
        disk.Append(T0, [1]);
        Assert.Single(disk.Files(HistoryTier.Hour));
        disk.Append(T0 + Day, [1]);
        disk.Append(T0 + (2 * Day), [1]);
        Assert.DoesNotContain(disk.Files(HistoryTier.Hour), f => f.End < T0 - (30 * Day));
    }

    [Fact]
    public void SizeCap_KeepsHourlyFilesWithinTheirReserve()
    {
        Directory.CreateDirectory(_dir);
        for (var h = 5; h <= 8; h++)
        {
            FakeFile($"raw-20261022-0{h}-fake0000.sdh", 100_000);
        }

        FakeFile("min-20261021-fake0000.sdh", 50_000);
        foreach (var month in new[] { "202607", "202608", "202609" })
        {
            FakeFile($"hour-{month}-fake0000.sdh", 10_000);
        }

        using var disk = Create(maxBytes: 400_000); // reserve 50,000
        disk.SetSensors(["a"]);
        disk.Append(T0, [1]);

        var names = Directory.GetFiles(_dir).Select(Path.GetFileName).ToArray();
        Assert.DoesNotContain("raw-20261022-05-fake0000.sdh", names);
        Assert.Contains("raw-20261022-06-fake0000.sdh", names);
        Assert.Equal(3, names.Count(n => n!.StartsWith("hour-", StringComparison.Ordinal)));
    }

    [Fact]
    public void SizeCap_HourlyFilesPastTheirReserve_GoFirst()
    {
        Directory.CreateDirectory(_dir);
        for (var h = 5; h <= 8; h++)
        {
            FakeFile($"raw-20261022-0{h}-fake0000.sdh", 100_000);
        }

        foreach (var month in new[] { "202607", "202608", "202609" })
        {
            FakeFile($"hour-{month}-fake0000.sdh", 30_000);
        }

        using var disk = Create(maxBytes: 400_000);
        disk.SetSensors(["a"]);
        disk.Append(T0, [1]);

        var names = Directory.GetFiles(_dir).Select(Path.GetFileName).ToArray();
        Assert.DoesNotContain("hour-202607-fake0000.sdh", names);
        Assert.DoesNotContain("hour-202608-fake0000.sdh", names);
        Assert.Contains("hour-202609-fake0000.sdh", names);
        Assert.DoesNotContain("raw-20261022-05-fake0000.sdh", names); // still over the cap after the hourly files
        Assert.Contains("raw-20261022-06-fake0000.sdh", names);
    }

    private static SensorHub HubWith(DiskHistory disk, params string[] ids)
    {
        var hub = new SensorHub(10, 1000, disk);
        hub.PublishCatalog(new Core.Model.SensorCatalog(1, [], [.. ids.Select(id => new Core.Model.SensorInfo(id, "h", id, Core.Model.SensorKind.Load, "%", "fake", null))]));
        return hub;
    }

    [Fact]
    public void Hour_KeepsSensorsThatWentAwayBeforeTheRollUp()
    {
        // A memory stick read until a crash at half past, and missing after the restart.
        using (var disk = Create())
        {
            disk.SetSensors(["a", "dimm"]);
            for (var m = 0; m < 30; m++)
            {
                disk.Append(T0 + (m * Minute), [m, 40 + m]);
            }
        }

        using (var disk = Create())
        {
            disk.SetSensors(["a"]);
            for (var m = 35; m <= 180; m++)
            {
                disk.Append(T0 + (m * Minute), [m]);
            }

            var hours = disk.Read(HistoryTier.Hour, ["dimm", "a"], T0, T0 + Day);
            Assert.Equal(new[] { T0, T0 + Hour, T0 + (2 * Hour) }, hours.Times);
            Assert.Equal(new[] { 40f, 54.5f, 69f }, new[] { hours.Min![0][0], hours.Values[0][0], hours.Max![0][0] });
            Assert.Equal(new[] { 0f, 59f }, new[] { hours.Min![0][1], hours.Max![0][1] }); // from before and after the restart
            Assert.True(float.IsNaN(hours.Values[1][0]));
        }
    }

    [Fact]
    public void Hour_RepairsHoursSavedWithoutASensor_AndTouchesNoOldFile()
    {
        using (var disk = Create())
        {
            disk.SetSensors(["a", "dimm"]);
            for (var m = 0; m < 60; m++)
            {
                disk.Append(T0 + (m * Minute), [m, 40 + m]);
            }
        }

        // The hour file as collectors before 0.3.0 wrote it: only the sensors of after the restart.
        DeleteHourFiles();
        var other = _dir + "-other";
        try
        {
            using (var disk = new DiskHistory(new DiskHistoryOptions { Directory = other }))
            {
                disk.SetSensors(["a"]);
                for (var m = 0; m <= 60; m++)
                {
                    disk.Append(T0 + (m * Minute), [m]);
                }
            }

            var source = Assert.Single(Directory.GetFiles(other, "hour-*.sdh"));
            File.Copy(source, Path.Combine(_dir, Path.GetFileName(source)));
        }
        finally
        {
            Directory.Delete(other, recursive: true);
        }

        var old = Assert.Single(Directory.GetFiles(_dir, "hour-*.sdh"));
        var before = File.ReadAllBytes(old);
        for (var start = 0; start < 2; start++)
        {
            using var disk = Create();
            disk.SetSensors(["a"]);
            for (var m = 1; m <= 5; m++)
            {
                disk.Append(T0 + Hour + (((start * 10) + m) * Minute), [1]);
            }

            var hours = disk.Read(HistoryTier.Hour, ["a", "dimm"], T0, T0 + Day);
            Assert.Equal(T0, Assert.Single(hours.Times)); // one row, although it is in two files
            Assert.Equal(new[] { 29.5f, 69.5f }, hours.Values[0]);
            Assert.Equal(new[] { 0f, 40f }, hours.Min![0]);
            Assert.Equal(new[] { 59f, 99f }, hours.Max![0]);
            Assert.Equal(before, File.ReadAllBytes(old));
            var files = Directory.GetFiles(_dir, "hour-*.sdh");
            Assert.Equal(2, files.Length);
            Assert.Equal(2, files.Select(f => new FileInfo(f).Length).Count(length => length < 200)); // the second start added nothing
        }
    }

    [Fact]
    public void Hour_GoesOnAfterTheClockWasAhead()
    {
        // Two hours with the date set three days ahead, then right again; a restart in between or not.
        for (var restart = 0; restart < 2; restart++)
        {
            var disk = Create();
            disk.SetSensors(["a"]);
            foreach (var (from, to) in new[] { (0L, 90L), (3 * 1440L, (3 * 1440L) + 130), (95L, 301L) })
            {
                if (restart == 1)
                {
                    disk.Dispose();
                    disk = Create();
                    disk.SetSensors(["a"]);
                }

                for (var m = from; m <= to; m++)
                {
                    disk.Append(T0 + (m * Minute), [m]);
                }
            }

            Assert.Equal(new[] { 59f, 119f, 179f, 239f, 299f }, disk.Read(HistoryTier.Hour, ["a"], T0, T0 + Day).Max!.Select(r => r[0]));
            Assert.Equal(new[] { 59f, 119f, 179f, 239f, 299f, 300f }, disk.ReadHours(["a"], T0, T0 + Day).Max!.Select(r => r[0]));
            disk.Dispose();
            Directory.Delete(_dir, recursive: true);
        }
    }

    [Fact]
    public void Retention_KeepsMinuteFilesUntilTheyAreInTheHourFiles()
    {
        // Three days of minutes not rolled up, then three weeks without the collector.
        using (var disk = Create())
        {
            disk.SetSensors(["a"]);
            for (var d = 0; d < 3; d++)
            {
                disk.Append(T0 + (d * Day), [d]);
                disk.Append(T0 + (d * Day) + Minute, [d]);
            }
        }

        DeleteHourFiles();
        using (var disk = Create())
        {
            disk.SetSensors(["a"]);
            var now = T0 + (21 * Day);
            for (var m = 0; m <= 120; m++)
            {
                disk.Append(now + (m * Minute), [9]);
            }

            var hours = disk.Read(HistoryTier.Hour, ["a"], 0, T0 + (4 * Day));
            Assert.Equal(new[] { 0f, 1f, 2f }, hours.Values.Select(r => r[0]));

            // And then they go, once the days after the pause confirm the date.
            for (var h = 3; h <= 50; h++)
            {
                disk.Append(now + (h * Hour), [9]);
            }

            Assert.All(disk.Files(HistoryTier.Minute), f => Assert.True(f.End > now));
        }
    }

    [Fact]
    public void Query_ChartJustPastTheRawFiles_StartsWhereItWasAsked()
    {
        using var disk = Create();
        var hub = HubWith(disk, "a");
        long now = 0;
        for (var m = 0; m <= 26 * 60; m++)
        {
            now = T0 + (m * Minute);
            hub.PublishValues(new ValuesMessage(1, m, now, [m], [m], [m]));
        }

        // Raw files are deleted by whole hours: of 24.5 hours, the first half hour is only there per minute.
        var from = now - (24 * Hour) - (30 * Minute);
        var chart = HistoryQuery.Answer(hub, new HistoryRequest(1, ["a"], 0, from, now, MaxPoints: 5000), now);
        Assert.InRange(chart.TimestampsUnixMs[0], from, from + Minute);
        Assert.DoesNotContain(null, chart.Values[0]);
    }

    [Fact]
    public void Query_ChartAfterTheSizeCapTookRawFiles_UsesMinutes()
    {
        using var disk = Create();
        var hub = HubWith(disk, "a");
        for (var m = 0; m <= 180; m++)
        {
            hub.PublishValues(new ValuesMessage(1, m, T0 + (m * Minute), [m], [m], [m]));
        }

        var now = T0 + (3 * Hour);
        foreach (var file in Directory.GetFiles(_dir, "raw-*.sdh").Order(StringComparer.Ordinal).Take(2))
        {
            File.Delete(file);
        }

        var chart = HistoryQuery.Answer(hub, new HistoryRequest(1, ["a"], 0, T0, now, MaxPoints: 5000), now);
        Assert.Equal(T0, chart.TimestampsUnixMs[0]);
    }

    [Fact]
    public void Year_SurvivesTheSizeCapAndRestarts_AndIsAnsweredWithRangeAndGaps()
    {
        // A year of 60 sensors, read every six hours, with ten days off in the middle. The cap is small enough that raw
        // and minute files go over it; the hour files have to stay.
        const int Rows = 365 * 4;
        string[] ids = [.. Enumerable.Range(0, 60).Select(i => $"sensor/{i}")];
        bool Off(int i) => i is >= 800 and < 840;
        var now = T0 + (Rows * 6L * Hour);
        var disk = Create(maxBytes: 11_000_000);
        var hub = HubWith(disk, ids);
        try
        {
            for (var i = 0; i <= Rows; i++)
            {
                if (i % 300 == 299)
                {
                    disk.Dispose();
                    disk = Create(maxBytes: 11_000_000);
                    hub = HubWith(disk, ids);
                }

                if (Off(i))
                {
                    continue;
                }

                // Two samples in one minute: 1 and a peak.
                var t = T0 + (i * 6L * Hour);
                float?[] low = [.. ids.Select(_ => (float?)1)], high = [.. ids.Select(_ => (float?)(i == 100 ? 95 : 3))];
                hub.PublishValues(new ValuesMessage(1, i * 2, t, low, low, low));
                hub.PublishValues(new ValuesMessage(1, (i * 2) + 1, t + 1000, high, high, high));
                if (i == 700)
                {
                    File.WriteAllBytes(Path.Combine(_dir, "raw-20270401-00-big00000.sdh"), new byte[11_000_000]);
                }
            }

            var hours = disk.Read(HistoryTier.Hour, [ids[0]], T0, now);
            Assert.Equal(Rows - 40, hours.Count);
            Assert.False(File.Exists(Path.Combine(_dir, "raw-20270401-00-big00000.sdh")));

            var year = HistoryQuery.Answer(hub, new HistoryRequest(1, [ids[0]], 0, T0, now, MaxPoints: 600), now);
            Assert.InRange(year.TimestampsUnixMs.Length, 400, 600);
            Assert.InRange(year.TimestampsUnixMs[0], T0, T0 + Day);
            Assert.InRange(year.TimestampsUnixMs[^1], now - Day, now);
            Assert.Equal(95f, year.Max![0].Max()); // the peak is not averaged away
            Assert.Equal(1f, year.Min![0].Min());
            var gap = Assert.Single(Enumerable.Range(0, year.Values[0].Length), i => year.Values[0][i] is null);
            Assert.InRange(year.TimestampsUnixMs[gap], T0 + (799 * 6L * Hour), T0 + (840 * 6L * Hour));

            // An export of the year goes on from hours to minutes to samples, forward and without holes or repeats.
            var times = new List<long>();
            long? from = T0;
            for (var pages = 0; from is not null && pages < 10; pages++)
            {
                var page = HistoryQuery.Answer(hub, new HistoryRequest(2, [ids[0]], 0, from, now), now);
                Assert.True(page.NextFromUnixMs is null || page.NextFromUnixMs > from);
                times.AddRange(page.TimestampsUnixMs);
                from = page.NextFromUnixMs;
            }

            Assert.Null(from);
            Assert.Equal(times.Order(), times);
            Assert.Equal(Rows + 1 - 40, times.Select(t => t / Hour).Distinct().Count());
        }
        finally
        {
            disk.Dispose();
        }
    }

    [Fact]
    public void Query_HoursThePcWasOff_BreakTheLine_AlsoWhenNothingIsCombined()
    {
        using var disk = Create();
        var hub = HubWith(disk, "a");
        for (var m = 0; m <= 600; m++)
        {
            if (m is < 60 or >= 480)
            {
                hub.PublishValues(new ValuesMessage(1, m, T0 + (m * Minute), [5], [5], [5]));
            }
        }

        var now = T0 + (10 * Hour);
        var chart = HistoryQuery.Answer(hub, new HistoryRequest(1, ["a"], 0, now - Day, now, MaxPoints: 600), now);
        var gap = Assert.Single(Enumerable.Range(0, chart.Values[0].Length), i => chart.Values[0][i] is null);
        Assert.Equal(T0 + Hour, chart.TimestampsUnixMs[gap]);
        Assert.Null(chart.Min![0][gap]);
        Assert.Null(chart.Max![0][gap]);
    }

    [Fact]
    public void Hash_IsStable() => Assert.Equal("36e65dea", DiskHistory.Hash(["a", "b"])); // the names of files on disk have it
}
