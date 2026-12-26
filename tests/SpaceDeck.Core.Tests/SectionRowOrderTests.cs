using SpaceDeck.Core.Dashboards;

namespace SpaceDeck.Core.Tests;

public sealed class SectionRowOrderTests
{
    private static string Sorted(string rows, params string[]? order) =>
        string.Join(' ', SectionRowOrder.Sort(rows.Split(' '), r => r, r => r.StartsWith('#'), order));

    [Fact]
    public void WithoutAnOrder_TheRowsStayAsTheyAre()
    {
        Assert.Equal("a b c", Sorted("a b c", null));
        Assert.Equal("a b c", Sorted("a b c"));
    }

    [Fact]
    public void RowsWithoutAPlace_FollowInTheirAutomaticOrder() => Assert.Equal("c a b d", Sorted("a b c d", "c", "gone", "c"));

    [Fact]
    public void Headings_KeepTheirPlace_AndTheirRows() => Assert.Equal("#one used temp #two used temp", Sorted("#one temp used #two temp used", "used", "temp"));

    private static readonly RowPlace[] Places =
    [
        new("Temperature", 0), new("Load", 0),
        new("P-Core 1", 1, IsFixed: true), new("P-Core 2", 1, IsFixed: true), new("Power", 1), new("Vcore", 1),
    ];

    [Fact]
    public void ARow_MovesOnlyWithinItsGroup()
    {
        Assert.Equal(["Load", "Temperature", "P-Core 1", "P-Core 2", "Power", "Vcore"], SectionRowOrder.Move(Places, 0, up: false));
        Assert.False(SectionRowOrder.CanMove(Places, 0, up: true));
        Assert.False(SectionRowOrder.CanMove(Places, 1, up: false));
        Assert.False(SectionRowOrder.CanMove(Places, 5, up: false));
        Assert.Equal(Places.Select(p => p.Key), SectionRowOrder.Move(Places, 1, up: false));
    }

    [Fact]
    public void ARow_PassesAllTheCoresAtOnce_AndACoreDoesNotMove()
    {
        Assert.Equal(["Temperature", "Load", "Power", "P-Core 1", "P-Core 2", "Vcore"], SectionRowOrder.Move(Places, 4, up: true));
        Assert.False(SectionRowOrder.CanMove(Places, 3, up: false));
        RowPlace[] first = [new("Power", 1), new("P-Core 1", 1, true), new("P-Core 2", 1, true)];
        Assert.Equal(["P-Core 1", "P-Core 2", "Power"], SectionRowOrder.Move(first, 0, up: false));
    }
}
