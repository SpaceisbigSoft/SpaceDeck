using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Tests;

/// <summary>What is saved when a reading or a heading is dragged on the Devices dashboard.</summary>
public sealed class CardMovesTests
{
    private const string Cpu = "cpu";
    private const string Drive = "drive";

    private static CardSensor Sensor(string device, HardwareKind hardware, SensorKind kind, string name, double? nominal = null) =>
        new($"{device}/{name}", device, device == Cpu ? "Intel Core i9-14900K" : device == Drive ? "Samsung SSD 980 1TB" : "Nuvoton NCT6687D", hardware, kind, name, name,
            HasTurned: kind == SensorKind.Fan ? true : null, NominalValue: nominal);

    private static List<CardSensor> Pc() =>
    [
        Sensor(Cpu, HardwareKind.Cpu, SensorKind.Temperature, "CPU Package"),
        Sensor(Cpu, HardwareKind.Cpu, SensorKind.Load, "CPU Total"),
        Sensor(Cpu, HardwareKind.Cpu, SensorKind.Power, "CPU Cores"),
        .. Enumerable.Range(1, 8).Select(i => Sensor(Cpu, HardwareKind.Cpu, SensorKind.Temperature, $"P-Core #{i}")),
        Sensor("chip", HardwareKind.SuperIo, SensorKind.Temperature, "System"),
        Sensor("chip", HardwareKind.SuperIo, SensorKind.Voltage, "+12V", 12),
        Sensor("chip", HardwareKind.SuperIo, SensorKind.Fan, "Pump Fan"),
        Sensor("chip", HardwareKind.SuperIo, SensorKind.Fan, "System Fan #1"),
        Sensor(Drive, HardwareKind.Storage, SensorKind.Temperature, "Temperature"),
        Sensor(Drive, HardwareKind.Storage, SensorKind.Load, "Used Space"),
    ];

    private const string Package = "cpu/CPU Package";
    private const string Load = "cpu/CPU Total";
    private const string Warm = "drive/Temperature";
    private const string Used = "drive/Used Space";

    private static TileSpec Tile(string key)
    {
        var tile = new TileSpec { Type = WidgetType.Devices, Hardware = key, ColSpan = DeviceTiles.ColSpan };
        tile.RowSpan = Needed(tile);
        return tile;
    }

    private static int Needed(TileSpec tile) => DeviceTiles.RowsFor(DeviceCards.CardFor(Pc(), tile)!, tile, (tile.ColSpan * GridLayout.ColumnPitchPx) - GridLayout.GapPx);

    private static string[] On(TileSpec tile) => [.. CardFlow.Items(DeviceCards.CardFor(Pc(), tile)!, tile).Select(i => i.Id)];

    [Fact]
    public void WithinACard_TheReadingStandsWhereItWasDropped()
    {
        var tile = Tile(Cpu);
        var start = On(tile);
        Assert.Equal([Package, Load], start[..2]);
        Assert.False(CardMoves.Reorder(Pc(), tile, Package, Load)); // there already
        Assert.Null(tile.RowOrder);

        Assert.True(CardMoves.Reorder(Pc(), tile, Load, Package));
        Assert.Equal([Load, Package, .. start[2..]], On(tile));
        Assert.True(CardMoves.Reorder(Pc(), tile, Load, null));
        Assert.Equal(Load, On(tile)[^1]);
        Assert.Null(tile.HiddenRows);

        Assert.True(CardMoves.UseStandardOrder(Pc(), tile));
        Assert.Equal(start, On(tile));
        Assert.False(CardMoves.UseStandardOrder(Pc(), tile));
        Assert.False(CardMoves.Reorder(Pc(), tile, "gone", null));
    }

    [Fact]
    public void AHeading_TakesItsSectionAlong()
    {
        var tile = Tile(DeviceCards.BoardKey);
        var start = On(tile);
        Assert.Equal(["#system", "#voltages", "#fans"], start.Where(i => i[0] == '#'));
        Assert.True(CardMoves.Reorder(Pc(), tile, "#fans", "#voltages"));
        Assert.Equal(["#system", "chip/System", "#fans", "chip/Pump Fan", "chip/System Fan #1", "#voltages", "chip/+12V"], On(tile));
        Assert.False(CardMoves.Reorder(Pc(), tile, "#fans", "chip/Pump Fan")); // into itself
        Assert.True(CardMoves.Reorder(Pc(), tile, "#fans", null));
        Assert.Equal(start, On(tile));
    }

