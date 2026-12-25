using SpaceDeck.Core.Protocol;
using SpaceDeck.Core.Search;
using SpaceDeck.Core.Status;

namespace SpaceDeck.Core.Tests;

public class SwitchedOffGroupsTests
{
    private static CollectorStatusMessage Status(bool drives, bool network, bool usb, bool? memory, bool? graphics) =>
        new(1000, drives, network, usb, 3600, true, true, "x", null, MemoryTemperaturesEnabled: memory, GpuEnabled: graphics);

    [Fact]
    public void NamesWhatIsOff_InOrder()
    {
        Assert.Equal("Not read because it is switched off: drives, network adapters, memory temperatures.",
            SwitchedOffGroups.Text(SwitchedOffGroups.Of(Status(false, false, true, false, true))));
        Assert.Equal("Not read because it is switched off: USB fan and cooler controllers, graphics cards. Leave the USB controllers off while FanControl uses them.",
            SwitchedOffGroups.Text(SwitchedOffGroups.Of(Status(true, true, false, true, false))));
    }

    [Fact]
    public void WhatIsNotKnown_IsNotCalledOff()
    {
        Assert.Empty(SwitchedOffGroups.Of(null));
        Assert.Empty(SwitchedOffGroups.Of(Status(true, true, true, null, null))); // an older collector
        Assert.Empty(SwitchedOffGroups.Of(Status(true, true, true, true, true)));
    }

    [Fact]
    public void EveryKey_IsARowOfTroubleshooting()
    {
        var off = SwitchedOffGroups.Of(Status(false, false, false, false, false));
        Assert.Equal(5, off.Count);
        Assert.All(off, g => Assert.Contains(SettingsIndex.All, e => e.Key == g.Key && e.Tab == SettingsIndex.Troubleshooting));
    }
}
