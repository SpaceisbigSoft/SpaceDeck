namespace SpaceDeck.Core.Screens.Art.Designs;

/// <summary>What SpaceDeck's own two displays, <see cref="ColourRingDesign"/> and <see cref="GreyRingDesign"/>, have in common.</summary>
internal static class OwnRings
{
    /// <summary>
    /// How far the light on a reading's bar has come, growing: by the load for the processor and the graphics card, by the
    /// pump for the pump itself and, slower, for the coolant.
    /// </summary>
    public static double FlowOf(ArtMotion motion, PumpDisplayValue value) => value.Part switch
    {
        PumpDisplayPart.Cpu => motion.CpuFlow,
        PumpDisplayPart.Gpu => motion.GpuFlow,
        PumpDisplayPart.Coolant => motion.PumpTurns * 0.6,
        _ => motion.PumpTurns,
    };

    /// <summary>0 in a still picture, 1 two seconds later: for what a still picture doesn't have.</summary>
    public static double Arrived(ArtMotion motion) => Math.Min(1, motion.Seconds / 2);

    /// <summary>A soft white light on a bar; painted over the bar's own shape, so it never reaches past the reading.</summary>
    public static ArtPaint Light(ArtPoint at, double reach, double strength) =>
        ArtPaint.Radial(at.X, at.Y, reach, new(0, Rgba.White.Alpha(strength)), new(0.45, Rgba.White.Alpha(strength * 0.4)), new(1, Rgba.White.Alpha(0)));

    /// <summary>A bar's colour: amber or red past a limit, a little lighter with every beat then.</summary>
    public static Rgba FillOf(PumpDisplayValue value, Rgba normal, Rgba ground, ArtMotion motion) =>
        ArtPalette.ForState(value.State, normal, ground).Mix(Rgba.White, 0.3 * motion.Pulse(value.State));

    /// <summary>A text with digits of equal width, so nothing moves when a number changes; nothing for an empty one.</summary>
    /// <returns>The width it took.</returns>
    public static double Write(IArtCanvas c, string text, double x, double baseline, double size, ArtFont font, Rgba colour, ArtAnchor anchor = ArtAnchor.Start, double? room = null) =>
        text.Length == 0 ? 0 : c.Text(text, x, baseline, new(font, size, colour) { Anchor = anchor, MaxWidth = room, EqualDigits = true });
}
