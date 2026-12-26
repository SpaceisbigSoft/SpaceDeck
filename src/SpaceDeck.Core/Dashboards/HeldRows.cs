namespace SpaceDeck.Core.Dashboards;

/// <summary>
/// The height of a tile that grows with its rows (<see cref="GridLayout.Grow"/>): it grows at once, but keeps its height for
/// a while when it needs less, so a fan that drops out for a few seconds moves nothing. Pure: the caller brings the time.
/// </summary>
public sealed class HeldRows
{
    /// <summary>How long it must need less before it gets lower. Longer than the half minute sensors may take after a wake.</summary>
    public static readonly TimeSpan HoldTime = TimeSpan.FromMinutes(1);

    private object? _setup;
    private DateTime? _lowerSince;

    /// <summary>The grid rows kept; 0 = none yet.</summary>
    public int Rows { get; private set; }

    /// <summary>It needs less than it keeps: look again later.</summary>
    public bool IsHolding => _lowerSince is not null;

    /// <param name="needed">The grid rows it needs now.</param>
    /// <param name="setup">What only the user changes (the window's width, the tile's settings): another one counts at once.</param>
    /// <param name="isWaiting">Its sensors aren't there yet, which says nothing about its rows: the time starts over.</param>
    /// <returns>True when the kept rows changed.</returns>
    public bool Update(int needed, object setup, bool isWaiting, DateTime now)
    {
        var before = Rows;
        if (needed >= Rows || !Equals(setup, _setup) || (!isWaiting && now - _lowerSince >= HoldTime))
        {
            Rows = needed;
            _lowerSince = null;
        }
        else
        {
            _lowerSince = isWaiting ? now : _lowerSince ?? now;
        }

        _setup = setup;
        return Rows != before;
    }
}
