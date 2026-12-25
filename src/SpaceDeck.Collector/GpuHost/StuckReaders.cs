using System.ComponentModel;
using System.Diagnostics;

namespace SpaceDeck.Collector.GpuHost;

/// <summary>
/// GPU readers that were ended but are still there: a process whose thread hangs inside a driver goes only when the driver lets
/// go of it. Without a limit they would pile up for as long as the driver hangs, one for every restart. A few are allowed,
/// because after Windows reset the driver a new reader can work while an old one still hangs.
/// </summary>
/// <remarks>Poll thread only.</remarks>
internal sealed class StuckReaders
{
    /// <summary>With this many still there no other reader is started.</summary>
    public const int Max = 3;

    private readonly List<(Func<bool> HasExited, IDisposable? Handle)> _readers = [];

    /// <summary>True while <see cref="Max"/> or more are still there.</summary>
    public bool IsFull
    {
        get
        {
            for (var i = _readers.Count - 1; i >= 0; i--)
            {
                if (_readers[i].HasExited())
                {
                    _readers[i].Handle?.Dispose();
                    _readers.RemoveAt(i);
                }
            }

            return _readers.Count >= Max;
        }
    }

    /// <summary>Remembers the process with a handle of its own. Call it while another handle to the process is open.</summary>
    public void Add(int processId)
    {
        Process? process = null;
        try
        {
            process = Process.GetProcessById(processId);
            _ = process.SafeHandle; // held, so that the id can't become another process's
            var reader = process;
            Add(() => HasExited(reader), reader);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception or NotSupportedException)
        {
            process?.Dispose(); // gone already
        }
    }

    internal void Add(Func<bool> hasExited, IDisposable? handle = null) => _readers.Add((hasExited, handle));

    private static bool HasExited(Process process)
    {
        try
        {
            return process.HasExited;
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
        {
            return true; // can't tell: must not keep the GPUs off
        }
    }
}
