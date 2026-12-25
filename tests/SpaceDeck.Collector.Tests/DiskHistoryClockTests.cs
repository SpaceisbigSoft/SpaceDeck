using SpaceDeck.Collector.Polling;
using SpaceDeck.Collector.Storage;
using SpaceDeck.Core.History;
using SpaceDeck.Core.Protocol;

namespace SpaceDeck.Collector.Tests;

/// <summary>What must never cost stored history: a wrong clock, a pause before an update, damaged or locked files, a full disk.</summary>
public sealed class DiskHistoryClockTests : IDisposable
{
    // 2026-10-22 10:00:00 UTC
    private const long T0 = 1_792_663_200_000;
    private const long Minute = 60_000;
    private const long Hour = 60 * Minute;
    private const long Day = 24 * Hour;

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "spacedeck-hist-" + Guid.NewGuid().ToString("N"));

    /// <summary>The running time, which a wrong date doesn't move.</summary>
    private long _running;

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    private DiskHistory Open()
    {
        var disk = new DiskHistory(new DiskHistoryOptions { Directory = _dir, RunningMs = _ => _running });
        disk.SetSensors(["a"]);
        return disk;
    }

    private void Append(DiskHistory disk, long at, long passed)
    {
        _running += passed;
        disk.Append(at, [1]);
    }

    /// <summary>Hours of a hundred days; the last ones also by the minute and by the sample.</summary>
    private void Fill()
    {
        using var disk = Open();
        for (var t = T0 - (100 * Day); t <= T0; t += Hour)
        {
            Append(disk, t, Hour - Minute);
            Append(disk, t + Minute, Minute); // the repair, which old minutes wait for, needs a minute without a new hour
        }
    }

    private string[] Names() => [.. Directory.GetFiles(_dir).Select(f => Path.GetFileName(f)!).Order(StringComparer.Ordinal)];

    [Theory]
    [InlineData(3, false)]
    [InlineData(200, false)]
    [InlineData(730, false)]
    [InlineData(3, true)]
    [InlineData(200, true)]
    [InlineData(730, true)]
    public void ASampleFarAhead_DeletesNothing_AlsoAsTheFirstOneAfterAStart(int days, bool afterStart)
    {
        Fill();
        var before = Names();
        Assert.True(before.Length > 30);

        var disk = Open();
        if (!afterStart)
        {
            Append(disk, T0 + (2 * Minute), Minute);
        }

        // Some hours of it, over the turn of an hour, then right again.
        for (var h = 0; h < 5; h++)
        {
            Append(disk, T0 + (days * Day) + (h * Hour), Hour);
        }

        Append(disk, T0 + (6 * Hour), Hour);
        disk.Dispose();
        Assert.All(before.Where(n => !n.StartsWith("raw-", StringComparison.Ordinal) || Newer(n, T0 - Day + (6 * Hour))), n => Assert.Contains(n, Names()));

        // The files from then don't make the next start's cleanup wrong either.
        disk = Open();
        for (var h = 7; h < 12; h++)
        {
            Append(disk, T0 + (h * Hour), Hour);
        }

        disk.Dispose();
        var kept = Names();
        Assert.All(before.Where(n => n.StartsWith("hour-", StringComparison.Ordinal)), n => Assert.Contains(n, kept));
        Assert.Contains($"min-{DateTimeOffset.FromUnixTimeMilliseconds(T0 - (6 * Day)):yyyyMMdd}-{DiskHistory.Hash(["a"])}.sdh", kept);
    }

    private static bool Newer(string rawName, long than) =>
        DateTimeOffset.ParseExact(rawName[4..15] + "+0", "yyyyMMdd-HHz", System.Globalization.CultureInfo.InvariantCulture).ToUnixTimeMilliseconds() >= than;

    [Fact]
    public void RetentionClock_CountsAtOnceOnlyWhenItRanEvenlyAndGoesOnFromTheStoredDays()
    {
        const long Today = T0 / Day;
        var clock = new RetentionClock();
        Assert.Null(clock.CertainTime([Today]));

        // A start: the day before last that has readings.
        clock.Sample(T0, 0);
        Assert.Equal((Today - 1) * Day, clock.CertainTime([Today - 1, Today - 2, Today - 3]));
        clock.Sample(T0 + Hour, Hour);
        Assert.Equal(T0 + Hour, clock.CertainTime([Today - 1, Today - 2, Today - 3]));

        // Days still to come say nothing; a pause of more than a day needs days after it.
        Assert.Equal(T0 + Hour, clock.CertainTime([Today + 400, Today + 401, Today - 1, Today - 2]));
        Assert.Equal((Today - 5) * Day, clock.CertainTime([Today - 5, Today - 6]));
        Assert.Null(clock.CertainTime([Today - 30, Today - 31]));

        // Half a day ahead has to hold for half a day; back again for an hour.
        clock.Sample(T0 + (13 * Hour), Hour + Minute);
        clock.Sample(T0 + (15 * Hour), (3 * Hour) + Minute);
        Assert.NotEqual(T0 + (15 * Hour), clock.CertainTime([Today - 1, Today - 2]));
        clock.Sample(T0 + (3 * Hour), (3 * Hour) + Minute);
        clock.Sample(T0 + (4 * Hour), (4 * Hour) + Minute);
        Assert.Equal(T0 + (4 * Hour), clock.CertainTime([Today - 1, Today - 2]));
    }

    [Fact]
    public void ASmallJumpAfterALargeOne_DoesNotMakeTheDateSure()
    {
        const long Today = T0 / Day;
        var clock = new RetentionClock();
        clock.Sample(T0, 0);
        clock.Sample(T0 + (2 * Hour), 2 * Hour);
        clock.Sample(T0 + (28 * Hour), 2 * Hour); // 26 hours ahead
        clock.Sample(T0 + (28 * Hour) + (6 * Minute), 2 * Hour);
        clock.Sample(T0 + (34 * Hour), 8 * Hour);
        Assert.Equal(Today * Day, clock.CertainTime([Today, Today - 1, Today - 2]));

        // Right again: an hour is enough.
        clock.Sample(T0 + (8 * Hour), 8 * Hour);
        clock.Sample(T0 + (9 * Hour), 9 * Hour);
        Assert.Equal(T0 + (9 * Hour), clock.CertainTime([Today + 1, Today, Today - 1, Today - 2]));
    }

    [Fact]
    public void ASensorThatWasThereForAPartOfTheHour_HasItsOwnMinutes()
    {
        using var disk = Open();
        var hub = new SensorHub(10, 1000, disk);
        hub.PublishCatalog(new Core.Model.SensorCatalog(1, [], [.. new[] { "a", "b" }.Select(id => new Core.Model.SensorInfo(id, "h", id, Core.Model.SensorKind.Load, "%", "fake", null))]));
        for (var m = 0; m <= 120; m++)
        {
            float?[] row = [1, m < 5 || m >= 90 ? 2 : null];
            hub.PublishValues(new ValuesMessage(1, m, T0 + (m * Minute), row, row, row));
        }

        var now = T0 + (2 * Hour);
        var hours = HistoryQuery.Answer(hub, new HistoryRequest(1, ["b", "a"], 0, T0 - 1, now - 1, MaxPoints: 2), now);
        Assert.Equal([5, 30], hours.RowMinutes![0]);
        Assert.Equal([60, 60], hours.RowMinutes[1]);
    }

    [Fact]
    public void TheClockSetBack_DeletesNothing()
    {
        Fill();
        var before = Names();
        using var disk = Open();
        for (var h = 0; h < 5; h++)
        {
            Append(disk, T0 - (2000 * Day) + (h * Hour), Hour);
        }

        Assert.All(before, n => Assert.Contains(n, Names()));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(10)]
    public void HoursSavedWithoutASensor_AreRepaired_AlsoWhenThePcWasOffBeforeTheUpdate(int daysOff)
    {
        // Seven days with a memory stick; the hour files as 0.2.3 left them, without it.
        void Days(DiskHistory disk, float?[] values)
        {
            for (var t = T0; t < T0 + (7 * Day); t += 30 * Minute)
            {
                _running += 30 * Minute;
                disk.Append(t, values);
            }
        }

        var other = _dir + "-other";
        try
        {
            using (var old = new DiskHistory(new DiskHistoryOptions { Directory = other, RunningMs = _ => _running }))
            {
                old.SetSensors(["a"]);
                Days(old, [1]);
            }

            using (var disk = Open())
            {
                disk.SetSensors(["a", "dimm"]);
                Days(disk, [1, 40]);
            }

            foreach (var file in Directory.GetFiles(_dir, "hour-*.sdh"))
            {
                File.Delete(file);
            }

            foreach (var file in Directory.GetFiles(other, "hour-*.sdh"))
            {
                File.Copy(file, Path.Combine(_dir, Path.GetFileName(file)));
            }
        }
        finally
        {
            Directory.Delete(other, recursive: true);
        }

        var first = new DiskHistory(new DiskHistoryOptions { Directory = _dir, RunningMs = t => t });
        first.SetSensors(["a"]);
        for (var t = T0 + ((7 + daysOff) * Day); t < T0 + ((10 + daysOff) * Day); t += Minute)
        {
            first.Append(t, [1]);
        }

        var hours = first.Read(HistoryTier.Hour, ["dimm"], T0, T0 + (7 * Day) - 1);
        Assert.Equal(7 * 24, hours.Values.Count(v => v[0] == 40));
        Assert.DoesNotContain(first.Files(HistoryTier.Minute), f => f.End < T0 + ((2 + daysOff) * Day)); // and then they expire
        first.Dispose();
    }

    [Fact]
    public void ALockedMinuteFile_IsReadAgain_InsteadOfLeavingAHole()
    {
        using (var before = Open())
        {
            for (var m = 0; m < 30; m++)
            {
                Append(before, T0 + (m * Minute), Minute);
            }
        }

        using var disk = Open();
        disk.SetSensors(["b"]); // writes a file of its own
        Append(disk, T0 + (40 * Minute), Minute);
        var file = Assert.Single(Directory.GetFiles(_dir, $"min-*-{DiskHistory.Hash(["a"])}.sdh"));
        using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Append(disk, T0 + Hour, Minute);
            Assert.Equal(0, disk.Read(HistoryTier.Hour, ["a"], T0, T0 + Hour).Count);
        }

        Append(disk, T0 + Hour + Minute, Minute);
        Assert.Equal(1, Assert.Single(disk.Read(HistoryTier.Hour, ["a"], T0, T0 + Hour - 1).Values)[0]);
    }

    [Theory]
    [InlineData(2)] // in the header
    [InlineData(20)]
    [InlineData(int.MaxValue)] // the last record without its last byte
    public void ACutFile_KeepsWhatIsWhole_AndTheRestGoesOn(int length)
    {
        using (var disk = Open())
        {
            for (var s = 0; s < 5; s++)
            {
                Append(disk, T0 + (s * 1000), 1000);
            }
        }

        var file = Assert.Single(Directory.GetFiles(_dir, "raw-*.sdh"));
        using (var stream = File.OpenWrite(file))
        {
            stream.SetLength(Math.Min(length, stream.Length - 1));
        }

        using var again = Open();
        Append(again, T0 + 6000, 1000);
        var times = again.Read(HistoryTier.Raw, ["a"], T0, T0 + Hour).Times;
        Assert.Equal(T0 + 6000, times[^1]);
        Assert.Equal(length == int.MaxValue ? 5 : 1, times.Count);
        Assert.Null(again.LastError);
        Assert.Single(Directory.GetFiles(_dir, "raw-*.sdh")); // started again, not one more file beside it
    }

    [Fact]
    public void DamagedFiles_AreSkipped_AndLeftAlone()
    {
        using (var disk = Open())
        {
            Append(disk, T0, 1000);
            Append(disk, T0 + Hour, Hour);
        }

        foreach (var file in Directory.GetFiles(_dir, "raw-*.sdh"))
        {
            if (file.Contains("-10-", StringComparison.Ordinal))
            {
                File.WriteAllBytes(file, [.. Enumerable.Repeat((byte)0xFF, 200)]);
            }
        }

        using var again = Open();
        Append(again, T0 + 2000, 1000);
        Assert.Equal([T0 + 2000, T0 + Hour], again.Read(HistoryTier.Raw, ["a"], T0, T0 + Day).Times);
        Assert.Equal(T0 + 2000, again.FirstTime(HistoryTier.Raw, T0));
        again.Dispose(); // Windows lets nobody else open a file for reading alone while it is written
        Assert.Contains(Directory.GetFiles(_dir, "raw-*.sdh"), f => File.ReadAllBytes(f).AsSpan().IndexOfAnyExcept((byte)0xFF) < 0);
    }

    [Fact]
    public void AFolderThatIsGone_IsSaid_AndWritingGoesOnWhenItIsBack()
    {
        using var disk = Open();
        Directory.Delete(_dir, recursive: true);
        Append(disk, T0, 1000);
        Assert.NotNull(disk.LastError);
        Directory.CreateDirectory(_dir);
        Append(disk, T0 + 1000, 1000);
        Assert.Null(disk.LastError);
        Assert.Equal([T0 + 1000], disk.Read(HistoryTier.Raw, ["a"], T0, T0 + Hour).Times);
    }

    [Fact]
    public async Task ReadingWhileWriting_NeverGivesHalfARecord()
    {
        using var disk = Open();
        using var done = new CancellationTokenSource();
        var reader = Task.Run(() =>
        {
            var most = 0;
            while (!done.IsCancellationRequested)
            {
                var table = disk.Read(HistoryTier.Raw, ["a"], T0, T0 + Day);
                Assert.All(table.Values, v => Assert.Equal(1, v[0]));
                Assert.True(table.Count >= most);
                most = table.Count;
            }
        });
        for (var s = 0; s < 3000; s++)
        {
            Append(disk, T0 + (s * 1000), 1000);
        }

        await done.CancelAsync();
        await reader;
        Assert.Equal(3000, disk.Read(HistoryTier.Raw, ["a"], T0, T0 + Day).Count);
    }

    [Fact]
    public void AfterTheClockWasSetBack_TheFirstTimeIsStillFound()
    {
        using var disk = Open();
        foreach (var m in new[] { 0, 5, 40, 45, 6, 7, 8, 9, 10, 11 })
        {
            Append(disk, T0 + (m * Minute), Minute);
        }

        Assert.Equal(T0 + (6 * Minute), disk.FirstTime(HistoryTier.Raw, T0 + (6 * Minute)));
    }

    [Fact]
    public void AnAnswerSaysWhatItsRowsAre_AndHowMuchOfAnHourThereWas()
    {
        using var disk = Open();
        var hub = new SensorHub(10, 1000, disk);
        hub.PublishCatalog(new Core.Model.SensorCatalog(1, [], [new Core.Model.SensorInfo("a", "h", "A", Core.Model.SensorKind.Load, "%", "fake", null)]));
        for (var m = 45; m < 240; m++)
        {
            hub.PublishValues(new ValuesMessage(1, m, T0 + (m * Minute), [m], [m], [m]));
        }

        var now = T0 + (4 * Hour);
        var hours = HistoryQuery.Answer(hub, new HistoryRequest(1, ["a"], 0, T0 - 1, now - 1, MaxPoints: 4), now);
        Assert.Equal(["a"], hours.SensorIds);
        Assert.Single(hours.Values);
        Assert.Equal([15, 60, 60, 59], hours.RowMinutes![0]); // the last one from the minutes so far
        Assert.Equal(Hour, hours.RowMs);

        var samples = HistoryQuery.Answer(hub, new HistoryRequest(1, ["a"], 0, T0, now, MaxPoints: 5000), now);
        Assert.Equal((0L, null), (samples.RowMs, samples.RowMinutes));
        Assert.Null(HistoryQuery.Answer(hub, new HistoryRequest(1, ["a"], 0, T0, now, MaxPoints: 20), now).RowMs); // combined
        Assert.Equal(0, HistoryQuery.Answer(hub, new HistoryRequest(1, ["a"], 0, T0, now), now).RowMs);
    }
}
