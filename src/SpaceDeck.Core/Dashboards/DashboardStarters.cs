using System.Text.RegularExpressions;
using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Dashboards;

/// <summary>What a new dashboard can start with.</summary>
public enum DashboardStarter
{
    ByPart,
    Headroom,
    QuietRuler,
    WideScreen,
    TallScreen,
    SquareScreen,
    Empty,
}

/// <summary>What the starters need to know about a sensor (the app maps its live sensors to this).</summary>
/// <param name="HardwareName">"NVIDIA GeForce RTX 3060 Ti".</param>
/// <param name="OriginalName">The name the hardware reports (never the user's rename), so the picks recognize it.</param>
/// <param name="Name">The name shown, which a section's rows for fans go by.</param>
/// <param name="HasNominal">A voltage rail with a known right value.</param>
/// <param name="IsExtra">Hidden by the user, or an advanced reading that sections leave out.</param>
/// <param name="Runs">A fan that turns now: it comes first where there is no room for all.</param>
/// <param name="IsDriven">A fan whose duty is known (<see cref="CoolingFan"/>).</param>
/// <param name="HasTurned">A fan that has been seen turning; null = not known yet.</param>
public sealed record StarterSensor(string Id, string HardwareId, string HardwareName, HardwareKind HardwareKind, SensorKind Kind,
    string OriginalName, string Name, bool HasNominal = false, bool IsExtra = false, bool Runs = false, bool IsDriven = false, bool? HasTurned = null);

/// <summary>A ready-made dashboard, and in words what it does without on this PC.</summary>
/// <param name="Missing">Parts it would show that this PC has no readings for.</param>
/// <param name="NoRoom">Parts of this PC that it leaves out.</param>
public sealed record StarterResult(DashboardDocument Document, IReadOnlyList<string> Missing, IReadOnlyList<string> NoRoom)
{
    /// <summary>"No readings on this PC for: graphics card, cooling."; empty when nothing is left out.</summary>
    public string LeftOutText => string.Join(' ', new[]
    {
        Missing.Count == 0 ? "" : $"No readings on this PC for: {string.Join(", ", Missing)}.",
        NoRoom.Count == 0 ? "" : $"Left out: {string.Join(", ", NoRoom)}.",
    }.Where(s => s.Length > 0));
}

/// <summary>
/// The ready-made dashboards of "New dashboard", built from the hardware that is there: a part without readings is left
/// out and the others take its place, so there are no holes and nothing is made up. Pure; sizes are in grid cells.
/// </summary>
public static partial class DashboardStarters
{
    /// <summary>The longest time a chart tile can show.</summary>
    private const int ChartSeconds = 3600;

    /// <summary>A small screen shows this many parts at most: more would be too small to read from a distance.</summary>
    private const int MaxScreenParts = 4;

    /// <summary>One part of the PC as a section.</summary>
    /// <param name="Readings">The rows it can show, each with the option that switches it on (<see cref="TileSpec.Rows"/>).</param>
    private sealed record Part(string Section, string Name, IReadOnlyList<(string Option, PartReading Row)> Readings, PartCoreCounts Cores, string? Hardware = null, string? HardwareName = null);

    /// <summary>The names in the dialog, which are also the names the new dashboards get.</summary>
    public static string NameOf(DashboardStarter starter) => starter switch
    {
        DashboardStarter.ByPart => "By part",
        DashboardStarter.Headroom => "Headroom",
        DashboardStarter.QuietRuler => "Quiet Ruler",
        DashboardStarter.WideScreen => "Wide small screen",
        DashboardStarter.TallScreen => "Tall small screen",
        DashboardStarter.SquareScreen => "Square cooler screen",
        _ => "Dashboard",
    };

    /// <summary>The screen a starter is made for; null = an ordinary dashboard.</summary>
    public static DashboardScreen? ScreenOf(DashboardStarter starter) => starter switch
    {
        DashboardStarter.WideScreen => new DashboardScreen { Width = 1920, Height = 480 },
        DashboardStarter.TallScreen => new DashboardScreen { Width = 480, Height = 1920 },
        DashboardStarter.SquareScreen => new DashboardScreen { Width = 480, Height = 480 },
        _ => null,
    };

