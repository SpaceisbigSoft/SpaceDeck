using SpaceDeck.Core.Dashboards;

namespace SpaceDeck.Core.Tests;

/// <summary>Order, sizes and places of the readings on a device's card.</summary>
public sealed class CardFlowTests
{
    private static DeviceCard Card(params CardGroup[] groups) => new("cpu", "CPU", "Processor", groups, [.. groups.SelectMany(g => g.SensorIds)], 0);

    private static CardGroup Readings(params string[] ids) => new(null, CardGroupStyle.Readings, ids);

    private static CardGroup Fans(params string[] ids) => new("Fans", CardGroupStyle.Readings, ids) { Key = "fans" };

    private static CardGroup Cores(int count) => new("Cores", CardGroupStyle.Cores, [.. Enumerable.Range(1, count).Select(n => $"c{n}")]) { Key = "cores", StartsFolded = count > 32 };

    private static TileSpec Spec() => new() { Type = WidgetType.Devices };

    /// <summary>"a:4N b:8B | …": a line per bar, each item with its units and the first letter of its look.</summary>
    private static string Draw(CardPlan plan) => string.Join(" | ", plan.Cells.GroupBy(c => c.Line).Select(l => string.Join(" ", l.Select(c => $"{c.Item.Id}:{c.Units}{c.Look.ToString()[0]}"))));

    private static CardPlan Place(DeviceCard card, TileSpec? spec = null, int units = CardFlow.Units) => CardFlow.Place(CardFlow.Items(card, spec ?? Spec()), units);

    [Theory]
    [InlineData(1, "a1:12B", 92)]
    [InlineData(2, "a1:6N a2:6N", 128)]
    [InlineData(3, "a1:4N a2:4N a3:4N", 128)]
    [InlineData(4, "a1:4N a2:4N a3:4N | a4:12B", 220)]
    [InlineData(5, "a1:4N a2:4N a3:4N | a4:6N a5:6N", 256)]
    public void Automatic_ThreeInALine_AndTheLastLineIsFull(int count, string drawn, double height)
    {
        var plan = Place(Card(Readings([.. Enumerable.Range(1, count).Select(n => $"a{n}")])));
        Assert.Equal((drawn, height), (Draw(plan), plan.Height));
    }

    [Fact]
    public void Cores_AreFourInALine_UnderTheirHeading_AndStaySmall()
    {
        var card = Card(Readings("a"), Cores(6));
        var plan = Place(card);
        Assert.Equal("a:12B | #cores:12H | c1:3S c2:3S c3:3S c4:3S | c5:3S c6:3S", Draw(plan));
        Assert.Equal((0, 3, 92.0 + 43 + 66), (plan.Cells[6].Col, plan.Cells[7].Col, plan.Cells[6].Top));
        Assert.Equal(92 + 43 + 132, plan.Height);
        Assert.Equal(120 + 56 + (2 * 86), CardFlow.Place(CardFlow.Items(card, Spec()), scale: 1.3).Height); // whole pixels
    }

    [Fact]
    public void VeryManyCores_AreClosed_UntilTheyAreOpened()
    {
        var card = Card(Readings("a"), Cores(96));
        var closed = CardFlow.Items(card, Spec());
        Assert.Equal(["a", "#cores"], closed.Select(i => i.Id));
        Assert.Equal((96, 92.0 + 43 + 36), (closed[1].FoldedCount, CardFlow.Place(closed).Height));
        Assert.Equal(98, CardFlow.Items(card, Spec(), key => key == "#cores").Count);

        var spec = Spec();
        spec.RowOrder = [.. CardFlow.Move(CardFlow.Order(card, spec), "c7", "a")];
        Assert.Equal(["c7", "a", "#cores"], CardFlow.Items(card, spec).Select(i => i.Id)); // dragged out: always there
        spec.RowOrder = [.. CardFlow.Move(CardFlow.StandardOrder(card), "a", "c9")]; // among them: the ones behind it close too
        Assert.Equal(["#cores", "a"], CardFlow.Items(card, spec).Select(i => i.Id));
    }

    [Theory]
    [InlineData(332, 12)]
    [InlineData(294, 12)]
    [InlineData(246, 8)]
    [InlineData(150, 4)]
    [InlineData(20, 4)]
    public void ANarrowCard_HasFewerUnits(double width, int units) => Assert.Equal(units, CardFlow.UnitsFor(width));

    [Fact]
    public void OnANarrowCard_FewerStandSideBySide()
    {
        var card = Card(Readings("a", "b", "c"), Cores(3));
        Assert.Equal("a:4N b:4N | c:8B | #cores:8H | c1:4S c2:4S | c3:4S", Draw(Place(card, units: 8)));
        Assert.Equal("a:4N | b:4N | c:4N | #cores:4H | c1:2S c2:2S | c3:2S", Draw(Place(card, units: 4)));
    }

