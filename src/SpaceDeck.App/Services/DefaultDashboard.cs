using SpaceDeck.App.ViewModels;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Model;

namespace SpaceDeck.App.Services;

/// <summary>
/// Builds the first dashboard from whatever hardware was detected, so it's useful before any editing: CPU/GPU
/// temperatures and loads up top, power/pump/system/memory/battery trends, then rails, fans and a temperature chart.
/// </summary>
/// <remarks>
/// Names differ by vendor and chip (Intel "CPU Package" vs AMD "Core (Tctl/Tdie)"; Nuvoton "Vcore" vs ITE
/// "CPU Vcore"), so each tile tries a list of known names, then falls back to any sensor of the right kind. With two
/// or more GPUs the discrete one leads (it has a temperature; integrated ones usually don't) and a second gets its own
/// tile. Laptops get battery tiles; boards without a Super I/O chip simply have no rails or fan tiles.
/// </remarks>
public static class DefaultDashboard
{
    /// <param name="topRows">How high the first row is; null = as the current look has it (<see cref="TopRowsOf"/> for one there already is).</param>
    /// <param name="as030">With the sensors 0.3.0 would have chosen: tells what is new on the PC from what is only chosen differently now.</param>
    /// <param name="keepsPump">A pump header where nothing has turned keeps its tile: it may still start.</param>
    public static DashboardDocument Create(IReadOnlyList<SensorItem> sensors, string name = "Main", int? topRows = null, bool as030 = false, bool keepsPump = false)
    {
        ArgumentNullException.ThrowIfNull(sensors);
        var doc = new DashboardDocument { Name = name };

        var gpus = GpusByImportance(sensors);
        if (as030)
        {
            gpus = [.. gpus.OrderByDescending(g => g.Any(s => s.Kind == SensorKind.Temperature))]; // any temperature came before all else
        }

        var gpu = gpus.FirstOrDefault() ?? new List<SensorItem>();
        var gpu2 = gpus.Skip(1).FirstOrDefault(g => g.Any(s => s.Kind == SensorKind.Temperature) && (as030 || !GpuNames.IsAmdIntegrated(g[0].GroupName)));

        var cpuTemp = Pick(sensors, HardwareKind.Cpu, SensorKind.Temperature, CpuTemperatureNames);
        var gpuTemp = Pick(gpu, HardwareKind.Gpu, SensorKind.Temperature, GpuTemperatureNames);

        // Null: the tile shows the sensor's own name. For a reading that was only found because the usual one is missing.
        static string? Titled(string title, SensorItem? sensor, params string[] names) =>
            sensor is null || names.Contains(sensor.OriginalName, StringComparer.OrdinalIgnoreCase) ? title : null;

        var cpuLoad = Pick(sensors, HardwareKind.Cpu, SensorKind.Load, ["CPU Total"]);
        var gpuLoad = Pick(gpu, HardwareKind.Gpu, SensorKind.Load, ["GPU Core", "D3D 3D"]);

        var gpuPower = Pick(gpu, HardwareKind.Gpu, SensorKind.Power, as030 ? ["GPU Package", "GPU Power", "GPU Core"] : [.. GpuNames.PowerOrCoreNames], anyFallback: as030);
        var hotSpot = Pick(gpu, HardwareKind.Gpu, SensorKind.Temperature, ["GPU Hot Spot"], anyFallback: false);

        // Row 0: headline numbers, 3 columns each. The new look's need three rows; the classic number would shrink in them.
        var top = topRows ?? (Themes.SkinManager.NewLook ? 3 : 4);
        var col = 0;
        foreach (var (title, sensor) in new[]
                 {
                     (cpuTemp?.OriginalName.Contains("Package", StringComparison.OrdinalIgnoreCase) == true ? "CPU package" : "CPU", cpuTemp),
                     (Titled("GPU core", gpuTemp, GpuTemperatureNames), gpuTemp),
                     (Titled("CPU load", cpuLoad, "CPU Total"), cpuLoad),
                     (Titled("GPU load", gpuLoad, "GPU Core", "D3D 3D"), gpuLoad),
                 })
        {
            if (sensor is not null)
            {
                doc.Tiles.Add(Tile(WidgetType.BigNumber, title, col, 0, 3, top, sensor));
                col += 3;
            }
        }

        // Below: secondary numbers with trends, 2 × 4 each.
        var memory = sensors.FirstOrDefault(s => s.HardwareKind == HardwareKind.Memory && s.Kind == SensorKind.Load && s.GroupName.Contains("Total", StringComparison.OrdinalIgnoreCase))
            ?? sensors.FirstOrDefault(s => s.HardwareKind == HardwareKind.Memory && s.Kind == SensorKind.Load);
        col = 0;
        var battery = sensors.FirstOrDefault(s => s.HardwareKind == HardwareKind.Battery && s.Kind == SensorKind.Level && s.OriginalName.Contains("Charge", StringComparison.OrdinalIgnoreCase))
            ?? sensors.FirstOrDefault(s => s.HardwareKind == HardwareKind.Battery && s.Kind == SensorKind.Level);
        var batteryRate = sensors.FirstOrDefault(s => s.HardwareKind == HardwareKind.Battery && s.Kind == SensorKind.Power);
        var pumps = Pumps(sensors);
        var pump = as030 ? pumps.FirstOrDefault() : PumpToShow(pumps) ?? (keepsPump ? pumps.FirstOrDefault() : null);
        var system = Pick(sensors, HardwareKind.SuperIo, SensorKind.Temperature, ["System", "Motherboard", "MB"], anyFallback: false)
            ?? (as030 ? null : Pick(sensors, HardwareKind.SuperIo, SensorKind.Temperature, ["System #1"], anyFallback: false) // Gigabyte
                ?? Pick(sensors, HardwareKind.EmbeddedController, SensorKind.Temperature, ["Motherboard"], anyFallback: false)); // ASUS
        foreach (var (title, sensor) in new[]
                 {
                     ("CPU power", Pick(sensors, HardwareKind.Cpu, SensorKind.Power, ["CPU Package", "Package"], anyFallback: false)),
                     (gpuPower?.OriginalName == GpuNames.CorePower ? "GPU core power" : "GPU power", gpuPower),
                     ("GPU hot spot", hotSpot == gpuTemp && !as030 ? null : hotSpot),
                     ("GPU 2", gpu2 is null ? null : Pick(gpu2, HardwareKind.Gpu, SensorKind.Temperature, GpuTemperatureNames, anyFallback: as030)),
                     ("Battery", battery),
                     ("Battery power", batteryRate),
                     (pump is not null && Themes.SkinManager.NewLook ? Core.Status.StatusNames.Pump(pump.HardwareKind) ?? "Pump" : "Pump", pump),
                     ("System", system),
                     ("Memory used", memory),
                 })
        {
            if (sensor is not null && col < GridLayout.Columns)
            {
                var tile = Tile(WidgetType.Sparkline, title, col, top, 2, 4, sensor);
                tile.ShowMinMax = false;
                doc.Tiles.Add(tile);
                col += 2;
            }
        }

        // Below those: rails · fans · temperature chart, 4 columns each.
        var rails = sensors.Where(s => s is { Kind: SensorKind.Voltage, HasNominal: true }).ToList();
        if (!as030 && rails.Find(s => !s.HasTolerance && s.HardwareKind == HardwareKind.SuperIo) is { } cmos)
        {
            rails.RemoveAll(s => s != cmos && !s.HasTolerance && s.HardwareKind == HardwareKind.SuperIo); // a second chip measures the same one again
        }

        var vcore = Pick(sensors, HardwareKind.SuperIo, SensorKind.Voltage, ["Vcore", "CPU Vcore", "CPU Core", "VCORE"], anyFallback: false)
            ?? sensors.FirstOrDefault(s => s is { Kind: SensorKind.Voltage, HardwareKind: HardwareKind.SuperIo }
                && s.OriginalName.Contains("Vcore", StringComparison.OrdinalIgnoreCase) && !s.OriginalName.Contains("SoC", StringComparison.OrdinalIgnoreCase))
            ?? Pick(sensors, HardwareKind.Cpu, SensorKind.Voltage, as030 ? ["CPU Core"] : CpuVoltageNames, anyFallback: false);
        if (vcore is not null && !rails.Contains(vcore))
        {
            rails.Add(vcore);
        }

        // Built before the first readings arrive, so every header is included; remove idle ones in edit mode. Eight at first, as most boards
        // have at most; one with more (MSI's X870 and B850: ten) shows all of its own.
        var headers = sensors.Count(s => s is { Kind: SensorKind.Fan, HardwareKind: HardwareKind.Motherboard or HardwareKind.SuperIo or HardwareKind.EmbeddedController });
        var fans = FanRow.Build(sensors)
            .OrderBy(r => r.Fan.HardwareKind == HardwareKind.Gpu)
            .ThenBy(r => !as030 && headers > MostFans && Sections.HasTurned(r.Fan) == false) // so many that some are surely empty: those last
            .Take(as030 ? MostFans : Math.Clamp(headers, MostFans, MostHeaders))
            .Select(r => r.Fan)
            .ToList();

        col = 0;
        if (rails.Count > 0)
        {
            doc.Tiles.Add(Tile(WidgetType.Rails, null, col, top + 4, 4, TileSpec.DefaultSize(WidgetType.Rails, rails.Count).RowSpan, [.. rails]));
            col += 4;
        }

        if (fans.Count > 0)
        {
            doc.Tiles.Add(Tile(WidgetType.Fans, null, col, top + 4, 4, TileSpec.DefaultSize(WidgetType.Fans, fans.Count).RowSpan, [.. fans]));
            col += 4;
        }

        var chartSensors = new[] { cpuTemp, gpuTemp }.OfType<SensorItem>().ToArray();
        if (chartSensors.Length > 0)
        {
            doc.Tiles.Add(Tile(WidgetType.Chart, "Temperatures", col, top + 4, GridLayout.Columns - col, 6, chartSensors));
        }

        foreach (var tile in doc.Tiles)
        {
            TileDevices.Remember(tile, sensors);
        }

        return doc;
    }