    /// <param name="style">One of <see cref="DashboardStyles"/> for a screen starter; the others have their own.</param>
    public static StarterResult Create(DashboardStarter starter, IReadOnlyList<StarterSensor> sensors, string? style = null)
    {
        ArgumentNullException.ThrowIfNull(sensors);
        var doc = new DashboardDocument { Name = NameOf(starter), Screen = ScreenOf(starter) };
        doc.Style = starter switch
        {
            DashboardStarter.Headroom => DashboardStyles.Headroom,
            DashboardStarter.QuietRuler => DashboardStyles.QuietRuler,
            _ => doc.Screen is null ? null : DashboardStyles.Normalize(style),
        };
        var missing = new List<string>();
        var noRoom = new List<string>();
        var result = new StarterResult(doc, missing, noRoom);
        if (starter == DashboardStarter.Empty)
        {
            return result;
        }

        if (starter == DashboardStarter.SquareScreen)
        {
            Square(doc, sensors, missing);
            return result;
        }

        var cpus = Processors(sensors);
        var gpus = GraphicsCards(sensors, noRoom);
        var cooling = Cooling(sensors);
        var memory = Memory(sensors);
        var battery = Battery(sensors); // laptops; a desktop doesn't miss it
        AddMissing(missing, (cpus.Count == 0, "processor"), (gpus.Count == 0, "graphics card"), (cooling is null, "cooling"), (memory is null, "memory"));
        if (doc.Screen is not null)
        {
            Screen(doc, sensors, cpus, gpus, cooling, memory, battery, noRoom);
            return result;
        }

        var voltages = Voltages(sensors);
        AddMissing(missing, (voltages is null, "voltages"));
        List<Part> big = [.. cpus, .. gpus];
        switch (starter)
        {
            case DashboardStarter.Headroom:
                Headroom(doc, sensors, cpus, gpus, cooling, memory, voltages, battery);
                break;
            case DashboardStarter.QuietRuler:
                Quiet(doc, big, cooling, memory, voltages, battery);
                break;
            default:
                ByPart(doc, sensors, big, [.. new[] { cooling, memory, voltages, battery }.OfType<Part>()], missing);
                break;
        }

        return result;
    }

    // ── The dashboards. Every part is as high as its rows need (PartHeight); the least heights are those of the pictures. ──

    private static void ByPart(DashboardDocument doc, IReadOnlyList<StarterSensor> sensors, List<Part> big, List<Part> small, List<string> missing)
    {
        var row = BigRows(doc, big, small, 7, 0);
        row = PartRows(doc, small, row, 5);

        var temperatures = sensors.Where(s => s.HardwareKind == HardwareKind.Cpu).GroupBy(s => s.HardwareId)
            .Select(g => Pick(g, HardwareKind.Cpu, SensorKind.Temperature, CoolerScreenLayout.CpuTemperatureNames))
            .Concat(big.Where(p => p.Section == "gpu").Select(p => HotSpot([.. sensors.Where(s => s.HardwareId == p.Hardware)])))
            .OfType<StarterSensor>().ToList();
        if (temperatures.Count == 0)
        {
            missing.Add("temperature chart");
            return;
        }

        doc.Tiles.Add(new TileSpec
        {
            Type = WidgetType.Chart,
            Title = "Temperatures",
            Row = row,
            ColSpan = GridLayout.Columns,
            RowSpan = 4,
            Sensors = [.. temperatures.Select(s => s.Id)],
            WindowSeconds = ChartSeconds,
        });
    }

