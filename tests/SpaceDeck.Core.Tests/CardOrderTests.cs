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
}