    private const int MostFans = 8;
    private const int MostHeaders = 12;

    /// <summary>Every sensor that the hardware calls a pump, in the order of the catalog: the motherboard's headers first.</summary>
    internal static IReadOnlyList<SensorItem> Pumps(IEnumerable<SensorItem> sensors) =>
        [.. sensors.Where(s => s.Kind == SensorKind.Fan && s.OriginalName.Contains("Pump", StringComparison.OrdinalIgnoreCase))];

    /// <summary>
    /// The pump that a tile or the tray shows: the first that turns or isn't read yet, else the cooler's own, else one that has stopped.
    /// Null when there are only headers where nothing has ever turned: many boards list one that is empty. Outside a start nobody
    /// waits for a reading any more, but a header that comes with the driver hasn't given its first one yet either.
    /// </summary>
    internal static SensorItem? PumpToShow(IReadOnlyList<SensorItem> pumps) =>
        pumps.FirstOrDefault(p => p.Value is null ? !p.HasDelivered || Sections.HasTurned(p) != false : p.Value > 0)
        ?? pumps.FirstOrDefault(p => p.HardwareKind == HardwareKind.Cooler)
        ?? pumps.FirstOrDefault(p => Sections.HasTurned(p) == true);

    /// <summary>How high the first row of a dashboard made by <see cref="Create"/> is; null when it has no tiles.</summary>
    internal static int? TopRowsOf(DashboardDocument made) =>
        made.Tiles.Find(t => t.Type == WidgetType.BigNumber)?.RowSpan
            ?? made.Tiles.Find(t => t.Type == WidgetType.Sparkline)?.Row
            ?? made.Tiles.FirstOrDefault()?.Row - 4; // only the lists and the chart, below both rows

