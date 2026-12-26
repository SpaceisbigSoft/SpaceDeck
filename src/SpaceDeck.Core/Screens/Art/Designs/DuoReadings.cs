namespace SpaceDeck.Core.Screens.Art.Designs;

/// <summary>One half of a display with two halves: a main reading, with the load and the past that belong to it.</summary>
/// <param name="Flow">A phase that runs faster with this side's load.</param>
internal sealed record DuoSide(PumpDisplayValue Value, ArtReading? Load, IReadOnlyList<ArtPast> History, double Flow)
{
    public bool IsTemperature => Value.Part != PumpDisplayPart.Pump;
}

/// <summary>The two readings a display with two halves shows: normally processor and graphics card, otherwise the first two there are.</summary>
internal static class DuoReadings
{
    public static DuoSide First(ArtModel m) => Of(m, m.Main);

    /// <summary>Null on a PC with a single reading.</summary>
    public static DuoSide? Second(ArtModel m) => m.Readings.Others.Count > 0 ? Of(m, m.Readings.Others[0]) : null;

    /// <summary>The passed limit belongs to a reading that neither half shows, so the words need a sign of their own.</summary>
    public static bool IsAlertElsewhere(ArtModel m) =>
        m.Alert is { State: not PumpDisplayState.NoReading } && !m.Main.IsTrouble && Second(m) is not { Value.IsTrouble: true };

    /// <summary>A value on a scale from 0 to 1, kept inside it.</summary>
    public static double On(double value, double from, double to) => Math.Clamp((value - from) / (to - from), 0, 1);

    /// <summary>
    /// The colour of a reading in a slow pulse past a limit, stronger past a critical one. It moves away from the ground: a
    /// number that dims towards it can't be read just when it matters.
    /// </summary>
    public static Rgba Beat(this ArtMotion motion, PumpDisplayState state, Rgba colour, Rgba ground) =>
        colour.Mix(colour.Luminance >= ground.Luminance ? Rgba.White : Rgba.Black, (state == PumpDisplayState.Critical ? 0.45 : 0.35) * motion.Pulse(state));

    /// <summary>A soft light that passes along a line: how strong it is at a place. Nothing at phase 0 and between two passes.</summary>
    /// <param name="phase">One pass for every whole number.</param>
    /// <param name="at">0–1 along the line.</param>
    /// <param name="reach">How far the light reaches to both sides.</param>
    public static double Passing(double phase, double at, double reach)
    {
        var middle = -reach + ((phase - Math.Floor(phase)) * (1 + (2 * reach)));
        var away = Math.Abs(at - middle) / reach;
        return away >= 1 ? 0 : (1 + Math.Cos(Math.PI * away)) / 2;
    }

    private static DuoSide Of(ArtModel m, PumpDisplayValue value) => value.Part switch
    {
        PumpDisplayPart.Cpu => new(value, m.CpuLoad, m.CpuHistory, m.Motion.CpuFlow),
        PumpDisplayPart.Gpu => new(value, m.GpuLoad, m.GpuHistory, m.Motion.GpuFlow),
        _ => new(value, null, [], m.Motion.PumpTurns),
    };
}
