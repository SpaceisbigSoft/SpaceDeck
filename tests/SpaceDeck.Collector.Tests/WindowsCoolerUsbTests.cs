using SpaceDeck.Collector.Plugins;
using SpaceDeck.Core.Cooling;

namespace SpaceDeck.Collector.Tests;

/// <summary>The Windows side of "Restart cooler USB", as far as it goes without touching a device.</summary>
public sealed class WindowsCoolerUsbTests
{
    [Theory]
    [InlineData("")]
    [InlineData(@"USB\VID_046D&PID_C52B\5&1A2B3C&0&4")] // another maker's device
    [InlineData(@"USB\VID_0416&PID_7395&MI_00\6&1A2B3C&0&0000")] // one part of the cooler
    [InlineData(@"USB\VID_0416&PID_7395\")]
    [InlineData(@"USB\VID_0416&PID_7395\*")]
    [InlineData("USB\\VID_0416&PID_7395\\1\" /force")]
    [InlineData("/restart-device")]
    public async Task AnythingButAWholeCooler_IsRefused_BeforeWindowsIsAsked(string id)
    {
        // ArgumentException and not Win32Exception: it never got as far as starting pnputil.
        var refused = await Assert.ThrowsAsync<ArgumentException>(() => new WindowsCoolerUsb().RestartAsync(id));
        Assert.Equal("instanceId", refused.ParamName);
    }

    [Fact]
    public void TheDeviceList_HoldsCoolersOnly()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        // Most PCs have USB devices and none of these coolers: whatever is found must be one, whole ids and each once.
        var found = new WindowsCoolerUsb().FindCoolers();
        Assert.All(found, id => Assert.True(CoolerUsbDevice.IsCooler(id), id));
        Assert.Equal(found.Count, found.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }
}
