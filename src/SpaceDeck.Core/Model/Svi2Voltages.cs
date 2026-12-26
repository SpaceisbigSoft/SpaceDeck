namespace SpaceDeck.Core.Model;

/// <summary>
/// AMD's "Core (SVI2 TFN)" and "SoC (SVI2 TFN)" voltages: LibreHardwareMonitor works them out as 1.55 V minus the register's
/// steps, also for processors that don't have that register there. One that reads 0 gives exactly 1.55 V, for ever. Such a
/// voltage isn't listed until it once says something else. Not thread-safe.
/// </summary>
public sealed class Svi2Voltages
{
    private readonly HashSet<string> _read = new(StringComparer.Ordinal);
    private readonly HashSet<string> _leftOut = new(StringComparer.Ordinal);

    /// <summary>The value stands for an empty register. The next step is 1.54375 V.</summary>
    public static bool IsEmpty(string name, float? value)
    {
        ArgumentNullException.ThrowIfNull(name);
        return value is { } v && Math.Abs(v - 1.55f) < 0.001f && name.EndsWith("(SVI2 TFN)", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>For a new sensor list: whether to leave this one out. Never one that was read before: a missed look reads 0 too.</summary>
    public bool LeavesOut(string id, string name, float? value)
    {
        if (!IsEmpty(name, value))
        {
            _leftOut.Remove(id);
            if (value is not null)
            {
                _read.Add(id);
            }

            return false;
        }

        if (_read.Contains(id))
        {
            return false;
        }

        _leftOut.Add(id);
        return true;
    }

    /// <summary>One that was left out says something now: the list must be made anew.</summary>
    public bool IsBack(string id, string name, float? value) => _leftOut.Contains(id) && value is not null && !IsEmpty(name, value);
}