    private static void Headroom(DashboardDocument doc, IReadOnlyList<StarterSensor> sensors, List<Part> cpus, List<Part> gpus, Part? cooling, Part? memory, Part? voltages, Part? battery)
    {
        doc.Tiles.Add(new TileSpec { Type = WidgetType.ActiveWarnings, ColSpan = 5, RowSpan = 3 });
        doc.Tiles.Add(new TileSpec { Type = WidgetType.ClosestToLimit, Col = 5, ColSpan = 7, RowSpan = 3 });
        List<Part> big = [.. cpus, .. gpus, .. new[] { cooling }.OfType<Part>()];

        // A processor's cores have a panel of their own; the map stands in for several processors, or with only loads.
        var hasPanel = cpus.Count == 1 && cpus[0].Cores.Counts.Count > 0;
        var row = PartRows(doc, big, 3, 10, (tile, part) =>
        {
            // The large temperature with every reading on its track; the graphics card's memory card is large enough.
            tile.BigRows = part.Section switch { "cpu" => ["Temperature"], "gpu" => [], _ => null };
            if (part.Section == "cpu" && hasPanel && !part.Cores.HaveTemperatures)
            {
                tile.Rows = ["name", "temp", "load", "power", "vcore"]; // without a chart to draw it would show the same cells
            }
        });
        List<Part> small = [.. new[] { memory, voltages, battery }.OfType<Part>()];
        if (CoreMetric(sensors) is { } metric)
        {
            // The cores, with one or two parts beside them; what is left goes below.
            var beside = small.Take(2).ToList();
            var cores = hasPanel
                ? new TileSpec
                {
                    Type = WidgetType.Section, Section = "cpu", Layout = SectionLayouts.Part, Title = cpus[0].Cores.HaveTemperatures ? "Cores: MHz, temperature, peak" : "Cores: MHz",
                    Rows = ["core_clock", "core_temp"],
                }
                : new TileSpec { Type = WidgetType.CoreMap, Metric = metric };
            (cores.Row, cores.ColSpan) = (row, beside.Count == 0 ? GridLayout.Columns : 6);
            var height = hasPanel ? RowsOf(cores, cpus[0], doc.Style) : PartHeight.RowsFor(40 + (CoreGroupLines(sensors) * 45));
            doc.Tiles.Add(cores);
            cores.RowSpan = AddRow(doc, beside, 6, 6, row, Math.Max(6, height));
            row += cores.RowSpan;
            small.RemoveRange(0, beside.Count);
        }

        PartRows(doc, small, row, 6);
    }

    private static void Quiet(DashboardDocument doc, List<Part> big, Part? cooling, Part? memory, Part? voltages, Part? battery)
    {
        doc.Tiles.Add(new TileSpec { Type = WidgetType.ActiveWarnings, ColSpan = GridLayout.Columns, RowSpan = 2 });
        List<Part> small = [.. new[] { cooling, memory, battery }.OfType<Part>()];
        var row = BigRows(doc, big, small, 10, 2);
        row = PartRows(doc, small, row, 6);
        if (voltages is not null)
        {
            AddRow(doc, [voltages], 0, GridLayout.Columns, row, 3);
        }
    }

    /// <summary>
    /// Processors and graphics cards two a row. The odd one gets a small part beside it (taken out of
    /// <paramref name="small"/>), or the whole row when there is none.
    /// </summary>
    private static int BigRows(DashboardDocument doc, List<Part> big, List<Part> small, int least, int row)
    {
        foreach (var pair in big.Chunk(2))
        {
            List<Part> parts = [.. pair];
            if (parts.Count == 1 && big.Count > 1 && small.Count > 0)
            {
                parts.Add(small[0]);
                small.RemoveAt(0);
            }

            row += AddRow(doc, parts, 0, GridLayout.Columns, row, least);
        }

        return row;
    }

    /// <summary>Parts beside each other, up to three a row (four: two and two), each row as high as its longest part needs.</summary>
    private static int PartRows(DashboardDocument doc, IReadOnlyList<Part> parts, int row, int least, Action<TileSpec, Part>? change = null)
    {
        for (var i = 0; i < parts.Count;)
        {
            var line = parts.Skip(i).Take(parts.Count - i == 4 ? 2 : 3).ToList();
            row += AddRow(doc, line, 0, GridLayout.Columns, row, least, change);
            i += line.Count;
        }

        return row;
    }

    /// <summary>Parts that share the columns from <paramref name="col"/> on evenly, as high as the longest needs; returns that height.</summary>
    private static int AddRow(DashboardDocument doc, IReadOnlyList<Part> parts, int col, int columns, int row, int least, Action<TileSpec, Part>? change = null)
    {
        var tiles = new List<TileSpec>();
        var height = least;
        for (var i = 0; i < parts.Count; i++)
        {
            var (from, to) = (columns * i / parts.Count, columns * (i + 1) / parts.Count);
            var tile = new TileSpec
            {
                Type = WidgetType.Section,
                Section = parts[i].Section,
                Layout = SectionLayouts.Part,
                Hardware = parts[i].Hardware,
                HardwareName = parts[i].HardwareName,
                Col = col + from,
                Row = row,
                ColSpan = to - from,
            };
            change?.Invoke(tile, parts[i]);
            height = Math.Max(height, RowsOf(tile, parts[i], doc.Style));
            tiles.Add(tile);
        }

        foreach (var tile in tiles)
        {
            tile.RowSpan = height;
            doc.Tiles.Add(tile);
        }

        return height;
    }

