namespace SpaceDeck.Core.Dashboards;

/// <summary>
/// The height of a tile that grows with its rows (<see cref="GridLayout.Grow"/>): it grows at once, but keeps for a while
/// what it needed before, so a fan that drops out for a few seconds moves nothing: it is as high as it needed to be at any
/// time in the last minute. Pure: the caller brings the time.
/// </summary>
public sealed class HeldRows
{
    /// <summary>How long a height is kept after it was last needed. Longer than the half minute sensors may take after a wake.</summary>
    public static readonly TimeSpan HoldTime = TimeSpan.FromMinutes(1);

    /// <summary>Heights and when each was last needed, highest first; the last one is needed now.</summary>
    private readonly List<(int Rows, DateTime Needed)> _heights = [];

    private object? _setup;

    /// <summary>The grid rows kept; 0 = none yet.</summary>
    public int Rows => _heights.Count == 0 ? 0 : _heights[0].Rows;

    /// <summary>It needs less than it keeps: look again later.</summary>
    public bool IsHolding { get; private set; }

    /// <param name="needed">The grid rows it needs now.</param>
    /// <param name="setup">What only the user changes (the window's width, the tile's settings): another one counts at once.</param>
    /// <param name="isWaiting">Its sensors aren't there yet, which says nothing about its rows: the time starts over.</param>
    /// <returns>True when the kept rows changed.</returns>
    public bool Update(int needed, object setup, bool isWaiting, DateTime now)
    {
        var before = Rows;
        if (!Equals(setup, _setup))
        {
            _heights.Clear();
            _setup = setup;
        }

        if (isWaiting && needed < Rows)
        {
            for (var i = 0; i < _heights.Count; i++)
            {
                _heights[i] = _heights[i] with { Needed = now };
            }
        }
        else
        {
            if (_heights.Count > 0 && needed < _heights[^1].Rows)
            {
                _heights[^1] = _heights[^1] with { Needed = now }; // until this moment
            }

            _heights.RemoveAll(h => h.Rows <= needed || now - h.Needed >= HoldTime);
            _heights.Add((needed, now));
        }

        IsHolding = needed < Rows;
        return Rows != before;
    }
}
