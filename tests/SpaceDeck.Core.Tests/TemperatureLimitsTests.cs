using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Tests;

public sealed class TemperatureLimitsTests
{
    private static (double, double)? Of(HardwareKind hardware, string name, string hardwareName = "", string id = "x", bool battery = false) =>
        TemperatureLimits.For(hardware, hardwareName, name, id, battery);

    [Theory]
    [InlineData("AMD Ryzen 9 3950X 16-Core Processor", 95d, 94, 100)]
    [InlineData("AMD Ryzen 5 3600", 95d, 94, 100)]
    [InlineData("AMD Ryzen 9 5950X", 90d, 92, 97)]
    [InlineData("AMD Ryzen 7 5800X3D", 90d, 89, 95)]
    [InlineData("AMD Ryzen 5 PRO 5650G", 95d, 94, 100)]
    [InlineData("AMD Ryzen 7 7800X3D 8-Core Processor", 89d, 88, 94)]
    [InlineData("AMD Ryzen 9 7950X3D", 89d, 88, 94)]
    [InlineData("AMD Ryzen 7 5700 8-Core Processor", 95d, 94, 100)] // not the 5700X's chip
    [InlineData("AMD Ryzen 7 5700X", 90d, 92, 97)]
    [InlineData("AMD Ryzen 7 9800X3D", 95d, 94, 100)]
    [InlineData("AMD Ryzen 9 9900X3D", 95d, 94, 100)]
    [InlineData("AMD Ryzen 9 9950X3D", 95d, 94, 100)]
    [InlineData("AMD Ryzen 9 7950X", null, 100, 105)] // works at 95 on purpose and overshoots to 101
    [InlineData("AMD Ryzen 9 9950X", null, 100, 105)]
    [InlineData("AMD Ryzen 9 7945HX3D", null, 100, 105)] // laptops
    [InlineData("AMD Ryzen 7 5800H with Radeon Graphics", null, 100, 105)]
    [InlineData("AMD Ryzen AI 9 HX 370", null, 100, 105)]
    [InlineData("AMD Ryzen 5 3400G", null, 100, 105)] // not Zen 2
    [InlineData("AMD Ryzen 5 5500", null, 100, 105)]
    [InlineData("AMD Ryzen Threadripper 3970X", null, 100, 105)]
    [InlineData("", null, 100, 105)]
    public void ARyzensLimits_GoByItsModel(string processor, double? rated, double warning, double critical)
    {
        Assert.Equal(rated, ProcessorLimits.RatedMaximum(processor));
        foreach (var name in new[] { "Core (Tctl/Tdie)", "Core (Tdie)", "Core (Tctl)", "CCDs Max (Tdie)" })
        {
            Assert.Equal((warning, critical), Of(HardwareKind.Cpu, name, processor));
        }
    }

    /// <summary>What a processor does at its limit, against what the alert makes of it.</summary>
    [Theory]
    [InlineData("AMD Ryzen 7 7800X3D", 89, true)] // slows down at 89 and gets no hotter
    [InlineData("AMD Ryzen 7 5800X3D", 90, true)]
    [InlineData("AMD Ryzen 7 7800X3D", 84, false)]
    [InlineData("AMD Ryzen 9 5950X", 90, false)] // boosts until there on purpose
    [InlineData("AMD Ryzen 9 7950X", 96, false)]
    [InlineData("AMD Ryzen 9 7950X", 102, true)]
    public void AStressTest_WarnsOnlyWhereItShould(string processor, double held, bool warns)
    {
        var (warning, critical) = Of(HardwareKind.Cpu, "Core (Tctl/Tdie)", processor)!.Value;
        var rule = new AlertRule { WarningAbove = warning, CriticalAbove = critical };
        var tracker = new AlertTracker("cpu");
        for (var i = 0; i < 30; i++)
        {
            tracker.Update(rule, held, i * 1000);
        }

        Assert.Equal(warns ? AlertLevel.Warning : AlertLevel.Normal, tracker.Level);
    }

    [Fact]
    public void AnIntelProcessor_HasALaptopsLimitsOnlyInALaptop()
    {
        Assert.Equal((85, 95), Of(HardwareKind.Cpu, "CPU Package", "Intel Core i7-13700H"));
        Assert.Equal((97, 100), Of(HardwareKind.Cpu, "CPU Package", "Intel Core i7-13700H", battery: true));
        Assert.Equal((97, 100), Of(HardwareKind.Cpu, "Core Max", "Intel Core Ultra 9 285H", battery: true));

        // A UPS on USB can count as a battery.
        Assert.Equal((85, 95), Of(HardwareKind.Cpu, "CPU Package", "Intel Core i9-14900K", battery: true));
        Assert.Equal((85, 95), Of(HardwareKind.Cpu, "Core Max", "Intel Core Ultra 9 285K", battery: true));
        Assert.Null(Of(HardwareKind.Cpu, "P-Core #1", "Intel Core i9-14900K")); // borrows the package's
    }

    [Theory]
    [InlineData(HardwareKind.Cooler, "Coolant", true)] // lianli:/LianLi/0
    [InlineData(HardwareKind.Cooler, "Liquid Temperature", true)]
    [InlineData(HardwareKind.Cooler, "Water", true)]
    [InlineData(HardwareKind.EmbeddedController, "Water In", true)]
    [InlineData(HardwareKind.SuperIo, "Coolant", true)]
    [InlineData(HardwareKind.Cooler, "Pump Motor", false)]
    [InlineData(HardwareKind.Cooler, "Temperature", false)]
    [InlineData(HardwareKind.Gpu, "GPU Liquid", false)]
    [InlineData(HardwareKind.Other, "Water", false)]
    public void OnlyRealCoolant_Has45And50(HardwareKind hardware, string name, bool isCoolant) =>
        Assert.Equal(isCoolant ? (45, 50) : null, Of(hardware, name));

    [Fact]
    public void OtherHardware()
    {
        Assert.Equal((60, 70), Of(HardwareKind.Storage, "Composite Temperature", id: "lhm:/nvme/0/temperature/0"));
        Assert.Equal((60, 70), Of(HardwareKind.Storage, "Temperature", id: "lhm:/ssd/1/temperature/0"));
        Assert.Equal((55, 60), Of(HardwareKind.Storage, "Temperature", id: "lhm:/hdd/2/temperature/0"));
        Assert.Equal((80, 88), Of(HardwareKind.Gpu, "GPU Core"));
        Assert.Equal((95, 105), Of(HardwareKind.Gpu, "GPU Hot Spot"));
        Assert.Equal((55, 85), Of(HardwareKind.Memory, "DIMM #1"));
        Assert.Equal((60, 90), TemperatureLimits.For(HardwareKind.Memory, "", "DIMM #1", "x", stick: (60, 90)));
        Assert.Null(Of(HardwareKind.Memory, "Thermal Sensor High Limit"));
        Assert.Equal((90, 105), Of(HardwareKind.SuperIo, "VRM MOS"));
        Assert.Null(Of(HardwareKind.SuperIo, "System"));
    }
}
