namespace SpaceDeck.Core.Replay;

/// <summary>
/// Whether automation may start a recording while its rule is on: not after the user stopped one, and not at once after a
/// recording that couldn't be written, or a full disk would get a new file every second.
/// Times are <see cref="Environment.TickCount64"/>, which goes on evenly when the clock is set.
/// </summary>
public sealed class AutomaticRecordingGate
{
    /// <summary>How long automation waits after a failed recording: the user may have made room by then.</summary>
    public static readonly TimeSpan RetryAfter = TimeSpan.FromMinutes(10);

    private bool _stoppedByUser;
    private long? _failedAt;

    /// <summary>
    /// The user stopped a recording. Stopping one they started themselves changes nothing about an automatic one they
    /// stopped before.
    /// </summary>
    public void StoppedByUser(bool wasAutomatic) => _stoppedByUser |= wasAutomatic;

    /// <summary>A recording couldn't be started or written (disk full or gone).</summary>
    public void Failed(long now) => _failedAt = now;

    /// <summary>No rule asks for a recording any more: the next one that does may start at once.</summary>
    public void RuleEnded() => (_stoppedByUser, _failedAt) = (false, null);

    public bool MayStart(long now) => !_stoppedByUser && !(_failedAt is { } at && now - at < RetryAfter.TotalMilliseconds);
}