    [Fact]
    public void ASection_LivesOnAnotherCard_UnderItsHeading_AndComesHomeAgain()
    {
        var (board, cpu) = (Tile(DeviceCards.BoardKey), Tile(Cpu));
        var (boardStart, cpuStart) = (On(board), On(cpu));
        CardMoves.Resize(Pc(), board, "chip/Pump Fan", new CardSize(8, 1));
        Assert.True(CardMoves.MoveTo(Pc(), board, cpu, "#fans", "#cores"));
        Assert.Equal([Package, Load, "#fans@board", "chip/Pump Fan", "chip/System Fan #1", .. cpuStart[2..]], On(cpu));
        Assert.Equal(["#system", "chip/System", "#voltages", "chip/+12V"], On(board));
        var card = DeviceCards.CardFor(Pc(), cpu)!;
        Assert.Equal("Fans and pump", CardFlow.Items(card, cpu)[2].Heading);
        Assert.Equal("System Fan #1, Motherboard", card.Labels["chip/System Fan #1"]);
        Assert.Equal(new CardSize(8, 1), CardFlow.SizeOf(cpu, "chip/Pump Fan"));
        Assert.Equal((Needed(board), Needed(cpu)), (board.RowSpan, cpu.RowSpan));

        Assert.True(CardMoves.MoveTo(Pc(), cpu, board, "#fans@board", null));
        Assert.Equal(boardStart, On(board));
        Assert.Equal(cpuStart, On(cpu));
        Assert.Equal((null, null, null), (cpu.Rows, cpu.HiddenRows, cpu.RowOrder));
        Assert.Null(board.HiddenRows);
        Assert.Null(cpu.SensorDevices);
        Assert.False(CardMoves.MoveTo(Pc(), cpu, board, "#fans@board", null)); // it isn't there
    }

    [Fact]
    public void ASection_BecomesATile_WithItsHeading_AndTheCoresStaySmall()
    {
        var (board, cpu) = (Tile(DeviceCards.BoardKey), Tile(Cpu));
        CardMoves.MoveTo(Pc(), Tile(Drive), board, Warm, "chip/System Fan #1"); // a guest in the section goes along
        var fans = CardMoves.TakeOut(Pc(), board, "#fans")!;
        var card = DeviceCards.CardFor(Pc(), fans)!;
        Assert.Equal(("Fans and pump", "Motherboard"), (card.Title, card.KindText));
        Assert.Equal(["chip/Pump Fan", Warm, "chip/System Fan #1"], On(fans));
        Assert.Equal(["#system", "chip/System", "#voltages", "chip/+12V"], On(board));
        Assert.Null(board.Rows);

        var cores = CardMoves.TakeOut(Pc(), cpu, "#cores")!;
        var plan = CardFlow.Place(CardFlow.Items(DeviceCards.CardFor(Pc(), cores)!, cores));
        Assert.Equal((8, 2), (plan.Cells.Count(c => c.Look == CardItemLook.Small), plan.Cells[^1].Line + 1));
        Assert.Equal(Needed(cores), cores.RowSpan);
    }

    /// <summary>Two processors: the cores of one on the other's card keep a heading of their own, and find their way back.</summary>
    [Fact]
    public void TwoSectionsOfTheSameKind_StayTwo()
    {
        List<CardSensor> pc = [.. Pc(), .. Pc().Where(s => s.HardwareId == Cpu).Select(s => s with { Id = "b" + s.Id, HardwareId = "bcpu", HardwareName = "Intel Xeon 1234" })];
        var (one, two) = (new TileSpec { Type = WidgetType.Devices, Hardware = Cpu }, new TileSpec { Type = WidgetType.Devices, Hardware = "bcpu" });
        string[] Headings(TileSpec tile) => [.. CardFlow.Items(DeviceCards.CardFor(pc, tile)!, tile).Where(i => i.IsHeading).Select(i => i.Id)];
        foreach (var before in new[] { null, "#cores" })
        {
            Assert.True(CardMoves.MoveTo(pc, one, two, "#cores", before));
            Assert.Equal(new[] { "#cores", "#cores@cpu" }.Order(), Headings(two).Order());
            Assert.Equal(before is null ? "#cores" : "#cores@cpu", Headings(two)[0]);
            Assert.Equal(9, CardFlow.Section(CardFlow.Order(DeviceCards.CardFor(pc, two)!, two), "#cores@cpu").Count);
            Assert.True(CardMoves.MoveTo(pc, two, one, "#cores@cpu", null));
            Assert.Equal(["#cores"], Headings(one));
            Assert.Equal(["#cores"], Headings(two));
        }
    }

