using SpaceDeck.Core.Formatting;

namespace SpaceDeck.Core.Tests;

public class MemorySlotsTests
{
    [Fact]
    public void Sticks_AreCalledByTheirSlot_WhenThatIsCertain()
    {
        Assert.Equal(["DIMM 2", "DIMM 4"], MemorySlots.StickNames(["DIMM #1", "DIMM #3"], [2, 4]));
        string?[] none = [null, null];
        Assert.Equal(none, MemorySlots.StickNames(["DIMM #1", "DIMM #3"], []));
        Assert.Equal(none, MemorySlots.StickNames(["DIMM #1", "DIMM #3"], [2, null]));
        Assert.Equal(none, MemorySlots.StickNames(["DIMM #0", "DIMM #1"], [1, 1])); // two controllers with a channel A each
        Assert.Equal(none, MemorySlots.StickNames(["DIMM #1", "Temperature"], [2, 4]));
    }

    [Theory]
    [InlineData("G.Skill DDR5 - #1", "G.Skill DDR5 - DIMM 2")]
    [InlineData("G Skill Intl - F5-8000J4048F24G (#1)", "G Skill Intl - F5-8000J4048F24G (DIMM 2)")]
    [InlineData("Memory module", "Memory module")]
    public void TheHeadingOverAStick_NamesItsSlot(string group, string expected) => Assert.Equal(expected, MemorySlots.GroupHeading(group, "DIMM 2"));

    [Theory]
    [InlineData("Controller0-DIMMA1", 1)]
    [InlineData("Controller0-DIMMA2", 2)]
    [InlineData("Controller1-DIMMB1", 3)]
    [InlineData("Controller1-DIMMB2", 4)]
    [InlineData("DIMM_B2", 4)]
    [InlineData("ChannelA-DIMM0", 1)]
    [InlineData("ChannelB-DIMM1", 4)]
    [InlineData("DIMM 3", 3)]
    [InlineData("DIMM1", 1)]
    [InlineData("P0 CHANNEL A", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void SlotNumber_ReadsCommonLocators(string? locator, int? expected) =>
        Assert.Equal(expected, MemorySlots.SlotNumber(locator));
}
