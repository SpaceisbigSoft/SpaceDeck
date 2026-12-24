namespace SpaceDeck.Core.Screens.Art.Designs;

/// <summary>One half of a display with two halves: a main reading, with the load and the past that belong to it.</summary>
internal sealed record DuoSide(PumpDisplayValue Value, ArtReading? Load, IReadOnlyList<ArtPast> History)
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
        m.Alert is not null && !m.Main.IsTrouble && Second(m) is not { Value.IsTrouble: true };

    /// <summary>A value on a scale from 0 to 1, kept inside it.</summary>
    public static double On(double value, double from, double to) => Math.Clamp((value - from) / (to - from), 0, 1);

    private static DuoSide Of(ArtModel m, PumpDisplayValue value) => value.Part switch
    {
        PumpDisplayPart.Cpu => new(value, m.CpuLoad, m.CpuHistory),
        PumpDisplayPart.Gpu => new(value, m.GpuLoad, m.GpuHistory),
        _ => new(value, null, []),
    };
}