    /// <summary>The grid rows a part needs with the tile's choices and at its width.</summary>
    private static int RowsOf(TileSpec tile, Part part, string? style) => PartHeight.RowsFor(HeightOf(tile, part, style));

    private static int HeightOf(TileSpec tile, Part part, string? style)
    {
        bool IsOn(string option) => tile.Rows?.Contains(option) != false;
        var cores = tile.Section == "cpu" && (IsOn("core_clock") || IsOn("core_temp")) ? part.Cores : PartCoreCounts.None;
        return PartHeight.Of(style, tile, [.. part.Readings.Where(r => IsOn(r.Option) && tile.HiddenRows?.Contains(r.Row.Key) != true).Select(r => r.Row)], cores);
    }

    /// <summary>One big number and a few rows per part, side by side on a wide screen and below each other on a tall one.</summary>
    private static void Screen(DashboardDocument doc, IReadOnlyList<StarterSensor> sensors, List<Part> cpus, List<Part> gpus, Part? cooling, Part? memory, Part? battery, List<string> noRoom)
    {
        // The main ones first; the battery or a second card only where there is room.
        List<Part> all = [.. cpus, .. gpus, .. new[] { cooling, memory, battery }.OfType<Part>()];
        var chosen = new[] { cpus.FirstOrDefault(), gpus.FirstOrDefault(), cooling, memory, battery }.OfType<Part>()
            .Concat(gpus.Skip(1)).Concat(cpus.Skip(1)).Take(MaxScreenParts).ToList();
        noRoom.AddRange(all.Where(p => !chosen.Contains(p)).Select(p => p.Name));
        List<Part> parts = [.. all.Where(chosen.Contains)];
        if (parts.Count == 0)
        {
            return;
        }

        var grid = ScreenLayoutGrid.For(doc.Screen!);
        if (doc.Screen!.Width > doc.Screen.Height)
        {
            AddRow(doc, parts, 0, grid.Columns, 0, 1);
            doc.Tiles.ForEach(t => t.RowSpan = grid.Rows);
        }
        else
        {
            // The rows left over by dividing go to the parts with the most to show.
            var heights = parts.Select(_ => grid.Rows / parts.Count).ToArray();
            foreach (var i in Enumerable.Range(0, parts.Count).OrderByDescending(i => parts[i].Section is "cooling" or "memory" ? parts[i].Readings.Count : 3).Take(grid.Rows % parts.Count))
            {
                heights[i]++;
            }

            var row = 0;
            for (var i = 0; i < parts.Count; i++)
            {
                AddRow(doc, [parts[i]], 0, grid.Columns, row, 1);
                doc.Tiles[^1].RowSpan = heights[i];
                row += heights[i];
            }
        }

        for (var i = 0; i < parts.Count; i++)
        {
            FitForScreen(doc.Tiles[i], parts[i], sensors, doc.Style, noRoom);
        }
    }

