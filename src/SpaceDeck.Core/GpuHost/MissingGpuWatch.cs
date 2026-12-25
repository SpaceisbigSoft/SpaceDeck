using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.GpuHost;

/// <summary>
/// Decides when the GPU reader is started again because a graphics card may be missing although it found another one.
/// LibreHardwareMonitor lists cards only when it opens, so one whose driver wasn't ready then stays away until the reader
/// starts again. Not thread-safe: the poll thread calls it.
/// </summary>
public sealed class MissingGpuWatch
{
    /// <summary>When only graphics built into the processor were found: one more look this long after the start.</summary>
    public static readonly TimeSpan SecondLook = TimeSpan.FromSeconds(30);

    private RedetectSchedule? _looks;
    private TimeSpan _since;
    private bool _lookedAgain;

    /// <summary>For the status: which card is missing; null when none is.</summary>
    public string? Message { get; private set; }

    /// <summary>
    /// One poll's look at a reader that found at least one GPU. True: start it again now. A card seen before is looked for at
    /// 10 s, 30 s and 2 min (then left alone: every look costs the other card's readings a moment); with only built-in
    /// graphics found, once.
    /// </summary>
    /// <param name="missing">Names of the cards seen before that the running reader doesn't list.</param>
    /// <param name="onlyBuiltIn">Every GPU it found is built into a processor (<see cref="IsBuiltIn"/>).</param>
    /// <param name="running">How long the reader has been running.</param>
    /// <param name="now">Any steadily increasing clock.</param>
    public bool Look(IReadOnlyList<string> missing, bool onlyBuiltIn, TimeSpan running, TimeSpan now)
    {
        ArgumentNullException.ThrowIfNull(missing);
        if (missing.Count > 0)
        {
            if (_looks is null)
            {
                _looks = new RedetectSchedule();
                _since = now;
            }

            var due = _looks.IsDue(now - _since, missing: true);
            var names = string.Join(", ", missing);
            Message = _looks.IsFinished && !due
                ? $"{names}: not found any more, so its readings stay blank. If it is still in this PC, try \"Restart sensors\"."
                : $"{names}: not found any more; looking again shortly. Its readings are blank until then.";
            return due;
        }

        _looks = null;
        Message = null;
        if (!onlyBuiltIn || _lookedAgain || running < SecondLook)
        {
            return false;
        }

        _lookedAgain = true;
        return true;
    }

    /// <summary>
    /// Whether a GPU is part of a processor, by LibreHardwareMonitor's id (Intel) or name (AMD: "AMD Radeon(TM) Graphics",
    /// "AMD Radeon 780M Graphics"; cards are "AMD Radeon RX 7900 XT").
    /// </summary>
    public static bool IsBuiltIn(HardwareInfo hardware)
    {
        ArgumentNullException.ThrowIfNull(hardware);
        return hardware.Id.Contains("/gpu-intel-integrated/", StringComparison.OrdinalIgnoreCase)
            || (hardware.Id.Contains("/gpu-amd/", StringComparison.OrdinalIgnoreCase)
                && hardware.Name.TrimEnd().EndsWith("Graphics", StringComparison.OrdinalIgnoreCase));
    }
}
