using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Tests;

/// <summary>A tile per device: from the one with all of them, for new devices, and the card on each.</summary>
public sealed class DeviceTilesTests
{
    private const string Cpu = "cpu/0";
    private const string Gpu = "gpu/0";

    private static CardSensor S(string device, HardwareKind kind, SensorKind sensor, string name) => new($"{device}/{sensor}/{name}", device, "Maker " + device, kind, sensor, name, name);

    private static List<CardSensor> Pc(int drives = 2) =>
    [
        S(Cpu, HardwareKind.Cpu, SensorKind.Temperature, "CPU Package"), S(Cpu, HardwareKind.Cpu, SensorKind.Load, "CPU Total"), S(Cpu, HardwareKind.Cpu, SensorKind.Power, "CPU Package"),
        .. Enumerable.Range(1, 8).Select(n => S(Cpu, HardwareKind.Cpu, SensorKind.Temperature, $"P-Core #{n}")),
        S(Cpu, HardwareKind.Cpu, SensorKind.Power, "CPU Cores"),
        S(Gpu, HardwareKind.Gpu, SensorKind.Temperature, "GPU Core"), S(Gpu, HardwareKind.Gpu, SensorKind.Load, "GPU Core"), S(Gpu, HardwareKind.Gpu, SensorKind.Clock, "GPU Memory"),
        .. Enumerable.Range(0, drives).SelectMany(n => new[] { S($"ssd/{n}", HardwareKind.Storage, SensorKind.Temperature, "Temperature"), S($"ssd/{n}", HardwareKind.Storage, SensorKind.Load, "Used Space") }),
    ];

    private static TileSpec All() => new() { Type = WidgetType.Devices, ColSpan = 12, RowSpan = 16 };

    private static IReadOnlyList<DeviceCard> Cards(List<CardSensor> pc, TileSpec? spec = null) => DeviceCards.Build(pc, spec ?? All());

    private static void AssertNoOverlap(DashboardDocument doc)
    {
        foreach (var tile in doc.Tiles)
        {
            Assert.DoesNotContain(doc.Tiles, t => t != tile && CellRect.Of(t).Overlaps(CellRect.Of(tile)));
            Assert.InRange(tile.Col + tile.ColSpan, 1, GridLayout.Columns);
        }
    }

    [Fact]
    public void TheOneTile_BecomesOnePerDevice_WithWhatTheUserChose()
    {
        var pc = Pc();
        var all = All();
        all.RowOrder = [Gpu, Cpu];
        all.HiddenRows = ["ssd/1", $"{Cpu}/Load/CPU Total", $"{Cpu}/Load/Late"];
        all.Rows = [$"{Cpu}/Power/CPU Cores", $"{Gpu}/Clock/GPU Memory"];
        all.Labels = new() { [Cpu] = "Mine" };
        (all.KindColours, all.OneColour) = (new() { ["Load"] = "#112233" }, "#445566");
        var (shown, hidden) = DeviceCards.Split(pc, all);
        var doc = new DashboardDocument { Tiles = [all] };
        DeviceTiles.Replace(doc, all, shown, hidden);

        Assert.Equal([Gpu, "ssd/0", Cpu], doc.Tiles.Select(t => t.Hardware));
        Assert.All(doc.Tiles, t => Assert.Equal((WidgetType.Devices, 4, 0, null, "#112233", "#445566"), (t.Type, t.ColSpan, t.Row, t.RowOrder, t.KindColours!["Load"], t.OneColour)));
        Assert.Equal([0, 4, 8], doc.Tiles.Select(t => t.Col));
        var cpu = doc.Tiles[2];
        Assert.Equal([$"{Cpu}/Load/CPU Total", $"{Cpu}/Load/Late"], cpu.HiddenRows!);
        Assert.Equal([$"{Cpu}/Power/CPU Cores"], cpu.Rows!);
        Assert.Equal("Mine", Assert.Single(cpu.Labels!).Value);
        Assert.Equal("Maker cpu/0", cpu.HardwareName); // not the user's heading
        Assert.Null(doc.Tiles[0].Labels);
        Assert.True(new[] { Gpu, Cpu, "ssd/0", "ssd/1" }.All(doc.DeviceKeys!.Contains));

        // Each shows what the card did, and the hidden drive doesn't come back by itself.
        Assert.All(doc.Tiles, t => Assert.Equal(shown.Single(c => c.Key == t.Hardware).Groups.SelectMany(g => g.SensorIds), DeviceCards.CardFor(pc, t)!.Groups.SelectMany(g => g.SensorIds)));
        Assert.Empty(DeviceTiles.Missing(doc, Cards(pc)));
        Assert.Null(doc.LateDevices);
    }

