using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Tests;

public sealed class ImpossibleReadingFilterTests
{
    private static float? Filter(HardwareKind hardware, SensorKind kind, float? value)
    {
        var filter = new ImpossibleReadingFilter();
        filter.SetSensors([new HardwareInfo("h", "Device", hardware, null, "lhm")], [new SensorInfo("h/0", "h", "Sensor", kind, "", "lhm", null)]);
        var shown = filter.Filter(0, value);
        Assert.Equal(value is not null && shown is null && kind != SensorKind.Factor ? 1 : 0, filter.TakeDropped().Sum(d => d.Count));
        Assert.Empty(filter.TakeDropped());
        return shown;
    }

    [Theory]
    [InlineData(HardwareKind.Cpu, SensorKind.Temperature, -50.1f)]
    [InlineData(HardwareKind.Cpu, SensorKind.Temperature, 150.1f)]
    [InlineData(HardwareKind.Gpu, SensorKind.Temperature, 255f)]
    [InlineData(HardwareKind.Cpu, SensorKind.Power, 2001f)]
    [InlineData(HardwareKind.Gpu, SensorKind.Power, float.MaxValue)]
    [InlineData(HardwareKind.Gpu, SensorKind.Factor, -1f)]
    public void WhatCantBe_IsNoReading(HardwareKind hardware, SensorKind kind, float value) => Assert.Null(Filter(hardware, kind, value));

    [Theory]
    [InlineData(HardwareKind.Cpu, SensorKind.Temperature, -50f)]
    [InlineData(HardwareKind.Cpu, SensorKind.Temperature, 0f)]
    [InlineData(HardwareKind.Gpu, SensorKind.Temperature, 150f)]
    [InlineData(HardwareKind.Gpu, SensorKind.Power, 2000f)]
    [InlineData(HardwareKind.Cpu, SensorKind.Factor, -1f)]
    [InlineData(HardwareKind.Cpu, SensorKind.Clock, 99999f)]
    [InlineData(HardwareKind.SuperIo, SensorKind.Temperature, 216f)]
    [InlineData(HardwareKind.Psu, SensorKind.Power, 2100f)]
    [InlineData(HardwareKind.Cpu, SensorKind.Temperature, null)]
    [InlineData(HardwareKind.Cpu, SensorKind.Temperature, float.NaN)]
    public void EverythingElse_Passes(HardwareKind hardware, SensorKind kind, float? value) => Assert.Equal(value, Filter(hardware, kind, value));
}
