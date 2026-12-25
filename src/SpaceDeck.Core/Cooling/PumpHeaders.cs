using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Cooling;

/// <summary>
/// What the motherboard's pump headers read, poll by poll. Only a header's name says "pump": the cooler's pump may be on another
/// one (some manuals say CPU fan), and a case fan on this one. So it also gives the header's name, for the user to compare, and
/// says when the pump seems to be somewhere else. Not thread-safe.
/// </summary>
public sealed class PumpHeaders
{
    private readonly FrozenBoardWatch _frozen = new();
    private readonly HashSet<string> _turned = new(StringComparer.Ordinal); // by sensor id: a new catalog doesn't forget it
    private IReadOnlyList<SensorInfo> _sensors = [];
    private int[] _pumps = [];
    private int[] _others = [];

    /// <summary>
    /// The lowest speed of the pump headers; null when one can't be read, there is none, the board only repeats old values, or
    /// <see cref="IsHeldBack"/>.
    /// </summary>
    public float? Rpm { get; private set; }

    /// <summary>
    /// All headers were read, but one just jumped and that has to be confirmed: its speed now isn't known. False when another
    /// one surely reads less than <see cref="PumpWatch.AlarmRpm"/>: that is <see cref="Rpm"/> then, and nothing may hide it.
    /// </summary>
    public bool IsHeldBack { get; private set; }

    /// <summary>The header <see cref="Rpm"/> is from, or the one that can't be read; null when the board has none named for a pump.</summary>
    public string? Name { get; private set; }

    /// <summary>
    /// Another header of the board that turns, when there is no pump header or it has read 0 rpm all along: the pump may be
    /// there. Null otherwise, also for a pump header that turned before and stands still now.
    /// </summary>
    public string? Elsewhere { get; private set; }

    public void SetSensors(SensorCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        _sensors = catalog.Sensors;
        _pumps = CoolerRestartSensors.PumpHeaders(catalog);

        // The likeliest place first: another pump header, the CPU's, then any.
        _others = [.. CoolerRestartSensors.BoardFans(catalog)
            .OrderBy(i => _pumps.Contains(i) ? 0 : _sensors[i].Name.Contains("CPU", StringComparison.OrdinalIgnoreCase) ? 1 : 2)];
        _frozen.SetSensors(catalog, _pumps);
        Name = _pumps.Length > 0 ? _sensors[_pumps[0]].Name : null;
        Rpm = null;
        IsHeldBack = false;
        Elsewhere = null;
    }

    /// <summary>Takes a poll's values.</summary>
    /// <param name="isHeldBack">Whether the value at a place in the catalog is an older one, shown while a jump waits to be confirmed.</param>
    public void Look(IReadOnlyList<float?> values, TimeSpan now, Func<int, bool>? isHeldBack = null)
    {
        ArgumentNullException.ThrowIfNull(values);
        var frozen = _frozen.Look(values, now);
        var lowest = CoolerRestartSensors.Lowest(values, _pumps);
        foreach (var i in _pumps.Where(Turns))
        {
            _turned.Add(_sensors[i].Id);
        }

        var held = lowest is not null && isHeldBack is not null && _pumps.Any(isHeldBack);
        if (held && CoolerRestartSensors.Lowest(values, [.. _pumps.Where(i => !isHeldBack!(i))]) is { } sure && sure < PumpWatch.AlarmRpm)
        {
            (held, lowest) = (false, sure);
        }

        var at = lowest is null ? -1 : Array.Find(_pumps, i => values[i] == lowest && (held || isHeldBack?.Invoke(i) != true));
        if (_pumps.Length > 0)
        {
            // Without a speed: the header that has none.
            Name = _sensors[at >= 0 ? at : _pumps.FirstOrDefault(i => i >= values.Count || values[i] is null, _pumps[0])].Name;
        }

        IsHeldBack = held && !frozen;
        Rpm = frozen || IsHeldBack ? null : lowest;
        var seemsUnused = _pumps.Length == 0 || (at >= 0 && !Turns(at) && !_turned.Contains(_sensors[at].Id));
        Elsewhere = seemsUnused && _others.Where(i => i != at && Turns(i)).Select(i => (int?)i).FirstOrDefault() is { } other ? _sensors[other].Name : null;

        bool Turns(int i) => i < values.Count && values[i] >= 1;
    }

    /// <summary>A poll whose values can't be read: from another catalog than the one that is known.</summary>
    public void Miss() => (Rpm, IsHeldBack) = (null, false);
}
