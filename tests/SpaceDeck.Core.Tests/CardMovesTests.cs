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
    public void AHeading_MovesByItself()
    {
        var tile = Tile(DeviceCards.BoardKey);
        var start = On(tile);
        Assert.Equal(["#system", "#voltages", "#fans"], start.Where(i => i[0] == '#'));
        Assert.True(CardMoves.Reorder(Pc(), tile, "#fans", "#voltages"));
        Assert.Equal("#fans", On(tile)[start.ToList().IndexOf("#voltages")]);
        Assert.Equal(start.Order(), On(tile).Order());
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
        Assert.Null(CardMoves.TakeOut(Pc(), cpu, "#cores"));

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