    /// <summary>A drive and the cooler can come after the one tile was replaced: they still find what the user had chosen for them.</summary>
    [Fact]
    public void ALateDevice_KeepsItsChoices_AndItsPlace()
    {
        var all = All();
        const string late = "ssd/1/Load/Used Space";
        (all.RowOrder, all.OneColour, all.Labels) = ([Cpu, "ssd/1", Gpu, "ssd/0"], "#445566", new() { ["ssd/1"] = "Games" });
        (all.HiddenRows, all.Rows) = ([late, "ssd/2"], ["ssd/1/Temperature/Second"]);
        var pc = Pc(drives: 1);
        var (shown, hidden) = DeviceCards.Split(pc, all);
        var doc = new DashboardDocument { Tiles = [all] };
        DeviceTiles.Replace(doc, all, shown, hidden);
        Assert.All(doc.Tiles, t => Assert.Null(t.Rows ?? t.HiddenRows)); // on no other card
        doc = DashboardRepository.Deserialize(DashboardRepository.ForFile(doc))!;

        doc.Tiles.ForEach(t => t.OneColour = "#112233"); // changed since
        List<CardSensor> now = [.. Pc(drives: 3), .. Enumerable.Range(1, 9).Select(n => S("ssd/1", HardwareKind.Storage, SensorKind.Power, $"P{n}"))];
        doc.LateDevices!.Rows!.AddRange(Enumerable.Range(1, 9).Select(n => $"ssd/1/Power/P{n}"));
        var tile = Assert.Single(DeviceTiles.Missing(doc, Cards(now), t => DeviceCards.CardFor(now, t))); // the third was hidden
        Assert.Equal(DeviceTiles.RowsFor(DeviceCards.CardFor(now, tile)!, tile, 332), tile.RowSpan);
        Assert.True(tile.RowSpan >= 11, $"{tile.RowSpan}");
        tile.Rows!.RemoveRange(1, 9);
        Assert.Equal(("ssd/1", "Games", "#112233", late, "ssd/1/Temperature/Second"), (tile.Hardware, tile.Labels!["ssd/1"], tile.OneColour, Assert.Single(tile.HiddenRows!), Assert.Single(tile.Rows!)));
        var cpu = doc.Tiles.Single(t => t.Hardware == Cpu);
        Assert.Equal((cpu.Col, cpu.Row + cpu.RowSpan), (tile.Col, tile.Row));
    }

    private static CardSensor Named(string device, string name, SensorKind kind = SensorKind.Temperature) => new($"{device}/{kind}/1", device, name, HardwareKind.Storage, kind, kind == SensorKind.Load ? "Used Space" : "Temperature", kind == SensorKind.Load ? "Used Space" : "Temperature");

    private const string Old = "Samsung SSD 980 1TB";
    private const string New = "WD Black SN850X";

    private static DashboardDocument WithDrive()
    {
        var doc = DashboardStarters.Create(DashboardStarter.AllDevices, [], devices: Cards([.. Pc(drives: 0), Named("ssd/0", Old), Named("ssd/0", Old, SensorKind.Load)])).Document;
        var drive = doc.Tiles.Single(t => t.Hardware == "ssd/0");
        (drive.Labels, drive.HiddenRows, drive.ReadingSizes, drive.RowOrder) = (new() { ["ssd/0"] = "Games" }, ["ssd/0/Load/1"], new() { ["ssd/0/Temperature/1"] = "6x1" }, ["ssd/0/Load/1", "ssd/0/Temperature/1"]);
        doc.Tiles.Single(t => t.Hardware == Cpu).Rows = ["ssd/0/Load/1"];
        return doc;
    }