    /// <summary>Another drive has the id now: the card shows none of it, and keeps the place for the old one.</summary>
    [Fact]
    public void AGuest_IsNotReplacedByAnotherDevicesReading()
    {
        var (cpu, drive) = (Tile(Cpu), Tile(Drive));
        CardMoves.MoveTo(Pc(), drive, cpu, Warm, null);
        List<CardSensor> swapped = [.. Pc().Select(s => s.HardwareId == Drive ? s with { HardwareName = "WD Black SN850X" } : s)];
        Assert.DoesNotContain(Warm, DeviceCards.CardFor(swapped, cpu)!.AllSensorIds);
        Assert.Contains(Warm, On(cpu)); // it is back
        cpu.HiddenRows = [.. On(cpu).Where(i => i[0] != '#' && i != Warm)];
        Assert.False(CardMoves.IsEmpty(swapped, cpu));
    }

    /// <summary>A Threadripper's cores are closed: what stands behind them must not open them.</summary>
    [Fact]
    public void AClosedSection_StaysClosedWhenItMoves()
    {
        List<CardSensor> pc = [Sensor(Cpu, HardwareKind.Cpu, SensorKind.Load, "CPU Total"), .. Enumerable.Range(1, 64).Select(i => Sensor(Cpu, HardwareKind.Cpu, SensorKind.Clock, $"Core #{i}"))];
        var tile = new TileSpec { Type = WidgetType.Devices, Hardware = Cpu, ColSpan = 4, RowSpan = 9 };
        Assert.True(CardMoves.Reorder(pc, tile, "#cores", Load));
        Assert.Equal(["#cores", Load], CardFlow.Items(DeviceCards.CardFor(pc, tile)!, tile).Select(i => i.Id));
    }

    /// <summary>Whether it is in the standard selection can change later: a fan that turns for the first time.</summary>
    [Fact]
    public void WhatWasMoved_IsNeverThereTwice()
    {
        List<CardSensor> Fans(bool turned) => [.. Pc().Select(s => s.Name == "System Fan #1" ? s with { HasTurned = turned } : s)];
        const string fan = "chip/System Fan #1";
        var (board, cpu) = (Tile(DeviceCards.BoardKey), Tile(Cpu));
        board.Rows = [fan];
        Assert.True(CardMoves.MoveTo(Fans(false), board, cpu, fan, null));
        Assert.DoesNotContain(fan, DeviceCards.CardFor(Fans(true), board)!.Groups.SelectMany(g => g.SensorIds));
        Assert.True(CardMoves.MoveTo(Fans(false), cpu, board, fan, null));
        Assert.Contains(fan, DeviceCards.CardFor(Fans(false), board)!.Groups.SelectMany(g => g.SensorIds));
        Assert.Null(board.HiddenRows);
    }

    [Fact]
    public void AGuestThatIsSwitchedOff_CanBeSwitchedOnAgain()
    {
        var (cpu, drive) = (Tile(Cpu), Tile(Drive));
        CardMoves.MoveTo(Pc(), drive, cpu, Warm, null);
        var card = DeviceCards.CardFor(Pc(), cpu)!;
        DeviceCards.Choose(cpu, card, card.Groups.SelectMany(g => g.SensorIds).Where(id => id != Warm));
        Assert.DoesNotContain(Warm, On(cpu));
        card = DeviceCards.CardFor(Pc(), cpu)!;
        Assert.Contains(Warm, card.AllSensorIds);
        DeviceCards.Choose(cpu, card, card.Groups.SelectMany(g => g.SensorIds).Append(Warm));
        Assert.Contains(Warm, On(cpu));
        Assert.Null(cpu.HiddenRows);
    }

    [Fact]
    public void ARemovedTile_GivesBackWhatItTook()
    {
        var (cpu, board, drive) = (Tile(Cpu), Tile(DeviceCards.BoardKey), Tile(Drive));
        const string power = "cpu/CPU Cores";
        cpu.Rows = [power];
        cpu.RowSpan = Needed(cpu);
        cpu.HiddenRows = [Package]; // the user's own choice
        var (before, rows) = (On(cpu), cpu.RowSpan);
        var its = CardMoves.TakeOut(Pc(), cpu, power)!;
        var section = CardMoves.TakeOut(Pc(), cpu, "#cores")!;
        CardMoves.MoveTo(Pc(), cpu, board, Load, null);
        var twin = its.Clone();
        var doc = new DashboardDocument { Tiles = [cpu, drive, twin] };
        Assert.Empty(CardMoves.GiveBack(Pc(), doc, its)); // the other one still has it
        doc.Tiles.Remove(twin);
        Assert.Equal([cpu], CardMoves.GiveBack(Pc(), doc, twin));
        CardMoves.GiveBack(Pc(), doc, section);
        CardMoves.GiveBack(Pc(), doc, board);
        Assert.Equal(before, On(cpu));
        Assert.Equal((rows, Package), (cpu.RowSpan, Assert.Single(cpu.HiddenRows!)));

        // Also while the device is gone, one that isn't in the standard selection.
        its = CardMoves.TakeOut(Pc(), cpu, power)!;
        CardMoves.GiveBack([.. Pc().Where(s => s.HardwareId != Cpu)], doc, its);
        Assert.Equal(before, On(cpu));

        // A copy that has it switched off doesn't count as showing it.
        CardMoves.MoveTo(Pc(), cpu, board, Load, null);
        var copy = board.Clone();
        copy.HiddenRows = [Load];
        doc.Tiles.Add(copy);
        CardMoves.GiveBack(Pc(), doc, board);
        Assert.Equal(before, On(cpu));

        // A second tile of the same device had nothing from the first.
        var second = Tile(Cpu);
        second.Rows = [Package];
        Assert.Empty(CardMoves.GiveBack(Pc(), doc, second));
    }

