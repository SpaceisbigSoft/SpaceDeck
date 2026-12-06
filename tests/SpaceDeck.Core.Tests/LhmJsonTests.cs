using System.Text.Json;
using System.Text.RegularExpressions;
using SpaceDeck.Core.Export;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Tests;

public class LhmJsonTests
{
    private const string Cpu = "lhm:/intelcpu/0";
    private const string Board = "lhm:/motherboard";
    private const string SuperIo = "lhm:/lpc/nct6798d/0";

    private static readonly HardwareInfo[] Hardware =
    [
        new(Cpu, "Intel Core i7-12700K", HardwareKind.Cpu, null, "lhm"),
        new(Board, "ASUS PRIME Z690-P", HardwareKind.Motherboard, null, "lhm"),
        new(SuperIo, "Nuvoton NCT6798D", HardwareKind.SuperIo, Board, "lhm"),
    ];

    // Catalog order on purpose differs from LHM's type order (Power sorts before Temperature and Load).
    private static readonly ExportSensor[] Sensors =
    [
        new("lhm:/intelcpu/0/temperature/0", Cpu, "CPU Package", SensorKind.Temperature, "°C", 45f, 31.5f, 80.5f),
        new("lhm:/intelcpu/0/load/0", Cpu, "CPU Total", SensorKind.Load, "%", 12.5f, null, 100f),
        new("lhm:/intelcpu/0/power/0", Cpu, "CPU Package", SensorKind.Power, "W", 65.5f, 10f, 125f),
        new("lhm:/lpc/nct6798d/0/fan/1", SuperIo, "Fan #2", SensorKind.Fan, "RPM", 1200f, 1100f, 1500f),
        new("lhm:/lpc/nct6798d/0/voltage/0", SuperIo, "Vcore", SensorKind.Voltage, "V", 1.25f, 0.5f, 1.375f),
    ];

    [Fact]
    public void Build_MatchesLhmTree()
    {
        const string Expected = """
            {"id":0,"Text":"Sensor","Min":"Min","Value":"Value","Max":"Max","ImageURL":"","Version":"0.9.6","Children":[
              {"id":1,"Text":"DESKTOP","Min":"","Value":"","Max":"","ImageURL":"images_icon/computer.png","Children":[
                {"id":2,"Text":"Intel Core i7-12700K","Min":"","Value":"","Max":"","HardwareId":"/intelcpu/0","ImageURL":"images_icon/cpu.png","Children":[
                  {"id":3,"Text":"Powers","Min":"","Value":"","Max":"","ImageURL":"images_icon/power.png","Children":[
                    {"id":4,"Text":"CPU Package","Min":"10.0 W","Value":"65.5 W","Max":"125.0 W","SensorId":"/intelcpu/0/power/0","Type":"Power","ImageURL":"images/transparent.png","Children":[]}]},
                  {"id":5,"Text":"Temperatures","Min":"","Value":"","Max":"","ImageURL":"images_icon/temperature.png","Children":[
                    {"id":6,"Text":"CPU Package","Min":"31.5 °C","Value":"45.0 °C","Max":"80.5 °C","SensorId":"/intelcpu/0/temperature/0","Type":"Temperature","ImageURL":"images/transparent.png","Children":[]}]},
                  {"id":7,"Text":"Load","Min":"","Value":"","Max":"","ImageURL":"images_icon/load.png","Children":[
                    {"id":8,"Text":"CPU Total","Min":"-","Value":"12.5 %","Max":"100.0 %","SensorId":"/intelcpu/0/load/0","Type":"Load","ImageURL":"images/transparent.png","Children":[]}]}]},
                {"id":9,"Text":"ASUS PRIME Z690-P","Min":"","Value":"","Max":"","HardwareId":"/motherboard","ImageURL":"images_icon/mainboard.png","Children":[
                  {"id":10,"Text":"Nuvoton NCT6798D","Min":"","Value":"","Max":"","HardwareId":"/lpc/nct6798d/0","ImageURL":"images_icon/chip.png","Children":[
                    {"id":11,"Text":"Voltages","Min":"","Value":"","Max":"","ImageURL":"images_icon/voltage.png","Children":[
                      {"id":12,"Text":"Vcore","Min":"0.500 V","Value":"1.250 V","Max":"1.375 V","SensorId":"/lpc/nct6798d/0/voltage/0","Type":"Voltage","ImageURL":"images/transparent.png","Children":[]}]},
                    {"id":13,"Text":"Fans","Min":"","Value":"","Max":"","ImageURL":"images_icon/fan.png","Children":[
                      {"id":14,"Text":"Fan #2","Min":"1100 RPM","Value":"1200 RPM","Max":"1500 RPM","SensorId":"/lpc/nct6798d/0/fan/1","Type":"Fan","ImageURL":"images/transparent.png","Children":[]}]}]}]}]}]}
            """;

        Assert.Equal(Compact(Expected), LhmJson.Build("DESKTOP", Hardware, Sensors));
    }

