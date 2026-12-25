using SpaceDeck.Collector.Stability;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Stability;

namespace SpaceDeck.Collector.Tests;

public sealed class CrashRingRecorderTests : IDisposable
{
    // 2026-12-04 21:10:00 UTC
    private const long T0 = 1_796_418_600_000;

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "spacedeck-ring-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    internal static SensorCatalog Catalog(int version, params (string Id, SensorKind Kind)[] sensors) => new(
        version,
        [new HardwareInfo("lhm:/cpu/0", "AMD Ryzen 9 7950X", HardwareKind.Cpu, null, "lhm")],
        [.. sensors.Select(s => new SensorInfo(s.Id, "lhm:/cpu/0", s.Id.ToUpperInvariant(), s.Kind, "", "lhm", null))]);

    private static CrashRingData ReadFile(string path)
    {
        // The recorder may still have it open for writing, which Windows only allows when it is shared.
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return CrashRing.Read(stream);
    }

    [Fact]
    public void KeepsRecordedKindsOnly_AtMostOneSampleASecond()
    {
        using (var recorder = new CrashRingRecorder(_dir, startTimer: false))
        {
            recorder.SetSensors(Catalog(1, ("temp", SensorKind.Temperature), ("net", SensorKind.Throughput), ("power", SensorKind.Power)));
            recorder.Append(T0, [50f, 1e6f, 100f]);
            recorder.Append(T0 + 500, [99f, 1e6f, 999f]); // too soon after the last one
            recorder.Append(T0 + 1000, [51f, 1e6f, null]);
            recorder.Append(T0 + 2000, [52f, 1e6f]); // doesn't match the catalog: ignored
            recorder.Flush();
            Assert.Null(recorder.LastError);
        }

        var data = ReadFile(Path.Combine(_dir, "current.sdr"));
        Assert.Equal(new[] { "temp", "power" }, data.Sensors.Select(s => s.Id));
        Assert.Equal("AMD Ryzen 9 7950X", data.Sensors[0].Hardware);
        Assert.Equal(new[] { T0, T0 + 1000 }, data.Rows.Select(r => r.TimeUnixMs));
        Assert.Equal(51f, data.Rows[1].Values[0]);
        Assert.True(float.IsNaN(data.Rows[1].Values[1]));
    }

    [Fact]
    public void ACatalogChange_KeepsTheEarlierMinutes_AndTheNextStartMovesBothAside()
    {
        using (var recorder = new CrashRingRecorder(_dir, startTimer: false))
        {
            Assert.Empty(recorder.LastRunFiles);
            recorder.SetSensors(Catalog(1, ("temp", SensorKind.Temperature)));
            recorder.Append(T0, [50f]);
            recorder.Flush();
            recorder.SetSensors(Catalog(2, ("temp", SensorKind.Temperature), ("fan", SensorKind.Fan)));
            recorder.Append(T0 + 1000, [51f, 1200f]);
        } // Dispose writes what was queued

        using var next = new CrashRingRecorder(_dir, startTimer: false);

        Assert.Equal(new[] { "last-run-previous.sdr", "last-run.sdr" }, next.LastRunFiles.Select(p => Path.GetFileName(p) ?? ""));
        Assert.False(File.Exists(Path.Combine(_dir, "current.sdr")));
        Assert.Equal(new[] { T0 }, ReadFile(next.LastRunFiles[0]).Rows.Select(r => r.TimeUnixMs));
        Assert.Equal(new[] { T0 + 1000 }, ReadFile(next.LastRunFiles[1]).Rows.Select(r => r.TimeUnixMs));
    }

    private static void Fill(CrashRingRecorder recorder, long from, int samples, params float?[] values)
    {
        for (var i = 0; i < samples; i++)
        {
            recorder.Append(from + (i * 1000L), values);
        }

        recorder.Flush();
    }

    [Fact]
    public void TwoQuickCatalogChanges_DontPushOutTheMinutesBefore()
    {
        using var recorder = new CrashRingRecorder(_dir, startTimer: false);
        recorder.SetSensors(Catalog(1, ("temp", SensorKind.Temperature)));
        Fill(recorder, T0, 100, 50f);
        recorder.SetSensors(Catalog(2, ("temp", SensorKind.Temperature), ("fan", SensorKind.Fan)));
        Fill(recorder, T0 + 100_000, 3, 50f, 900f);
        recorder.SetSensors(Catalog(3, ("temp", SensorKind.Temperature)));
        Fill(recorder, T0 + 103_000, 3, 50f);

        Assert.Equal(100, ReadFile(Path.Combine(_dir, "previous.sdr")).Rows.Count);
        Assert.Equal(3, ReadFile(Path.Combine(_dir, "current.sdr")).Rows.Count);
    }

    [Fact]
    public void ACatalogWithTheSameRecordedSensors_GoesOnInTheSameFile()
    {
        using var recorder = new CrashRingRecorder(_dir, startTimer: false);
        recorder.SetSensors(Catalog(1, ("temp", SensorKind.Temperature)));
        Fill(recorder, T0, 40, 50f);
        recorder.SetSensors(Catalog(2, ("temp", SensorKind.Temperature)));
        Fill(recorder, T0 + 40_000, 40, 50f);

        Assert.False(File.Exists(Path.Combine(_dir, "previous.sdr")));
        Assert.Equal(80, ReadFile(Path.Combine(_dir, "current.sdr")).Rows.Count);
    }

    [Fact]
    public void AfterAWriteError_TheMinutesBeforeAreKept()
    {
        using var recorder = new CrashRingRecorder(_dir, startTimer: false);
        recorder.SetSensors(Catalog(1, ("temp", SensorKind.Temperature)));
        Fill(recorder, T0, 600, 50f);
        recorder.FailNextWrite = true;
        Fill(recorder, T0 + 600_000, 1, 50f);
        Assert.NotNull(recorder.LastError);

        Fill(recorder, T0 + 601_000, 1, 50f);

        Assert.Null(recorder.LastError);
        Assert.Equal(600, ReadFile(Path.Combine(_dir, "previous.sdr")).Rows.Count);
        Assert.Equal(2, ReadFile(Path.Combine(_dir, "current.sdr")).Rows.Count); // the one that failed too
    }

    [Fact]
    public void AFileThatCantBeMovedAside_StaysUntilItCan()
    {
        var blocked = Path.Combine(_dir, "previous.sdr");
        using var recorder = new CrashRingRecorder(_dir, startTimer: false);
        recorder.SetSensors(Catalog(1, ("temp", SensorKind.Temperature)));
        Fill(recorder, T0, 100, 50f);
        Directory.CreateDirectory(blocked); // nothing can be moved there
        recorder.SetSensors(Catalog(2, ("temp", SensorKind.Temperature), ("fan", SensorKind.Fan)));
        Fill(recorder, T0 + 100_000, 1, 50f, 900f);
        Fill(recorder, T0 + 101_000, 1, 50f, 900f);
        Assert.NotNull(recorder.LastError);
        Assert.Equal(100, ReadFile(Path.Combine(_dir, "current.sdr")).Rows.Count);

        Directory.Delete(blocked);
        Fill(recorder, T0 + 102_000, 1, 50f, 900f);

        Assert.Null(recorder.LastError);
        Assert.Equal(100, ReadFile(blocked).Rows.Count);
        Assert.Equal(3, ReadFile(Path.Combine(_dir, "current.sdr")).Rows.Count);
    }

    [Fact]
    public void AFileThatCanNeverBeMovedAside_DoesntStopTheRecording()
    {
        using var recorder = new CrashRingRecorder(_dir, startTimer: false);
        recorder.SetSensors(Catalog(1, ("temp", SensorKind.Temperature)));
        Fill(recorder, T0, 100, 50f);
        Directory.CreateDirectory(Path.Combine(_dir, "previous.sdr"));
        recorder.SetSensors(Catalog(2, ("temp", SensorKind.Temperature), ("fan", SensorKind.Fan)));
        for (var i = 0; i <= CrashRingRecorder.MaxMoveTries; i++)
        {
            Fill(recorder, T0 + 100_000 + (i * 1000L), 1, 50f, 900f);
        }

        Assert.Null(recorder.LastError);
        Assert.Equal(CrashRingRecorder.MaxMoveTries + 1, ReadFile(Path.Combine(_dir, "current.sdr")).Rows.Count);
    }

    [Fact]
    public void TheTwoRunsBeforeTheLast_AreKeptToo()
    {
        for (var run = 0; run < 4; run++)
        {
            using var recorder = new CrashRingRecorder(_dir, startTimer: false);
            recorder.SetSensors(Catalog(1, ("temp", SensorKind.Temperature)));
            recorder.Append(T0 + (run * 60_000), [50f]);
        }

        using var now = new CrashRingRecorder(_dir, startTimer: false);

        long[] times = [.. new[] { now.LastRunFiles }.Concat(now.OlderRunFiles).Select(files => Assert.Single(ReadFile(Assert.Single(files)).Rows).TimeUnixMs)];
        Assert.Equal([T0 + 180_000, T0 + 120_000, T0 + 60_000], times);
    }

    [Fact]
    public void WrapsAround_KeepingTheNewestSlots()
    {
        using (var recorder = new CrashRingRecorder(_dir, startTimer: false))
        {
            recorder.SetSensors(Catalog(1, ("temp", SensorKind.Temperature)));
            for (var i = 0; i < CrashRingRecorder.Slots + 5; i++)
            {
                recorder.Append(T0 + (i * 1000L), [i]);
                if (i % 100 == 0)
                {
                    recorder.Flush();
                }
            }

            recorder.Flush();
        }

        var data = ReadFile(Path.Combine(_dir, "current.sdr"));
        Assert.Equal(CrashRingRecorder.Slots, data.Rows.Count);
        Assert.Equal(T0 + 5000, data.Rows[0].TimeUnixMs);
        Assert.Equal(CrashRingRecorder.Slots + 4f, data.Rows[^1].Values[0]);
    }

    [Fact]
    public void AStartWithoutARun_LeavesNoStaleLastRun()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, "last-run.sdr"), "old");

        using var recorder = new CrashRingRecorder(_dir, startTimer: false);

        Assert.Empty(recorder.LastRunFiles);
        Assert.False(File.Exists(Path.Combine(_dir, "last-run.sdr")));
    }
}