    [Fact]
    public void ARelinkedReading_BelongsToItsNewDevice()
    {
        var its = new TileSpec { Type = WidgetType.Devices, Hardware = "old", HardwareName = "Old drive", Only = ["old/x"], Labels = new() { ["old"] = "Mine" } };
        var mixed = new TileSpec { Type = WidgetType.Devices, Hardware = Cpu, Only = [Load, "old/x"] };
        var drive = Tile(Drive);
        var doc = new DashboardDocument { Tiles = [its, mixed, drive] };
        doc.ReplaceSensor("old/x", Warm);
        CardMoves.Rehome(Pc(), doc, Warm);
        Assert.Equal((Drive, "Samsung SSD 980 1TB", "Mine"), (its.Hardware, its.HardwareName, its.Labels![Drive]));
        Assert.Equal([Warm], On(its));
        Assert.Equal(Cpu, mixed.Hardware);
        Assert.Equal([Load, Warm], On(mixed));
        Assert.Equal([Used], On(drive));

        // The old device's own tile has it and isn't there: then the new device shows it.
        (doc.Tiles, drive) = ([new TileSpec { Type = WidgetType.Devices, Hardware = "old", HardwareName = "Old drive", Rows = ["old/x"] }, Tile(Drive)], doc.Tiles[2]);
        doc.ReplaceSensor("old/x", Warm);
        CardMoves.Rehome(Pc(), doc, Warm);
        Assert.Equal([Warm, Used], On(doc.Tiles[1]));
    }

    [Fact]
    public void AHeadingFromAnotherCard_GoesWithItsLastReading()
    {
        var (board, cpu) = (Tile(DeviceCards.BoardKey), Tile(Cpu));
        var (boardStart, cpuStart) = (On(board), On(cpu));
        CardMoves.MoveTo(Pc(), board, cpu, "#fans", Load);
        CardMoves.MoveTo(Pc(), cpu, board, "chip/Pump Fan", null);
        Assert.Equal([Package, "#fans@board", "chip/System Fan #1", Load], On(cpu)[..4]);
        CardMoves.MoveTo(Pc(), cpu, board, "chip/System Fan #1", null);
        Assert.Equal(cpuStart, On(cpu));
        Assert.Null(cpu.RowOrder);
        Assert.Equal(boardStart, On(board));
    }

    [Fact]
    public void OntoAnotherCard_ItLivesThere_WithItsSize_AndComesHomeAgain()
    {
        var (cpu, drive) = (Tile(Cpu), Tile(Drive));
        var (cpuStart, driveStart) = (On(cpu), On(drive));
        CardMoves.Resize(Pc(), drive, Warm, new CardSize(12, 2));
        Assert.True(CardMoves.MoveTo(Pc(), drive, cpu, Warm, Load));
        Assert.Equal([Package, Warm, Load, .. cpuStart[2..]], On(cpu));
        Assert.Equal([Used], On(drive));
        Assert.Equal([Warm], cpu.Rows);
        Assert.Equal([Warm], drive.HiddenRows);
        Assert.Equal("12x2", cpu.ReadingSizes![Warm]);
        Assert.Null(drive.ReadingSizes);
        Assert.Equal((Needed(cpu), Needed(drive)), (cpu.RowSpan, drive.RowSpan));

        // The guest goes on to a third card, and leaves nothing on the second.
        var board = Tile(DeviceCards.BoardKey);
        Assert.True(CardMoves.MoveTo(Pc(), cpu, board, Warm, "#system"));
        Assert.Equal(Warm, On(board)[0]);
        Assert.Null(cpu.Rows);
        Assert.Null(cpu.HiddenRows);
        Assert.Equal(cpuStart, On(cpu));

        CardMoves.Resize(Pc(), board, Warm, null);
        Assert.True(CardMoves.MoveTo(Pc(), board, drive, Warm, Used));
        Assert.Equal(driveStart, On(drive));
        Assert.Null(drive.HiddenRows);
        Assert.Null(board.Rows);
        Assert.Null(board.ReadingSizes);
    }

