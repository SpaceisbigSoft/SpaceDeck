using System.Globalization;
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
        "CPU Package" => "CPU package",
        "GPU Core" => "GPU core",
        "GPU Hot Spot" => "GPU hot spot",
        "GPU Memory" => "GPU memory",
        "GPU Memory Junction" => "GPU memory junction",
        "Core (Tctl/Tdie)" or "Core (Tdie)" or "Core (Tctl)" when hardware == HardwareKind.Cpu => "CPU temperature",

        // A drive's only name for it is "Temperature": say which drive.
        "Temperature" or "Composite Temperature" when kind == SensorKind.Temperature => $"{hardwareName} temperature",
        // The rows' own words for used memory: "VRAM used", "RAM used".
        "GPU Memory Used" or "D3D Dedicated Memory Used" => "VRAM used",
        "Memory" or "Memory Used" when hardware == HardwareKind.Memory && kind is SensorKind.Load or SensorKind.Data
            && !hardwareName.Contains("Virtual", StringComparison.OrdinalIgnoreCase) => "RAM used",
        "Used Space" when hardware == HardwareKind.Storage => $"{hardwareName} used space",
        _ when ReadingRules.IsCpuCore(kind, hardware, originalName) => originalName.Replace("#", "", StringComparison.Ordinal), // "P-Core 5", as in the sidebar
        _ => originalName,
    };

    /// <summary>A liquid cooler's coolant temperature.</summary>
    public static bool IsCoolant(SensorKind kind, string originalName) =>
        kind == SensorKind.Temperature && CoolantWords.Any(w => originalName.Contains(w, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// A motherboard header named for a pump. What is plugged into it isn't known (it may be a case fan), so say only what the
    /// header reads. The cooler's own pump speed doesn't qualify: it comes over USB and
    /// stops together with the coolant reading.
    /// </summary>
    public static bool IsPumpHeader(SensorKind kind, HardwareKind hardware, string originalName) =>
        kind == SensorKind.Fan
        && hardware is HardwareKind.Motherboard or HardwareKind.SuperIo or HardwareKind.EmbeddedController
        && originalName.Contains("Pump", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// A moment after "since": the time when it was today, else with the date ("21 Dec, 9:14 PM"). The one wording for tiles
    /// (<see cref="ReadingState"/>), the status line and the cooler's panel.
    /// </summary>
    /// <param name="time">The clock format the user chose.</param>
    public static string When(DateTime moment, DateTime now, Func<DateTime, string> time, CultureInfo? culture = null)
    {
        ArgumentNullException.ThrowIfNull(time);
        return moment.Date == now.Date
            ? time(moment)
            : $"{moment.ToString(moment.Year == now.Year ? "d MMM" : "d MMM yyyy", culture ?? CultureInfo.CurrentCulture)}, {time(moment)}";
    }
}
