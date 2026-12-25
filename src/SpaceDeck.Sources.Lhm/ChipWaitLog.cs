namespace SpaceDeck.Sources.Lhm;

/// <summary>
/// Counts how often another program held a motherboard chip when it was to be read, for the log: the first missed read at once,
/// then one line an hour while there is something to say.
/// </summary>
/// <remarks>Not thread-safe.</remarks>
internal sealed class ChipWaitLog(TimeProvider time)
{
    /// <summary>LibreHardwareMonitor's own wait. A longer one would have left the chip's old values in place.</summary>
    internal static readonly TimeSpan LhmWait = TimeSpan.FromMilliseconds(10);

    internal static readonly TimeSpan Every = TimeSpan.FromHours(1);

    private long _since = time.GetTimestamp();
    private bool _missLogged;
    private int _reads;
    private int _waited;
    private int _missed;
    private int _inARow;
    private int _mostInARow;
    private TimeSpan _longest;

    public void Add(bool entered, TimeSpan waited)
    {
        _reads++;
        _longest = waited > _longest ? waited : _longest;
        if (entered)
        {
            _inARow = 0;
            _waited += waited > LhmWait ? 1 : 0;
            return;
        }

        _missed++;
        _mostInARow = Math.Max(_mostInARow, ++_inARow);
    }

    /// <summary>The line that is due now, or null.</summary>
    public string? Take()
    {
        if (_missed > 0 && !_missLogged)
        {
            _missLogged = true;
            return FormattableString.Invariant($"Another program (such as FanControl) held the motherboard chip for over {DeviceUpdater.ChipWait.TotalMilliseconds:0} ms, so this reading is blank; from now on counted once an hour.");
        }

        if (time.GetElapsedTime(_since) < Every)
        {
            return null;
        }

        var line = _waited + _missed == 0 ? null
            : FormattableString.Invariant($"Motherboard chip, {_reads} reads in the last hour: {_waited} waited over {LhmWait.TotalMilliseconds:0} ms for another program and were read, {_missed} gave up and are blank (most in a row: {_mostInARow}); longest wait {_longest.TotalMilliseconds:0} ms.");
        _since = time.GetTimestamp();
        (_reads, _waited, _missed, _mostInARow, _longest) = (0, 0, 0, 0, TimeSpan.Zero);
        return line;
    }
}