    /// <summary>Chooses the big number and as many rows below it as the tile has room for in this style.</summary>
    private static void FitForScreen(TileSpec tile, Part part, IReadOnlyList<StarterSensor> sensors, string? style, List<string> noRoom)
    {
        bool Fits() => HeightOf(tile, part, style) <= PartHeight.PixelsOf(tile.RowSpan);

        // Leaves out one row after the other until the rest fits.
        void Shorten(params (string Option, string Name)[] rows)
        {
            foreach (var (option, name) in rows)
            {
                if (Fits())
                {
                    return;
                }

                if (tile.Rows!.Remove(option) && part.Readings.Any(r => r.Option == option))
                {
                    noRoom.Add(name);
                }
            }
        }

        switch (tile.Section)
        {
            case "cpu":
                tile.Rows = ["temp", "load", "power"];
                tile.BigRows = ["Temperature"];
                Shorten(("power", "processor power"), ("load", "processor load"));
                break;
            case "gpu":
                var hotSpot = part.Readings.Any(r => r.Option == "hotspot");
                tile.Rows = [hotSpot ? "hotspot" : "temp", "load", "power", "vram"];
                tile.BigRows = [hotSpot ? "Hot spot" : "Temperature"];
                Shorten(("power", "graphics card power"), ("vram", "graphics memory"), ("load", "graphics card load"));
                break;
            case "cooling":
                var fans = part.Readings.Where(r => r.Option == "fans").Select(r => r.Row.Key).ToList();
                tile.Rows = ["coolant", "pump", "fans"];
                tile.BigRows = [part.Readings.Any(r => r.Option == "coolant") ? "Coolant" : part.Readings.Any(r => r.Option == "pump") ? "Pump" : fans[0]];

                // Those that turn stay longest, in their order.
                var hidden = new List<string>();
                foreach (var fan in fans.Where(f => f != tile.BigRows[0]).OrderByDescending(f => sensors.Any(s => s.Kind == SensorKind.Fan && s.Name == f && s.Runs)).Reverse().ToList())
                {
                    if (Fits())
                    {
                        break;
                    }

                    hidden.Insert(0, fan);
                    tile.HiddenRows = hidden;
                }

                if (hidden.Count > 0)
                {
                    noRoom.Add(hidden.Count == 1 ? "one fan" : $"{hidden.Count} fans");
                }

                break;
            case "memory":
                var used = part.Readings.Any(r => r.Option == "used");
                tile.Rows = used ? ["used", "temps"] : ["temps"];
                tile.BigRows = used ? ["Used"] : [];
                if (used)
                {
                    Shorten(("temps", "memory stick temperatures"));
                }

                break;
            case "battery":
                tile.BigRows = ["Charge"];
                break;
        }
    }

    /// <summary>The processor biggest, then the graphics card and the coolant, then the pump, as numbers that fill their tiles.</summary>
    private static void Square(DashboardDocument doc, IReadOnlyList<StarterSensor> sensors, List<string> missing)
    {
        var cpu = Pick(sensors, HardwareKind.Cpu, SensorKind.Temperature, CoolerScreenLayout.CpuTemperatureNames);
        var gpu = HotSpot(GpusByImportance(sensors).FirstOrDefault() ?? []);
        var coolant = Coolant(sensors);
        var pump = Pump(sensors);
        AddMissing(missing, (cpu is null, "processor temperature"), (gpu is null, "graphics card temperature"), (coolant is null, "coolant"), (pump is null, "pump"));
        var gpuTitle = gpu is not null && Is(gpu, "GPU Hot Spot") ? "GPU hot spot" : "GPU";
        var readings = new (string Title, StarterSensor? Sensor)[] { ("CPU", cpu), (gpuTitle, gpu), ("Coolant", coolant), ("Pump", pump) }
            .Where(r => r.Sensor is not null).ToList();
        var cells = CoolerScreenLayout.Arrange(readings.Count, ScreenLayoutGrid.For(doc.Screen!));
        for (var i = 0; i < readings.Count; i++)
        {
            doc.Tiles.Add(new TileSpec
            {
                Type = WidgetType.BigNumber,
                Title = readings[i].Title,
                Col = cells[i].Col,
                Row = cells[i].Row,
                ColSpan = cells[i].ColSpan,
                RowSpan = cells[i].RowSpan,
                Sensors = [readings[i].Sensor!.Id],
                ShowMinMax = false,
            });
        }
    }

    // ── What this PC has. The picks follow the app's Sections. ──

    private static List<Part> Processors(IReadOnlyList<StarterSensor> sensors)
    {
        var all = sensors.Where(s => s.HardwareKind == HardwareKind.Cpu).GroupBy(s => s.HardwareId)
            .Where(g => g.Any(s => s.Kind is SensorKind.Temperature or SensorKind.Load or SensorKind.Power or SensorKind.Clock)).ToList();

        // A single one stays automatic, so it is still right after the processor was changed.
        return all.Count == 1
            ? [Processor([.. all[0]], sensors, "processor", null)]
            : [.. all.Select(g => Processor([.. g], sensors, g.First().HardwareName, g.Key))];
    }

