using System.IO.Pipes;

namespace SpaceDeck.Collector.Plugins;

/// <summary>
/// The instances of one FanControl pipe (plugin or screen) that exist, listening or connected, and a wake-up for the
/// accept loop when one is closed. Thread-safe.
/// </summary>
/// <remarks>
/// <para>An instance is uncounted <em>before</em> it is closed, so <see cref="Count"/> is never higher than what exists:
/// at 0 the next instance is created with FirstPipeInstance, which fails rather than joining a pipe another process
/// created under our name. (While one is still closing that create fails too, and the loop retries when the close
/// has finished: <see cref="WaitForCloseAsync"/>.)</para>
/// <para>When all instances are connected the accept loop waits here instead of sleeping, so it creates the next
/// listener the moment one is closed and the name is never left without an instance of ours for long.</para>
/// </remarks>
internal sealed class PipeInstances : IDisposable
{
    private readonly SemaphoreSlim _closed = new(0, 1);
    private int _count;

    /// <summary>Instances created and not yet being closed.</summary>
    public int Count => Volatile.Read(ref _count);

    /// <summary>An instance was created.</summary>
    public void Created() => Interlocked.Increment(ref _count);

    /// <summary>Uncounts and closes an instance, then wakes the accept loop.</summary>
    public async Task CloseAsync(NamedPipeServerStream pipe)
    {
        ArgumentNullException.ThrowIfNull(pipe);
        Interlocked.Decrement(ref _count);
        try
        {
            await pipe.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception)
        {
            // A broken pipe can fail to flush on close; it is gone either way.
        }

        try
        {
            if (_closed.CurrentCount == 0)
            {
                _closed.Release();
            }
        }
        catch (Exception ex) when (ex is SemaphoreFullException or ObjectDisposedException)
        {
            // Already signalled, or the server is gone.
        }
    }

    /// <summary>Waits until an instance is closed or <paramref name="atMost"/> has passed; false if the service is stopping.</summary>
    public async Task<bool> WaitForCloseAsync(TimeSpan atMost, CancellationToken stoppingToken)
    {
        try
        {
            await _closed.WaitAsync(atMost, stoppingToken).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
        {
            return false;
        }
    }

    public void Dispose() => _closed.Dispose();
}
