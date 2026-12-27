using SpaceDeck.Core.Cooling;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Status;

namespace SpaceDeck.Core.Tests;

/// <summary>Which fan sensors count as a pump, by the names LibreHardwareMonitor and the plugin give them.</summary>
public sealed class PumpNamesTests
{
    [Theory]
    [InlineData("Pump Fan", null, true)] // MSI
    [InlineData("Pump Fan #1", null, true)]
    [InlineData("CPU Pump Fan", null, true)]
    [InlineData("AIO Pump", null, true)] // ASUS
    [InlineData("Water Pump", null, true)] // ASRock
    [InlineData("Lian Li GA II LCD Pump RPM", null, true)]
    [InlineData("Pump Fan", "Front fan", true)] // as before: only a header that takes either goes by its new name
    [InlineData("System Fan #5 / Pump", null, false)] // Gigabyte
    [InlineData("System Fan #5 / Pump", "System Fan #5 / Pump", false)]
    [InlineData("CPU Fan #2 / Pump", "Front fan", false)] // ASRock
    [InlineData("System Fan #5 / Pump", "AIO pump", true)]
    [InlineData("CPU Optional Fan", null, false)]
    public void APump_IsKnownByItsName(string original, string? shown, bool expected)
    {
        Assert.Equal(expected, PumpNames.IsPump(original, shown));
        Assert.Equal(expected, StatusNames.IsPumpHeader(SensorKind.Fan, HardwareKind.SuperIo, original, shown));
        Assert.Equal(expected ? 0 : null, CoolingParts.Choose([new CoolingFan(original, false, true, true, shown)]).Pump);
        var picks = CoolerScreenLayout.Pick([new ScreenSensor("f", "chip", HardwareKind.SuperIo, SensorKind.Fan, original, false, ShownName: shown)], null);
        Assert.Equal(expected, picks.Pump is not null);
    }

    /// <summary>The restart of a cooler's USB stays as careful as it was: such a header must turn too.</summary>
    [Fact]
    public void ForTheCoolersRestart_AHeaderThatTakesEitherStillCounts() =>
        Assert.Equal([1], CoolerRestartSensors.PumpHeaders(new SensorCatalog(1, [new HardwareInfo("chip", "chip", HardwareKind.SuperIo, null, "lhm")],
            [.. new[] { "CPU Fan", "System Fan #5 / Pump" }.Select(n => new SensorInfo(n, "chip", n, SensorKind.Fan, "RPM", "lhm", null))])));
}