    private static Part Processor(List<StarterSensor> cpu, IReadOnlyList<StarterSensor> sensors, string name, string? hardware)
    {
        var temperatures = Cores(cpu, SensorKind.Temperature);
        var cores = new PartCoreCounts(temperatures.Count > 0 || Cores(cpu, SensorKind.Clock).Count > 0 ? CoreCounts(cpu) : [], temperatures.Count > 0);
        var hasVcore = sensors.Any(s => s.Kind == SensorKind.Voltage && !s.HasNominal
            && (s.HardwareKind == HardwareKind.SuperIo ? Is(s, "Vcore") || Is(s, "CPU Vcore") || Is(s, "CPU Core") : s.HardwareId == cpu[0].HardwareId && (Is(s, "CPU Core") || Is(s, "Core (SVI2 TFN)"))));
        return new Part("cpu", name,
            Rows(cpu[0].HardwareKind,
                ("temp", "Temperature", SensorKind.Temperature, cpu.Any(s => s.Kind == SensorKind.Temperature)),
                ("load", "Load", SensorKind.Load, cpu.Any(s => s.Kind == SensorKind.Load)),
                ("power", "Power", SensorKind.Power, cpu.Any(s => s.Kind == SensorKind.Power)),
                ("vcore", "Vcore", SensorKind.Voltage, hasVcore)),
            cores, hardware, hardware is null ? null : cpu[0].HardwareName);
    }

    private static List<(string, PartReading)> Rows(HardwareKind hardware, params (string Option, string Key, SensorKind Kind, bool IsThere)[] rows) =>
        [.. rows.Where(r => r.IsThere).Select(r => (r.Option, new PartReading(r.Key, r.Kind, hardware, HasTotal: true)))];

    /// <summary>
    /// The main card, and further ones that report a temperature: graphics inside the processor report little, so beside
    /// a card they are left out.
    /// </summary>
    private static List<Part> GraphicsCards(IReadOnlyList<StarterSensor> sensors, List<string> leftOut)
    {
        var all = GpusByImportance(sensors).Where(g => g.Any(s => s.Kind is SensorKind.Temperature or SensorKind.Load or SensorKind.Power or SensorKind.SmallData)).ToList();
        var shown = all.Where((g, i) => i == 0 || g.Any(s => s.Kind == SensorKind.Temperature)).ToList();
        leftOut.AddRange(all.Except(shown).Select(g => g[0].HardwareName));
        return [.. shown.Select(g => new Part("gpu", g[0].HardwareName, CardRows(g), PartCoreCounts.None, g[0].HardwareId, g[0].HardwareName))];
    }

    private static List<(string, PartReading)> CardRows(List<StarterSensor> card)
    {
        bool Any(SensorKind kind) => card.Any(s => s.Kind == kind);
        return Rows(HardwareKind.Gpu,
            ("temp", "Temperature", SensorKind.Temperature, Any(SensorKind.Temperature)),
            ("hotspot", "Hot spot", SensorKind.Temperature, card.Any(s => s.Kind == SensorKind.Temperature && Is(s, "GPU Hot Spot"))),
            ("load", "Load", SensorKind.Load, Any(SensorKind.Load)),
            ("vram", "VRAM used", SensorKind.SmallData, card.Any(s => s.Kind == SensorKind.SmallData && (Is(s, "GPU Memory Used") || Is(s, "D3D Dedicated Memory Used")))),
            ("power", "Power", SensorKind.Power, Any(SensorKind.Power)),
            ("fan", "Fan", SensorKind.Fan, Any(SensorKind.Fan) || Any(SensorKind.Control)),
            ("core_clock", "Core clock", SensorKind.Clock, Any(SensorKind.Clock)),
            ("mem_clock", "Memory clock", SensorKind.Clock, card.Any(s => s.Kind == SensorKind.Clock && Is(s, "GPU Memory"))));
    }

