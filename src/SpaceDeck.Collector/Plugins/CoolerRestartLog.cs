using SpaceDeck.Core.Cooling;
using SpaceDeck.Core.Storage;

namespace SpaceDeck.Collector.Plugins;

/// <summary>
/// When the cooler's USB connection was restarted (<see cref="CoolerRestartTimes"/>), in a file, so the limits
/// (<see cref="CoolerRestartRules"/>) also hold after the service or the PC restarts. In the protected data folder: only
/// administrators can change it. A file with anything else in it means the limits can't be checked, and then there is no
/// restart until an administrator deletes it.
/// </summary>
internal sealed class CoolerRestartLog
{
    internal const string FileName = "cooler-usb-restarts.txt";

    /// <summary>How soon it is tried again after something couldn't be written down.</summary>
    private const long WriteAgainMs = 60_000;

    private readonly string? _path;
    private readonly bool _canRecord;
    private CoolerRestartTimes _times = new();
    private long _uptimeMs;
    private long? _unwrittenSinceMs;

    /// <param name="directory">The data folder; null when it can't be used, and then no restart can be recorded.</param>
    public CoolerRestartLog(string? directory)
    {
        _path = directory is null ? null : Path.Combine(directory, FileName);
        _canRecord = _path is not null;
        try
        {
            if (File.Exists(_path))
            {
                // Never written empty, and always whole: any other line was a restart that can't be counted any more.
                if (CoolerRestartTimes.Parse(File.ReadAllLines(_path)) is { } times)
                {
                    _times = times;
                }
                else
                {
                    IsDamaged = true;
                    _canRecord = false;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            IsDamaged = true; // how often it was restarted is unknown
            _canRecord = false;
        }
    }

    /// <summary>False when restarts, or a change of the clock, can't be written down: then none may happen.</summary>
    public bool CanRecord => _canRecord && _unwrittenSinceMs is null;

    /// <summary>The file was there but couldn't be read or understood.</summary>
    public bool IsDamaged { get; }

    /// <summary>The restarts by <see cref="NowUnixMs"/>, oldest first.</summary>
    public IReadOnlyList<long> Times => _times.Restarts;

    /// <summary>Now, by the clock the times are in.</summary>
    public long NowUnixMs => _times.NowUnixMs;

    public long UptimeMs => _uptimeMs;

    /// <summary>Takes the time. Call it before any of the above, and about once a second, so a clock that is set is noticed.</summary>
    public void Look(long wallUnixMs, long uptimeMs)
    {
        _uptimeMs = uptimeMs;
        var isDue = _times.Look(wallUnixMs, uptimeMs) || uptimeMs - _unwrittenSinceMs >= WriteAgainMs;
        if (isDue && _canRecord)
        {
            // Without a restart there is nothing to write (a file without one would count as damaged). The button comes back, and a press
            // on a disk that is still full is refused again: none starts without being written down.
            _unwrittenSinceMs = _times.IsEmpty || TryWrite(_times) ? null : uptimeMs;
        }
    }

    /// <summary>Writes down a restart that is about to start. False (and none may start) when that fails.</summary>
    public bool TryAdd()
    {
        if (!CanRecord)
        {
            return false;
        }

        var times = _times.Copy();
        times.Add();
        if (!TryWrite(times))
        {
            _unwrittenSinceMs = _uptimeMs; // a disk that was full for a moment: looked at again like a clock change
            return false;
        }

        _times = times;
        return true;
    }

    private bool TryWrite(CoolerRestartTimes times)
    {
        try
        {
            // In one step: on a full disk the old times stay.
            SafeJsonFile.WriteAtomic(_path!, string.Concat(times.Lines().Select(l => l + Environment.NewLine)));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
