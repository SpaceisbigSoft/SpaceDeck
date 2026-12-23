using System.Globalization;

namespace SpaceDeck.Core.Cooling;

/// <summary>
/// The last restarts of the cooler's USB connection, with their ages, so the limits of <see cref="CoolerRestartRules"/> hold
/// when the clock is set. Between two looks in one run of the PC the ages grow by the time since the PC started, which nobody
/// can set; a clock that jumped only moves the times shown. After a start of the PC only the clock can say how long it was
/// off: a time it contradicts counts as the moment the PC started.
/// </summary>
/// <remarks>
/// <para>"The PC started later" is seen by a time since the start that is shorter than at the last look. Taking another run
/// for the same one makes ages too short, never too long. That is why <see cref="Look"/> asks to be written down once more
/// after <see cref="CoolerRestartRules.MinInterval"/>: any later start is seen then.</para>
/// <para>What can't be noticed: a clock put forward while the PC is off or this program isn't running before a shutdown. Then
/// the limit per day may end early; the ten minutes still hold, as they are also counted from the PC's start.</para>
/// <para>Times are Unix milliseconds. Not thread-safe.</para>
/// </remarks>
public sealed class CoolerRestartTimes
{
    /// <summary>A clock that differs by less from the time since the start is only being kept right.</summary>
    public const long JumpMs = 5000;

    /// <summary>2020: a smaller number is a time that was cut off.</summary>
    private const long EarliestUnixMs = 1_577_836_800_000;

    private const string LookWord = "looked";

    private readonly List<long> _at = [];
    private long _wall;
    private long? _uptime;
    private long _latestUptime;

    /// <summary>The PC's clock as it would be if nobody had set it since the last jump: ages count by this one.</summary>
    public long NowUnixMs { get; private set; }

    public bool IsEmpty => _at.Count == 0;

    /// <summary>When the restarts were, oldest first, none after <see cref="NowUnixMs"/>.</summary>
    public IReadOnlyList<long> Restarts => [.. _at.Select(Known)];

    /// <summary>Reads the file's lines; null when any of them isn't one this program writes.</summary>
    public static CoolerRestartTimes? Parse(IReadOnlyList<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var times = new CoolerRestartTimes();
        foreach (var line in lines)
        {
            var parts = line.Trim().Split(' ');
            if (parts is [LookWord, var wall, var uptime] && times._uptime is null && Number(wall) is { } w && Number(uptime) is { } u)
            {
                times._wall = w;
                times._uptime = u;
            }
            else if (parts is [var restart] && Number(restart) is { } at && at >= EarliestUnixMs)
            {
                times._at.Add(at);
            }
            else
            {
                return null;
            }
        }

        return times._at.Count == 0 ? null : times; // never written without a restart

        static long? Number(string text) => long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : null;
    }

    public IEnumerable<string> Lines() =>
        [.. _at.Select(t => t.ToString(CultureInfo.InvariantCulture)), string.Create(CultureInfo.InvariantCulture, $"{LookWord} {_wall} {_uptime ?? 0}")];

    /// <summary>Call before asking for anything, and about once a second. True = write it down now.</summary>
    /// <param name="wallUnixMs">The PC's clock.</param>
    /// <param name="uptimeMs">Since the PC started, sleep included.</param>
    public bool Look(long wallUnixMs, long uptimeMs)
    {
        var isSameRun = uptimeMs >= _latestUptime && uptimeMs >= (_uptime ?? long.MaxValue);
        var needsWriting = false;
        if (isSameRun)
        {
            var expected = _wall + (uptimeMs - _uptime!.Value);
            var jump = wallUnixMs - expected;
            if (Math.Abs(jump) >= JumpMs)
            {
                for (var i = 0; i < _at.Count; i++)
                {
                    if (_at[i] > expected)
                    {
                        // The clock contradicted it, and one that is set twice proves nothing: before the PC started, no more.
                        _at[i] = Math.Max(_at[i], wallUnixMs - uptimeMs);
                        continue;
                    }

                    // In this run the age is known, whatever the clock says. That of an earlier one came from the clock, which
                    // may be put right just now: then the shorter age counts.
                    var isOfThisRun = expected - _at[i] <= uptimeMs;
                    _at[i] += isOfThisRun || jump > 0 ? jump : 0;
                }

                (_wall, _uptime) = (wallUnixMs, uptimeMs);
                needsWriting = true;
            }
            else if (_uptime < Settled && uptimeMs >= Settled)
            {
                (_wall, _uptime) = (expected, uptimeMs);
                needsWriting = true;
            }

            NowUnixMs = _wall + (uptimeMs - _uptime.Value);
        }
        else
        {
            (_wall, _uptime) = (wallUnixMs, uptimeMs);
            NowUnixMs = wallUnixMs;
            needsWriting = true;
        }

        _latestUptime = uptimeMs;
        for (var i = 0; i < _at.Count; i++)
        {
            // The clock is normally right by then. From here the time counts, also over the next start.
            if (_at[i] > NowUnixMs && uptimeMs >= Settled)
            {
                _at[i] = NowUnixMs - uptimeMs;
                needsWriting = true;
            }
        }

        return needsWriting && _at.Count > 0;
    }

    /// <summary>A restart that starts now. Look first.</summary>
    public void Add()
    {
        var restarts = Restarts;
        _at.Clear();
        _at.AddRange(restarts.Append(NowUnixMs).TakeLast(CoolerRestartRules.PerDay));
        (_wall, _uptime) = (NowUnixMs, _latestUptime);
    }

    public CoolerRestartTimes Copy()
    {
        var copy = new CoolerRestartTimes { _wall = _wall, _uptime = _uptime, _latestUptime = _latestUptime, NowUnixMs = NowUnixMs };
        copy._at.AddRange(_at);
        return copy;
    }

    private static long Settled => (long)CoolerRestartRules.MinInterval.TotalMilliseconds;

    /// <summary>A time after now: all that is known is that it was before the PC started.</summary>
    private long Known(long at) => at <= NowUnixMs ? at : NowUnixMs - _latestUptime;
}
