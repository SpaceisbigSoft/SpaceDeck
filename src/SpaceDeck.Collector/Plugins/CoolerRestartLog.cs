using System.Globalization;
using SpaceDeck.Core.Cooling;
using SpaceDeck.Core.Stability;
using SpaceDeck.Core.Storage;

namespace SpaceDeck.Collector.Plugins;

/// <summary>
/// When the cooler's USB connection was restarted, in a file, so the limits (<see cref="CoolerRestartRules"/>) also hold after
/// the service or the PC restarts. In the protected data folder: only administrators can change it. A file with anything else in it
/// means the limits can't be checked, and then there is no restart until an administrator deletes it.
/// </summary>
internal sealed class CoolerRestartLog
{
    internal const string FileName = "cooler-usb-restarts.txt";

    /// <summary>2020: a smaller number is a time that was cut off.</summary>
    private const long EarliestUnixMs = 1_577_836_800_000;

    private readonly string? _path;
    private List<long> _times = [];

    /// <param name="directory">The data folder; null when it can't be used, and then no restart can be recorded.</param>
    public CoolerRestartLog(string? directory)
    {
        _path = directory is null ? null : Path.Combine(directory, FileName);
        CanRecord = _path is not null;
        try
        {
            if (File.Exists(_path))
            {
                var lines = File.ReadAllLines(_path);
                _times = [.. RestartLoop.Parse(lines).Where(t => t >= EarliestUnixMs)];

                // Never written empty, and always whole: any other line was a restart that can't be counted any more.
                IsDamaged = _times.Count == 0 || _times.Count != lines.Length;
                CanRecord &= !IsDamaged;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            IsDamaged = true; // how often it was restarted is unknown
            CanRecord = false;
        }
    }

    /// <summary>False when restarts can't be written down: then none may happen.</summary>
    public bool CanRecord { get; private set; }

    /// <summary>The file was there but couldn't be read or understood.</summary>
    public bool IsDamaged { get; }

    public IReadOnlyList<long> Times => _times;

    /// <summary>Writes down a restart that is about to start. False (and none may start) when that fails.</summary>
    public bool TryAdd(long nowUnixMs)
    {
        if (!CanRecord)
        {
            return false;
        }

        List<long> times = [.. _times.Append(nowUnixMs).TakeLast(CoolerRestartRules.PerDay)];
        try
        {
            // In one step: on a full disk the old times stay.
            SafeJsonFile.WriteAtomic(_path!, string.Concat(times.Select(t => t.ToString(CultureInfo.InvariantCulture) + Environment.NewLine)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CanRecord = false;
            return false;
        }

        _times = times;
        return true;
    }
}
