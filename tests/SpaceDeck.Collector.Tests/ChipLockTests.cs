using LibreHardwareMonitor.Hardware;
using SpaceDeck.Core.Model;
using SpaceDeck.Sources.Lhm;

namespace SpaceDeck.Collector.Tests;

/// <summary>The lock on the motherboard's chips, with real named mutexes (never the real chips' names).</summary>
public sealed class ChipLockTests : IDisposable
{
    private readonly string _name = "SpaceDeck.Tests." + Guid.NewGuid().ToString("N");
    private readonly Mutex _others;

    public ChipLockTests() => _others = new Mutex(false, _name);

    public void Dispose() => _others.Dispose();

    [Fact]
    public void ALockNobodyMade_IsNotCreated()
    {
        Assert.Null(ChipLock.TryOpen(_name + ".none", out var problem));
        Assert.Equal("it doesn't exist", problem); // for the log
        Assert.False(Mutex.TryOpenExisting(_name + ".none", out _));
    }

    [Fact]
    public void WhileHeldHere_TheSameThreadGetsItThroughAnotherHandle_AsLhmDoes()
    {
        using var chip = ChipLock.TryOpen(_name, out _)!;
        Assert.True(chip.TryEnter(TimeSpan.Zero));

        Assert.True(_others.WaitOne(10)); // LHM's own wait, on this thread
        _others.ReleaseMutex();
        Assert.False(OnAnotherThread(() => _others.WaitOne(0)));

        chip.Exit();
        Assert.True(OnAnotherThread(TakeAndGiveBack));
    }

    [Fact]
    public void HeldByAnother_IsAMiss_AndGoesToTheOneWhoWaits()
    {
        using var chip = ChipLock.TryOpen(_name, out _)!;
        using var held = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var other = new Thread(() =>
        {
            _others.WaitOne();
            held.Set();
            release.Wait();
            _others.ReleaseMutex();
        });
        other.Start();
        held.Wait();

        Assert.False(chip.TryEnter(TimeSpan.FromMilliseconds(20)));
        release.Set();
        Assert.True(chip.TryEnter(TimeSpan.FromSeconds(10)));
        chip.Exit();
        other.Join();
    }

    [Fact]
    public void AnOwnerThatEnded_LeavesItToUs()
    {
        using var chip = ChipLock.TryOpen(_name, out _)!;
        OnAnotherThread(() => _others.WaitOne(0)); // ends without giving it back

        Assert.True(chip.TryEnter(TimeSpan.FromSeconds(5)));
        chip.Exit();
        Assert.True(OnAnotherThread(TakeAndGiveBack));
    }

    [Fact]
    public void ExitAll_GivesBackWhatAFailedReadLeft()
    {
        using var chip = ChipLock.TryOpen(_name, out _)!;
        Assert.True(chip.TryEnter(TimeSpan.Zero));
        Assert.True(_others.WaitOne(0));

        chip.ExitAll();

        Assert.True(OnAnotherThread(TakeAndGiveBack));
        chip.ExitAll(); // nothing held: nothing happens
    }

    [Fact]
    public void Waits_AreLoggedOnceAnHour_TheFirstMissAtOnce()
    {
        var time = new ManualTimeProvider();
        var log = new ChipWaitLog(time, "motherboard chip");
        log.Add(entered: true, TimeSpan.Zero);
        log.Add(entered: true, TimeSpan.FromMilliseconds(120));
        Assert.Null(log.Take());
        log.Add(entered: false, TimeSpan.FromMilliseconds(250));
        log.Add(entered: false, TimeSpan.FromMilliseconds(250));
        Assert.NotNull(log.Take());
        Assert.Null(log.Take());

        time.Advance(ChipWaitLog.Every);
        Assert.Equal("The motherboard chip, 4 reads in the last hour: 1 waited over 10 ms for another program and were read, 2 gave up and are blank (most in a row: 2); longest wait 250 ms.", log.Take());

        log.Add(entered: true, TimeSpan.Zero);
        time.Advance(ChipWaitLog.Every);
        Assert.Null(log.Take()); // nothing to say
    }

    [Fact]
    public void MemoryModules_AreRememberedOverRestarts()
    {
        var path = Path.Combine(Path.GetTempPath(), _name + ".txt");
        try
        {
            Assert.Equal(0, new MemoryModulesSeen(path).Count);
            new MemoryModulesSeen(path).Set(4);
            Assert.Equal(4, new MemoryModulesSeen(path).Count);

            File.WriteAllText(path, "not a number");
            Assert.Equal(0, new MemoryModulesSeen(path).Count);

            var here = new MemoryModulesSeen(null);
            here.Set(2);
            Assert.Equal(2, here.Count);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void EveryKindOfLhmSensorAndDevice_IsMapped()
    {
        var sensors = Enum.GetValues<SensorType>().Where(t => LhmMapping.ToSensorKind(t) == SensorKind.Other).Select(t => t.ToString());
        Assert.Subset(new HashSet<string> { "Conductivity" }, sensors.ToHashSet());
        Assert.DoesNotContain(HardwareKind.Other, Enum.GetValues<HardwareType>().Select(LhmMapping.ToHardwareKind));
    }

    private bool TakeAndGiveBack()
    {
        if (!_others.WaitOne(0))
        {
            return false;
        }

        _others.ReleaseMutex();
        return true;
    }

    private static bool OnAnotherThread(Func<bool> run)
    {
        var result = false;
        var thread = new Thread(() => result = run());
        thread.Start();
        thread.Join();
        return result;
    }
}
