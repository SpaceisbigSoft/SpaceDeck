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
public sealed record StarterSensor(string Id, string HardwareId, string HardwareName, HardwareKind HardwareKind, SensorKind Kind,
    string OriginalName, string Name, bool HasNominal = false, bool IsExtra = false, bool Runs = false);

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

    private static readonly string[] CoolantWords = ["Coolant", "Liquid", "Water"];

    /// <summary>One part of the PC as a section, and how many readings it has to show.</summary>
    private sealed record Part(string Section, string Name, int Rows, string? Hardware = null, string? HardwareName = null);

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
                Headroom(doc, sensors, big, cooling, memory, voltages, battery);
                break;
            case DashboardStarter.QuietRuler:
                Quiet(doc, sensors, big, cooling, memory, voltages, battery);
                break;
            default:
                ByPart(doc, sensors, big, [.. new[] { cooling, memory, voltages, battery }.OfType<Part>()], missing);
                break;
        }

        return result;
    }

    // ── The dashboards. The pixel heights are those of the approved pictures. ──

    private static void ByPart(DashboardDocument doc, IReadOnlyList<StarterSensor> sensors, List<Part> big, List<Part> small, List<string> missing)
    {
        // The heading and the three numbers, a line per eight cores, and Vcore. 7 rows hold 24 cores.
        var bigHeight = Math.Max(7, RowsFor(173 + (CoreGroupLines(sensors) * 20) + 26));
        var row = BigRows(doc, big, small, bigHeight, SmallRows, 0);
        row = PartRows(doc, small, row, SmallRows);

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

        static int SmallRows(Part part) => Math.Max(5, RowsFor(30 + (part.Rows * 26)));
    }

    private static void Headroom(DashboardDocument doc, IReadOnlyList<StarterSensor> sensors, List<Part> big, Part? cooling, Part? memory, Part? voltages, Part? battery)
    {
        doc.Tiles.Add(new TileSpec { Type = WidgetType.ActiveWarnings, ColSpan = 5, RowSpan = 2 });
        doc.Tiles.Add(new TileSpec { Type = WidgetType.ClosestToLimit, Col = 5, ColSpan = 7, RowSpan = 2 });
        if (cooling is not null)
        {
            big.Add(cooling);
        }

        // Every reading on a track of its own: about a row each.
        var row = PartRows(doc, big, 2, p => p == cooling ? Math.Max(10, p.Rows + 4) : 10);
        List<Part> small = [.. new[] { memory, voltages, battery }.OfType<Part>()];
        if (CoreMetric(sensors) is { } metric)
        {
            // The cores, with one or two parts beside them; what is left goes below.
            var beside = small.Take(2).ToList();
            var height = beside.Select(SmallRows).Append(Math.Max(6, RowsFor(40 + (CoreGroupLines(sensors) * 45)))).Max();
            doc.Tiles.Add(new TileSpec
            {
                Type = WidgetType.CoreMap, Metric = metric,
                Row = row, ColSpan = beside.Count == 0 ? GridLayout.Columns : 6, RowSpan = height,
            });
            AddRow(doc, beside, 6, 6, row, height);
            row += height;
            small.RemoveRange(0, beside.Count);
        }

        PartRows(doc, small, row, SmallRows);

        static int SmallRows(Part part) => Math.Max(6, part.Section == "voltages"
            ? RowsFor(80 + (part.Rows * 29))
            : RowsFor(150 + (Math.Max(0, part.Rows - 2) * 54))); // the total, then a stick each
    }

    private static void Quiet(DashboardDocument doc, IReadOnlyList<StarterSensor> sensors, List<Part> big, Part? cooling, Part? memory, Part? voltages, Part? battery)
    {
        doc.Tiles.Add(new TileSpec { Type = WidgetType.ActiveWarnings, ColSpan = GridLayout.Columns, RowSpan = 2 });
        List<Part> small = [.. new[] { cooling, memory, battery }.OfType<Part>()];

        // Three columns of cores under four boxes: 8 lines for 24 cores.
        var lines = (CoreCounts(sensors).Sum() + 2) / 3;
        var row = BigRows(doc, big, small, Math.Max(10, RowsFor(260 + (lines * 21))), SmallRows, 2);
        row = PartRows(doc, small, row, SmallRows);
        if (voltages is not null)
        {
            AddRow(doc, [voltages], 0, GridLayout.Columns, row, 2 + ((voltages.Rows + 5) / 6)); // six boxes a line
        }

        static int SmallRows(Part part) => Math.Max(6, part.Section == "cooling"
            ? RowsFor(165 + (Math.Max(0, part.Rows - 2) * 33))
            : RowsFor(180 + ((Math.Max(0, part.Rows - 2) + 1) / 2 * 90))); // two sticks beside each other
    }

    /// <summary>
    /// Processors and graphics cards two a row. The odd one gets a small part beside it (taken out of
    /// <paramref name="small"/>), or the whole row when there is none.
    /// </summary>
    private static int BigRows(DashboardDocument doc, List<Part> big, List<Part> small, int height, Func<Part, int> smallRows, int row)
    {
        foreach (var pair in big.Chunk(2))
        {
            List<Part> parts = [.. pair];
            var rowHeight = height;
            if (parts.Count == 1 && big.Count > 1 && small.Count > 0)
            {
                parts.Add(small[0]);
                small.RemoveAt(0);
                rowHeight = Math.Max(height, smallRows(parts[1]));
            }

            AddRow(doc, parts, 0, GridLayout.Columns, row, rowHeight);
            row += rowHeight;
        }

        return row;
    }

    /// <summary>Parts beside each other, up to three a row (four: two and two), each row as high as its longest part needs.</summary>
    private static int PartRows(DashboardDocument doc, IReadOnlyList<Part> parts, int row, Func<Part, int> rows)
    {
        for (var i = 0; i < parts.Count;)
        {
            var line = parts.Skip(i).Take(parts.Count - i == 4 ? 2 : 3).ToList();
            var height = line.Max(rows);
            AddRow(doc, line, 0, GridLayout.Columns, row, height);
            row += height;
            i += line.Count;
        }

        return row;
    }

    /// <summary>Parts that share the columns from <paramref name="col"/> on evenly.</summary>
    private static void AddRow(DashboardDocument doc, IReadOnlyList<Part> parts, int col, int columns, int row, int height)
    {
        for (var i = 0; i < parts.Count; i++)
        {
            var (from, to) = (columns * i / parts.Count, columns * (i + 1) / parts.Count);
            doc.Tiles.Add(new TileSpec
            {
                Type = WidgetType.Section,
                Section = parts[i].Section,
                Layout = SectionLayouts.Part,
                Hardware = parts[i].Hardware,
                HardwareName = parts[i].HardwareName,
                Col = col + from,
                Row = row,
                ColSpan = to - from,
                RowSpan = height,
            });
        }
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
            AddRow(doc, parts, 0, grid.Columns, 0, grid.Rows);
        }
        else
        {
            // The rows left over by dividing go to the parts with the most to show.
            var heights = parts.Select(_ => grid.Rows / parts.Count).ToArray();
            foreach (var i in Enumerable.Range(0, parts.Count).OrderByDescending(i => parts[i].Section is "cooling" or "memory" ? parts[i].Rows : 3).Take(grid.Rows % parts.Count))
            {
                heights[i]++;
            }

            var row = 0;
            for (var i = 0; i < parts.Count; i++)
            {
                AddRow(doc, [parts[i]], 0, grid.Columns, row, heights[i]);
                row += heights[i];
            }
        }

        foreach (var tile in doc.Tiles)
        {
            // Below the big number and its bar (128 px) a row with a bar takes 33 px.
            FitForScreen(tile, sensors, Math.Max(1, ((tile.RowSpan * GridLayout.RowPitchPx) - GridLayout.GapPx - 128) / 33), noRoom);
        }
    }

    /// <summary>Chooses the big number and at most <paramref name="room"/> rows below it.</summary>
    private static void FitForScreen(TileSpec tile, IReadOnlyList<StarterSensor> sensors, int room, List<string> noRoom)
    {
        switch (tile.Section)
        {
            case "cpu":
                tile.Rows = ["temp", "load", "power"];
                tile.BigRows = ["Temperature"];
                break;
            case "gpu":
                var hotSpot = sensors.Any(s => s.HardwareId == tile.Hardware && s.Kind == SensorKind.Temperature && Is(s, "GPU Hot Spot"));
                tile.Rows = [hotSpot ? "hotspot" : "temp", "load", "power", "vram"];
                tile.BigRows = [hotSpot ? "Hot spot" : "Temperature"];
                break;
            case "cooling":
                var coolant = Coolant(sensors) is not null;
                var pump = Pump(sensors) is not null;
                var fans = Fans(sensors).OrderByDescending(f => f.Runs).ToList(); // those that turn, in their order
                tile.Rows = ["coolant", "pump", "fans"];
                tile.BigRows = [coolant ? "Coolant" : pump ? "Pump" : fans[0].Name];
                var fanRoom = room - (coolant && pump ? 1 : 0) + (coolant || pump ? 0 : 1);
                var hidden = fans.Skip(Math.Max(0, fanRoom)).Select(f => f.Name).ToList();
                if (hidden.Count > 0)
                {
                    tile.HiddenRows = hidden;
                    noRoom.Add(hidden.Count == 1 ? "one fan" : $"{hidden.Count} fans");
                }

                break;
            case "memory":
                var fits = MemorySticks(sensors) <= room;
                var used = HasMemoryUsed(sensors);
                tile.Rows = !used ? ["temps"] : fits ? ["used", "temps"] : ["used"];
                tile.BigRows = used ? ["Used"] : [];
                if (used && !fits)
                {
                    noRoom.Add("memory stick temperatures");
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
            ? [new Part("cpu", "processor", 0)]
            : [.. all.Select(g => new Part("cpu", g.First().HardwareName, 0, g.Key, g.First().HardwareName))];
    }

    /// <summary>
    /// The main card, and further ones that report a temperature: graphics inside the processor report little, so beside
    /// a card they are left out.
    /// </summary>
    private static List<Part> GraphicsCards(IReadOnlyList<StarterSensor> sensors, List<string> leftOut)
    {
        var all = GpusByImportance(sensors).Where(g => g.Any(s => s.Kind is SensorKind.Temperature or SensorKind.Load or SensorKind.Power or SensorKind.SmallData)).ToList();
        var shown = all.Where((g, i) => i == 0 || g.Any(s => s.Kind == SensorKind.Temperature)).ToList();
        leftOut.AddRange(all.Except(shown).Select(g => g[0].HardwareName));
        return [.. shown.Select(g => new Part("gpu", g[0].HardwareName, 0, g[0].HardwareId, g[0].HardwareName))];
    }

    private static Part? Cooling(IReadOnlyList<StarterSensor> sensors)
    {
        var rows = (Coolant(sensors) is null ? 0 : 1) + (Pump(sensors) is null ? 0 : 1) + Fans(sensors).Count;
        return rows == 0 ? null : new Part("cooling", "cooling", rows);
    }

    private static Part? Memory(IReadOnlyList<StarterSensor> sensors)
    {
        var rows = MemorySticks(sensors) + (HasMemoryUsed(sensors) ? 2 : 0); // used and available
        return rows == 0 ? null : new Part("memory", "memory", rows);
    }

    private static Part? Voltages(IReadOnlyList<StarterSensor> sensors)
    {
        var rows = sensors.Count(s => s is { HardwareKind: HardwareKind.SuperIo, Kind: SensorKind.Voltage, IsExtra: false } && (s.HasNominal || Has(s, "CMOS")));
        return rows == 0 ? null : new Part("voltages", "voltages", rows);
    }

    private static Part? Battery(IReadOnlyList<StarterSensor> sensors) =>
        sensors.Any(s => s is { HardwareKind: HardwareKind.Battery, Kind: SensorKind.Level } && Has(s, "Charge")) ? new Part("battery", "battery", 3) : null;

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

    private static StarterSensor? Coolant(IReadOnlyList<StarterSensor> sensors)
    {
        var cooler = sensors.Where(s => s is { HardwareKind: HardwareKind.Cooler, Kind: SensorKind.Temperature }).ToList();
        return cooler.FirstOrDefault(s => CoolantWords.Any(w => Has(s, w))) ?? cooler.FirstOrDefault(s => !s.IsExtra);
    }

    /// <summary>The cooler's own pump speed before the motherboard's.</summary>
    private static StarterSensor? Pump(IReadOnlyList<StarterSensor> sensors) =>
        sensors.Where(s => s.Kind == SensorKind.Fan && Has(s, "Pump")).OrderByDescending(s => s.HardwareKind == HardwareKind.Cooler).FirstOrDefault();

    /// <summary>The fans of the case and the cooler; a graphics card's stand in its own section.</summary>
    private static List<StarterSensor> Fans(IReadOnlyList<StarterSensor> sensors) =>
        [.. sensors.Where(s => s is { Kind: SensorKind.Fan, IsExtra: false, HardwareKind: HardwareKind.SuperIo or HardwareKind.Cooler } && !Has(s, "Pump"))];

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

    /// <summary>Grid rows for this many pixels.</summary>
    private static int RowsFor(int height) => Math.Min(40, (height + GridLayout.GapPx + GridLayout.RowPitchPx - 1) / GridLayout.RowPitchPx);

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
