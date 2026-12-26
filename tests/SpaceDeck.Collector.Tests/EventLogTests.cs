using System.Diagnostics.Eventing.Reader;
using SpaceDeck.Collector.Stability;
using SpaceDeck.Core.Stability;

namespace SpaceDeck.Collector.Tests;

/// <summary>
/// Windows' own System log, read only: nothing is written to it, so no test sees a new event arrive (that part of the watch is
/// tested with a fake log in <see cref="StabilityMonitorTests"/>). Elsewhere than on Windows these tests return at once.
/// </summary>
public sealed class EventLogTests
{
    [Fact]
    public void TheNewestEvents_ComeFirst_AndAreUnderstood()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var log = new WindowsStabilityEventLog();
        var events = log.Query("*", 20, withDescription: false);
        Assert.InRange(events.Count, 1, 20);
        var times = events.Select(e => SystemEvent.Parse(e.Xml)!.TimeCreated.ToUnixTimeMilliseconds()).ToList();
        Assert.InRange(log.OldestEventUnixMs()!.Value, 1, times.Max());
        var records = events.Select(e => SystemEvent.Parse(e.Xml)!.RecordId).ToList();
        Assert.Equal(records.OrderDescending(), records);
    }

    /// <summary>The queries as the collector asks them: Windows must take them, whether or not this PC has such events.</summary>
    [Fact]
    public void Windows_TakesEveryQuery()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var log = new WindowsStabilityEventLog();
        foreach (var (provider, id) in new (string, int?)[]
                 {
                     (StabilityEvents.WheaProvider, null),
                     (StabilityEvents.KernelPowerProvider, StabilityEvents.KernelPowerUnexpected),
                     (StabilityEvents.BugCheckProvider, StabilityEvents.BugCheckSaved),
                     (StabilityEvents.EventLogProvider, StabilityEvents.DirtyShutdown),
                     (StabilityEvents.EventLogProvider, StabilityEvents.CleanStop),
                 })
        {
            foreach (var e in log.Query(StabilityEvents.Query(provider, id, 30), 5, withDescription: true))
            {
                var read = SystemEvent.Parse(e.Xml)!;
                Assert.Equal(provider, read.Provider, ignoreCase: true);
                Assert.Equal(id ?? read.EventId, read.EventId);
            }
        }
    }

    /// <summary>A watch that is ended or replaced says nothing: Windows' "canceled" would be reported as a problem.</summary>
    [Fact]
    public async Task AWatchEndedByUs_ReportsNoError_AndCanStartAgain()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var errors = 0;
        var log = new WindowsStabilityEventLog();
        for (var i = 0; i < 5; i++)
        {
            log.Watch(StabilityEvents.LiveQuery(StabilityEvents.WheaProvider), _ => { }, _ => Interlocked.Increment(ref errors));
        }

        log.Dispose();
        log.Watch(StabilityEvents.LiveQuery(StabilityEvents.WheaProvider), _ => { }, _ => Interlocked.Increment(ref errors));
        log.Dispose();
        log.Dispose();
        await Task.Delay(500); // Windows answers on another thread
        Assert.Equal(0, Volatile.Read(ref errors));
    }

    [Fact]
    public void AQueryWindowsRefuses_IsAnException_AndLeavesTheLogUsable()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var log = new WindowsStabilityEventLog();
        Assert.ThrowsAny<EventLogException>(() => log.Query("*[", 1, withDescription: false));
        _ = Record.Exception(() => log.Watch("*[", _ => { }, _ => { })); // Windows doesn't say no to every bad live query; ours are fixed
        log.Watch(StabilityEvents.LiveQuery(StabilityEvents.WheaProvider), _ => { }, _ => { });
    }
}
