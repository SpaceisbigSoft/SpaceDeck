using System.Text.RegularExpressions;

namespace SpaceDeck.Core.Model;

/// <summary>What a graphics chip's name says about it.</summary>
public static partial class GpuNames
{
    /// <summary>Graphics in the processor, by its name ("Intel UHD Graphics 770", "AMD Radeon(TM) Graphics", "AMD Radeon 780M").</summary>
    public static bool IsIntegrated(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        var plain = MarksPattern().Replace(name, "");
        return IntegratedPattern().IsMatch(plain);
    }

    /// <summary>
    /// AMD's graphics in the processor. They report a temperature whether they are used or not (Intel's mostly report none), so
    /// beside a card a new dashboard leaves them out.
    /// </summary>
    public static bool IsAmdIntegrated(string? name) => IsIntegrated(name) && name!.Contains("Radeon", StringComparison.OrdinalIgnoreCase);

    /// <summary>The watts of the whole card or chip, best first. "GPU Core" is only a part of them, "GPU SoC" another.</summary>
    public static IReadOnlyList<string> PowerNames { get; } = ["GPU Package", "GPU Power", "GPU PPT"];

    /// <summary>The same, then the core's, for where the reading is called what it is.</summary>
    public static IReadOnlyList<string> PowerOrCoreNames { get; } = [.. PowerNames, CorePower];

    /// <summary>The core's watts have the name of its temperature.</summary>
    public const string CorePower = "GPU Core";

    /// <summary>AMD's name for how busy the memory is; NVIDIA's "GPU Memory" load is how full it is.</summary>
    public const string MemoryActivity = "GPU Memory Activity";

    /// <summary>
    /// What a sensor is called here. LibreHardwareMonitor has one name for two readings: the load "GPU Memory" is the memory in use
    /// on NVIDIA and Intel cards and its activity on AMD's. Versions up to 0.3.0 saved AMD's by that name.
    /// </summary>
    public static string ReadingName(string sensorId, SensorKind kind, string name)
    {
        ArgumentNullException.ThrowIfNull(sensorId);
        return kind == SensorKind.Load && name == "GPU Memory" && sensorId.Contains("/gpu-amd/", StringComparison.OrdinalIgnoreCase) ? MemoryActivity : name;
    }

    [GeneratedRegex(@"\((?:R|TM)\)", RegexOptions.IgnoreCase)]
    private static partial Regex MarksPattern();

    // Intel: all but the Arc cards (A770, B580), whose names have a letter and a number; Arc 140V and "Arc Graphics" are in the
    // processor. AMD: "Radeon Graphics", "Radeon R7 Graphics", "Radeon Vega 8 Graphics", three digits with an M (780M) and four with an
    // S (8060S); RX 7900M, RX 6800S and "RX 480 Graphics" are cards.
    [GeneratedRegex(@"\bIntel\b(?!.*\bArc\s+(?:Pro\s+)?[A-Z]\d)|\bRadeon\s+(?:Graphics|R\d\s+Graphics|(?:RX\s+)?Vega\s+\d{1,2}\b(?=.*\bGraphics\b)|\d{3}M\b|\d{4}S\b)", RegexOptions.IgnoreCase)]
    private static partial Regex IntegratedPattern();
}