    /// <summary>Name of the dashboard made the first time a cooler screen is turned on.</summary>
    public const string CoolerScreenName = CoolerScreenLayout.Name;

    /// <summary>
    /// The built-in cooler screen dashboard (<see cref="CoolerScreenLayout"/>): a screen layout for a
    /// <paramref name="width"/> × <paramref name="height"/> screen, filled with large numbers: the CPU temperature
    /// biggest, then the GPU and coolant temperatures and the pump. Sensors are picked by original name and kind;
    /// coolant and pump come from the cooler with the screen when it has them. Readings that are missing leave no gap.
    /// </summary>
    /// <param name="coolerHardwareId">The screen's hardware id, e.g. <c>lianli:/LianLi/0</c>.</param>
    public static DashboardDocument CreateCoolerScreen(IReadOnlyList<SensorItem> sensors, string? coolerHardwareId, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(sensors);
        var doc = CoolerScreenLayout.Create(PickForCooler(sensors, coolerHardwareId), width, height, Themes.SkinManager.NewLook);
        foreach (var tile in doc.Tiles)
        {
            TileDevices.Remember(tile, sensors);
        }

        return doc;
    }

    /// <summary>The processor, graphics card, coolant and pump a cooler screen shows.</summary>
    internal static CoolerScreenPicks PickForCooler(IEnumerable<SensorItem> sensors, string? coolerHardwareId) => CoolerScreenLayout.Pick(
        sensors.Select(s => new ScreenSensor(s.Id, s.HardwareId, s.HardwareKind, s.Kind, s.OriginalName, s.IsAdvanced, s.GroupName)).ToList(), coolerHardwareId);

