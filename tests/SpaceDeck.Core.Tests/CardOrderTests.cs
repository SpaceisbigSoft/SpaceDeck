using SpaceDeck.Core.Dashboards;

namespace SpaceDeck.Core.Tests;

public sealed class CardOrderTests
{
    /// <summary>A drive that is unplugged now comes back where it was.</summary>
    [Fact]
    public void WhatIsAway_KeepsItsPlace()
    {
        Assert.Equal(["cpu", "gpu", "usb", "ram"], CardOrder.WithGone(["cpu", "gpu", "ram"], ["cpu", "gpu", "usb", "ram"]));
        Assert.Equal(["usb", "ram", "cpu"], CardOrder.WithGone(["ram", "cpu"], ["usb", "cpu", "ram"]));
        Assert.Equal(["a", "b"], CardOrder.WithGone(["a", "b"], null));
    }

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