    /// <summary>The coolant, the pump and the driven fans, as the section finds them: without headers where nothing turns.</summary>
    private static Part? Cooling(IReadOnlyList<StarterSensor> sensors)
    {
        var fans = sensors.Where(s => s is { Kind: SensorKind.Fan, IsExtra: false } && s.HardwareKind != HardwareKind.Gpu).ToList();
        var chosen = CoolingParts.Choose([.. fans.Select(f => new CoolingFan(f.OriginalName, f.HardwareKind == HardwareKind.Cooler, f.IsDriven, f.HasTurned))]);
        List<(string, PartReading)> rows = [];
        if (Coolant(sensors) is { } coolant)
        {
            rows.Add(("coolant", new PartReading("Coolant", SensorKind.Temperature, coolant.HardwareKind)));
        }

        if (chosen.Pump is { } pump)
        {
            rows.Add(("pump", new PartReading("Pump", SensorKind.Fan, fans[pump].HardwareKind)));
        }

        rows.AddRange(chosen.Fans.Select(i => ("fans", new PartReading(fans[i].Name, SensorKind.Fan, fans[i].HardwareKind))));
        return rows.Count == 0 ? null : new Part("cooling", "cooling", rows, PartCoreCounts.None);
    }

    private static Part? Memory(IReadOnlyList<StarterSensor> sensors)
    {
        List<(string, PartReading)> rows =
        [
            .. HasMemoryUsed(sensors) ? Rows(HardwareKind.Memory, ("used", "Used", SensorKind.Data, true), ("free", "Available", SensorKind.Data, true)) : [],
            .. Enumerable.Range(1, MemorySticks(sensors)).Select(n => ("temps", new PartReading($"Module {n}", SensorKind.Temperature, HardwareKind.Memory))),
        ];
        return rows.Count == 0 ? null : new Part("memory", "memory", rows, PartCoreCounts.None);
    }

    private static Part? Voltages(IReadOnlyList<StarterSensor> sensors)
    {
        var rails = sensors.Where(s => s is { Kind: SensorKind.Voltage, HasNominal: true, IsExtra: false }).ToList();
        if (rails.Any(s => s.HardwareKind != HardwareKind.Psu))
        {
            rails.RemoveAll(s => s.HardwareKind == HardwareKind.Psu); // the same rails again
        }

        // Only whether it is the battery matters here, not the value itself.
        List<(string, PartReading)> rows = [.. rails.Where(s => !IsCmos(s)).Select(s => ("rails", new PartReading(s.Name, SensorKind.Voltage, s.HardwareKind, Nominal: 12)))];
        if (rails.Any(IsCmos))
        {
            rows.Add(("battery", new PartReading(PartRules.CmosBattery, SensorKind.Voltage, HardwareKind.SuperIo, Nominal: 3)));
        }

        return rows.Count == 0 ? null : new Part("voltages", "voltages", rows, PartCoreCounts.None);

        static bool IsCmos(StarterSensor s) => Has(s, "CMOS") || Has(s, "VBAT") || Has(s, "Battery");
    }

    private static Part? Battery(IReadOnlyList<StarterSensor> sensors) =>
        sensors.Any(s => s is { HardwareKind: HardwareKind.Battery, Kind: SensorKind.Level } && Has(s, "Charge"))
            ? new Part("battery", "battery",
                Rows(HardwareKind.Battery, ("charge", "Charge", SensorKind.Level, true), ("rate", "Rate", SensorKind.Power, true), ("time", "Time left", SensorKind.TimeSpan, true)), PartCoreCounts.None)
            : null;

    private static List<List<StarterSensor>> GpusByImportance(IReadOnlyList<StarterSensor> sensors) =>
        [.. sensors.Where(s => s.HardwareKind == HardwareKind.Gpu)
            .GroupBy(s => s.HardwareId)
            .OrderByDescending(g => g.Any(s => s.Kind == SensorKind.Temperature))
            .ThenByDescending(g => g.Count())
            .Select(g => g.ToList())];

    /// <summary>A card's hot spot, or its temperature when it reports none.</summary>
    private static StarterSensor? HotSpot(List<StarterSensor> card) =>
        card.FirstOrDefault(s => s.Kind == SensorKind.Temperature && Is(s, "GPU Hot Spot"))
        ?? Pick(card, HardwareKind.Gpu, SensorKind.Temperature, CoolerScreenLayout.GpuTemperatureNames);