    [Fact]
    public void AReadingWithItsOwnSize_KeepsIt_AndTheOthersFillTheLine()
    {
        var card = Card(Readings("a", "b", "c", "d"));
        var spec = Spec();
        CardFlow.Resize(spec, "a", new CardSize(8, 2));
        Assert.Equal("a:8L b:4N | c:6N d:6N", Draw(Place(card, spec)));
        Assert.Equal(200 + 128, Place(card, spec).Height);
        CardFlow.Resize(spec, "b", new CardSize(6, 0));
        Assert.Equal("a:8L | b:6S c:6N | d:12B", Draw(Place(card, spec))); // beside a there is no room for b
        CardFlow.Resize(spec, "a", null);
        CardFlow.Resize(spec, "b", null);
        Assert.Null(spec.ReadingSizes);

        CardFlow.Resize(spec, "a", new CardSize(12, 1));
        Assert.Equal("a:8B | b:4N c:4N | d:8B", Draw(Place(card, spec, 8))); // never wider than the card
        CardFlow.Resize(spec, "a", new CardSize(3, 1));
        Assert.Equal("a:3N b:5N c:4N | d:12B", Draw(Place(card, spec))); // whole units
    }

    [Theory]
    [InlineData("4x1", true)]
    [InlineData("12x2", true)]
    [InlineData("5x1", false)]
    [InlineData("4x3", false)]
    [InlineData("4x-1", false)]
    [InlineData("4", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void OnlyRealSizesCount(string? text, bool isOne) => Assert.Equal(isOne ? text : null, CardSize.Parse(text)?.ToString());

    [Fact]
    public void AnEdgeGoesToTheNearestSize_AndAKeyByOneStep()
    {
        Assert.Equal(new CardSize(4, 1), CardFlow.Nearest(4.8, 120));
        Assert.Equal(new CardSize(6, 2), CardFlow.Nearest(5.2, 170));
        Assert.Equal(new CardSize(12, 0), CardFlow.Nearest(40, 10));
        Assert.Equal(new CardSize(12, 1), CardFlow.Nearest(12, CardFlow.BesideHeight));

        var cells = Place(Card(Readings("a"), Cores(1))).Cells;
        Assert.Equal(new CardSize(8, 1), CardFlow.Step(cells[0], -1, 0));
        Assert.Equal(new CardSize(12, 2), CardFlow.Step(cells[0], 1, 1));
        Assert.Equal(new CardSize(4, 0), CardFlow.Step(cells[2], 1, -1));
    }

    [Fact]
    public void TheOrder_IsFree_AlsoForHeadings_AndANewReadingStandsAfterItsUsualNeighbour()
    {
        var card = Card(Readings("a", "b"), Fans("f1", "f2"));
        var spec = Spec();
        Assert.Equal(["a", "b", "#fans", "f1", "f2"], CardFlow.Order(card, spec));
        CardFlow.SaveOrder(spec, card, CardFlow.Move(CardFlow.Order(card, spec), "f2", "a"));
        Assert.Equal(["f2", "a", "b", "#fans", "f1"], spec.RowOrder!);
        CardFlow.SaveOrder(spec, card, CardFlow.Move(CardFlow.Order(card, spec), "#fans", null));
        Assert.Equal(["f2", "a", "b", "#fans", "f1"], CardFlow.Items(card, spec).Select(i => i.Id));

        var more = Card(Readings("a", "new", "b"), Fans("f1", "f2", "f3"));
        Assert.Equal(["f2", "f3", "a", "new", "b", "#fans", "f1"], CardFlow.Order(more, spec));

        // One that is gone keeps its place for when it is back.
        var less = Card(Readings("a", "b"), Fans("f1"));
        CardFlow.SaveOrder(spec, less, CardFlow.Move(CardFlow.Order(less, spec), "b", "a"));
        Assert.Equal(["f2", "b", "a", "#fans", "f1"], CardFlow.Order(card, spec));

        CardFlow.SaveOrder(spec, card, CardFlow.StandardOrder(card));
        Assert.Null(spec.RowOrder);
    }

    /// <summary>The rest stands in the standard order now, but not with the one that is gone.</summary>
    [Fact]
    public void ReorderedWhileOneIsGone_ItsPlaceIsKept()
    {
        var spec = Spec();
        spec.RowOrder = ["c", "b", "a"];
        var less = Card(Readings("a", "c"));
        CardFlow.SaveOrder(spec, less, CardFlow.Move(CardFlow.Order(less, spec), "a", "c"));
        Assert.Equal(["a", "c"], CardFlow.Order(less, spec));
        Assert.Equal(["a", "c", "b"], CardFlow.Order(Card(Readings("a", "b", "c")), spec));
    }

    [Fact]
    public void AHeadingWithNothingBelowIt_IsntShown()
    {
        var card = Card(Readings("a"), Fans("f1"));
        var spec = Spec();
        spec.RowOrder = ["f1", "a", "#fans"];
        Assert.Equal(["f1", "a"], CardFlow.Order(card, spec));
        Assert.Equal(["#fans", "f1"], CardFlow.Section(CardFlow.StandardOrder(card), "#fans"));
        Assert.Empty(CardFlow.Section(["a"], "b"));
    }

    [Fact]
    public void AMove_IsBeforeOrAfterTheTarget_AlsoFromAnotherCard()
    {
        string[] order = ["a", "b", "c"];
        Assert.Equal(["a", "x", "b", "c"], CardFlow.Move(order, "x", "b"));
        Assert.Equal(["b", "a", "c"], CardFlow.Move(order, "a", "b", after: true));
        Assert.Equal(["b", "c", "a"], CardFlow.Move(order, "a", null));
        Assert.Equal(["a", "b", "c", "x"], CardFlow.Move(order, "x", "gone"));
        Assert.Same(order, CardFlow.Move(order, "a", "a"));
    }
}
