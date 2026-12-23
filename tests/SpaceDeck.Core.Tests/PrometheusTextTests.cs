using SpaceDeck.Core.Export;
using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Tests;

public class PrometheusTextTests
{
    private const string Cpu = "lhm:/intelcpu/0";

    private static readonly HardwareInfo[] Hardware = [new(Cpu, "Intel Core i7-12700K", HardwareKind.Cpu, null, "lhm")];

    [Fact]
    public void Build_WritesOneGaugeInBaseUnits()
    {
        ExportSensor[] sensors =
        [
            new("lhm:/intelcpu/0/temperature/0", Cpu, "CPU Package", SensorKind.Temperature, "°C", 45f, 30f, 80f),
            new("lhm:/intelcpu/0/load/0", Cpu, "CPU Total", SensorKind.Load, "%", 12.5f, null, null),
            new("lhm:/intelcpu/0/clock/1", Cpu, "Core #1", SensorKind.Clock, "MHz", 4875.5f, null, null),
            new("lhm:/intelcpu/0/missing/0", Cpu, "No reading", SensorKind.Power, "W", null, null, null),
            new("lhm:/memory/0/data/0", "lhm:/memory/0", "Memory Used", SensorKind.Data, "GB", 16f, null, null),
            new("calc:ab12", "calc", "Fan \"A\"\\B\nC", SensorKind.Fan, "RPM", 1200f, null, null),
            new("lhm:/intelcpu/0/temperature/0", Cpu, "Duplicate", SensorKind.Temperature, "°C", 99f, null, null),
        ];

        const string Expected =
            "# HELP spacedeck_sensor_value Current sensor reading in the base unit named by the unit label (temperatures in degrees Celsius, percentages as 0-1 ratios).\n" +
            "# TYPE spacedeck_sensor_value gauge\n" +
            "spacedeck_sensor_value{id=\"lhm:/intelcpu/0/temperature/0\",hardware=\"Intel Core i7-12700K\",name=\"CPU Package\",type=\"temperature\",unit=\"celsius\"} 45\n" +
            "spacedeck_sensor_value{id=\"lhm:/intelcpu/0/load/0\",hardware=\"Intel Core i7-12700K\",name=\"CPU Total\",type=\"load\",unit=\"ratio\"} 0.125\n" +
            "spacedeck_sensor_value{id=\"lhm:/intelcpu/0/clock/1\",hardware=\"Intel Core i7-12700K\",name=\"Core #1\",type=\"clock\",unit=\"hertz\"} 4875500000\n" +
            "spacedeck_sensor_value{id=\"lhm:/memory/0/data/0\",hardware=\"lhm:/memory/0\",name=\"Memory Used\",type=\"data\",unit=\"bytes\"} 17179869184\n" +
            "spacedeck_sensor_value{id=\"calc:ab12\",hardware=\"calc\",name=\"Fan \\\"A\\\"\\\\B\\nC\",type=\"fan\",unit=\"rpm\"} 1200\n";

        Assert.Equal(Expected, PrometheusText.Build(Hardware, sensors));
    }

    [Fact]
    public void Build_WithNoSensors_StillDescribesTheMetric()
    {
        var text = PrometheusText.Build([], []);

        Assert.StartsWith("# HELP spacedeck_sensor_value ", text, StringComparison.Ordinal);
        Assert.EndsWith("# TYPE spacedeck_sensor_value gauge\n", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Build_WithStatus_AddsUpAndLastUpdateAfterTheSensors()
    {
        ExportSensor[] sensors = [new("lhm:/intelcpu/0/temperature/0", Cpu, "CPU Package", SensorKind.Temperature, "°C", 45f, null, null)];
        var last = DateTimeOffset.FromUnixTimeMilliseconds(1_766_245_200_123);

        var text = PrometheusText.Build(Hardware, sensors, up: true, last);

        Assert.StartsWith(PrometheusText.Build(Hardware, sensors), text, StringComparison.Ordinal);
        Assert.Contains("# TYPE spacedeck_up gauge\nspacedeck_up 1\n", text, StringComparison.Ordinal);
        Assert.EndsWith(
            "# TYPE spacedeck_last_update_timestamp_seconds gauge\nspacedeck_last_update_timestamp_seconds 1766245200.123\n",
            text,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Build_WhenDown_SaysZeroAndLeavesOutAnUnknownLastUpdate()
    {
        var text = PrometheusText.Build([], [], up: false, lastUpdate: null);

        Assert.EndsWith("# TYPE spacedeck_up gauge\nspacedeck_up 0\n", text, StringComparison.Ordinal);
        Assert.DoesNotContain("spacedeck_last_update_timestamp_seconds", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Build_LeavesOutNonFiniteValues()
    {
        ExportSensor[] sensors =
        [
            new("a", Cpu, "NaN", SensorKind.Power, "W", float.NaN, null, null),
            new("b", Cpu, "Inf", SensorKind.Power, "W", float.PositiveInfinity, null, null),
        ];

        Assert.DoesNotContain("spacedeck_sensor_value{", PrometheusText.Build(Hardware, sensors), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("plain", "plain")]
    [InlineData("a\"b", "a\\\"b")]
    [InlineData("a\\b", "a\\\\b")]
    [InlineData("a\nb", "a\\nb")]
    [InlineData("45 °C", "45 °C")]
    public void EscapeLabel_EscapesBackslashQuoteAndNewline(string value, string expected)
    {
        Assert.Equal(expected, PrometheusText.EscapeLabel(value));
    }

    [Theory]
    [InlineData(SensorKind.Voltage, 1.25f, "volts", "1.25")]
    [InlineData(SensorKind.Control, 37.3f, "ratio", "0.373")]
    [InlineData(SensorKind.Humidity, 45f, "ratio", "0.45")]
    [InlineData(SensorKind.SmallData, 512f, "bytes", "536870912")]
    [InlineData(SensorKind.Energy, 52000f, "joules", "187200")]
    [InlineData(SensorKind.Throughput, 2048f, "bytes_per_second", "2048")]
    [InlineData(SensorKind.TimeSpan, 3725f, "seconds", "3725")]
    [InlineData(SensorKind.TemperatureDifference, 12.5f, "celsius", "12.5")]
    public void Build_ScalesToBaseUnit(SensorKind kind, float value, string unit, string expected)
    {
        ExportSensor[] sensors = [new("s", Cpu, "S", kind, "", value, null, null)];

        var line = PrometheusText.Build(Hardware, sensors).Split('\n')[2];

        Assert.EndsWith($"unit=\"{unit}\"}} {expected}", line, StringComparison.Ordinal);
    }

    [Fact]
    public void BaseUnit_CoversEveryKind()
    {
        foreach (var kind in Enum.GetValues<SensorKind>())
        {
            var (type, _, scale) = PrometheusText.BaseUnit(kind);
            Assert.Matches("^[a-z_]+$", type);
            Assert.True(scale > 0);
        }

        Assert.Equal("furlongs", PrometheusText.BaseUnit(SensorKind.Other, "furlongs").Unit);
    }
}
