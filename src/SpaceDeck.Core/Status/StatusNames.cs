using System.Globalization;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Readings;

namespace SpaceDeck.Core.Status;

/// <summary>Wording shared by the status line, the sidebar's header and the Alerts page.</summary>
public static class StatusNames
{
    private static readonly string[] CoolantWords = ["Coolant", "Liquid", "Water"];

    /// <summary>A sensor's own name as a sentence uses it: "CPU Package" → "CPU package". Not for names the user gave.</summary>
    public static string For(string originalName, SensorKind kind, HardwareKind hardware, string hardwareName) => originalName switch
    {
        // The hardware gives a load, a power and a temperature the same name.
        "CPU Package" when kind == SensorKind.Power => "CPU power",
        "CPU Package" => "CPU package",
        "Package" when kind == SensorKind.Power && hardware == HardwareKind.Cpu => "CPU power", // AMD's name for the same
        "GPU Core" when kind == SensorKind.Load => "GPU load",
        "GPU Core" when kind == SensorKind.Clock => "GPU core clock",
        "GPU Core" when kind == SensorKind.Power => "GPU core power", // AMD's, a part of the card's
        "GPU Core" => "GPU core",
        "GPU Package" when kind == SensorKind.Power => "GPU power",
        "GPU Power" when kind == SensorKind.Load => "GPU power load", // NVIDIA: percent of the card's limit, beside the watts
        "GPU Memory" when kind == SensorKind.Clock => "GPU memory clock",
        GpuNames.MemoryActivity => "GPU memory activity",
        "GPU Hot Spot" => "GPU hot spot",
        "GPU Memory" => "GPU memory",
        "GPU Memory Junction" => "GPU memory junction",
        "Core (Tctl/Tdie)" or "Core (Tdie)" when hardware == HardwareKind.Cpu => "CPU temperature",
        CpuTemperatures.OffsetName when hardware == HardwareKind.Cpu => "CPU control temperature", // stands above the real one beside it

        // A drive's only name for it is "Temperature": say which drive.
        "Temperature" or "Composite Temperature" when kind == SensorKind.Temperature => $"{hardwareName} temperature",
        // The rows' own words for used memory: "VRAM used", "RAM used".
        "GPU Memory Used" or "D3D Dedicated Memory Used" => "VRAM used",
        "Memory" or "Memory Used" when hardware == HardwareKind.Memory && kind is SensorKind.Load or SensorKind.Data
            && !hardwareName.Contains("Virtual", StringComparison.OrdinalIgnoreCase) => "RAM used",
        "Pump" or "Pump Fan" when kind == SensorKind.Fan => Pump(hardware) ?? originalName,
        "Used Space" when hardware == HardwareKind.Storage => $"{hardwareName} used space",
        _ when ReadingRules.IsCpuCore(kind, hardware, originalName) => originalName.Replace("#", "", StringComparison.Ordinal), // "P-Core 5", as in the sidebar
        _ => originalName,
    };

    /// <summary>
    /// The name in lists, where the device stands above or below it: one spelling for what tiles and sentences name as well
    /// ("CPU package", "Board pump"), else the hardware's own.
    /// </summary>
    public static string InList(string originalName, SensorKind kind, HardwareKind hardware) => originalName switch
    {
        "CPU Package" or "GPU Core" or "GPU Package" or "GPU Power" or "GPU Hot Spot" or "GPU Memory Junction" or GpuNames.MemoryActivity or "Pump" or "Pump Fan" => For(originalName, kind, hardware, ""),
        "Package" when kind == SensorKind.Power => For(originalName, kind, hardware, ""),
        _ => originalName,
    };

    private const string BoardPump = "Board pump";

    /// <summary>What 0.3.0 called the board's header. The classic look still does, and dashboards were saved with it.</summary>
    public const string FormerBoardPump = "Motherboard pump";

    /// <summary>
    /// Whose reading of the pump it is, or null when neither: the cooler's own stops when the cooler stops answering, the
    /// motherboard's doesn't.
    /// </summary>
    public static string? Pump(HardwareKind hardware) => hardware switch
    {
        HardwareKind.Cooler => "Cooler pump",
        HardwareKind.Motherboard or HardwareKind.SuperIo or HardwareKind.EmbeddedController => BoardPump, // short enough for every tile and row
        _ => null,
    };

    /// <summary>The same in the classic look's words. Rows of a section are saved by these too, so they must never change.</summary>
    public static string? ClassicPump(HardwareKind hardware) => Pump(hardware) is var name && name == BoardPump ? FormerBoardPump : name;

    /// <summary>A liquid cooler's coolant temperature.</summary>
    public static bool IsCoolant(SensorKind kind, string originalName) =>
        kind == SensorKind.Temperature && CoolantWords.Any(w => originalName.Contains(w, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// A motherboard header named for a pump. What is plugged into it isn't known (it may be a case fan), so say only what the
    /// header reads. The cooler's own pump speed doesn't qualify: it comes over USB and
    /// stops together with the coolant reading.
    /// </summary>
    /// <param name="shownName">For a header that takes a fan as well (<see cref="PumpNames.IsPump"/>).</param>
    public static bool IsPumpHeader(SensorKind kind, HardwareKind hardware, string originalName, string? shownName = null) =>
        kind == SensorKind.Fan
        && hardware is HardwareKind.Motherboard or HardwareKind.SuperIo or HardwareKind.EmbeddedController
        && PumpNames.IsPump(originalName, shownName);

    /// <summary>
    /// A moment after "since": the time when it was today, else with the date ("Dec 21, 9:14 PM"). The one wording for tiles
    /// (<see cref="ReadingState"/>), the status line and the cooler's panel.
    /// </summary>
    /// <param name="time">The clock format the user chose.</param>
    public static string When(DateTime moment, DateTime now, Func<DateTime, string> time, CultureInfo? culture = null)
    {
        ArgumentNullException.ThrowIfNull(time);
        return moment.Date == now.Date
            ? time(moment)
            : $"{DateWords.Short(moment, now, culture ?? CultureInfo.CurrentCulture)}, {time(moment)}";
    }
}
