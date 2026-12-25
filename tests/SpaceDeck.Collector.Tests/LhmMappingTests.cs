using System.Reflection;
using LibreHardwareMonitor.Hardware;
using SpaceDeck.Core.Model;
using SpaceDeck.Sources.Lhm;

namespace SpaceDeck.Collector.Tests;

/// <summary>
/// LibreHardwareMonitor's names for things, in SpaceDeck's words. They are matched as text, so a name that changes in an
/// update of the library would only show as sensors that turned into "Other": these tests fail instead.
/// </summary>
public sealed class LhmMappingTests
{
    [Theory]
    [InlineData("Motherboard", HardwareKind.Motherboard)]
    [InlineData("SuperIO", HardwareKind.SuperIo)]
    [InlineData("EmbeddedController", HardwareKind.EmbeddedController)]
    [InlineData("Cpu", HardwareKind.Cpu)]
    [InlineData("GpuNvidia", HardwareKind.Gpu)]
    [InlineData("GpuAmd", HardwareKind.Gpu)]
    [InlineData("GpuIntel", HardwareKind.Gpu)]
    [InlineData("Memory", HardwareKind.Memory)]
    [InlineData("Storage", HardwareKind.Storage)]
    [InlineData("Network", HardwareKind.Network)]
    [InlineData("Cooler", HardwareKind.Cooler)]
    [InlineData("Psu", HardwareKind.Psu)]
    [InlineData("Battery", HardwareKind.Battery)]
    public void Hardware_IsMappedByItsName(string lhm, HardwareKind expected)
    {
        Assert.True(Enum.TryParse<HardwareType>(lhm, out var type), $"LibreHardwareMonitor has no {lhm} any more.");
        Assert.Equal(expected, LhmMapping.ToHardwareKind(type));
    }

    [Fact]
    public void NoKindOfHardware_IsLeftToOther()
    {
        Assert.DoesNotContain(Enum.GetValues<HardwareType>(), t => LhmMapping.ToHardwareKind(t) == HardwareKind.Other);
        Assert.Equal(HardwareKind.Other, LhmMapping.ToHardwareKind((HardwareType)9999));
    }

    /// <summary>Same words on both sides, so a mix-up of two (Data and SmallData are 1024 apart) shows here.</summary>
    [Fact]
    public void EverySensor_KeepsItsKind()
    {
        // Conductivity has no kind of its own in SpaceDeck; a type a later version adds belongs in one or in this line.
        SensorType[] types = [.. Enum.GetValues<SensorType>().Where(t => t.ToString() != "Conductivity")];
        Assert.Equal(types.Select(t => t.ToString()), types.Select(t => LhmMapping.ToSensorKind(t).ToString()));
    }

    [Fact]
    public void AnUnknownSensor_IsOther() => Assert.Equal(SensorKind.Other, LhmMapping.ToSensorKind((SensorType)9999));

    [Fact]
    public void Ids_AreTheLibrarysOwn_WithItsPrefix()
    {
        // Dashboards, history and renamed sensors are kept under these.
        var hardware = DispatchProxy.Create<IHardware, Identified>();
        ((Identified)(object)hardware).Id = new Identifier("gpu-nvidia", "0");
        var sensor = DispatchProxy.Create<ISensor, Identified>();
        ((Identified)(object)sensor).Id = new Identifier("gpu-nvidia", "0", "temperature", "2");

        Assert.Equal("lhm:/gpu-nvidia/0", LhmMapping.HardwareId(hardware));
        Assert.Equal("lhm:/gpu-nvidia/0/temperature/2", LhmMapping.SensorId(sensor));
    }

    [Fact]
    public void AGarbledName_IsReplacedByWords()
    {
        foreach (var kind in Enum.GetValues<HardwareKind>())
        {
            Assert.False(string.IsNullOrWhiteSpace(LhmMapping.FallbackName(kind)), kind.ToString());
        }

        Assert.Equal("Memory module", LhmMapping.FallbackName(HardwareKind.Memory));
        Assert.Equal("Power supply", LhmMapping.FallbackName(HardwareKind.Psu));
    }

    /// <summary>Hardware or a sensor of which only the identifier is asked.</summary>
    public class Identified : DispatchProxy
    {
        public Identifier? Id { get; set; }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            targetMethod?.Name == "get_Identifier" ? Id : throw new NotSupportedException(targetMethod?.Name);
    }
}