    /// <summary>The coolant's own temperature; another one of the cooler may not be the liquid's.</summary>
    private static StarterSensor? Coolant(IReadOnlyList<StarterSensor> sensors) =>
        sensors.Where(s => s is { Kind: SensorKind.Temperature, IsExtra: false, HardwareKind: HardwareKind.Cooler or HardwareKind.SuperIo or HardwareKind.EmbeddedController } && CoolingParts.IsCoolant(s.OriginalName))
            .OrderBy(s => s.HardwareKind == HardwareKind.Cooler ? 0 : 1).FirstOrDefault();

    /// <summary>The cooler's own pump speed before the motherboard's.</summary>
    private static StarterSensor? Pump(IReadOnlyList<StarterSensor> sensors) =>
        sensors.Where(s => s.Kind == SensorKind.Fan && Has(s, "Pump")).OrderByDescending(s => s.HardwareKind == HardwareKind.Cooler).FirstOrDefault();

    private static bool HasMemoryUsed(IReadOnlyList<StarterSensor> sensors) =>
        sensors.Any(s => s is { HardwareKind: HardwareKind.Memory, Kind: SensorKind.Data } && Has(s, "Used") && !s.HardwareName.Contains("Virtual", StringComparison.OrdinalIgnoreCase));

    private static int MemorySticks(IReadOnlyList<StarterSensor> sensors) =>
        sensors.Where(s => s is { HardwareKind: HardwareKind.Memory, Kind: SensorKind.Temperature, IsExtra: false }).Select(s => s.HardwareId).Distinct().Count();

    // "P-Core #1", "CPU Core #1", "Core #1"; not the threads.
    [GeneratedRegex(@"^(?:CPU )?(?:(?<type>[PE])-)?Core #[0-9]{1,5}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CoreName();

    private static List<StarterSensor> Cores(IReadOnlyList<StarterSensor> sensors, SensorKind kind) =>
        [.. sensors.Where(s => s.HardwareKind == HardwareKind.Cpu && s.Kind == kind && CoreName().IsMatch(s.OriginalName))];

    /// <summary>What the core map shows: temperatures where the processor has them, else clocks, else load; null = no cores.</summary>
    private static string? CoreMetric(IReadOnlyList<StarterSensor> sensors) =>
        Cores(sensors, SensorKind.Temperature).Count > 0 ? "temperature"
        : Cores(sensors, SensorKind.Clock).Count > 0 ? "clock"
        : Cores(sensors, SensorKind.Load).Count > 0 ? "load" : null;

    /// <summary>How many cores of each kind the processor has (of several processors, the one with the most).</summary>
    private static List<int> CoreCounts(IReadOnlyList<StarterSensor> sensors)
    {
        var cores = new[] { SensorKind.Temperature, SensorKind.Clock, SensorKind.Load }.Select(k => Cores(sensors, k)).FirstOrDefault(c => c.Count > 0) ?? [];
        return cores.GroupBy(s => s.HardwareId).OrderByDescending(g => g.Count()).FirstOrDefault() is { } largest
            ? [.. largest.GroupBy(s => CoreName().Match(s.OriginalName).Groups["type"].Value.ToUpperInvariant()).Select(g => g.Count())]
            : [];
    }

    /// <summary>Lines of eight cores, and a heading for each kind.</summary>
    private static int CoreGroupLines(IReadOnlyList<StarterSensor> sensors) => CoreCounts(sensors).Sum(n => 1 + ((n + 7) / 8));

    private static void AddMissing(List<string> missing, params (bool IsMissing, string Name)[] parts) =>
        missing.AddRange(parts.Where(p => p.IsMissing).Select(p => p.Name));

    private static StarterSensor? Pick(IEnumerable<StarterSensor> sensors, HardwareKind hardware, SensorKind kind, IReadOnlyList<string> names)
    {
        var all = sensors.Where(s => s.HardwareKind == hardware && s.Kind == kind).ToList();
        return names.Select(n => all.FirstOrDefault(s => Is(s, n))).FirstOrDefault(s => s is not null) ?? all.FirstOrDefault(s => !s.IsExtra);
    }

    private static bool Is(StarterSensor sensor, string name) => sensor.OriginalName.Equals(name, StringComparison.OrdinalIgnoreCase);

    private static bool Has(StarterSensor sensor, string text) => sensor.OriginalName.Contains(text, StringComparison.OrdinalIgnoreCase);
}
