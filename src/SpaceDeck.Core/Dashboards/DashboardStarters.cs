using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Dashboards;

/// <summary>What a new dashboard can start with.</summary>
public enum DashboardStarter
{
    WideScreen,
    TallScreen,
    SquareScreen,
    Empty,

    /// <summary>"All devices": a <see cref="WidgetType.Devices"/> tile for each.</summary>
    AllDevices,
}

/// <summary>What the starters need to know about a sensor (the app maps its live sensors to this).</summary>
/// <param name="HardwareName">"NVIDIA GeForce RTX 3060 Ti".</param>
/// <param name="OriginalName">The name the hardware reports (never the user's rename), so the picks recognize it.</param>
/// <param name="Name">The name shown, which a section's rows for fans go by.</param>
/// <param name="IsExtra">Hidden by the user, or an advanced reading that sections leave out.</param>
/// <param name="Runs">A fan that turns now: it comes first where there is no room for all.</param>
/// <param name="IsDriven">A fan whose duty is known (<see cref="CoolingFan"/>).</param>
/// <param name="HasTurned">A fan that has been seen turning; null = not known yet.</param>
/// <param name="HasDelivered">It has given a reading at least once; an ASUS board's "Water In" without a probe never does.</param>
public sealed record StarterSensor(string Id, string HardwareId, string HardwareName, HardwareKind HardwareKind, SensorKind Kind,
    string OriginalName, string Name, bool IsExtra = false, bool Runs = false, bool IsDriven = false, bool? HasTurned = null, bool HasDelivered = true);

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
public static class DashboardStarters
{
    /// <summary>A small screen shows this many parts at most: more would be too small to read from a distance.</summary>
    private const int MaxScreenParts = 4;

    /// <summary>One part of the PC as a section.</summary>
    /// <param name="Readings">The rows it can show, each with the option that switches it on (<see cref="TileSpec.Rows"/>).</param>
    private sealed record Part(string Section, string Name, IReadOnlyList<(string Option, PartReading Row)> Readings, string? Hardware = null, string? HardwareName = null);