    /// <summary>One of the ready-made dashboards of "New dashboard" for the sensors there are (<see cref="DashboardStarters"/>).</summary>
    public static StarterResult CreateStarter(DashboardStarter starter, IReadOnlyList<SensorItem> sensors, DashboardScreen? screen = null)
    {
        ArgumentNullException.ThrowIfNull(sensors);
        var facts = sensors.Select(s => new StarterSensor(s.Id, s.HardwareId, s.GroupName, s.HardwareKind, s.Kind, s.OriginalName, s.Name,
            s.IsHidden || s.IsAdvanced, Runs: s is { Kind: SensorKind.Fan, Value: > 0 },
            IsDriven: s.Duty is not null, HasTurned: s.Kind == SensorKind.Fan ? Sections.HasTurned(s) : null, HasDelivered: s.HasDelivered)).ToList();
        var result = DashboardStarters.Create(starter, facts, screen);
        foreach (var tile in result.Document.Tiles)
        {
            TileDevices.Remember(tile, sensors);
        }

        return result;
    }

    /// <summary>The temperature a processor is judged by: its cores take that one's limits in the new look.</summary>
    internal static SensorItem? CpuPackage(IReadOnlyList<SensorItem> sensors, string hardwareId) =>
        Pick([.. sensors.Where(s => s.HardwareId == hardwareId)], HardwareKind.Cpu, SensorKind.Temperature, CpuTemperatureNames, anyFallback: false);

    /// <summary>GPUs in order of importance (<see cref="GpuOrder"/>).</summary>
    internal static List<List<SensorItem>> GpusByImportance(IReadOnlyList<SensorItem> sensors) =>
        GpuOrder.MainFirst(sensors.Where(s => s.HardwareKind == HardwareKind.Gpu), s => new GpuSensor(s.HardwareId, s.GroupName, s.Kind, s.OriginalName));

    /// <summary>Intel first, then AMD (Zen: Tctl/Tdie), then generic names (one list, kept in Core).</summary>
    internal static readonly string[] CpuTemperatureNames = [.. CoolerScreenLayout.CpuTemperatureNames];

    /// <summary>The processor's own reading of its core voltage, where the board has none: Intel, AMD up to Zen 3, some Zen 4. Not a core's VID, which is only asked for.</summary>
    internal static readonly string[] CpuVoltageNames = ["CPU Core", "Core (SVI2 TFN)", "VDDCR"];

    internal static readonly string[] GpuTemperatureNames = [.. CoolerScreenLayout.GpuTemperatureNames];

    /// <summary>The first sensor matching a name in order; otherwise (with <paramref name="anyFallback"/>) any of that kind that isn't another part's.</summary>
    internal static SensorItem? Pick(IReadOnlyList<SensorItem> sensors, HardwareKind hardware, SensorKind kind, string[] names, bool anyFallback = true)
    {
        foreach (var name in names)
        {
            if (sensors.FirstOrDefault(s => s.HardwareKind == hardware && s.Kind == kind && s.OriginalName.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } match)
            {
                return match;
            }
        }

        return anyFallback ? sensors.FirstOrDefault(s => s.HardwareKind == hardware && s.Kind == kind && !s.IsAdvanced
            && !(hardware == HardwareKind.Cpu && kind == SensorKind.Temperature && CpuTemperatures.IsOtherPart(s.OriginalName))) : null;
    }

    private static TileSpec Tile(WidgetType type, string? title, int col, int row, int colSpan, int rowSpan, params SensorItem[] sensors) => new()
    {
        Type = type,
        Title = title,
        Col = col,
        Row = row,
        ColSpan = colSpan,
        RowSpan = rowSpan,
        Sensors = [.. sensors.Select(s => s.Id)],
    };
}
