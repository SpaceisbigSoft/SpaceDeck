using System.Windows;
using SpaceDeck.App.Views;
using SpaceDeck.Core.Dashboards;

namespace SpaceDeck.App.Tests;

/// <summary>Where a dragged reading goes, and which size a dragged corner gives. Without any window.</summary>
public sealed class ReadingDragTests
{
    private const double Pitch = 86;
    private const double Row = 48;

    /// <summary>Two cards side by side, a clock beside them. The first card: a wide one, a heading, two small ones and a gap.</summary>
    private static ReadingScene Scene() => new(new Rect(0, 0, 12 * Pitch, 20 * Row),
        [
            new CardSpot("one", new Rect(0, 0, 332, 372),
            [
                new("wide", new Rect(0, 46, 332, 92), IsHeading: false, IsWide: true),
                new("#cores", new Rect(0, 138, 332, 43), IsHeading: true, IsWide: true),
                new("a", new Rect(0, 181, 74, 66), IsHeading: false, IsWide: false),
                new("b", new Rect(86, 181, 74, 128), IsHeading: false, IsWide: false),
            ]),
            new CardSpot("two", new Rect(344, 0, 332, 180), [new("c", new Rect(344, 46, 332, 92), IsHeading: false, IsWide: true)]),
        ],
        [new(0, 0, 4, 8), new(4, 0, 4, 4), new(8, 0, 4, 4)], Pitch, Row);

    private static ReadingDrop Drop(string id, double x, double y, CellRect? alone = null, string tile = "one")
    {
        var drag = new ReadingDrag(tile, id == "#cores" ? [id, "a", "b"] : [id], new Point(-500, -500), 1, alone);
        Assert.True(drag.Move(new Point(x, y), Scene));
        return drag.Drop;
    }

    [Theory]
    [InlineData(1, 4, false)]
    [InlineData(1, 5, true)]
    [InlineData(0.5, 9, false)] // drawn at half the size the pointer has to go as far
    [InlineData(0.5, 10, true)]
    public void AClick_IsNoDrag(double scale, double moved, bool isDrag)
    {
        var drag = new ReadingDrag("one", ["a"], new Point(10, 190), scale);
        Assert.Equal(isDrag, drag.Move(new Point(10 + moved, 190), Scene));
        Assert.Equal(isDrag, drag.IsStarted);
        drag.Move(new Point(100, 300), Scene);
        Assert.True(drag.Move(new Point(10, 190), Scene)); // back where it was: still a drag, that changes nothing
        Assert.Equal(ReadingDrop.None, drag.Drop);
    }

    [Theory]
    [InlineData("a", 20, 60, "wide")] // upper half of a wide one: above it
    [InlineData("a", 300, 130, "#cores")] // lower half: below it
    [InlineData("wide", 20, 190, "a")] // left half
    [InlineData("wide", 70, 190, "b")] // right half
    [InlineData("wide", 82, 190, "b")] // between two: the nearer one
    [InlineData("wide", 70, 300, "b")] // below a low one, in its line
    [InlineData("a", 150, 190, null)] // behind the last one
    [InlineData("a", 250, 200, null)] // the free room of the line
    [InlineData("a", 100, 360, null)] // the free room below
    [InlineData("#cores", 100, 60, "wide")]
    public void OnItsCard_ItGoesBeforeOrBehindWhatIsThere(string id, double x, double y, string? before)
    {
        var drop = Drop(id, x, y);
        Assert.Equal(("one", before), (drop.TileId, drop.BeforeId));
        Assert.Null(drop.Cells);
        Assert.False(drop.Mark.IsEmpty);
    }

    [Theory]
    [InlineData("a", 30, 190)] // on itself
    [InlineData("a", 90, 190)] // before the one that follows it
    [InlineData("b", 70, 190)] // behind the one before it
    [InlineData("b", 100, 360)] // the last one to the end
    [InlineData("a", 700, 40)] // another kind of tile
    [InlineData("a", -5, 40)] // beside the dashboard
    [InlineData("#cores", 20, 190)] // a section on its own readings
    [InlineData("#cores", 100, 360)] // the last section to the end
    [InlineData("#cores", 100, 130)] // behind what it stands behind
    public void NothingChanges(string id, double x, double y) => Assert.Equal(ReadingDrop.None, Drop(id, x, y));

