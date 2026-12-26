namespace SpaceDeck.Core.Model;

/// <summary>
/// The one place that knows which of an AMD processor's temperatures aren't how hot it is, so that nothing names or judges the
/// processor by them while the real one is there too:
/// <list type="bullet">
/// <item>"Package" (Ryzen 9 7900X and 7950X): from a table of the power controller, with single wrong values (111 °C at most where
/// "Core (Tctl/Tdie)" said 96, tester's 7950X, 2026-12-22).</item>
/// <item>"Core (Tctl)" (1600X to 2700X, Threadripper 1900 and 2900): what fans go by, 10 to 27 °C above the real "Core (Tdie)".</item>
/// </list>
/// Intel's "CPU Package" is a real one.
/// </summary>
public static class CpuTemperatures
{
    /// <summary>LibreHardwareMonitor's name for the power controller's own value; only AMD processors have it.</summary>
    public const string ControllerName = "Package";

    /// <summary>The value the fans go by, where it isn't the real temperature.</summary>
    public const string OffsetName = "Core (Tctl)";

    /// <summary>The name of the real temperature that takes its place, on the same processor; null for one that is right itself.</summary>
    /// <param name="name">The hardware's own name of a processor's temperature.</param>
    public static string? RealNameFor(string name) =>
        Is(name, ControllerName) ? "Core (Tctl/Tdie)" : Is(name, OffsetName) ? "Core (Tdie)" : null;

    /// <summary>
    /// These temperatures without those that aren't how hot the processor is. One stays when the list doesn't have the real one of
    /// the same device: better that than none.
    /// </summary>
    /// <param name="temperatures">Temperatures with a reading, of any hardware.</param>
    /// <param name="nameOf">The hardware's own name for it.</param>
    public static IReadOnlyList<T> WithoutMisleading<T>(IReadOnlyCollection<T> temperatures, Func<T, string> nameOf, Func<T, string> deviceOf)
    {
        ArgumentNullException.ThrowIfNull(temperatures);
        ArgumentNullException.ThrowIfNull(nameOf);
        ArgumentNullException.ThrowIfNull(deviceOf);
        return [.. temperatures.Where(t => RealNameFor(nameOf(t)) is not { } real
            || !temperatures.Any(o => Is(nameOf(o), real) && deviceOf(o) == deviceOf(t)))];
    }

    /// <summary>A temperature listed with the processor that is another part's: never to be shown as the processor's own for want of a better one.</summary>
    public static bool IsOtherPart(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return Is(name, "SoC") || Is(name, "GFX") || name.StartsWith("IOD", StringComparison.OrdinalIgnoreCase) || name.StartsWith("L3 ", StringComparison.OrdinalIgnoreCase);
    }

    private static bool Is(string name, string expected) => name.Equals(expected, StringComparison.OrdinalIgnoreCase);
}
