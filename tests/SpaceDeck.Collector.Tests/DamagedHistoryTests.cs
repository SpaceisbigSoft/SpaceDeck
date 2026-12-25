using System.Text;
using SpaceDeck.Collector.Storage;

namespace SpaceDeck.Collector.Tests;

/// <summary>
/// History files that a crash, a full disk, another program or a bad sector left in a state they shouldn't be in: what is
/// whole is still read, nothing is thrown at the collector, and recording goes on.
/// </summary>
public sealed class DamagedHistoryTests : IDisposable
{
    // 2026-10-22 10:00:00 UTC
    private const long T0 = 1_792_663_200_000;
    private const long Hour = 3_600_000;

    /// <summary>Magic, tier, count, then "a" and "b" with their lengths.</summary>
    private const int HeaderBytes = 4 + 4 + 4 + 2 + 2;

    private static readonly string[] Ids = ["a", "b"];

    private readonly string _dir = Directory.CreateTempSubdirectory("spacedeck-damaged-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private DiskHistory Open(params string[] ids)
    {
        var disk = new DiskHistory(new DiskHistoryOptions { Directory = _dir });
        disk.SetSensors(ids.Length == 0 ? Ids : ids);
        return disk;
    }

    /// <summary>Three samples at each of two hours; returns the first hour's file.</summary>
    private string TwoHours()
    {
        using (var disk = Open())
        {
            for (var hour = 0; hour < 2; hour++)
            {
                for (var i = 0; i < 3; i++)
                {
                    disk.Append(T0 + (hour * Hour) + (i * 1000), [(hour * 10) + i, 100]);
                }
            }
        }

        return Assert.Single(Directory.GetFiles(_dir, "raw-20261022-10-*.sdh"));
    }

    private static float[] Raw(DiskHistory disk) => [.. disk.Read(HistoryTier.Raw, ["a"], T0, T0 + (24 * Hour)).Values.Select(r => r[0])];

    private static void Change(string path, Action<byte[]> change)
    {
        var bytes = File.ReadAllBytes(path);
        change(bytes);
        File.WriteAllBytes(path, bytes);
    }

    [Fact]
    public void TheFilesNames_StayTheSameFromVersionToVersion()
    {
        // FNV-1a over the ids. With another hash the files of the version before would not be gone on with.
        Assert.Equal("36e65dea", DiskHistory.Hash(["a", "b"]));
        Assert.NotEqual(DiskHistory.Hash(["ab"]), DiskHistory.Hash(["a", "b"]));
        Assert.NotEqual(DiskHistory.Hash(["b", "a"]), DiskHistory.Hash(["a", "b"]));
    }

    [Fact]
    public void ARecordCutOffByACrash_IsDropped_AndTheFileGoesOn()
    {
        var file = TwoHours();
        using (var stream = File.OpenWrite(file))
        {
            Assert.Equal(HeaderBytes + (3 * 16), stream.Length);
            stream.SetLength(stream.Length - 5);
        }

        using var disk = Open();
        Assert.Equal([0f, 1f, 10f, 11f, 12f], Raw(disk));
        Assert.Equal(T0 + 1000, disk.FirstTime(HistoryTier.Raw, T0 + 500));

        disk.Append(T0 + 5000, [5, 100]);
        Assert.Null(disk.LastError);
        Assert.Equal([0f, 1f, 5f, 10f, 11f, 12f], Raw(disk));
        Assert.Single(Directory.GetFiles(_dir, "raw-20261022-10-*.sdh"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(10)] // inside the count
    [InlineData(HeaderBytes - 1)] // inside the last id
    public void AFileCutOffInItsHeader_IsStartedAgain(int length)
    {
        var file = TwoHours();
        using (var stream = File.OpenWrite(file))
        {
            stream.SetLength(length);
        }

        using var disk = Open();
        Assert.Equal([10f, 11f, 12f], Raw(disk));
        Assert.Equal(T0 + Hour, disk.FirstTime(HistoryTier.Raw, T0));

        disk.Append(T0 + 5000, [5, 100]);
        Assert.Null(disk.LastError);
        Assert.Equal([5f, 10f, 11f, 12f], Raw(disk));
        Assert.Equal(file, Assert.Single(Directory.GetFiles(_dir, "raw-20261022-10-*.sdh"))); // not one more file at every start
    }

    [Theory]
    [InlineData(0, 0x58)] // no history file
    [InlineData(11, 0xFF)] // a count below zero
    [InlineData(10, 0x7F)] // a count of millions
    [InlineData(12, 0x7F)] // an id longer than the file
    public void ADamagedHeader_LosesThatFile_NotTheOthers(int at, byte value)
    {
        var file = TwoHours();
        Change(file, bytes => bytes[at] = value);
        var damaged = File.ReadAllBytes(file);

        using var disk = Open();
        Assert.Equal([10f, 11f, 12f], Raw(disk));
        Assert.Equal(T0 + Hour, disk.FirstTime(HistoryTier.Raw, T0));

        disk.Append(T0 + 5000, [5, 100]);
        disk.Append(T0 + 6000, [6, 100]);
        Assert.Null(disk.LastError);
        Assert.Equal([5f, 6f, 10f, 11f, 12f], Raw(disk));
        Assert.Equal(damaged, File.ReadAllBytes(file)); // beside it: perhaps it can still be rescued
    }

    /// <summary>Whatever is in the files, recording goes on. The same damage in every run: a failure names its round.</summary>
    [Fact]
    public void BytesChangedAnywhere_NeverStopTheHistory()
    {
        var clean = new Dictionary<string, byte[]>();
        using (var disk = Open())
        {
            for (var i = 0; i < 4 * 60; i += 5)
            {
                disk.Append(T0 + (i * 60_000L), [i, 100]);
            }
        }

        foreach (var file in Directory.GetFiles(_dir))
        {
            clean[file] = File.ReadAllBytes(file);
        }

        Assert.Equal(3, clean.Keys.Select(f => Path.GetFileName(f).Split('-')[0]).Distinct().Count()); // samples, minutes and hours
        var random = new Random(20261224);
        for (var round = 0; round < 60; round++)
        {
            foreach (var file in Directory.GetFiles(_dir))
            {
                File.Delete(file);
            }

            foreach (var (file, bytes) in clean)
            {
                var copy = (byte[])bytes.Clone();
                for (var i = 0; i < 3; i++)
                {
                    copy[random.Next(round % 2 == 0 ? HeaderBytes : copy.Length)] = (byte)random.Next(256);
                }

                File.WriteAllBytes(file, copy);
            }

            var problem = Record.Exception(() =>
            {
                using var disk = Open();
                foreach (var tier in Enum.GetValues<HistoryTier>())
                {
                    _ = disk.FirstTime(tier, T0);
                    _ = disk.Read(tier, Ids, T0, T0 + (24 * Hour));
                }

                _ = disk.ReadHours(Ids, T0, T0 + (24 * Hour));
                for (var i = 0; i < 3; i++)
                {
                    disk.Append(T0 + (4 * Hour) + (i * 60_000), [7, 100]); // also builds the hours from the minutes
                }

                Assert.Null(disk.LastError);
                Assert.Equal(3, disk.Read(HistoryTier.Raw, ["a"], T0 + (4 * Hour), T0 + (5 * Hour)).Values.Count(r => r[0] == 7));
            });
            Assert.True(problem is null, $"Round {round}: {problem}");
        }
    }

    [Fact]
    public void AFileAnotherProgramHolds_IsLeftOut_UntilItIsFree()
    {
        var file = TwoHours();
        using var disk = Open();
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None)) // a backup or a virus scanner
        {
            Assert.Equal([10f, 11f, 12f], Raw(disk));
            Assert.Equal(T0 + Hour, disk.FirstTime(HistoryTier.Raw, T0));
            disk.Append(T0 + 5000, [5, 100]);
            Assert.NotNull(disk.LastError); // that sample is lost, and the collector says why
        }

        disk.Append(T0 + 6000, [6, 100]);
        Assert.Null(disk.LastError);
        Assert.Equal([0f, 1f, 2f, 6f, 10f, 11f, 12f], Raw(disk));
    }

    [Fact]
    public void WhenAFileCantBeMade_ReadingsGoOn_AndRecordingWhenItCanAgain()
    {
        // A folder in the file's place is refused like a write-protected or full disk is.
        var inTheWay = Directory.CreateDirectory(Path.Combine(_dir, $"raw-20261022-10-{DiskHistory.Hash(Ids)}.sdh"));
        using var disk = Open();
        for (var i = 0; i < 5; i++)
        {
            disk.Append(T0 + (i * 1000), [i, 100]);
            Assert.NotNull(disk.LastError);
        }

        Assert.Empty(Raw(disk));
        inTheWay.Delete();

        disk.Append(T0 + 5000, [5, 100]);
        Assert.Null(disk.LastError);
        Assert.Equal([5f], Raw(disk));
    }

    /// <summary>
    /// The disk is full in the middle of a file. A real full disk can't be made in a test: part of the file locked by
    /// another handle makes Windows refuse the same write, with an error of the same kind.
    /// </summary>
    [Fact]
    public void WhenAWriteFails_WhatWasWrittenStays_AndRecordingGoesOnAfterwards()
    {
        if (!OperatingSystem.IsWindows())
        {
            return; // elsewhere such a lock only counts against other programs
        }

        // Records larger than a file's buffer, so that every one is written at once.
        string[] ids = [.. Enumerable.Range(0, 2000).Select(i => $"s{i}")];
        float?[] Row(float value) => [.. Enumerable.Repeat((float?)value, ids.Length)];
        float[] First(DiskHistory from) => [.. from.Read(HistoryTier.Raw, ["s0"], T0, T0 + Hour).Values.Select(r => r[0])];

        using var disk = Open(ids);
        disk.Append(T0, Row(0));
        disk.Append(T0 + 1000, Row(1));
        Assert.Null(disk.LastError);
        Assert.Equal([0f, 1f], First(disk));

        var file = Assert.Single(Directory.GetFiles(_dir, "raw-*.sdh"));
        using (var full = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            full.Lock(full.Length + 100, 1 << 30);
            disk.Append(T0 + 2000, Row(2));
            Assert.NotNull(disk.LastError);
            full.Unlock(full.Length + 100, 1 << 30);
        }

        // Only now: Windows refuses every read whose buffer reaches into a locked part too, even past the file's end. A full disk doesn't.
        Assert.Equal([0f, 1f], First(disk));

        disk.Append(T0 + 3000, Row(3));
        Assert.Null(disk.LastError);
        Assert.Equal([0f, 1f, 3f], First(disk));
        Assert.Equal(file, Assert.Single(Directory.GetFiles(_dir, "raw-*.sdh")));
    }

    [Fact]
    public async Task ReadingWhileItIsWritten_ShowsWholeSamplesOnly_InOrder()
    {
        const int Samples = 3000;
        using var disk = Open();
        disk.Append(T0, [0, 0]);
        var writing = Task.Run(() =>
        {
            for (var i = 1; i < Samples; i++)
            {
                disk.Append(T0 + (i * 1000L), [i, -i]);
            }
        });

        var seen = 0;
        bool last;
        do
        {
            last = writing.IsCompleted; // one more look after the end
            var table = disk.Read(HistoryTier.Raw, Ids, T0, T0 + (24 * Hour));
            Assert.True(table.Count >= seen, $"{table.Count} samples after {seen}");
            seen = table.Count;
            for (var i = 0; i < table.Count; i++)
            {
                if (table.Times[i] != T0 + (i * 1000L) || table.Values[i][0] != i || table.Values[i][1] != -i)
                {
                    Assert.Fail($"Sample {i} of {table.Count}: {table.Times[i] - T0} ms, {string.Join(", ", table.Values[i])}");
                }
            }
        }
        while (!last);

        await writing;
        Assert.Equal(Samples, seen);
        Assert.Null(disk.LastError);
    }

    [Fact]
    public void AStrangersFile_IsNeitherReadNorHarmful()
    {
        TwoHours();
        File.WriteAllText(Path.Combine(_dir, "raw-notes.sdh"), "mine");
        File.WriteAllText(Path.Combine(_dir, "raw-20261399-77-abc.sdh"), "mine");
        File.WriteAllText(Path.Combine(_dir, "raw-20261022-10-copy.sdh"), "a text, not a history file, and longer than a header");
        File.WriteAllBytes(Path.Combine(_dir, "min-20261022-empty.sdh"), []);

        using var disk = Open();
        Assert.Equal([0f, 1f, 2f, 10f, 11f, 12f], Raw(disk));
        Assert.Equal("mine", File.ReadAllText(Path.Combine(_dir, "raw-notes.sdh"), Encoding.UTF8));
    }
}