    [Fact]
    public void Build_UsesFahrenheitWhenAsked()
    {
        var json = LhmJson.Build("PC", Hardware, Sensors, TemperatureUnit.Fahrenheit);

        Assert.Contains("\"Value\":\"113.0 °F\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public void Build_PutsSensorsOfUnknownHardwareUnderAStandIn()
    {
        ExportSensor[] sensors = [new("calc:ab12", "calc", "CPU + GPU", SensorKind.Power, "W", 250f, null, null)];

        using var doc = JsonDocument.Parse(LhmJson.Build("PC", [], sensors));
        var hardware = doc.RootElement.GetProperty("Children")[0].GetProperty("Children")[0];

        Assert.Equal("calc", hardware.GetProperty("Text").GetString());
        Assert.Equal("/calc", hardware.GetProperty("HardwareId").GetString());
        Assert.Equal("images_icon/computer.png", hardware.GetProperty("ImageURL").GetString());
        var sensor = hardware.GetProperty("Children")[0].GetProperty("Children")[0];
        Assert.Equal("/calc/ab12", sensor.GetProperty("SensorId").GetString());
        Assert.Equal("250.0 W", sensor.GetProperty("Value").GetString());
        Assert.Equal("-", sensor.GetProperty("Max").GetString());
    }

    [Fact]
    public void Build_WritesHardwareWhoseParentsFormALoop()
    {
        HardwareInfo[] hardware =
        [
            new("x:/a", "A", HardwareKind.Other, "x:/b", "x"),
            new("x:/b", "B", HardwareKind.Other, "x:/a", "x"),
        ];

        using var doc = JsonDocument.Parse(LhmJson.Build("PC", hardware, []));
        var top = doc.RootElement.GetProperty("Children")[0].GetProperty("Children");

        Assert.Equal(1, top.GetArrayLength());
        Assert.Equal("A", top[0].GetProperty("Text").GetString());
        Assert.Equal("B", top[0].GetProperty("Children")[0].GetProperty("Text").GetString());
    }

    [Fact]
    public void Build_NumbersNodesInDocumentOrder()
    {
        using var doc = JsonDocument.Parse(LhmJson.Build("PC", Hardware, Sensors));
        var ids = new List<int>();
        Collect(doc.RootElement, ids);

        Assert.Equal(Enumerable.Range(0, ids.Count), ids);

        static void Collect(JsonElement node, List<int> ids)
        {
            ids.Add(node.GetProperty("id").GetInt32());
            foreach (var child in node.GetProperty("Children").EnumerateArray())
            {
                Collect(child, ids);
            }
        }
    }

    [Fact]
    public void Build_EscapesQuotesInNames()
    {
        HardwareInfo[] hardware = [new("x:/a", "Say \"hi\"\\", HardwareKind.Other, null, "x")];

        using var doc = JsonDocument.Parse(LhmJson.Build("PC", hardware, []));

        Assert.Equal("Say \"hi\"\\", doc.RootElement.GetProperty("Children")[0].GetProperty("Children")[0].GetProperty("Text").GetString());
    }

    [Theory]
    [InlineData(SensorKind.Temperature, 45.04f, "45.0 °C")]
    [InlineData(SensorKind.Voltage, 1.2126f, "1.213 V")]
    [InlineData(SensorKind.Current, 1.5f, "1.500 A")]
    [InlineData(SensorKind.Power, 125.33f, "125.3 W")]
    [InlineData(SensorKind.Clock, 4875.5f, "4875.5 MHz")]
    [InlineData(SensorKind.Load, 37.26f, "37.3 %")]
    [InlineData(SensorKind.Control, 60f, "60.0 %")]
    [InlineData(SensorKind.Level, 100f, "100.0 %")]
    [InlineData(SensorKind.Humidity, 45f, "45 %")]
    [InlineData(SensorKind.Frequency, 50f, "50.0 Hz")]
    [InlineData(SensorKind.Fan, 1250f, "1250 RPM")]
    [InlineData(SensorKind.Flow, 98.76f, "98.8 L/h")]
    [InlineData(SensorKind.Factor, 1.5f, "1.500")]
    [InlineData(SensorKind.Data, 45.9f, "45.9 GB")]
    [InlineData(SensorKind.SmallData, 2048f, "2048.0 MB")]
    [InlineData(SensorKind.Throughput, 280000f, "273.4 KB/s")]
    [InlineData(SensorKind.Throughput, 2097152f, "2.0 MB/s")]
    [InlineData(SensorKind.TimeSpan, 3725f, "1:02:05")]
    [InlineData(SensorKind.TimeSpan, 90061f, "25:01:01")]
    [InlineData(SensorKind.Timing, 13.75f, "13.750 ns")]
    [InlineData(SensorKind.Energy, 52000f, "52000 mWh")]
    [InlineData(SensorKind.Noise, 35f, "35 dBA")]
    [InlineData(SensorKind.TemperatureDifference, 12.5f, "12.5 °C")]
    public void FormatValue_UsesLhmPrecisionAndUnit(SensorKind kind, float value, string expected)
    {
        Assert.Equal(expected, LhmJson.FormatValue(kind, value));
    }

    [Fact]
    public void FormatValue_ConvertsToFahrenheit()
    {
        Assert.Equal("212.0 °F", LhmJson.FormatValue(SensorKind.Temperature, 100f, TemperatureUnit.Fahrenheit));
        Assert.Equal("18.0 °F", LhmJson.FormatValue(SensorKind.TemperatureDifference, 10f, TemperatureUnit.Fahrenheit));
    }

    [Fact]
    public void FormatValue_ShowsDashWithoutAReading()
    {
        Assert.Equal("-", LhmJson.FormatValue(SensorKind.Voltage, null));
        Assert.Equal("-", LhmJson.FormatValue(SensorKind.Voltage, float.NaN));
        Assert.Equal("-", LhmJson.FormatValue(SensorKind.Voltage, float.PositiveInfinity));
    }

    [Fact]
    public void FormatValue_AddsOwnUnitForOther()
    {
        Assert.Equal("1.500 x", LhmJson.FormatValue(SensorKind.Other, 1.5f, unit: "x"));
        Assert.Equal("1.500", LhmJson.FormatValue(SensorKind.Other, 1.5f));
    }

    [Theory]
    [InlineData("lhm:/intelcpu/0/temperature/0", "/intelcpu/0/temperature/0")]
    [InlineData("lhm:/gpu-nvidia/0", "/gpu-nvidia/0")]
    [InlineData("lianli:/LianLi/0/fan/1", "/lianli/LianLi/0/fan/1")]
    [InlineData("calc:ab12", "/calc/ab12")]
    [InlineData("calc", "/calc")]
    public void LhmId_IsAnLhmStylePath(string id, string expected)
    {
        Assert.Equal(expected, LhmJson.LhmId(id));
    }

    [Theory]
    [InlineData("lhm:/gpu-nvidia/0", "nvidia.png")]
    [InlineData("lhm:/gpu-amd/0", "ati.png")]
    [InlineData("lhm:/gpu-intel/integrated/0", "intel.png")]
    [InlineData("x:/gpu", "gpu.png")]
    public void HardwareImage_TellsGpuMakersApart(string id, string expected)
    {
        Assert.Equal(expected, LhmJson.HardwareImage(new HardwareInfo(id, "GPU", HardwareKind.Gpu, null, "lhm")));
    }

    [Fact]
    public void TypeName_CoversEveryKind()
    {
        string[] lhmTypes =
        [
            "Voltage", "Current", "Power", "Clock", "Temperature", "Load", "Frequency", "Fan", "Flow", "Control", "Level",
            "Factor", "Data", "SmallData", "Throughput", "TimeSpan", "Timing", "Energy", "Noise", "Humidity",
        ];

        foreach (var kind in Enum.GetValues<SensorKind>())
        {
            Assert.Contains(LhmJson.TypeName(kind), lhmTypes);
        }

        Assert.Equal("Temperature", LhmJson.TypeName(SensorKind.TemperatureDifference));
        Assert.Equal("Temperatures", LhmJson.GroupText("Temperature"));
        Assert.Equal("Data", LhmJson.GroupText("SmallData"));
    }

    /// <summary>The expected tree is indented for reading; the endpoint writes it on one line.</summary>
    private static string Compact(string json) => Regex.Replace(json, @"\r?\n\s*", "");
}
