using System.Reflection;
using LibreHardwareMonitor.Hardware;
using SpaceDeck.Sources.Lhm;

namespace SpaceDeck.Collector.Tests;

/// <summary>The CMOS battery of two Gigabyte boards, which LibreHardwareMonitor 0.9.6 shows at little more than half.</summary>
public sealed class BoardFixesTests
{
    [Theory]
    [InlineData("Gigabyte X570 AORUS MASTER", "it8688e", 8, 1f, 10f, true)]
    [InlineData("Gigabyte X570 AORUS ULTRA", "it8688e", 8, 1f, 10f, true)]
    [InlineData("Gigabyte X570 AORUS PRO", "it8688e", 8, 10f, 10f, false)] // the same chip, right in the table
    [InlineData("Gigabyte B550 AORUS MASTER", "it8688e", 8, 1f, 10f, false)]
    [InlineData("Gigabyte X570 AORUS MASTER", "it8688e", 8, 10f, 10f, false)] // a later LibreHardwareMonitor that has it right
    [InlineData("Gigabyte X570 AORUS MASTER", "it8792e", 8, 1f, 1f, false)] // the second chip measures it too
    [InlineData("Gigabyte X570 AORUS MASTER", "it8688e", 7, 1f, 10f, false)]
    [InlineData(null, "it8688e", 8, 1f, 10f, false)]
    public void OnlyTheseTwoBoards_AndOnlyTheirWrongDivider(string? board, string chip, int index, float ri, float rf, bool expected) =>
        Assert.Equal(expected, BoardFixes.IsHalvedBattery(board, Voltage(chip, index, ri, rf)));

    [Theory]
    [InlineData(1.705f, 3.1f)] // a full one
    [InlineData(1.32f, 2.4f)] // an empty one stays an empty one
    [InlineData(3.1f, 3.1f)] // twice of that is no battery: the reading was right
    [InlineData(null, null)]
    public void TheBattery_ReadsWhatItHas(float? reading, float? volts) =>
        Assert.Equal(volts is { } v ? Math.Round(v, 2) : null, BoardFixes.BatteryVolts(reading) is { } b ? Math.Round(b, 2) : (double?)null);

    /// <summary>LibreHardwareMonitor's own sensor, so its parameters are the real ones.</summary>
    private static ISensor Voltage(string chip, int index, float ri, float rf)
    {
        var assembly = typeof(Computer).Assembly;
        var settings = Activator.CreateInstance(typeof(Computer).GetNestedType("Settings", BindingFlags.NonPublic)!, nonPublic: true)!;
        var hardware = new Lpc(new Identifier("lpc", chip, "0"), (ISettings)settings);
        ParameterDescription[] parameters = [new("Ri [kΩ]", "", ri), new("Rf [kΩ]", "", rf), new("Vf [V]", "", 0)];
        return (ISensor)Activator.CreateInstance(assembly.GetType("LibreHardwareMonitor.Hardware.Sensor")!,
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null,
            ["CMOS Battery", index, false, SensorType.Voltage, hardware, parameters, settings, false], null)!;
    }

    private sealed class Lpc(Identifier id, ISettings settings) : Hardware("chip", id, settings)
    {
        public override HardwareType HardwareType => HardwareType.SuperIO;

        public override void Update()
        {
        }
    }
}
