using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Tests;

public sealed class DashboardStartersTests
{
    /// <summary>A PC put together from parts.</summary>
    private sealed class Pc
    {
        public List<StarterSensor> Sensors { get; } = [];

        public Pc Add(string hardware, string name, HardwareKind kind, params (SensorKind Kind, string Name)[] readings)
        {
            Sensors.AddRange(readings.Select(r => new StarterSensor($"{hardware}/{r.Kind}/{r.Name}", hardware, name, kind, r.Kind, r.Name, r.Name)));
            return this;
        }

        public Pc Intel() => Add("cpu", "Intel Core i9-14900K", HardwareKind.Cpu,
        [
            (SensorKind.Temperature, "CPU Package"), (SensorKind.Load, "CPU Total"), (SensorKind.Power, "CPU Package"),
            .. Enumerable.Range(1, 8).SelectMany(n => Both($"P-Core #{n}")), .. Enumerable.Range(1, 16).SelectMany(n => Both($"E-Core #{n}")),
        ]);

        /// <summary>One temperature for all cores.</summary>
        public Pc Amd(int cores) => Add("cpu", "AMD Ryzen", HardwareKind.Cpu,
            [(SensorKind.Temperature, "Core (Tctl/Tdie)"), (SensorKind.Load, "CPU Total"), (SensorKind.Power, "Package"), .. Enumerable.Range(1, cores).Select(n => (SensorKind.Clock, $"Core #{n}"))]);

        public Pc Nvidia(string id = "gpu", string name = "NVIDIA GeForce RTX 3060 Ti") => Add(id, name, HardwareKind.Gpu,
            (SensorKind.Temperature, "GPU Core"), (SensorKind.Temperature, "GPU Hot Spot"), (SensorKind.Load, "GPU Core"), (SensorKind.Power, "GPU Package"), (SensorKind.SmallData, "GPU Memory Used"),
            (SensorKind.Fan, "GPU Fan"), (SensorKind.Clock, "GPU Core"), (SensorKind.Clock, "GPU Memory"));

        /// <summary>Graphics in the processor: no temperature.</summary>
        public Pc Integrated() => Add("igpu", "Intel UHD Graphics 770", HardwareKind.Gpu, (SensorKind.Load, "D3D 3D"), (SensorKind.SmallData, "D3D Dedicated Memory Used"));

        public Pc Cooler() => Add("cooler", "Lian Li Liquid Cooler", HardwareKind.Cooler, (SensorKind.Temperature, "Coolant"), (SensorKind.Fan, "Pump"));

        public Pc Memory(int sticks)
        {
            Add("ram", "Total Memory", HardwareKind.Memory, (SensorKind.Data, "Memory Used"), (SensorKind.Data, "Memory Available"));
            for (var i = 0; i < sticks; i++)
            {
                Add($"dimm{i}", "Module", HardwareKind.Memory, (SensorKind.Temperature, $"DIMM #{i}"));
            }

            return this;
        }

        public Pc Board(int fans, int rails)
        {
            Add("sio", "Nuvoton", HardwareKind.SuperIo, [.. Enumerable.Range(1, fans).Select(n => (SensorKind.Fan, $"System Fan #{n}"))]);
            Sensors.AddRange(Enumerable.Range(1, rails).Select(n => new StarterSensor($"rail{n}", "sio", "Nuvoton", HardwareKind.SuperIo, SensorKind.Voltage, $"+{n}V", $"+{n}V", HasNominal: true)));
            if (rails > 0)
            {
                Sensors.Add(new StarterSensor("vbat", "sio", "Nuvoton", HardwareKind.SuperIo, SensorKind.Voltage, "CMOS Battery", "CMOS Battery", HasNominal: true));
                Sensors.Add(new StarterSensor("vcore", "sio", "Nuvoton", HardwareKind.SuperIo, SensorKind.Voltage, "Vcore", "Vcore"));
            }

            return this;
        }