    [Fact]
    public void OntoTheFreeDashboard_ItIsATileOfItsOwn()
    {
        var cpu = Tile(Cpu);
        cpu.OneColour = "#112233";
        CardMoves.Resize(Pc(), cpu, Load, new CardSize(3, 0));
        var its = CardMoves.TakeOut(Pc(), cpu, Load)!;
        Assert.Equal([Load], On(its));
        Assert.Equal((Cpu, "#112233", null), (its.Hardware, its.OneColour, its.ReadingSizes));
        Assert.False(string.IsNullOrEmpty(its.HardwareName));
        Assert.Equal(CardItemLook.Beside, CardFlow.Place(CardFlow.Items(DeviceCards.CardFor(Pc(), its)!, its)).Cells[0].Look); // the whole width
        Assert.Equal(Needed(its), its.RowSpan);
        Assert.DoesNotContain(Load, On(cpu));
        Assert.Null(CardMoves.TakeOut(Pc(), cpu, Load)); // not there any more
        Assert.Null(CardMoves.TakeOut(Pc(), cpu, "#fans"));

        // Another device's reading keeps its own device.
        CardMoves.MoveTo(Pc(), Drive2(), cpu, Warm, null);
        Assert.Equal(Drive, CardMoves.TakeOut(Pc(), cpu, Warm)!.Hardware);

        // And back on the big card.
        Assert.True(CardMoves.MoveTo(Pc(), its, cpu, Load, null));
        Assert.True(CardMoves.IsEmpty(Pc(), its));
        Assert.Equal(Load, On(cpu)[^1]);

        static TileSpec Drive2() => Tile(Drive);
    }

    [Fact]
    public void WithoutItsLastReading_ACardIsEmpty()
    {
        var (cpu, drive) = (Tile(Cpu), Tile(Drive));
        CardMoves.MoveTo(Pc(), drive, cpu, Warm, null);
        Assert.False(CardMoves.IsEmpty(Pc(), drive));
        CardMoves.MoveTo(Pc(), drive, cpu, Used, null);
        Assert.True(CardMoves.IsEmpty(Pc(), drive));
        Assert.False(CardMoves.IsEmpty([], drive)); // the device isn't there now: the tile waits for it

        // So does one with another device's reading that isn't there now.
        var guest = new TileSpec { Type = WidgetType.Devices, Hardware = Drive, HiddenRows = [Warm, Used], Rows = ["usb/Temperature"] };
        Assert.False(CardMoves.IsEmpty(Pc(), guest));
    }

    [Fact]
    public void TheHeight_FollowsTheCard_UnlessTheUserChoseAnother()
    {
        var tile = Tile(Drive);
        var usual = tile.RowSpan;
        Assert.True(CardMoves.Resize(Pc(), tile, Warm, new CardSize(12, 2)));
        Assert.False(CardMoves.Resize(Pc(), tile, Warm, new CardSize(12, 2)));
        Assert.True(tile.RowSpan > usual);
        CardMoves.Resize(Pc(), tile, Warm, null);
        Assert.Equal(usual, tile.RowSpan);

        tile.RowSpan = 30;
        CardMoves.Resize(Pc(), tile, Warm, new CardSize(12, 2));
        Assert.Equal(30, tile.RowSpan);

        var board = Tile(DeviceCards.BoardKey);
        board.RowSpan = 5;
        CardMoves.Resize(Pc(), board, "chip/System", new CardSize(12, 2));
        Assert.Equal(5, board.RowSpan);
    }

    [Theory]
    [InlineData(1, 0, 0)] // the middle of the tile is at the pointer
    [InlineData(5, 0, 4)]
    [InlineData(11, 0, 8)]
    [InlineData(4, 20, 4)] // one column aside there is nothing in the way
    [InlineData(1, 20, 0)] // nowhere free: around the pointer
    public void ANewTile_StandsAroundThePointer(int col, int row, int expected)
    {
        CellRect[] tiles = [new(0, 18, 4, 5)];
        Assert.Equal(new CellRect(expected, row, 4, 4), CardMoves.PlaceFor(tiles, col, row, 4, 4));
    }
}
