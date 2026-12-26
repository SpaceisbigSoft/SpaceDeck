using LibreHardwareMonitor.Hardware;

namespace SpaceDeck.Sources.Lhm;

/// <summary>Readings that LibreHardwareMonitor's own table for a motherboard gets wrong.</summary>
internal static class BoardFixes
{
    /// <summary>A coin cell has 3.0 to 3.3 V when new; more than this isn't one.</summary>
    private const float MostBatteryVolts = 3.6f;

    private static readonly string[] BatteryBoards = ["Gigabyte X570 AORUS MASTER", "Gigabyte X570 AORUS ULTRA"];

    /// <summary>
    /// The CMOS battery of these two boards. Their chip (IT8688E) measures half of it, which LibreHardwareMonitor 0.9.6 undoes for every
    /// board but these: its table has the divider 1/10 there instead of 10/10 (the X570 AORUS PRO, with the same chip), so a full
    /// battery reads 1.7 V. Only while the divider is still that one: a later version may have it right.
    /// </summary>
    /// <param name="boardName">The motherboard's name as LibreHardwareMonitor gives it, with the maker.</param>
    public static bool IsHalvedBattery(string? boardName, ISensor sensor)
    {
        ArgumentNullException.ThrowIfNull(sensor);
        return sensor.SensorType == SensorType.Voltage
            && BatteryBoards.Contains(boardName?.Trim(), StringComparer.OrdinalIgnoreCase)
            && sensor.Identifier.ToString() == "/lpc/it8688e/0/voltage/8"
            && sensor.Parameters is [{ DefaultValue: 1 } ri, { DefaultValue: 10 } rf, ..] && ri.IsDefault && rf.IsDefault;
    }

    /// <summary>What the battery really has; the reading as it is where that would be more than a battery can have.</summary>
    public static float? BatteryVolts(float? reading) => reading * 2 / 1.1f is { } volts && volts <= MostBatteryVolts ? volts : reading;
}