    /// <summary>A second drive is put in, and Windows counts it first.</summary>
    [Fact]
    public void ARenumberedDrive_TakesItsTileAlong_AndTheNewOneGetsItsOwn()
    {
        var doc = WithDrive();
        List<CardSensor> pc = [.. Pc(drives: 0), Named("ssd/0", New), Named("ssd/1", Old), Named("ssd/1", Old, SensorKind.Load)];
        Assert.Null(DeviceCards.CardFor(pc, doc.Tiles.Single(t => t.Hardware == "ssd/0")));
        Assert.Equal(2, DeviceTiles.FollowDevices(doc, Cards(pc)).Count);
        var drive = doc.Tiles.Single(t => t.Hardware == "ssd/1");
        Assert.Equal(("Games", "ssd/1/Load/1", "6x1"), (drive.Labels!["ssd/1"], Assert.Single(drive.HiddenRows!), drive.ReadingSizes!["ssd/1/Temperature/1"]));
        Assert.Equal(["ssd/1/Load/1", "ssd/1/Temperature/1"], drive.RowOrder!);
        Assert.Equal(["ssd/1/Load/1"], doc.Tiles.Single(t => t.Hardware == Cpu).Rows!); // also on another card
        var added = Assert.Single(DeviceTiles.Missing(doc, Cards(pc)));
        Assert.Equal(("ssd/0", New), (added.Hardware, added.HardwareName));
        Assert.Empty(DeviceTiles.FollowDevices(doc, Cards(pc)));
        Assert.Empty(DeviceTiles.Missing(doc, Cards(pc))); // it was removed
    }

    /// <summary>Drive 0 is taken out and 1 becomes 0, while a third card has a reading of each, with a size: nothing can be told apart there.</summary>
    [Fact]
    public void WhenReadingsWouldMix_NothingMoves()
    {
        List<CardSensor> Drives(params string[] names) => [.. Pc(drives: 0), .. names.Select((n, i) => Named($"ssd/{i}", n))];
        var doc = DashboardStarters.Create(DashboardStarter.AllDevices, [], devices: Cards(Drives(New, Old))).Document;
        var cpu = doc.Tiles.Single(t => t.Hardware == Cpu);
        foreach (var n in new[] { 0, 1 })
        {
            CardMoves.MoveTo(Drives(New, Old), doc.Tiles.Single(t => t.Hardware == $"ssd/{n}"), cpu, $"ssd/{n}/Temperature/1", null);
            CardFlow.Resize(cpu, $"ssd/{n}/Temperature/1", new CardSize(6, 1));
        }

        Assert.Empty(DeviceTiles.FollowDevices(doc, Cards(Drives(Old))));
        Assert.Equal(2, cpu.ReadingSizes!.Count);
        Assert.Empty(DeviceCards.CardFor(Drives(Old), cpu)!.GuestIds);
        Assert.NotEmpty(DeviceTiles.Missing(doc, Cards(Drives(Old))));

        // Both there and only changed about: that is clear.
        Assert.Equal(3, DeviceTiles.FollowDevices(doc, Cards(Drives(Old, New))).Count(t => t.HardwareName is New or Old || t == cpu));
        Assert.Equal(2, DeviceCards.CardFor(Drives(Old, New), cpu)!.GuestIds.Count);
    }

    [Fact]
    public void TwoEqualDrives_DontBothBecomeTheOneThatIsLeft()
    {
        List<CardSensor> two = [.. Pc(drives: 0), Named("ssd/1", Old), Named("ssd/2", Old)];
        var doc = DashboardStarters.Create(DashboardStarter.AllDevices, [], devices: Cards(two)).Document;
        Assert.Empty(DeviceTiles.FollowDevices(doc, Cards([.. Pc(drives: 0), Named("ssd/0", Old)])));
        Assert.Equal(["ssd/1", "ssd/2"], doc.Tiles.Select(t => t.Hardware!).Where(h => h.StartsWith("ssd", StringComparison.Ordinal)).Order());
    }

    /// <summary>The board's second chip gives its first reading after the change: what was chosen for it is taken over once.</summary>
    [Fact]
    public void ALateSecondChip_FindsWhatWasChosen_Once()
    {
        CardSensor Of(string chip, HardwareKind kind, string name, bool there = true) => new($"{chip}/Temperature/{name}", chip, chip, kind, SensorKind.Temperature, name, name, HasDelivered: there);
        List<CardSensor> Board(bool there) => [.. Pc(drives: 0), Of("chip/0", HardwareKind.SuperIo, "System"), Of("ec/0", HardwareKind.EmbeddedController, "VRM", there), Of("ec/0", HardwareKind.EmbeddedController, "T_Sensor", there)];
        var all = All();
        all.HiddenRows = ["ec/0/Temperature/VRM"];
        var (shown, hidden) = DeviceCards.Split(Board(false), all);
        var doc = new DashboardDocument { Tiles = [all] };
        DeviceTiles.Replace(doc, all, shown, hidden);
        var board = doc.Tiles.Single(t => t.Hardware == DeviceCards.BoardKey);
        Assert.Null(board.HiddenRows);
        DeviceTiles.Missing(doc, Cards(Board(true)));
        Assert.Equal(["ec/0/Temperature/VRM"], board.HiddenRows!);
        board.HiddenRows = null; // the user's
        DeviceTiles.Missing(doc, Cards(Board(true)));
        Assert.Null(board.HiddenRows);
    }

