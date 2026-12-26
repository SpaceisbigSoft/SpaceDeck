using SpaceDeck.Core.Model;
using SpaceDeck.Core.Status;

namespace SpaceDeck.Core.Dashboards;

/// <summary>What the cooler screen layout needs to know about a sensor (the app maps its live sensors to this).</summary>
/// <param name="OriginalName">The name the hardware reports (never the user's rename), so the picks recognize it.</param>
/// <param name="HardwareName">Tells a graphics card from graphics in the processor.</param>
/// <param name="ShownName">The user's own name, or the one shown (<see cref="PumpNames.IsPump"/>).</param>
public sealed record ScreenSensor(string Id, string HardwareId, HardwareKind HardwareKind, SensorKind Kind, string OriginalName, bool IsAdvanced, string HardwareName = "", string? ShownName = null);

/// <summary>The readings the built-in cooler screen layout shows, most important first; any may be missing.</summary>
public sealed record CoolerScreenPicks(ScreenSensor? Cpu, ScreenSensor? Gpu, ScreenSensor? Coolant, ScreenSensor? Pump);

/// <summary>
/// The built-in "Cooler screen" dashboard: a screen layout (<see cref="ScreenLayoutGrid"/>) whose tiles fill the whole
/// screen with large numbers, readable at arm's length on a 480 × 480 LCD: the CPU temperature biggest, then the GPU
/// and coolant temperatures and the pump speed. Readings that aren't there leave no gap: the others grow.
/// </summary>
public static class CoolerScreenLayout
{
    public const string Name = "Cooler screen";

    /// <summary>Intel first, then AMD (Zen: Tctl/Tdie), then generic names.</summary>
    public static IReadOnlyList<string> CpuTemperatureNames { get; } =
        ["CPU Package", "Core (Tctl/Tdie)", "Core (Tdie)", "Core (Tctl)", "CCDs Max (Tdie)", "Core Max", "Package", "CPU Core"];

    public static IReadOnlyList<string> GpuTemperatureNames { get; } = ["GPU Core", "GPU Temperature", "GPU Edge"];

