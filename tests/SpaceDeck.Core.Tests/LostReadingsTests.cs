using SpaceDeck.Core.Model;
using SpaceDeck.Core.Protocol;
using SpaceDeck.Core.Status;

namespace SpaceDeck.Core.Tests;

/// <summary>The mark beside a silent reading and the status line follow one rule.</summary>
public class LostReadingsTests
{
    [Theory]
    [InlineData(HardwareKind.Cooler, "lianli:/LianLi/0", null, SourceStatus.Ok, true)]
    [InlineData(HardwareKind.Cooler, "lianli:/LianLi/0", "lianli", SourceStatus.DeviceNotFound, false)] // FanControl is closed
    [InlineData(HardwareKind.Cooler, "lhm:/kraken/0", "lianli", SourceStatus.DeviceNotFound, true)]
    [InlineData(HardwareKind.SuperIo, "lhm:/lpc", null, SourceStatus.Ok, true)]
    [InlineData(HardwareKind.Gpu, "gpu:/0", null, SourceStatus.Ok, false)]
    [InlineData(HardwareKind.Gpu, "gpu:/0", "gpu", SourceStatus.Error, true)]
    [InlineData(HardwareKind.Storage, "lhm:/nvme/0", null, SourceStatus.Ok, false)]
    public void TheMark_AgreesWithTheStatusLine(HardwareKind kind, string hardware, string? source, SourceStatus status, bool isProblem)
    {
        SourceStatusEntry[] sources = source is null ? [] : [new(source, status, "x")];
        Assert.Equal(isProblem, LostReadings.IsProblem(kind, hardware, SensorKind.Temperature, sources, null));

        var now = new DateTime(2026, 12, 22, 22, 42, 0);
        var line = StatusPicker.Pick(new StatusInput
        {
            Now = now, Time = t => "9:00 PM", HasReadings = true, IsConnected = true, Sources = sources,
            Sensors = [new("s", hardware, "Device", kind, SensorKind.Temperature, "Coolant", "Coolant", null, true, now.AddHours(-1), false)],
        }).Line;
        Assert.Contains("No coolant reading", line.Text, StringComparison.Ordinal); // said either way
        Assert.Equal(isProblem, line.Severity == StatusSeverity.Warning);
    }

    [Theory]
    [InlineData(false, SensorKind.Temperature, false)]
    [InlineData(false, SensorKind.Load, true)] // the switch is only for the modules' temperatures
    [InlineData(true, SensorKind.Temperature, true)]
    [InlineData(null, SensorKind.Temperature, true)] // an older collector
    public void AMemoryTemperatureThatIsSwitchedOff_IsNoProblem(bool? isOn, SensorKind kind, bool isProblem) =>
        Assert.Equal(isProblem, LostReadings.IsProblem(HardwareKind.Memory, "lhm:/memory/dimm/1", kind, [],
            new CollectorStatusMessage(1000, true, true, false, 3600, true, true, "x", null, MemoryTemperaturesEnabled: isOn)));
}
