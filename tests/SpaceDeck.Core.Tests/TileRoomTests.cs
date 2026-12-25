using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Layout;
using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Tests;

/// <summary>Where tiles may go, whole rows, and the keys of a cooling group's fans.</summary>
public class TileRoomTests
{
    private static readonly ScreenLayoutGrid Frame = new(12, 5); // 1920 × 480

    [Fact]
    public void ATileInsideTheFrame_StaysInsideIt()
    {
        var tile = new CellRect(0, 0, 3, 5);
        var room = TileRoom.For(tile, Frame);
        Assert.Equal(tile, room.Moved(tile, 0, 3));
        Assert.Equal(new CellRect(9, 0, 3, 5), room.Moved(tile, 20, 0));
        Assert.Equal(5, room.Resized(WidgetType.Section, tile, 3, 9).RowSpan);

        var small = new CellRect(0, 1, 3, 2);
        Assert.Equal(new CellRect(0, 3, 3, 2), TileRoom.For(small, Frame).Moved(small, 0, 9));
        Assert.Equal(4, TileRoom.For(small, Frame).Resized(WidgetType.Bar, small, 3, 9).RowSpan);
    }

    [Fact]
    public void OneOutside_AndAnyTileWithoutAFrame_GoesAsFarDownAsWanted()
    {
        var below = new CellRect(0, 6, 3, 2);
        Assert.Equal(16, TileRoom.For(below, Frame).Moved(below, 0, 10).Row);
        Assert.Equal(0, TileRoom.For(below, Frame).Moved(below, 0, -10).Row); // and comes back in
        Assert.Equal(16, TileRoom.For(below, null).Moved(below, 0, 10).Row);
        Assert.Equal(40, TileRoom.For(below, null).Resized(WidgetType.Bar, below, 3, 99).RowSpan);

        // Right of a narrow frame it may use the whole grid, as before.
        var right = new CellRect(8, 0, 2, 2);
        Assert.Equal(new TileRoom(12, int.MaxValue), TileRoom.For(right, new ScreenLayoutGrid(6, 11)));
        Assert.Equal(6, TileRoom.For(right with { Col = 2 }, new ScreenLayoutGrid(6, 11)).Columns);
    }

    [Fact]
    public void AList_EndsWithAWholeRow()
    {
        Assert.Equal(160, WholeRows.HeightOf(176, 40, 6, 234));
        Assert.Equal(195, WholeRows.HeightOf(195, 40, 6, 234)); // the fifth row fits; only the gap after it doesn't
        Assert.Equal(176, WholeRows.HeightOf(176, 40, 6, 154)); // all of it fits
        Assert.Equal(156, WholeRows.HeightOf(156, 40, 6, 154)); // also where a gap after the last row would not
        Assert.Equal(30, WholeRows.HeightOf(30, 40, 6, 234)); // not even one: as before
        Assert.Equal(176, WholeRows.HeightOf(176, 0, 6, 234));
    }

    [Theory]
    [InlineData("System Fan #1", "System Fan #1", HardwareKind.SuperIo, true, "System Fan #1")]
    [InlineData("Pump", "Pump Fan", HardwareKind.SuperIo, false, "Pump")] // no other row of that name
    [InlineData("Pump", "Pump Fan", HardwareKind.SuperIo, true, "Pump Fan")]
    [InlineData("Pump", "Pump", HardwareKind.SuperIo, true, "Motherboard pump")]
    [InlineData("Pump", "Pump", HardwareKind.Cooler, true, "Cooler pump")] // a second cooler's
    [InlineData("Pump", "Pump", HardwareKind.Cooler, false, "Pump")]
    public void AFanCalledPump_HasAKeyOfItsOwn(string name, string original, HardwareKind hardware, bool hasPumpRow, string key) =>
        Assert.Equal(key, CoolingParts.FanKey(name, original, hardware, hasPumpRow));
}
