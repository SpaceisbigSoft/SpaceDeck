using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Tests;

public sealed class Svi2VoltagesTests
{
    private const string Core = "Core (SVI2 TFN)";

    [Theory]
    [InlineData(Core, 1.55f, true)] // an empty register, on processors that don't have it there
    [InlineData("SoC (SVI2 TFN)", 1.55f, true)]
    [InlineData(Core, 1.54375f, false)] // one step below
    [InlineData(Core, 1.09f, false)]
    [InlineData(Core, null, false)]
    [InlineData("Core #1 VID", 1.55f, false)]
    [InlineData("Vcore", 1.55f, false)]
    public void AnEmptyRegister_Reads155(string name, float? value, bool isEmpty) => Assert.Equal(isEmpty, Svi2Voltages.IsEmpty(name, value));

    [Fact]
    public void ItIsLeftOut_UntilItSaysSomething()
    {
        var voltages = new Svi2Voltages();
        Assert.True(voltages.LeavesOut("a", Core, 1.55f));
        Assert.False(voltages.IsBack("a", Core, 1.55f));
        Assert.True(voltages.IsBack("a", Core, 1.09f));
        Assert.False(voltages.LeavesOut("a", Core, 1.09f));
        Assert.False(voltages.IsBack("a", Core, 1.09f)); // in the list again
        Assert.False(voltages.LeavesOut("a", Core, 1.55f)); // a missed look: a voltage that was read stays
    }
}