    /// <summary>The graphics chip's own temperature, not that of its memory or its voltage converters.</summary>
    public static bool IsGpuTemperature(string name) => GpuTemperatureNames.Contains(name, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Picks the readings by original name and kind: the CPU and (discrete first) GPU temperature as on the main
    /// dashboard; coolant and pump from the cooler with the screen when it has them, else from any hardware.
    /// </summary>
    public static CoolerScreenPicks Pick(IReadOnlyList<ScreenSensor> sensors, string? coolerHardwareId)
    {
        ArgumentNullException.ThrowIfNull(sensors);
        var cooler = sensors.Where(s => s.HardwareId == coolerHardwareId).ToList();
        var gpu = GpuOrder.MainFirst(sensors.Where(s => s.HardwareKind == HardwareKind.Gpu), s => new GpuSensor(s.HardwareId, s.HardwareName, s.Kind, s.OriginalName)).FirstOrDefault() ?? [];

        var coolant = cooler.FirstOrDefault(s => s.Kind == SensorKind.Temperature && Has(s, "Coolant"))
            ?? cooler.FirstOrDefault(IsCoolant) // never just any temperature of the cooler: it may not be the liquid's
            ?? sensors.FirstOrDefault(s => s.Kind == SensorKind.Temperature && Has(s, "Coolant"))
            ?? sensors.FirstOrDefault(s => s.HardwareKind == HardwareKind.Cooler && IsCoolant(s));
        var pump = cooler.FirstOrDefault(IsPump)
            ?? sensors.FirstOrDefault(IsPump);

        return new CoolerScreenPicks(
            PickNamed(sensors, HardwareKind.Cpu, SensorKind.Temperature, CpuTemperatureNames),
            PickNamed([.. gpu.Where(s => IsGpuTemperature(s.OriginalName))], HardwareKind.Gpu, SensorKind.Temperature, GpuTemperatureNames),
            coolant,
            pump);
    }

    /// <summary>
    /// Where the tiles go for <paramref name="count"/> readings (most important first) on <paramref name="grid"/>: the
    /// first takes the top half or so, the rest share what's left; together they cover the whole area.
    /// </summary>
    public static IReadOnlyList<CellRect> Arrange(int count, ScreenLayoutGrid grid)
    {
        var columns = grid.Columns;
        var rows = grid.Rows;
        var half = columns / 2;
        var top = Math.Max(1, (int)Math.Round(rows * 5 / 11.0)); // 5 of 11 rows on the GA II LCD
        return count switch
        {
            <= 0 => [],
            1 => [new CellRect(0, 0, columns, rows)],
            2 => [new CellRect(0, 0, columns, rows - (rows / 2)), new CellRect(0, rows - (rows / 2), columns, rows / 2)],
            3 => [new CellRect(0, 0, columns, top), new CellRect(0, top, half, rows - top), new CellRect(half, top, columns - half, rows - top)],
            _ => ArrangeFour(columns, rows, top, half),
        };
    }

    /// <summary>The built-in layout for these readings, as a screen layout for a <paramref name="width"/> × <paramref name="height"/> screen.</summary>
    /// <param name="newLook">The coolant stands before the graphics card, which is named "GPU core" there; the pump says whose reading it is.</param>
    public static DashboardDocument Create(CoolerScreenPicks picks, int width, int height, bool newLook = false)
    {
        ArgumentNullException.ThrowIfNull(picks);
        var screen = new DashboardScreen
        {
            Width = Math.Clamp(width, 1, DashboardScreen.CoolerMaxSide),
            Height = Math.Clamp(height, 1, DashboardScreen.CoolerMaxSide),
        };
        var doc = new DashboardDocument { Name = Name, Screen = screen };

        var readings = new List<(string Title, ScreenSensor Sensor)>();
        if (picks.Cpu is { } cpu)
        {
            readings.Add((Has(cpu, "Package") ? "CPU package" : "CPU", cpu));
        }

        if (picks.Gpu is { } gpu)
        {
            readings.Add((newLook ? "GPU core" : "GPU", gpu));
        }

        if (picks.Coolant is { } coolant)
        {
            readings.Insert(newLook && picks.Gpu is not null ? readings.Count - 1 : readings.Count, ("Coolant", coolant));
        }

        if (picks.Pump is { } pump)
        {
            readings.Add((newLook ? Status.StatusNames.Pump(pump.HardwareKind) ?? "Pump" : "Pump", pump));
        }

        var cells = Arrange(readings.Count, ScreenLayoutGrid.For(screen));
        for (var i = 0; i < readings.Count && i < cells.Count; i++)
        {
            doc.Tiles.Add(new TileSpec
            {
                Type = WidgetType.BigNumber,
                Title = readings[i].Title,
                Col = cells[i].Col,
                Row = cells[i].Row,
                ColSpan = cells[i].ColSpan,
                RowSpan = cells[i].RowSpan,
                Sensors = [readings[i].Sensor.Id],
                ShowMinMax = false, // a small screen reads better with just the numbers
            });
        }

        return doc;
    }

    /// <summary>First: the top rows across. Then two side by side, then the last across the bottom.</summary>
    private static CellRect[] ArrangeFour(int columns, int rows, int top, int half)
    {
        var rest = rows - top;
        var middle = rest - (rest / 2);
        return
        [
            new CellRect(0, 0, columns, top),
            new CellRect(0, top, half, middle),
            new CellRect(half, top, columns - half, middle),
            new CellRect(0, top + middle, columns, rest - middle),
        ];
    }

    private static bool IsCoolant(ScreenSensor sensor) => StatusNames.IsCoolant(sensor.Kind, sensor.OriginalName);

    private static bool IsPump(ScreenSensor sensor) => sensor.Kind == SensorKind.Fan && PumpNames.IsPump(sensor.OriginalName, sensor.ShownName);

    private static bool Has(ScreenSensor sensor, string text) => sensor.OriginalName.Contains(text, StringComparison.OrdinalIgnoreCase);

    /// <summary>The first sensor matching a name in order; otherwise any non-advanced one of that kind that isn't another part's.</summary>
    private static ScreenSensor? PickNamed(IReadOnlyList<ScreenSensor> sensors, HardwareKind hardware, SensorKind kind, IReadOnlyList<string> names)
    {
        foreach (var name in names)
        {
            if (sensors.FirstOrDefault(s => s.HardwareKind == hardware && s.Kind == kind && s.OriginalName.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } match)
            {
                return match;
            }
        }

        return sensors.FirstOrDefault(s => s.HardwareKind == hardware && s.Kind == kind && !s.IsAdvanced
            && !(hardware == HardwareKind.Cpu && CpuTemperatures.IsOtherPart(s.OriginalName)));
    }
}
