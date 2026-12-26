namespace SpaceDeck.Core.Readings;

/// <summary>
/// Where a section's bar stands: it follows its reading with a short delay, so a value that wobbles from second to second
/// doesn't make the bar bounce (owner, 2026-12-23). The number beside it is always the reading itself.
/// </summary>
public sealed class CalmShare
{
    /// <summary>The time in which about two thirds of a small change are made up.</summary>
    private const double SmallChangeMs = 2500;

    /// <summary>The same for a change of <see cref="LargeChange"/> or more: a real one, to be seen soon.</summary>
    private const double LargeChangeMs = 1000;

    private const double LargeChange = 0.4;

    /// <summary>Closer than this it is there.</summary>
    private const double Near = 0.005;

    /// <summary>Longer without a reading (sleep, a restarted service), and it starts at the new one.</summary>
    private const long ForgetMs = 15_000;

    private long _lastMs;

    /// <summary>The share to draw, 0–1; NaN before the first reading and without one.</summary>
    public double Value { get; private set; } = double.NaN;

    /// <param name="share">The reading's share of its maximum, 0–1; NaN = no reading.</param>
    /// <param name="nowMs">The reading's time.</param>
    public double Update(double share, long nowMs)
    {
        var passed = nowMs - _lastMs;
        _lastMs = nowMs;
        if (!double.IsFinite(share) || !double.IsFinite(Value) || passed is < 0 or > ForgetMs)
        {
            return Value = double.IsFinite(share) ? share : double.NaN;
        }

        var change = share - Value;
        var settle = Math.Abs(change) >= LargeChange ? LargeChangeMs : SmallChangeMs;
        var next = Value + (change * (1 - Math.Exp(-passed / settle)));
        return Value = Math.Abs(share - next) < Near ? share : next;
    }
}
