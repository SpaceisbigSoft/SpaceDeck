namespace SpaceDeck.Core.Status;

public enum SetupLevel
{
    Ok,
    Note,
    Warning,
}

/// <summary>One line of the setup checklist about readings that should be there.</summary>
/// <param name="CanRestart">Opening the sensors again may bring them.</param>
public sealed record SetupLine(string Title, SetupLevel Level, string Detail, bool CanRestart = false);

/// <summary>
/// Whether the readings that need the PawnIO driver really arrive. That the driver is registered and sensors are listed
/// says nothing about that: the driver may not load, and the processor or motherboard may be one nobody knows yet.
/// </summary>
/// <param name="CpuTemperature">The processor gives a temperature.</param>
/// <param name="BoardChip">The motherboard's sensor chip gives a voltage or fan speed.</param>
/// <param name="HasBattery">A laptop, most likely: few have a sensor chip that can be read.</param>
/// <param name="DriverMissing">PawnIO isn't there, or was only just installed: its own line says what to do.</param>
public sealed record SetupReadings(bool CpuTemperature, bool BoardChip, bool HasBattery, bool DriverMissing)
{
    private const string NeedsDriver = "Not read yet: this needs the PawnIO driver (see above).";

    public bool IsComplete => CpuTemperature && BoardChip;

    /// <param name="canRestart">The line comes with a button that opens the sensors again; without one it doesn't ask for that.</param>
    public IReadOnlyList<SetupLine> Lines(bool canRestart) =>
    [
        new("Processor temperature",
            CpuTemperature ? SetupLevel.Ok : SetupLevel.Warning,
            CpuTemperature ? "Read from the processor."
                : DriverMissing ? NeedsDriver
                : canRestart ? "Nothing is read. Restart the sensors once. If it stays like this, SpaceDeck can't read this processor yet."
                : "Nothing is read. SpaceDeck can't read this processor yet, or another program is in the way.",
            CanRestart: canRestart && !CpuTemperature && !DriverMissing),
        new("Motherboard fans and voltages",
            BoardChip ? SetupLevel.Ok : HasBattery ? SetupLevel.Note : SetupLevel.Warning,
            BoardChip ? "Read from the motherboard's sensor chip."
                : HasBattery ? "None found. That is normal for a laptop: most have no sensor chip that can be read."
                : DriverMissing ? NeedsDriver
                : canRestart ? "No sensor chip found. Restart the sensors once. If it stays like this, SpaceDeck can't read this motherboard yet."
                : "No sensor chip found. SpaceDeck can't read this motherboard yet, or another program is in the way.",
            CanRestart: canRestart && !BoardChip && !HasBattery && !DriverMissing),
    ];

    /// <summary>The checklist's summary while something is missing; null when everything is read.</summary>
    /// <param name="hasOtherWarnings">Other lines ask for something too.</param>
    public string? Summary(bool hasOtherWarnings)
    {
        if (IsComplete)
        {
            return null;
        }

        var missing = CpuTemperature ? "the motherboard's fans and voltages"
            : BoardChip ? "the processor's temperature"
            : "the processor's temperature or the motherboard's fans and voltages";
        var normal = CpuTemperature && HasBattery ? " That is normal for a laptop." : "";
        return $"SpaceDeck works, but it can't read {missing}.{normal}{(hasOtherWarnings ? " A few other things could be better too." : "")}";
    }
}

/// <summary>Whether a sensor's value counts as read.</summary>
public static class RealReading
{
    /// <summary>A chip that isn't understood can send no number (NaN) or an endless one.</summary>
    public static bool Is(double? value) => value is { } v && double.IsFinite(v);

    /// <summary>A processor at 0 °C or less is one whose temperature isn't read.</summary>
    public static bool IsProcessorTemperature(double? value) => Is(value) && value > 0;
}

/// <summary>What the PawnIO driver's version means.</summary>
public static class PawnIoVersions
{
    /// <summary>Older drivers are signed with a certificate that some games' anti-cheat blocks.</summary>
    private static readonly Version Wanted = new(2, 1);

    /// <summary>False when the version isn't known.</summary>
    public static bool IsOutdated(string? version) => Version.TryParse(version, out var v) && v < Wanted;
}
