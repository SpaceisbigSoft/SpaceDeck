namespace SpaceDeck.Sources.Lhm;

/// <summary>The lock every monitoring program takes before it talks to one of the motherboard's chips.</summary>
internal interface IChipLock : IDisposable
{
    /// <summary>Takes the lock for the calling thread; false when another program held it for all of <paramref name="wait"/>.</summary>
    bool TryEnter(TimeSpan wait);

    /// <summary>Gives back one <see cref="TryEnter"/>, on the same thread.</summary>
    void Exit();

    /// <summary>Gives back everything the calling thread holds, also what a read that threw didn't.</summary>
    void ExitAll();
}

/// <summary>
/// LibreHardwareMonitor's own named mutex, through a handle of ours. LHM waits only 10 ms for it, then silently keeps the
/// chip's last values; FanControl holds it 100 ms and more for each fan it sets. A Windows mutex belongs to a thread and can be
/// taken again by it, through any handle: while the hardware thread owns it here, LHM's short wait succeeds at once.
/// </summary>
internal sealed class ChipLock : IChipLock
{
    /// <summary>Super I/O chips (LHM's <c>Mutexes.WaitIsaBus</c>).</summary>
    public const string IsaBus = @"Global\Access_ISABUS.HTP.Method";

    /// <summary>Embedded controllers (LHM's <c>Mutexes.WaitEc</c>).</summary>
    public const string EmbeddedController = @"Global\Access_EC";

    /// <summary>AMD processors' temperatures and power (LHM's <c>Mutexes.WaitPciBus</c>).</summary>
    public const string PciBus = @"Global\Access_PCI";

    private readonly Mutex _mutex;

    private ChipLock(Mutex mutex) => _mutex = mutex;

    /// <summary>
    /// Opens a mutex LHM created or opened, so call it after LHM is open. Never creates one: LHM gives it the access rights that
    /// let other programs share it. Null when it isn't there or may not be opened; LHM then has none either and reads without.
    /// </summary>
    /// <param name="problem">Why it is null, for the log: without the lock old values can't be told from new ones.</param>
    public static ChipLock? TryOpen(string name, out string? problem)
    {
        problem = null;
        try
        {
            if (Mutex.TryOpenExisting(name, out var mutex))
            {
                return new ChipLock(mutex);
            }

            problem = "it doesn't exist";
            return null;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or WaitHandleCannotBeOpenedException)
        {
            problem = $"{ex.GetType().Name}: {ex.Message}";
            return null;
        }
    }

    public bool TryEnter(TimeSpan wait)
    {
        try
        {
            return _mutex.WaitOne(wait);
        }
        catch (AbandonedMutexException)
        {
            return true; // its owner ended without giving it back: it is ours now
        }
    }

    public void Exit() => _mutex.ReleaseMutex();

    public void ExitAll()
    {
        try
        {
            while (true)
            {
                _mutex.ReleaseMutex();
            }
        }
        catch (ApplicationException)
        {
            // Not ours any more: all of it is given back.
        }
    }

    public void Dispose() => _mutex.Dispose();
}