    /// <summary>The names in the dialog, which are also the names the new dashboards get.</summary>
    public static string NameOf(DashboardStarter starter) => starter switch
    {
        DashboardStarter.WideScreen => "Wide small screen",
        DashboardStarter.TallScreen => "Tall small screen",
        DashboardStarter.SquareScreen => "Square cooler screen",
        DashboardStarter.AllDevices => "Devices",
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

    /// <summary>The starter that suits a screen there already is: big numbers on a cooler, parts on a monitor.</summary>
    public static DashboardStarter For(DashboardScreen screen)
    {
        ArgumentNullException.ThrowIfNull(screen);
        return !screen.IsMonitor ? DashboardStarter.SquareScreen
            : screen.Width > screen.Height ? DashboardStarter.WideScreen : DashboardStarter.TallScreen;
    }

    /// <param name="screen">The screen to lay it out for; null = the one the starter is made for.</param>
    /// <param name="devices">For <see cref="DashboardStarter.AllDevices"/>: the cards of all devices; null while they aren't all known. Then it is one tile, which is replaced later (<see cref="DeviceTiles.Replace"/>).</param>
    public static StarterResult Create(DashboardStarter starter, IReadOnlyList<StarterSensor> sensors, DashboardScreen? screen = null, IReadOnlyList<DeviceCard>? devices = null)
    {
        ArgumentNullException.ThrowIfNull(sensors);
        var doc = new DashboardDocument { Name = NameOf(starter), Screen = screen?.Clone() ?? ScreenOf(starter) };
        var missing = new List<string>();
        var noRoom = new List<string>();
        var result = new StarterResult(doc, missing, noRoom);
        if (starter == DashboardStarter.Empty)
        {
            return result;
        }

        if (starter == DashboardStarter.AllDevices)
        {
            doc.Screen = null; // it takes the height it needs, which no small screen has
            var all = new TileSpec { Type = WidgetType.Devices, ColSpan = GridLayout.Columns, RowSpan = 16 };
            doc.Tiles.Add(all);
            if (devices is { Count: > 0 })
            {
                DeviceTiles.Replace(doc, all, devices, []);
            }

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
        Screen(doc, sensors, cpus, gpus, cooling, memory, battery, noRoom);
        return result;
    }

    // ── The dashboards. ──

    /// <summary>Parts beside each other that share the columns evenly.</summary>
    private static void AddRow(DashboardDocument doc, IReadOnlyList<Part> parts, int columns, int row, int rows)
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
                Col = from,
                Row = row,
                ColSpan = to - from,
                RowSpan = rows,
            });
        }
    }

    /// <summary>The pixels a part needs with the tile's choices and at its width; no small screen shows the cores.</summary>
    private static int HeightOf(TileSpec tile, Part part) => PartHeight.Of(tile,
        [.. part.Readings.Where(r => tile.Rows?.Contains(r.Option) != false && tile.HiddenRows?.Contains(r.Row.Key) != true).Select(r => r.Row)], PartCoreCounts.None);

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
            AddRow(doc, parts, grid.Columns, 0, grid.Rows);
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
                AddRow(doc, [parts[i]], grid.Columns, row, heights[i]);
                row += heights[i];
            }
        }

        for (var i = 0; i < parts.Count; i++)
        {
            FitForScreen(doc.Tiles[i], parts[i], sensors, noRoom);
        }
    }

    /// <summary>Chooses the big number and as many rows below it as the tile has room for.</summary>
    private static void FitForScreen(TileSpec tile, Part part, IReadOnlyList<StarterSensor> sensors, List<string> noRoom)
    {
        bool Fits() => HeightOf(tile, part) <= PartHeight.PixelsOf(tile.RowSpan);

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
        var readings = new (string Title, StarterSensor? Sensor)[] { ("CPU", cpu), (gpuTitle, gpu), ("Coolant", coolant), (pump is null ? "Pump" : Status.StatusNames.Pump(pump.HardwareKind) ?? "Pump", pump) }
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
            ? [Processor([.. all[0]], "processor", null)]
            : [.. all.Select(g => Processor([.. g], g.First().HardwareName, g.Key))];
    }

    private static Part Processor(List<StarterSensor> cpu, string name, string? hardware) =>
        new("cpu", name,
            Rows(
                ("temp", "Temperature", SensorKind.Temperature, cpu.Any(s => s.Kind == SensorKind.Temperature)),
                ("load", "Load", SensorKind.Load, cpu.Any(s => s.Kind == SensorKind.Load)),
                ("power", "Power", SensorKind.Power, cpu.Any(s => s.Kind == SensorKind.Power))),
            hardware, hardware is null ? null : cpu[0].HardwareName);

    private static List<(string, PartReading)> Rows(params (string Option, string Key, SensorKind Kind, bool IsThere)[] rows) =>
        [.. rows.Where(r => r.IsThere).Select(r => (r.Option, new PartReading(r.Key, r.Kind, HasTotal: true)))];

    /// <summary>
    /// The main card, and further ones that report a temperature: graphics inside the processor report little, so beside
    /// a card they are left out.
    /// </summary>
    private static List<Part> GraphicsCards(IReadOnlyList<StarterSensor> sensors, List<string> leftOut)
    {
        var all = GpusByImportance(sensors).Where(g => CardRows(g).Count > 0).ToList();
        var shown = all.Where((g, i) => i == 0 || (g.Any(s => s.Kind == SensorKind.Temperature) && !GpuNames.IsAmdIntegrated(g[0].HardwareName))).ToList();
        leftOut.AddRange(all.Except(shown).Select(g => g[0].HardwareName));
        return [.. shown.Select(g => new Part("gpu", g[0].HardwareName, CardRows(g), g[0].HardwareId, g[0].HardwareName))];
    }

    private static List<(string, PartReading)> CardRows(List<StarterSensor> card)
    {
        bool Any(SensorKind kind, IEnumerable<string> names) => card.Any(s => s.Kind == kind && names.Contains(s.OriginalName, StringComparer.OrdinalIgnoreCase));
        return Rows(
            ("temp", "Temperature", SensorKind.Temperature, Any(SensorKind.Temperature, CoolerScreenLayout.GpuTemperatureNames)),
            ("hotspot", "Hot spot", SensorKind.Temperature, card.Any(s => s.Kind == SensorKind.Temperature && Is(s, "GPU Hot Spot"))),
            ("load", "Load", SensorKind.Load, Any(SensorKind.Load, ["GPU Core", "D3D 3D"])),
            ("vram", "VRAM used", SensorKind.SmallData, card.Any(s => s.Kind == SensorKind.SmallData && (Is(s, "GPU Memory Used") || Is(s, "D3D Dedicated Memory Used")))),
            ("power", "Power", SensorKind.Power, Any(SensorKind.Power, GpuNames.PowerOrCoreNames)));
    }

    /// <summary>The coolant, the pump and the driven fans, as the section finds them: without headers where nothing turns.</summary>
    private static Part? Cooling(IReadOnlyList<StarterSensor> sensors)
    {
        var fans = sensors.Where(s => s is { Kind: SensorKind.Fan, IsExtra: false } && s.HardwareKind != HardwareKind.Gpu).ToList();
        var chosen = CoolingParts.Choose([.. fans.Select(f => new CoolingFan(f.OriginalName, f.HardwareKind == HardwareKind.Cooler, f.IsDriven, f.HasTurned, f.Name))]);
        List<(string, PartReading)> rows = [];
        if (Coolant(sensors) is not null)
        {
            rows.Add(("coolant", new PartReading("Coolant", SensorKind.Temperature)));
        }

        if (chosen.Pump is not null)
        {
            rows.Add(("pump", new PartReading("Pump", SensorKind.Fan)));
        }

        rows.AddRange(chosen.Fans.Select(i => ("fans", new PartReading(CoolingParts.FanKey(fans[i].Name, fans[i].OriginalName, fans[i].HardwareKind, chosen.Pump is not null), SensorKind.Fan))));
        return rows.Count == 0 ? null : new Part("cooling", "cooling", rows);
    }

    private static Part? Memory(IReadOnlyList<StarterSensor> sensors)
    {
        List<(string, PartReading)> rows =
        [
            .. HasMemoryUsed(sensors) ? Rows(("used", "Used", SensorKind.Data, true), ("free", "Available", SensorKind.Data, true)) : [],
            .. Enumerable.Range(1, MemorySticks(sensors)).Select(n => ("temps", new PartReading($"Module {n}", SensorKind.Temperature))),
        ];
        return rows.Count == 0 ? null : new Part("memory", "memory", rows);
    }

    private static Part? Battery(IReadOnlyList<StarterSensor> sensors) =>
        sensors.Any(s => s is { HardwareKind: HardwareKind.Battery, Kind: SensorKind.Level } && Has(s, "Charge"))
            ? new Part("battery", "battery",
                Rows(("charge", "Charge", SensorKind.Level, true), ("rate", "Rate", SensorKind.Power, true), ("time", "Time left", SensorKind.TimeSpan, true)))
            : null;

    private static List<List<StarterSensor>> GpusByImportance(IReadOnlyList<StarterSensor> sensors) =>
        GpuOrder.MainFirst(sensors.Where(s => s.HardwareKind == HardwareKind.Gpu), s => new GpuSensor(s.HardwareId, s.HardwareName, s.Kind, s.OriginalName));

    /// <summary>A card's hot spot, or its temperature when it reports none.</summary>
    private static StarterSensor? HotSpot(List<StarterSensor> card) =>
        card.FirstOrDefault(s => s.Kind == SensorKind.Temperature && Is(s, "GPU Hot Spot"))
        ?? Pick(card.Where(s => CoolerScreenLayout.IsGpuTemperature(s.OriginalName)), HardwareKind.Gpu, SensorKind.Temperature, CoolerScreenLayout.GpuTemperatureNames);

    /// <summary>The coolant's own temperature; another one of the cooler may not be the liquid's.</summary>
    private static StarterSensor? Coolant(IReadOnlyList<StarterSensor> sensors) =>
        sensors.Where(s => s is { Kind: SensorKind.Temperature, IsExtra: false, HardwareKind: HardwareKind.Cooler or HardwareKind.SuperIo or HardwareKind.EmbeddedController }
                && CoolingParts.IsCoolant(s.OriginalName) && (s.HardwareKind == HardwareKind.Cooler || s.HasDelivered))
            .OrderBy(s => s.HardwareKind == HardwareKind.Cooler ? 0 : 1).FirstOrDefault();

    /// <summary>The cooler's own pump speed before the motherboard's; not a header where nothing has ever turned.</summary>
    private static StarterSensor? Pump(IReadOnlyList<StarterSensor> sensors) =>
        sensors.Where(s => s.Kind == SensorKind.Fan && PumpNames.IsPump(s.OriginalName, s.Name) && (s.HardwareKind == HardwareKind.Cooler || s.HasTurned != false)).OrderByDescending(s => s.HardwareKind == HardwareKind.Cooler).FirstOrDefault();

    private static bool HasMemoryUsed(IReadOnlyList<StarterSensor> sensors) =>
        sensors.Any(s => s is { HardwareKind: HardwareKind.Memory, Kind: SensorKind.Data } && Has(s, "Used") && !s.HardwareName.Contains("Virtual", StringComparison.OrdinalIgnoreCase));

    private static int MemorySticks(IReadOnlyList<StarterSensor> sensors) =>
        sensors.Where(s => s is { HardwareKind: HardwareKind.Memory, Kind: SensorKind.Temperature, IsExtra: false }).Select(s => s.HardwareId).Distinct().Count();

    private static void AddMissing(List<string> missing, params (bool IsMissing, string Name)[] parts) =>
        missing.AddRange(parts.Where(p => p.IsMissing).Select(p => p.Name));

    private static StarterSensor? Pick(IEnumerable<StarterSensor> sensors, HardwareKind hardware, SensorKind kind, IReadOnlyList<string> names)
    {
        var all = sensors.Where(s => s.HardwareKind == hardware && s.Kind == kind).ToList();
        return names.Select(n => all.FirstOrDefault(s => Is(s, n))).FirstOrDefault(s => s is not null) ?? all.FirstOrDefault(s => !s.IsExtra
            && !(hardware == HardwareKind.Cpu && kind == SensorKind.Temperature && CpuTemperatures.IsOtherPart(s.OriginalName)));
    }

    private static bool Is(StarterSensor sensor, string name) => sensor.OriginalName.Equals(name, StringComparison.OrdinalIgnoreCase);

    private static bool Has(StarterSensor sensor, string text) => sensor.OriginalName.Contains(text, StringComparison.OrdinalIgnoreCase);
}
