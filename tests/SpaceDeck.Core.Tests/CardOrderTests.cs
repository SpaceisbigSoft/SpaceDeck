using SpaceDeck.Core.Dashboards;

namespace SpaceDeck.Core.Tests;

public sealed class CardOrderTests
{
    [Fact]
    public void ACard_TakesThePlaceOfTheOther()
    {
        Assert.Equal(["b", "a", "c"], CardOrder.Move(["a", "b", "c"], null, "b", "a"));
        Assert.Equal(["b", "a", "c"], CardOrder.Move(["a", "b", "c"], null, "a", "b"));
        Assert.Equal(["hidden", "b", "a"], CardOrder.Move(["a", "hidden", "b"], null, "a", "b"));
    }

    /// <summary>A drive that is unplugged now comes back where it was.</summary>
    [Fact]
    public void ADeviceThatIsAway_KeepsItsPlace()
    {
        Assert.Equal(["cpu", "gpu", "usb", "ram"], CardOrder.Move(["cpu", "ram", "gpu"], ["cpu", "gpu", "usb", "ram"], "gpu", "ram"));
        Assert.Equal(["usb", "ram", "cpu"], CardOrder.Move(["cpu", "ram"], ["usb", "cpu", "ram"], "ram", "cpu"));
    }

    [Fact]
    public void AnUnknownCard_ChangesNothing() => Assert.Equal(["a", "b"], CardOrder.Move(["a", "b"], null, "x", "a"));

    /// <summary>New hardware after a move: beside the card it usually follows, not at the end.</summary>
    [Theory]
    [InlineData("cpu gpu board ram ssd1", "ram gpu cpu board ssd0", "ram ssd1 gpu cpu board")]
    [InlineData("cpu gpu2 board ram", "cpu ram gpu board", "cpu gpu2 ram board")]
    [InlineData("cpu gpu board", "board gpu", "board cpu gpu")]
    [InlineData("a b", "x y", "a b")]
    [InlineData("a b", "", "a b")]
    public void ANewDevice_StandsWhereItUsuallyDoes(string cards, string order, string expected) =>
        Assert.Equal(expected, string.Join(' ', CardOrder.Sort(cards.Split(' '), c => c, order.Split(' ', StringSplitOptions.RemoveEmptyEntries))));
}