    /// <summary>Behind a closed heading are readings that aren't seen: right below it is in front of them.</summary>
    [Fact]
    public void BelowAClosedHeading_ItGoesBeforeWhatIsHidden()
    {
        var card = new CardSpot("one", new Rect(0, 0, 332, 200),
            [new("x", new Rect(0, 0, 332, 40), false, true), new("#cores", new Rect(0, 40, 332, 40), true, true, "c1"), new("#more", new Rect(0, 80, 332, 40), true, true), new("y", new Rect(0, 120, 332, 40), false, true)]);
        string? Before(string[] ids, double y)
        {
            var drag = new ReadingDrag("one", ids, new Point(-500, -500));
            drag.Move(new Point(50, y), () => Scene() with { Cards = [card] });
            return drag.Drop.BeforeId;
        }

        Assert.Equal(("c1", "c1", "#cores"), (Before(["x"], 75), Before(["x"], 85), Before(["y"], 45)));
        Assert.Equal("#cores", Before(["#more", "y"], 45));
        Assert.Null(Before(["#more", "y"], 75)); // a section stays out of another one
    }

    [Fact]
    public void OnAnotherCard_ItGoesThere()
    {
        Assert.Equal(("two", "c"), (Drop("a", 400, 50).TileId, Drop("a", 400, 50).BeforeId));
        Assert.Equal(("two", null), (Drop("a", 400, 170).TileId, Drop("a", 400, 170).BeforeId));
        Assert.Equal(("two", "c"), (Drop("#cores", 400, 50).TileId, Drop("#cores", 400, 50).BeforeId));
        Assert.NotNull(Drop("#cores", 500, 500).Cells);
    }

    /// <summary>A card cut off by its tile: the line stays inside it.</summary>
    [Fact]
    public void TheMark_StaysOnTheCard()
    {
        var bounds = new Rect(0, 0, 332, 150);
        var scene = Scene() with { Cards = [Scene().Cards[0] with { TileId = "cut", Bounds = bounds, View = bounds }] };
        var drag = new ReadingDrag("one", ["x"], new Point(-500, -500));
        drag.Move(new Point(100, 20), () => scene);
        Assert.Equal(("cut", null), (drag.Drop.TileId, drag.Drop.BeforeId));
        Assert.True(bounds.Contains(drag.Drop.Mark), $"{drag.Drop.Mark}");
    }

    [Fact]
    public void OnTheFreeDashboard_ItGetsATile()
    {
        var drop = Drop("a", (6 * Pitch) + 3, (10 * Row) + 3);
        Assert.Null(drop.TileId);
        Assert.Equal((new CellRect(5, 10, 4, 4), (6, 10)), (drop.Cells!.Value, drop.Pointer));

        // The only one of its card takes the tile along, as large as that is, and the tile isn't in its own way.
        var own = new CellRect(4, 0, 4, 4);
        Assert.Equal(new CellRect(4, 3, 4, 4), Drop("c", (5 * Pitch) + 3, (4 * Row) - 3, own, "two").Cells);
    }

    /// <summary>What is scrolled out of sight lies under the title and the last line: a drop there is on the card's free room.</summary>
    [Fact]
    public void AReadingOutOfSight_IsNoTarget()
    {
        var cut = Scene().Cards[0] with { TileId = "cut", View = new Rect(0, 150, 332, 100) };
        var drag = new ReadingDrag("one", ["x"], new Point(-500, -500));
        drag.Move(new Point(20, 60), () => Scene() with { Cards = [cut] }); // over "wide", which isn't seen
        Assert.Equal(("cut", null), (drag.Drop.TileId, drag.Drop.BeforeId));
        Assert.True(cut.View.Contains(drag.Drop.Mark), $"{drag.Drop.Mark}");
        drag.Move(new Point(20, 200), () => Scene() with { Cards = [cut] });
        Assert.Equal("a", drag.Drop.BeforeId);
    }

    // ── Sizes. ──

    private static ReadingResize Resize(int cellUnits, CardItemLook look, CardSize? own = null, int units = 12, double width = 332, double scale = 1) =>
        new(new CardCell(new CardItem("a", Size: own), 0, cellUnits, 0, 0, 0, look), units, width, scale, new Point(100, 100));