        public Pc Battery() => Add("battery", "Battery", HardwareKind.Battery, (SensorKind.Level, "Charge Level"), (SensorKind.Power, "Discharge Rate"));

        private static IEnumerable<(SensorKind, string)> Both(string core) => [(SensorKind.Temperature, core), (SensorKind.Clock, core)];
    }

    private static readonly Dictionary<string, Pc> Pcs = new()
    {
        ["the owner's"] = new Pc().Intel().Nvidia().Integrated().Cooler().Memory(2).Board(4, 5),
        ["no graphics card"] = new Pc().Intel().Cooler().Memory(2).Board(4, 5),
        ["no cooler"] = new Pc().Amd(8).Nvidia().Memory(4).Board(3, 7),
        ["no board"] = new Pc().Amd(8).Nvidia().Memory(0),
        ["two graphics cards"] = new Pc().Intel().Nvidia().Nvidia("gpu2", "NVIDIA GeForce RTX 4090").Cooler().Memory(2).Board(8, 5),
        ["two cards and little else"] = new Pc().Amd(6).Nvidia().Nvidia("gpu2", "NVIDIA GeForce RTX 4090"),
        ["three cards"] = new Pc().Amd(64).Nvidia().Nvidia("gpu2", "B").Nvidia("gpu3", "C").Memory(8).Board(12, 9),
        ["laptop"] = new Pc().Amd(8).Integrated().Memory(0).Battery(),
        ["laptop with a card"] = new Pc().Intel().Nvidia().Integrated().Memory(2).Battery(),
        ["everything"] = new Pc().Intel().Nvidia().Cooler().Memory(4).Board(8, 5).Battery(),
        ["memory alone"] = new Pc().Memory(0),
        ["a fan alone"] = new Pc().Board(1, 0),
        ["nothing"] = new Pc(),
    };

