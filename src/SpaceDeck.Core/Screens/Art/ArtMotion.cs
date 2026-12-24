namespace SpaceDeck.Core.Screens.Art;

/// <summary>
/// What moves in a design besides its readings. Everything only grows, smoothly, and is 0 in a still picture: take the fraction
/// or the sine of it. It never changes what a reading says.
/// </summary>
/// <param name="Seconds">Time that runs evenly while there are readings.</param>
/// <param name="PumpTurns">Turns of something the pump drives: about one in 4 s at full speed.</param>
/// <param name="FanTurns">The same for the fans.</param>
/// <param name="CpuFlow">A phase that runs faster with the processor's load: 0.05 a second when idle, 0.5 at full load.</param>
/// <param name="GpuFlow">The same for the graphics card.</param>
/// <param name="Slide">How far the time is to the next point of the histories, 0–1; <see cref="ArtModel.Trace"/> uses it for you.</param>
public readonly record struct ArtMotion(double Seconds = 0, double PumpTurns = 0, double FanTurns = 0, double CpuFlow = 0, double GpuFlow = 0, double Slide = 0)
{
    /// <summary>
    /// The slow pulse of a reading past a limit, 0–1: once a second for a warning, twice for a critical limit. 0 for any other
    /// state and in a still picture.
    /// </summary>
    public double Pulse(PumpDisplayState state) => state switch
    {
        PumpDisplayState.Warning => Wave(1.2),
        PumpDisplayState.Critical => Wave(0.55),
        _ => 0,
    };

    /// <summary>A soft wave between 0 and 1 that starts at 0, with this many seconds from crest to crest.</summary>
    public double Wave(double period) => (1 - Math.Cos(2 * Math.PI * Seconds / period)) / 2;

    /// <summary>−1 to 1, 0 in a still picture: for swaying.</summary>
    public double Sway(double period) => Math.Sin(2 * Math.PI * Seconds / period);
}
