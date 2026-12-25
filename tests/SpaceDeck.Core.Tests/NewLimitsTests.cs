using System.Globalization;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Tests;

/// <summary>The notice after an update from 0.2.3 names only limits that are new, and only for what the PC has.</summary>
public class NewLimitsTests
{
    private static NewLimits.Reading Of(HardwareKind hardware, string hardwareName, string name, string id = "x", bool hasBattery = false) =>
        new(hardware, hardwareName, name, TemperatureLimits.For(hardware, hardwareName, name, id, hasBattery)!.Value);

    private static string? Text(params NewLimits.Reading[] readings) => NewLimits.Text(readings, hasBattery: false, TemperatureUnit.Celsius, CultureInfo.InvariantCulture);

    private static readonly NewLimits.Reading Coolant = Of(HardwareKind.Cooler, "GA II LCD", "Coolant");
    private static readonly NewLimits.Reading Disk = Of(HardwareKind.Storage, "WD Blue", "Temperature", "lhm:/hdd/0/temperature/0");
    private static readonly NewLimits.Reading Stick = Of(HardwareKind.Memory, "Stick (#1)", "DIMM #1");
    private static readonly NewLimits.Reading X3D = Of(HardwareKind.Cpu, "AMD Ryzen 7 7800X3D 8-Core Processor", "Core (Tctl/Tdie)");

    [Fact]
    public void NamesEachKindOnce_WithItsLimits() =>
        Assert.Equal("New limits, warning and critical: coolant 45 and 50 °C, processor 88 and 94 °C, memory sticks 55 and 85 °C, hard disks 55 and 60 °C.",
            Text(Stick, Disk, X3D, Coolant, Stick, Disk));

    [Fact]
    public void WhatStayedAsItWas_IsNotNamed()
    {
        Assert.Null(Text());
        Assert.Null(Text(
            Of(HardwareKind.Cpu, "Intel Core i9-14900K", "CPU Package"), Of(HardwareKind.Cpu, "Intel Core i9-14900K", "Core Max"),
            Of(HardwareKind.Cpu, "AMD Ryzen 9 9950X 16-Core Processor", "Core (Tctl/Tdie)"), Of(HardwareKind.Cpu, "AMD Ryzen 9 9950X 16-Core Processor", "CCDs Max (Tdie)"),
            Of(HardwareKind.Gpu, "RTX 3060 Ti", "GPU Core"), Of(HardwareKind.Gpu, "RTX 3060 Ti", "GPU Hot Spot"),
            Of(HardwareKind.Storage, "Samsung 990", "Composite Temperature", "lhm:/nvme/0/temperature/0"), Of(HardwareKind.SuperIo, "NCT6687D", "VRM MOS")));
    }

    [Fact]
    public void ALaptopKeepsItsLimits_ADesktopWithABatteryDoesNot()
    {
        string? With(string processor) => NewLimits.Text([Of(HardwareKind.Cpu, processor, "CPU Package", hasBattery: true)], hasBattery: true, TemperatureUnit.Celsius, CultureInfo.InvariantCulture);
        Assert.Null(With("Intel Core i7-13700H"));
        Assert.Equal("New limits, warning and critical: processor 85 and 95 °C.", With("Intel Core i9-14900K"));
    }

    [Fact]
    public void SticksWithOtherLimits_AndFahrenheit()
    {
        Assert.Equal("New limits, warning and critical: memory sticks from 55 and 85 °C.", Text(Stick with { Limits = (70, 90) }, Stick));
        Assert.Equal("New limits, warning and critical: coolant 113 and 122 °F.",
            NewLimits.Text([Coolant], hasBattery: false, TemperatureUnit.Fahrenheit, CultureInfo.InvariantCulture));
    }
}