    [Fact]
    public void AnotherDriveInItsPlace_IsANewOne_Once()
    {
        var doc = WithDrive();
        List<CardSensor> pc = [.. Pc(drives: 0), Named("ssd/0", New)];
        Assert.Empty(DeviceTiles.FollowDevices(doc, Cards(pc)));
        Assert.Equal("Games", doc.Tiles.Single(t => t.Hardware == "ssd/0").Labels!["ssd/0"]);
        Assert.Equal(New, Assert.Single(DeviceTiles.Missing(doc, Cards(pc))).HardwareName);
        Assert.Empty(DeviceTiles.Missing(doc, Cards(pc))); // removed by the user, while the old one's tile is still there

        // The same when he added it himself before it came.
        doc = WithDrive();
        var added = DeviceTiles.TileFor(Cards(pc).Single(c => c.Key == "ssd/0"), doc);
        doc.Tiles.Add(added);
        DeviceTiles.NoteTiles(doc);
        doc.Tiles.Remove(added);
        Assert.Empty(DeviceTiles.Missing(doc, Cards(pc)));
    }

    /// <summary>Two equal drives can't be told apart, and a name without a model says nothing: then the id counts.</summary>
    [Fact]
    public void WhatCantBeTold_StaysWhereItIs()
    {
        var doc = WithDrive();
        Assert.Empty(DeviceTiles.FollowDevices(doc, Cards([.. Pc(drives: 0), Named("ssd/0", Old), Named("ssd/1", Old)])));
        Assert.Empty(DeviceTiles.FollowDevices(doc, Cards([.. Pc(drives: 0), Named("ssd/0", New), Named("ssd/1", Old), Named("ssd/2", Old)])));
        Assert.Empty(DeviceTiles.FollowDevices(doc, Cards([.. Pc(drives: 0), Named("ssd/0", "Generic drive")])));
    }

    [Fact]
    public void Closed_TheColumnsHaveNoHoles()
    {
        TileSpec At(int col, int row, int cols, int rows) => new() { Col = col, Row = row, ColSpan = cols, RowSpan = rows };
        TileSpec[] tiles = [At(0, 9, 4, 3), At(0, 2, 4, 5), At(4, 4, 4, 2), At(0, 14, 12, 2), At(8, 20, 4, 1)];
        GridLayout.CloseUp(tiles);
        Assert.Equal([5, 0, 0, 8, 10], tiles.Select(t => t.Row));
    }

    [Fact]
    public void ATileMadeByHand_IsNotedToo()
    {
        var doc = new DashboardDocument { DeviceKeys = [Cpu], Tiles = [new TileSpec { Type = WidgetType.Devices, Hardware = Gpu }] };
        DeviceTiles.NoteTiles(doc);
        Assert.Equal([Cpu, Gpu], doc.DeviceKeys);
        doc.DeviceKeys = null;
        DeviceTiles.NoteTiles(doc);
        Assert.Null(doc.DeviceKeys);
    }

    [Fact]
    public void TheColumns_AreEven_AndFollowEachOtherWithoutHoles()
    {
        var doc = new DashboardDocument { Tiles = [All()] };
        DeviceTiles.Replace(doc, doc.Tiles[0], Cards(Pc(drives: 7)), []);
        AssertNoOverlap(doc);
        Assert.Equal(9, doc.Tiles.Count);
        foreach (var column in doc.Tiles.GroupBy(t => t.Col))
        {
            Assert.Equal(column.Sum(t => t.RowSpan), column.Max(t => t.Row + t.RowSpan));
        }

        var ends = doc.Tiles.GroupBy(t => t.Col).Select(c => c.Max(t => t.Row + t.RowSpan)).ToList();
        Assert.Equal(3, ends.Count);
        Assert.True(ends.Max() - ends.Min() <= 5, string.Join(' ', ends));
    }