    [Fact]
    public void TheCorner_GoesInSteps_FromTheSizeThatIsShown()
    {
        const double unit = (332 + 12) / 12.0;
        var resize = Resize(4, CardItemLook.Normal);
        CardSize? At(double units, double height) => resize.At(new Point(100 + (units * unit), 100 + height));
        Assert.Null(At(0, 0)); // automatic stays automatic
        Assert.Null(At(0.4, 20));
        Assert.Equal(new CardSize(6, 1), At(1.2, 0));
        Assert.Equal(new CardSize(3, 0), At(-1, -40));
        Assert.Equal(new CardSize(8, 2), At(4, 50));
        Assert.Equal(new CardSize(12, 1), At(30, 0));
        Assert.Equal(new CardSize(3, 0), At(-30, -500));

        // Drawn beside its graph a reading is lower than a normal one: large is as much further, and narrower alone isn't small.
        var beside = Resize(12, CardItemLook.Beside);
        Assert.Null(beside.At(new Point(100, 100)));
        Assert.Null(beside.At(new Point(100, 150)));
        Assert.Equal(new CardSize(12, 2), beside.At(new Point(100, 160)));
        Assert.Equal(new CardSize(6, 1), beside.At(new Point(100 - (6 * unit), 100)));
        Assert.Equal(new CardSize(6, 2), Resize(6, CardItemLook.Large, new(6, 2)).At(new Point(100, 100)));

        // Alone in its line a small or large one has as far to a normal one as that is then high.
        var small = new ReadingResize(new CardCell(new CardItem("a", Size: new(12, 0)), 0, 12, 0, 0, 0, CardItemLook.Small), 12, 332, 1, new Point(100, 100), w => w >= 8);
        Assert.Equal(new CardSize(12, 1), small.At(new Point(100, 120)));
        Assert.Equal(new CardSize(6, 0), small.At(new Point(100 - (6 * unit), 120)));

        // Twice the text, twice the way.
        Assert.Null(Resize(4, CardItemLook.Normal, scale: 2).At(new Point(100, 165)));
        Assert.Equal(new CardSize(4, 2), Resize(4, CardItemLook.Normal, scale: 2).At(new Point(100, 180)));
    }

    [Fact]
    public void TheArrows_GoOneStep()
    {
        Assert.Equal(new CardSize(6, 1), Resize(4, CardItemLook.Normal).Step(1, 0));
        Assert.Equal(new CardSize(3, 1), Resize(4, CardItemLook.Normal).Step(-1, 0));
        Assert.Equal(new CardSize(4, 2), Resize(4, CardItemLook.Normal).Step(0, 1));
        Assert.Null(Resize(12, CardItemLook.Beside).Step(1, 0));
        Assert.Equal(new CardSize(3, 0), Resize(3, CardItemLook.Small, new(3, 0)).Step(-1, -1));
    }

    /// <summary>On a narrow card a line has fewer units: every step changes what is seen, and the whole line stays the whole line on a wider card.</summary>
    [Fact]
    public void ANarrowCard_HasFewerWidths()
    {
        Assert.Equal(new CardSize(12, 1), Resize(6, CardItemLook.Normal, units: 8, width: 240).Step(1, 0));
        Assert.Equal(new CardSize(6, 1), Resize(8, CardItemLook.Beside, new(12, 1), units: 8, width: 240).Step(-1, 0));
        Assert.Equal(new CardSize(12, 1), Resize(4, CardItemLook.Normal, units: 8, width: 240).At(new Point(400, 100)));

        // Two thirds of a wide card stay that when only the height is changed here.
        Assert.Equal(new CardSize(8, 2), Resize(8, CardItemLook.Beside, new(8, 1), units: 8, width: 240).Step(0, 1));
        Assert.Equal(new CardSize(8, 2), Resize(8, CardItemLook.Beside, new(8, 1), units: 8, width: 240).At(new Point(100, 180)));
    }

    [Fact]
    public void ASize_InWords()
    {
        Assert.Equal("Load: 50 % wide, large", Resize(4, CardItemLook.Normal).Describe("Load", new(6, 2)));
        Assert.Equal("Load: 33 % wide, normal", Resize(4, CardItemLook.Normal).Describe("Load", null));
        Assert.Equal("Load: 100 % wide, small", Resize(4, CardItemLook.Normal, units: 8).Describe("Load", new(12, 0)));
    }
}
