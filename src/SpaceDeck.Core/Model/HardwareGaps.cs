namespace SpaceDeck.Core.Model;

/// <summary>What a PC's sensor source found of the things nearly every PC has.</summary>
/// <param name="CpuTemperature">A processor temperature was read since the source opened.</param>
/// <param name="DriverStopped">The PawnIO driver is installed but Windows isn't running it.</param>
/// <param name="BoardChip">The motherboard's Super I/O chip was found (its fans, voltages and temperatures).</param>
/// <param name="EmbeddedController">The motherboard's embedded controller was found (some more of them, on some boards).</param>
/// <param name="MemoryModules">Memory modules whose temperature was read since the source opened.</param>
/// <param name="MemoryModulesBefore">How many there were at an earlier start; 0 when not known or too early to tell.</param>
public sealed record HardwareFound(bool CpuTemperature, bool DriverStopped, bool BoardChip, bool EmbeddedController, int MemoryModules, int MemoryModulesBefore);

/// <summary>
/// Says which readings nearly every PC has are missing here. A source that opened without them still works, so its status stays
/// <see cref="SourceStatus.Ok"/>; this goes into the status message, or nobody would learn why there is no processor temperature.
/// </summary>
public static class HardwareGaps
{
    /// <summary>Not judged before this long after opening: a chip can come up a few reads late, or at the first second look.</summary>
    public static readonly TimeSpan SettledAfter = TimeSpan.FromSeconds(15);

    /// <summary>The same for memory modules: LibreHardwareMonitor looks for them again for 10 s.</summary>
    public static readonly TimeSpan MemorySettledAfter = TimeSpan.FromSeconds(30);

    /// <summary>PawnIO before this has a signature that FACEIT's anti-cheat blocks.</summary>
    public static readonly Version CurrentDriver = new(2, 1);

    /// <summary>Plain sentences for the user, or null when nothing is missing.</summary>
    public static string? Describe(HardwareFound found)
    {
        ArgumentNullException.ThrowIfNull(found);
        var lines = new List<string>();
        if (!found.CpuTemperature)
        {
            lines.Add(found.DriverStopped
                ? "The processor's temperature is missing: the PawnIO driver is installed but isn't running. Restart the PC; if that doesn't help, install PawnIO again."
                : "The processor's temperature is missing: LibreHardwareMonitor can't read it on this processor.");
        }

        if (!found.BoardChip)
        {
            lines.Add(found.EmbeddedController
                ? "Some of the motherboard's fans, voltages and temperatures are missing: its main sensor chip wasn't found."
                : "The motherboard's fans, voltages and temperatures are missing: no sensor chip that LibreHardwareMonitor knows was found on it.");
        }

        if (found.MemoryModules < found.MemoryModulesBefore)
        {
            var missing = found.MemoryModulesBefore - found.MemoryModules;
            lines.Add($"The temperature of {(missing == 1 ? "a memory module" : $"{missing} memory modules")} is missing since this start. Restarting the PC usually brings it back.");
        }

        return lines.Count == 0 ? null : string.Join(" ", lines);
    }

    /// <summary>A line about a PawnIO version some anti-cheat programs block; null when it is current or not known.</summary>
    public static string? DescribeDriver(Version? version) =>
        version is not null && version < CurrentDriver
            ? $"PawnIO {version} is outdated, and some games' anti-cheat programs block it. Get the current version from pawnio.eu."
            : null;
}