    [Theory]
    [InlineData(0, 12, 40, 0)] // below everything there: room
    [InlineData(0, 12, 16, 20)] // the tile grew over it: below
    public void OtherTiles_StayWhereTheyAre(int col, int span, int otherRow, int expectedTop)
    {
        var all = All();
        var other = new TileSpec { Type = WidgetType.Clock, Col = col, Row = otherRow, ColSpan = span, RowSpan = 4 };
        var doc = new DashboardDocument { Tiles = [new TileSpec { Type = WidgetType.Label, ColSpan = 12, RowSpan = 1 }, all, other] };
        all.Row = 1;
        DeviceTiles.Replace(doc, all, Cards(Pc(drives: 14)), []);
        AssertNoOverlap(doc);
        Assert.Equal((col, otherRow), (other.Col, other.Row));
        Assert.Equal(expectedTop == 0 ? 1 : expectedTop, doc.Tiles.Where(t => t.Type == WidgetType.Devices).Min(t => t.Row));
        Assert.Equal([WidgetType.Label, WidgetType.Devices], doc.Tiles.Take(2).Select(t => t.Type)); // the Tab order stays
    }

    [Theory]
    [InlineData(6, 6, 1)]
    [InlineData(9, 3, 1)]
    [InlineData(2, 10, 2)]
    public void ANarrowerTile_GivesFewerColumns(int col, int span, int columns)
    {
        var all = All();
        (all.Col, all.ColSpan) = (col, span);
        var doc = new DashboardDocument { Tiles = DeviceTiles.Separate(all, Cards(Pc()), []).ToList() };
        AssertNoOverlap(doc);
        Assert.Equal(columns, doc.Tiles.Select(t => t.Col).Distinct().Count());
    }

    [Fact]
    public void ANewDevice_GetsATileOnce_InTheColumnThatEndsFirst()
    {
        var doc = DashboardStarters.Create(DashboardStarter.AllDevices, [], devices: Cards(Pc(drives: 1))).Document;
        Assert.Equal([Cpu, Gpu, "ssd/0"], doc.DeviceKeys!);
        doc.Tiles[1].OneColour = doc.Tiles[0].OneColour = "#123456";
        var before = doc.Tiles.Count;
        var tiles = DeviceTiles.Missing(doc, Cards(Pc(drives: 3)));
        Assert.Equal(["ssd/1", "ssd/2"], tiles.Select(t => t.Hardware));
        Assert.Equal(before, doc.Tiles.Count);
        Assert.All(tiles, t => Assert.Equal("#123456", t.OneColour));
        var ends = doc.Tiles.GroupBy(t => t.Col).ToDictionary(c => c.Key, c => c.Max(t => t.Row + t.RowSpan));
        Assert.Equal(ends.Values.Min(), tiles[0].Row);
        Assert.Equal(ends[tiles[0].Col], tiles[0].Row);
        doc.Tiles.AddRange(tiles);
        AssertNoOverlap(doc);

        Assert.Empty(DeviceTiles.Missing(doc, Cards(Pc(drives: 3))));
        doc.Tiles.Clear(); // removed by the user
        Assert.Empty(DeviceTiles.Missing(doc, Cards(Pc(drives: 3))));

        doc.DeviceKeys = null; // not made as "All devices"
        Assert.Empty(DeviceTiles.Missing(doc, Cards(Pc(drives: 9))));
        Assert.Null(doc.DeviceKeys);
        var old = new DashboardDocument { Tiles = [All()], DeviceKeys = [] };
        Assert.Empty(DeviceTiles.Missing(old, Cards(Pc()))); // that tile shows them
        Assert.Empty(old.DeviceKeys);
    }