    public static TheoryData<string, DashboardStarter> All
    {
        get
        {
            var data = new TheoryData<string, DashboardStarter>();
            foreach (var pc in Pcs.Keys)
            {
                foreach (var starter in Enum.GetValues<DashboardStarter>())
                {
                    data.Add(pc, starter);
                }
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(All))]
    public void EveryTile_IsInsideTheGrid_WithoutOverlapsOrHoles(string pc, DashboardStarter starter)
    {
        var doc = DashboardStarters.Create(starter, Pcs[pc].Sensors).Document;
        var cells = doc.Tiles.Select(CellRect.Of).ToList();
        var grid = doc.Screen is { } screen ? ScreenLayoutGrid.For(screen) : new ScreenLayoutGrid(GridLayout.Columns, GridLayout.MaxRow);
        Assert.True(grid.Contains(doc.Tiles));
        Assert.All(cells, (cell, i) => Assert.DoesNotContain(cells.Skip(i + 1), other => other.Overlaps(cell)));

        // Nothing missing between them: the tiles fill their rows, and on a screen all of it.
        var rows = doc.Tiles.Count == 0 ? 0 : cells.Max(c => c.Bottom);
        Assert.Equal((doc.Screen is null ? GridLayout.Columns : grid.Columns) * rows, cells.Sum(c => c.ColSpan * c.RowSpan));
        if (doc.Screen is not null && rows > 0)
        {
            Assert.Equal(grid.Rows, rows);
        }

        // As it comes back from its file: nothing had to be repaired.
        var loaded = DashboardRepository.Deserialize(DashboardRepository.Serialize(doc))!;
        Assert.Equal(cells, loaded.Tiles.Select(CellRect.Of));
        Assert.Equal((doc.Screen?.Width, doc.Screen?.Height, doc.Style), (loaded.Screen?.Width, loaded.Screen?.Height, loaded.Style));
    }

    [Theory]
    [MemberData(nameof(All))]
    public void EveryTile_ShowsSomethingThisPcHas(string pc, DashboardStarter starter)
    {
        var sensors = Pcs[pc].Sensors;
        var doc = DashboardStarters.Create(starter, sensors).Document;
        Assert.All(doc.Tiles, tile =>
        {
            Assert.All(tile.Sensors, id => Assert.Contains(sensors, s => s.Id == id));
            if (tile.Type is WidgetType.Chart or WidgetType.BigNumber)
            {
                Assert.NotEmpty(tile.Sensors);
            }

            if (tile.Type == WidgetType.Section)
            {
                Assert.True(SectionLayouts.IsPart(tile.Layout));
                Assert.Contains(sensors, s => s.HardwareKind == tile.Section switch
                {
                    "cpu" => HardwareKind.Cpu,
                    "gpu" => HardwareKind.Gpu,
                    "memory" => HardwareKind.Memory,
                    "voltages" => HardwareKind.SuperIo,
                    "battery" => HardwareKind.Battery,
                    _ => s.HardwareKind == HardwareKind.Cooler ? HardwareKind.Cooler : HardwareKind.SuperIo,
                });
                Assert.True(tile.Hardware is null || sensors.Any(s => s.HardwareId == tile.Hardware && s.HardwareName == tile.HardwareName));
            }
        });
    }

    [Fact]
    public void ByPart_IsThePicture_OnTheOwnersPc()
    {
        var result = DashboardStarters.Create(DashboardStarter.ByPart, Pcs["the owner's"].Sensors);
        Assert.Equal(
            [("cpu", new CellRect(0, 0, 6, 7)), ("gpu", new(6, 0, 6, 7)), ("cooling", new(0, 7, 4, 5)), ("memory", new(4, 7, 4, 5)), ("voltages", new(8, 7, 4, 5)), ("Chart", new(0, 12, 12, 4))],
            result.Document.Tiles.Select(t => (t.Section ?? t.Type.ToString(), CellRect.Of(t))));
        Assert.All(result.Document.Tiles, t => Assert.True(t.Rows is null && t.BigRows is null && t.PeakRows is null && t.RowOrder is null)); // the part group's own defaults
        var chart = result.Document.Tiles[^1];
        Assert.Equal(["cpu/Temperature/CPU Package", "gpu/Temperature/GPU Hot Spot"], chart.Sensors);
        Assert.Equal(3600, chart.WindowSeconds);
        Assert.Equal("Left out: Intel UHD Graphics 770.", result.LeftOutText);
        Assert.Null(result.Document.Style);
    }

    [Fact]
    public void Headroom_HasThePartsOfThePicture_OnTheOwnersPc()
    {
        var doc = DashboardStarters.Create(DashboardStarter.Headroom, Pcs["the owner's"].Sensors).Document;
        Assert.Equal(DashboardStyles.Headroom, doc.Style);
        Assert.Equal(
            [("ActiveWarnings", new CellRect(0, 0, 5, 3)), ("ClosestToLimit", new(5, 0, 7, 3)), ("cpu", new(0, 3, 4, 11)), ("gpu", new(4, 3, 4, 11)), ("cooling", new(8, 3, 4, 11)),
             ("cpu", new(0, 14, 6, 7)), ("memory", new(6, 14, 3, 7)), ("voltages", new(9, 14, 3, 7))],
            doc.Tiles.Select(t => (t.Section ?? t.Type.ToString(), CellRect.Of(t))));
        Assert.Equal(["Temperature"], doc.Tiles[2].BigRows!);
        Assert.Empty(doc.Tiles[3].BigRows!);
        Assert.Null(doc.Tiles[2].Rows); // its cores are a chart there
        Assert.Equal(["core_clock", "core_temp"], doc.Tiles[5].Rows!);
    }

    [Fact]
    public void Headroom_ShowsNoCoresTwice()
    {
        // Without a temperature per core the processor's own panel would show the same cells.
        var amd = DashboardStarters.Create(DashboardStarter.Headroom, Pcs["no cooler"].Sensors).Document;
        Assert.DoesNotContain("core_clock", amd.Tiles.First(t => t.Section == "cpu").Rows!);
        Assert.Contains("core_clock", amd.Tiles.Last(t => t.Section == "cpu").Rows!);

        // Only the load of each core, or several processors: the core map.
        var loads = new Pc().Add("cpu", "Intel Core i5", HardwareKind.Cpu, (SensorKind.Load, "CPU Total"), (SensorKind.Load, "CPU Core #1"), (SensorKind.Load, "CPU Core #2"));
        Assert.Equal("load", DashboardStarters.Create(DashboardStarter.Headroom, loads.Sensors).Document.Tiles.Single(t => t.Type == WidgetType.CoreMap).Metric);
        var two = new Pc().Intel().Add("cpu2", "Intel Xeon", HardwareKind.Cpu, (SensorKind.Temperature, "CPU Package"));
        Assert.Single(DashboardStarters.Create(DashboardStarter.Headroom, two.Sensors).Document.Tiles, t => t.Type == WidgetType.CoreMap);
    }

    [Fact]
    public void QuietRuler_IsThePicture_OnTheOwnersPc()
    {
        var doc = DashboardStarters.Create(DashboardStarter.QuietRuler, Pcs["the owner's"].Sensors).Document;
        Assert.Equal(DashboardStyles.QuietRuler, doc.Style);
        Assert.Equal(
            [("ActiveWarnings", new CellRect(0, 0, 12, 2)), ("cpu", new(0, 2, 6, 10)), ("gpu", new(6, 2, 6, 10)), ("cooling", new(0, 12, 6, 7)), ("memory", new(6, 12, 6, 7)), ("voltages", new(0, 19, 12, 3))],
            doc.Tiles.Select(t => (t.Section ?? t.Type.ToString(), CellRect.Of(t))));
    }

    [Fact]
    public void WideAndTall_ShowOneBigNumberPerPart_AndWhatFits()
    {
        var wide = DashboardStarters.Create(DashboardStarter.WideScreen, Pcs["the owner's"].Sensors);
        Assert.Equal([(0, 3), (3, 3), (6, 3), (9, 3)], wide.Document.Tiles.Select(t => (t.Col, t.ColSpan)));
        Assert.Equal(["Temperature", "Hot spot", "Coolant", "Used"], wide.Document.Tiles.Select(t => t.BigRows!.Single()));
        Assert.Contains("vram", wide.Document.Tiles[1].Rows!);
        Assert.Equal(["System Fan #3", "System Fan #4"], wide.Document.Tiles[2].HiddenRows);
        Assert.Equal("Left out: Intel UHD Graphics 770, 2 fans.", wide.LeftOutText);

        var tall = DashboardStarters.Create(DashboardStarter.TallScreen, Pcs["the owner's"].Sensors);
        Assert.Equal([5, 5, 6, 5], tall.Document.Tiles.Select(t => t.RowSpan));
        Assert.Equal(["System Fan #4"], tall.Document.Tiles[2].HiddenRows);

        // The styles need more room for a reading.
        var quiet = DashboardStarters.Create(DashboardStarter.WideScreen, Pcs["the owner's"].Sensors, DashboardStyles.QuietRuler);
        Assert.Equal(DashboardStyles.QuietRuler, quiet.Document.Style);
        Assert.Equal("Left out: Intel UHD Graphics 770, graphics card power, 3 fans.", quiet.LeftOutText);
        var headroom = DashboardStarters.Create(DashboardStarter.WideScreen, Pcs["the owner's"].Sensors, DashboardStyles.Headroom);
        Assert.Equal("Left out: Intel UHD Graphics 770, processor power, graphics card power, graphics memory, 4 fans, memory stick temperatures.", headroom.LeftOutText);
    }

    [Fact]
    public void FansThatTurn_ComeFirst_WhereThereIsNoRoomForAll()
    {
        var sensors = Pcs["the owner's"].Sensors.Select(s => s with { Runs = s.Name is "System Fan #3" or "System Fan #4" }).ToList();
        var tile = DashboardStarters.Create(DashboardStarter.WideScreen, sensors).Document.Tiles[2];
        Assert.Equal(["System Fan #1", "System Fan #2"], tile.HiddenRows);
    }

    [Fact]
    public void EmptyHeaders_TakeNoRoom()
    {
        var pc = new Pc().Intel().Cooler().Board(8, 5);
        var tall = DashboardStarters.Create(DashboardStarter.ByPart, pc.Sensors).Document.Tiles.Single(t => t.Section == "cooling").RowSpan;
        var sensors = pc.Sensors.Select(s => s.Name is "System Fan #7" or "System Fan #8" or "System Fan #6" or "System Fan #5" ? s with { HasTurned = false } : s).ToList();
        Assert.True(DashboardStarters.Create(DashboardStarter.ByPart, sensors).Document.Tiles.Single(t => t.Section == "cooling").RowSpan < tall);
    }

    [Fact]
    public void WhatIsMissing_IsSaidInWords()
    {
        Assert.Equal("No readings on this PC for: graphics card.", DashboardStarters.Create(DashboardStarter.ByPart, Pcs["no graphics card"].Sensors).LeftOutText);
        Assert.Equal("No readings on this PC for: cooling, voltages.", DashboardStarters.Create(DashboardStarter.Headroom, Pcs["laptop"].Sensors).LeftOutText);
        Assert.Equal("No readings on this PC for: coolant, pump.", DashboardStarters.Create(DashboardStarter.SquareScreen, Pcs["no cooler"].Sensors).LeftOutText);
        Assert.Contains("NVIDIA GeForce RTX 4090", DashboardStarters.Create(DashboardStarter.WideScreen, Pcs["two graphics cards"].Sensors).LeftOutText, StringComparison.Ordinal);
        Assert.Equal("", DashboardStarters.Create(DashboardStarter.Empty, []).LeftOutText);
    }

    [Fact]
    public void ACardWithoutHotSpot_ShowsItsTemperature()
    {
        var pc = new Pc().Amd(8).Add("gpu", "AMD Radeon", HardwareKind.Gpu, (SensorKind.Temperature, "GPU Core"), (SensorKind.Load, "GPU Core"));
        Assert.Equal(["Temperature"], DashboardStarters.Create(DashboardStarter.TallScreen, pc.Sensors).Document.Tiles[1].BigRows);
        Assert.Equal("GPU", DashboardStarters.Create(DashboardStarter.SquareScreen, pc.Sensors).Document.Tiles[1].Title);
    }

    [Theory]
    [InlineData(1920, 480, 12, 5)]
    [InlineData(480, 1920, 3, 21)]
    [InlineData(1920, 1080, 12, 12)]
    [InlineData(1280, 400, 12, 6)]
    [InlineData(480, 480, 6, 11)] // the cooler's, as it was
    [InlineData(1024, 1024, 12, 22)]
    public void ScreenGrid_FitsMonitorsToo(int width, int height, int columns, int rows) =>
        Assert.Equal(new ScreenLayoutGrid(columns, rows), ScreenLayoutGrid.For(width, height));

    [Fact]
    public void AMonitorSizedScreen_SurvivesItsFile_AndTheCoolerKeepsItsLimit()
    {
        var doc = new DashboardDocument { Screen = new DashboardScreen { Width = 1920, Height = 480 } };
        var json = DashboardRepository.Serialize(doc);
        Assert.DoesNotContain("isMonitor", json, StringComparison.OrdinalIgnoreCase);
        Assert.Equal((1920, 480, true), (DashboardRepository.Deserialize(json)!.Screen!.Width, doc.Screen.Height, doc.Screen.IsMonitor));
        Assert.Null(DashboardRepository.Deserialize("""{"name":"x","screen":{"width":9000,"height":480}}""")!.Screen);

        var cooler = CoolerScreenLayout.Create(new CoolerScreenPicks(null, null, null, null), 5000, 480).Screen!;
        Assert.Equal((1024, false), (cooler.Width, cooler.IsMonitor));
        Assert.False(new ScreenInfo(1920, 480).IsValid);
    }
}
