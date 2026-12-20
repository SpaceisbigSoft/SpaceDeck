using SpaceDeck.Collector.Stability;
using SpaceDeck.Core.Stability;

namespace SpaceDeck.Collector.Tests;

public sealed class RestartHistoryTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("spacedeck-restarts-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void CleanStops_AreNotCounted()
    {
        for (var i = 0; i < 6; i++)
        {
            Assert.Empty(RestartHistory.Start(_dir, 1000 + i));
            RestartHistory.Stopped(_dir);
        }
    }

    [Fact]
    public void RunsThatEndWithoutStopping_MakeALoop_AfterTheLimit()
    {
        var now = 1_800_000_000_000L;
        long[] ends = [];
        for (var i = 0; i <= RestartLoop.Limit; i++)
        {
            ends = RestartHistory.Start(_dir, now + i * 15_000); // no Stopped: each run crashed
        }

        Assert.Equal(RestartLoop.Limit, ends.Length);
        Assert.True(RestartLoop.IsLooping(ends));

        RestartHistory.Stopped(_dir);
        var later = RestartHistory.Start(_dir, now + (long)RestartLoop.Window.TotalMilliseconds + 60_000);
        Assert.False(RestartLoop.IsLooping(later));
    }

    [Fact]
    public void AStartAfterACleanStop_IsNeverALoop_WhateverTheFileHolds()
    {
        var now = 1_800_000_000_000L;
        for (var i = 0; i <= RestartLoop.Limit; i++)
        {
            RestartHistory.Start(_dir, now + i * 15_000); // each run crashed
        }

        RestartHistory.Stopped(_dir); // then one stopped cleanly
        Assert.Empty(RestartHistory.Start(_dir, now + 90_000));
        Assert.Equal(RestartLoop.Limit, File.ReadAllLines(Path.Combine(_dir, RestartHistory.EndsFile)).Length); // still known

        // Crashing again right after it: a loop again.
        Assert.True(RestartLoop.IsLooping(RestartHistory.Start(_dir, now + 100_000)));
    }

    [Fact]
    public void EndsBeforeThePcStarted_DontCount()
    {
        // Restarting the PC ends a loop, even when the run before the restart was ended with the PC.
        var now = 1_800_000_000_000L;
        for (var i = 0; i <= RestartLoop.Limit; i++)
        {
            RestartHistory.Start(_dir, now + i * 15_000);
        }

        var boot = now + 120_000;
        var afterBoot = RestartHistory.Start(_dir, boot + 30_000, bootUnixMs: boot);
        Assert.Equal([boot + 30_000], afterBoot);
        Assert.False(RestartLoop.IsLooping(afterBoot));
    }

    [Fact]
    public void ADamagedFile_IsNoReasonNotToStart()
    {
        File.WriteAllText(Path.Combine(_dir, RestartHistory.EndsFile), "\0\0garbage\n12x\n");
        Assert.Empty(RestartHistory.Start(_dir, 1000));
        Assert.Empty(RestartHistory.Start(Path.Combine(_dir, "missing"), 1000));
    }
}