    [Fact]
    public void AReadingOfAnotherDevice_LivesOnTheCard_WithItsDevicesNameWhereNeeded()
    {
        var pc = Pc();
        var (gpuLoad, clock) = ($"{Gpu}/Load/GPU Core", $"{Gpu}/Clock/GPU Memory");
        var spec = new TileSpec { Type = WidgetType.Devices, Hardware = Cpu, Rows = [gpuLoad, clock, "gone/1"] };
        var card = DeviceCards.CardFor(pc, spec)!;
        Assert.Equal([gpuLoad, clock], card.Groups[1].SensorIds);
        Assert.Equal(("cores", 3), (card.Groups[2].Key, card.Groups.Count));
        Assert.Equal(("Load, Maker gpu/0", "Memory clock, Maker gpu/0"), (card.Labels[gpuLoad], card.Labels[clock]));
        Assert.Contains(gpuLoad, card.AllSensorIds); // it can be taken off again
        DeviceCards.Choose(spec, card, card.Groups.SelectMany(g => g.SensorIds).Where(id => id != gpuLoad));
        Assert.Equal([gpuLoad], spec.HiddenRows!);
        Assert.Equal([gpuLoad, clock, "gone/1"], spec.Rows!); // it still lives here

        Assert.Equal([clock], DeviceCards.CardFor(pc, new TileSpec { Hardware = Cpu, Only = [], Rows = [clock] })!.Groups.Single().SensorIds);
        Assert.Null(DeviceCards.CardFor(pc, new TileSpec { Hardware = "gone" }));
    }

    [Fact]
    public void ATileWithOneReading_IsHeadedByIt()
    {
        var pc = Pc();
        var core = $"{Cpu}/Temperature/P-Core #3";
        var doc = new DashboardDocument();
        var tile = DeviceTiles.TileWith(core, Cards(pc).First(c => c.Key == Cpu), doc);
        var card = DeviceCards.CardFor(pc, tile)!;
        Assert.Equal(("P-core 3", "Maker cpu/0"), (card.Title, card.KindText));
        Assert.Equal((core, false, 12, CardItemLook.Beside), CardFlow.Place(CardFlow.Items(card, tile)).Cells.Select(c => (c.Item.Id, c.Item.IsCore, c.Units, c.Look)).Single());
        Assert.Equal((4, 4), (tile.ColSpan, tile.RowSpan));

        tile.Labels = new() { [Cpu] = "My core" };
        Assert.Equal("My core", DeviceCards.CardFor(pc, tile)!.Title);
        tile.Labels = null;
        Assert.NotNull(DeviceCards.CardFor([.. pc.Select(s => s.Id == core ? s with { HasDelivered = false } : s)], tile)!.Groups.Single());
        tile.Rows = [$"{Cpu}/Load/CPU Total"];
        card = DeviceCards.CardFor(pc, tile)!;
        Assert.Equal(("Maker cpu/0", "Processor", 2), (card.Title, card.KindText, card.Groups.Sum(g => g.SensorIds.Count)));
        Assert.Equal([core], card.StandardSensorIds);
        tile.HiddenRows = [core];
        Assert.Equal([$"{Cpu}/Load/CPU Total"], DeviceCards.CardFor(pc, tile)!.Groups.Single().SensorIds);
    }

    [Fact]
    public void TheNewFields_AreInTheFile_InACopy_AndFollowAReplacedSensor()
    {
        var doc = new DashboardDocument
        {
            DeviceKeys = [Cpu],
            Tiles = [new TileSpec { Type = WidgetType.Devices, ColSpan = 4, RowSpan = 6, Hardware = Cpu, Only = ["a", "b"], RowOrder = ["b", "#fans", "a"], ReadingSizes = new() { ["a"] = "8x2" } }],
        };
        var json = DashboardRepository.Serialize(doc);
        Assert.Equal(json, DashboardRepository.Serialize(DashboardRepository.Deserialize(DashboardRepository.ForFile(doc))!));
        var copy = doc.Clone("copy");
        Assert.Equal([Cpu], copy.DeviceKeys!);
        Assert.True(copy.ReplaceSensor("a", "new"));
        Assert.Equal(["new", "b"], copy.Tiles[0].Only!);
        Assert.Equal(["b", "#fans", "new"], copy.Tiles[0].RowOrder!);
        Assert.Equal(new CardSize(8, 2), CardFlow.SizeOf(copy.Tiles[0], "new"));
        Assert.Equal(json, DashboardRepository.Serialize(doc)); // the copy shares nothing

        var damaged = DashboardRepository.Deserialize("""{ "deviceKeys": [ null, "a" ], "tiles": [ { "type": "Devices", "only": [ null ], "readingSizes": { "a": null, "b": "big" } } ] }""")!;
        Assert.Equal(["a"], damaged.DeviceKeys!);
        Assert.Empty(damaged.Tiles[0].Only!);
        Assert.Null(CardFlow.SizeOf(damaged.Tiles[0], "b"));
    }
}
