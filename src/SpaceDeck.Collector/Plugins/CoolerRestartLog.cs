using System.Globalization;
using SpaceDeck.Core.Cooling;
using SpaceDeck.Core.Stability;

namespace SpaceDeck.Collector.Plugins;

/// <summary>
/// When the cooler's USB connection was restarted, in a file, so the limits (<see cref="CoolerRestartRules"/>) also hold after
/// the service or the PC restarts. In the protected data folder: only administrators can change it.
/// </summary>
internal sealed class CoolerRestartLog
{
    internal const string FileName = "cooler-usb-restarts.txt";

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
                _times = [.. RestartLoop.Parse(File.ReadLines(_path))];
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CanRecord = false; // how often it was restarted is unknown
        }
    }

    /// <summary>False when restarts can't be written down: then none may happen.</summary>
    public bool CanRecord { get; private set; }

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
            File.WriteAllLines(_path!, times.Select(t => t.ToString(CultureInfo.InvariantCulture)));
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
