using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Export;

/// <summary>
/// <c>/data.json</c> in LibreHardwareMonitor's web-server format, so tools written for LHM's remote web server read
/// SpaceDeck unchanged: Home Assistant's Libre Hardware Monitor integration, Stream Deck plugins, ESP32 displays.
/// </summary>
/// <remarks>
/// The tree LHM serves: a root ("Sensor", with the column titles as its values), the computer (machine name), each
/// hardware with its sub-hardware first and then one group per sensor type in LHM's type order ("Temperatures",
/// "Fans"…), and the sensors. Every node has <c>id</c> (numbered in document order from 0), <c>Text</c>, <c>Min</c>,
/// <c>Value</c>, <c>Max</c>, <c>ImageURL</c> and <c>Children</c>; hardware adds <c>HardwareId</c>, sensors add
/// <c>SensorId</c> and <c>Type</c>, and the root <c>Version</c> (as LHM 0.9.5 and later do). Values are text with
/// LHM's precision and unit per type ("45.0 °C", "1200 RPM", "273.4 KB/s"), "-" when there is no reading. LHM
/// formats with the PC's locale; this always uses a dot, which every known client accepts. Sensor and hardware ids
/// are LHM's own for LHM sensors (<c>lhm:</c> dropped), so a client that knew this PC through LHM keeps its entities.
/// </remarks>
public static class LhmJson
{
    /// <summary>The LibreHardwareMonitorLib version SpaceDeck reads sensors with: clients check it to pick a parser.</summary>
    public const string CompatibleVersion = "0.9.6";

    /// <summary>What LHM shows for a sensor without a reading.</summary>
    public const string Missing = "-";

    private const string TypeImageFolder = "images_icon/";

    /// <summary>LHM's SensorType order: the type groups under a hardware node appear in this order.</summary>
    private static readonly string[] TypeOrder =
    [
        "Voltage", "Current", "Power", "Clock", "Temperature", "Load", "Frequency", "Fan", "Flow", "Control", "Level",
        "Factor", "Data", "SmallData", "Throughput", "TimeSpan", "Timing", "Energy", "Noise", "Conductivity", "Humidity",
    ];

    /// <summary>LHM writes "°" and "µ" as they are; only quotes, backslashes and control characters are escaped.</summary>
    private static readonly JsonWriterOptions WriterOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>
    /// The whole tree for <paramref name="computerName"/>. Hardware keeps its order (children under their parent);
    /// a sensor whose hardware isn't listed gets a stand-in hardware node named by its hardware id.
    /// </summary>
    public static string Build(
        string computerName,
        IReadOnlyList<HardwareInfo> hardware,
        IReadOnlyList<ExportSensor> sensors,
        TemperatureUnit temperatureUnit = TemperatureUnit.Celsius,
        string version = CompatibleVersion)
    {
        ArgumentNullException.ThrowIfNull(computerName);
        ArgumentNullException.ThrowIfNull(hardware);
        ArgumentNullException.ThrowIfNull(sensors);
        using var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer, WriterOptions))
        {
            new TreeWriter(w, hardware, sensors, temperatureUnit).Write(computerName, version);
        }

        return System.Text.Encoding.UTF8.GetString(buffer.ToArray());
    }

    /// <summary>A reading as LHM shows it: its precision and unit per type, e.g. <c>45.0 °C</c>, <c>1.250 V</c>, <c>1200 RPM</c>.</summary>
    /// <param name="unit">The sensor's own unit, used only for kinds LHM has no type for (<see cref="SensorKind.Other"/>).</param>
    public static string FormatValue(SensorKind kind, float? value, TemperatureUnit temperatureUnit = TemperatureUnit.Celsius, string unit = "")
    {
        if (value is not { } v || !float.IsFinite(v))
        {
            return Missing;
        }

        var c = CultureInfo.InvariantCulture;
        var fahrenheit = temperatureUnit == TemperatureUnit.Fahrenheit;
        return kind switch
        {
            SensorKind.Temperature when fahrenheit => string.Create(c, $"{UnitFormatter.CelsiusToFahrenheit(v):F1} °F"),
            SensorKind.Temperature => string.Create(c, $"{v:F1} °C"),
            SensorKind.TemperatureDifference when fahrenheit => string.Create(c, $"{v * 9f / 5f:F1} °F"),
            SensorKind.TemperatureDifference => string.Create(c, $"{v:F1} °C"),
            SensorKind.Voltage => string.Create(c, $"{v:F3} V"),
            SensorKind.Current => string.Create(c, $"{v:F3} A"),
            SensorKind.Power => string.Create(c, $"{v:F1} W"),
            SensorKind.Clock => string.Create(c, $"{v:F1} MHz"),
            SensorKind.Load or SensorKind.Control or SensorKind.Level => string.Create(c, $"{v:F1} %"),
            SensorKind.Humidity => string.Create(c, $"{v:F0} %"),
            SensorKind.Frequency => string.Create(c, $"{v:F1} Hz"),
            SensorKind.Fan => string.Create(c, $"{v:F0} RPM"),
            SensorKind.Flow => string.Create(c, $"{v:F1} L/h"),
            SensorKind.Factor => string.Create(c, $"{v:F3}"),
            SensorKind.Data => string.Create(c, $"{v:F1} GB"),
            SensorKind.SmallData => string.Create(c, $"{v:F1} MB"),
            SensorKind.Throughput => Throughput(v),
            SensorKind.TimeSpan => Duration(v),
            SensorKind.Timing => string.Create(c, $"{v:F3} ns"),
            SensorKind.Energy => string.Create(c, $"{v:F0} mWh"),
            SensorKind.Noise => string.Create(c, $"{v:F0} dBA"),
            _ when unit.Length > 0 => string.Create(c, $"{v:F3} {unit}"),
            _ => string.Create(c, $"{v:F3}"),
        };
    }

    /// <summary>
    /// LHM's id for a catalog id: LHM's own for LHM sensors (<c>lhm:/intelcpu/0</c> → <c>/intelcpu/0</c>), and the
    /// source as the first path part for others (<c>calc:ab12</c> → <c>/calc/ab12</c>), so every id is an
    /// LHM-style path (clients split it on "/").
    /// </summary>
    public static string LhmId(string id)
    {
        ArgumentNullException.ThrowIfNull(id);
        var colon = id.IndexOf(':', StringComparison.Ordinal);
        if (colon < 0)
        {
            return "/" + id.TrimStart('/');
        }

        var source = id[..colon];
        var path = id[(colon + 1)..].TrimStart('/');
        return string.Equals(source, "lhm", StringComparison.Ordinal) ? "/" + path : $"/{source}/{path}";
    }

    /// <summary>LHM's SensorType name for a kind. SpaceDeck-only kinds map to the closest LHM type.</summary>
    public static string TypeName(SensorKind kind) => kind switch
    {
        SensorKind.TemperatureDifference => "Temperature",
        SensorKind.Other => "Factor",
        _ => kind.ToString(), // every other SensorKind is named as LHM's SensorType
    };

    /// <summary>The heading LHM gives a type's group under a hardware node.</summary>
    internal static string GroupText(string type) => type switch
    {
        "Voltage" => "Voltages",
        "Current" => "Currents",
        "Power" => "Powers",
        "Clock" => "Clocks",
        "Temperature" => "Temperatures",
        "Load" => "Load",
        "Frequency" => "Frequencies",
        "Fan" => "Fans",
        "Flow" => "Flows",
        "Control" => "Controls",
        "Level" => "Levels",
        "Factor" => "Factors",
        "Data" or "SmallData" => "Data",
        "Throughput" => "Throughput",
        "TimeSpan" => "Times",
        "Timing" => "Timings",
        "Energy" => "Capacities",
        "Noise" => "Noise Levels",
        "Conductivity" => "Conductivities",
        "Humidity" => "Humidity Levels",
        _ => type,
    };

    /// <summary>The icon LHM's web page shows for a type group (LHM falls back to the power icon).</summary>
    private static string GroupImage(string type) => type switch
    {
        "Voltage" => "voltage.png",
        "Clock" => "clock.png",
        "Load" => "load.png",
        "Temperature" => "temperature.png",
        "Fan" => "fan.png",
        "Flow" => "flow.png",
        "Control" => "control.png",
        "Level" => "level.png",
        "Throughput" => "throughput.png",
        _ => "power.png",
    };

    /// <summary>
    /// The icon LHM's web page shows for hardware. Home Assistant's integration turns its name into the device type
    /// ("cpu.png" → CPU), so it matters beyond looks.
    /// </summary>
    internal static string HardwareImage(HardwareInfo hardware) => hardware.Kind switch
    {
        HardwareKind.Cpu => "cpu.png",
        HardwareKind.Gpu when hardware.Id.Contains("/gpu-nvidia", StringComparison.OrdinalIgnoreCase) => "nvidia.png",
        HardwareKind.Gpu when hardware.Id.Contains("/gpu-amd", StringComparison.OrdinalIgnoreCase) => "ati.png",
        HardwareKind.Gpu when hardware.Id.Contains("/gpu-intel", StringComparison.OrdinalIgnoreCase) => "intel.png",
        HardwareKind.Gpu => "gpu.png",
        HardwareKind.Motherboard => "mainboard.png",
        HardwareKind.SuperIo or HardwareKind.EmbeddedController => "chip.png",
        HardwareKind.Memory => "ram.png",
        HardwareKind.Storage => "hdd.png",
        HardwareKind.Network => "nic.png",
        HardwareKind.Cooler => "fan.png",
        HardwareKind.Psu => "power-supply.png",
        HardwareKind.Battery => "battery.png",
        _ => "computer.png",
    };

    /// <summary>LHM: KB/s below 1 MB/s, else MB/s (1 KB = 1024 bytes).</summary>
    private static string Throughput(float bytesPerSecond)
    {
        const float Megabyte = 1024f * 1024f;
        return bytesPerSecond < Megabyte
            ? string.Create(CultureInfo.InvariantCulture, $"{bytesPerSecond / 1024f:F1} KB/s")
            : string.Create(CultureInfo.InvariantCulture, $"{bytesPerSecond / Megabyte:F1} MB/s");
    }

    /// <summary>
    /// Hours:minutes:seconds, hours not wrapped into days ("25:01:01"). LHM writes a .NET TimeSpan ("1.01:01:01" past
    /// a day); Home Assistant's parser only reads exactly three whole-number parts, which this always is.
    /// </summary>
    private static string Duration(float seconds)
    {
        var total = (long)Math.Round(Math.Clamp((double)seconds, -1e12, 1e12));
        var sign = total < 0 ? "-" : "";
        total = Math.Abs(total);
        return string.Create(CultureInfo.InvariantCulture, $"{sign}{total / 3600}:{total / 60 % 60:00}:{total % 60:00}");
    }

    /// <summary>Writes the tree depth-first, numbering nodes as it goes.</summary>
    private sealed class TreeWriter
    {
        private readonly Utf8JsonWriter _w;
        private readonly TemperatureUnit _temperatureUnit;
        private readonly List<HardwareInfo> _hardware = [];
        private readonly Dictionary<string, HardwareInfo> _hardwareById = new(StringComparer.Ordinal);
        private readonly Dictionary<string, List<HardwareInfo>> _children = new(StringComparer.Ordinal);
        private readonly Dictionary<string, List<ExportSensor>> _sensors = new(StringComparer.Ordinal);
        private readonly HashSet<string> _written = new(StringComparer.Ordinal);
        private int _id;

        public TreeWriter(Utf8JsonWriter w, IReadOnlyList<HardwareInfo> hardware, IReadOnlyList<ExportSensor> sensors, TemperatureUnit temperatureUnit)
        {
            _w = w;
            _temperatureUnit = temperatureUnit;
            foreach (var h in hardware)
            {
                if (_hardwareById.TryAdd(h.Id, h))
                {
                    _hardware.Add(h);
                }
            }

            foreach (var sensor in sensors)
            {
                if (!_hardwareById.ContainsKey(sensor.HardwareId))
                {
                    var standIn = new HardwareInfo(sensor.HardwareId, sensor.HardwareId, HardwareKind.Other, null, "");
                    _hardwareById.Add(standIn.Id, standIn);
                    _hardware.Add(standIn);
                }

                Add(_sensors, sensor.HardwareId, sensor);
            }

            foreach (var h in _hardware)
            {
                if (HasParent(h) && h.ParentId is { } parent)
                {
                    Add(_children, parent, h);
                }
            }
        }

        public void Write(string computerName, string version)
        {
            _w.WriteStartObject();
            Header("Sensor", "Min", "Value", "Max");
            _w.WriteString("ImageURL", "");
            _w.WriteString("Version", version);
            _w.WriteStartArray("Children");

            _w.WriteStartObject();
            Header(computerName, "", "", "");
            _w.WriteString("ImageURL", TypeImageFolder + "computer.png");
            _w.WriteStartArray("Children");
            foreach (var h in _hardware.Where(x => !HasParent(x)))
            {
                WriteHardware(h);
            }

            // Hardware whose parents point at each other has no top: still shown, from the first of them.
            foreach (var h in _hardware)
            {
                if (!_written.Contains(h.Id))
                {
                    WriteHardware(h);
                }
            }

            _w.WriteEndArray();
            _w.WriteEndObject();

            _w.WriteEndArray();
            _w.WriteEndObject();
        }

        private bool HasParent(HardwareInfo h) =>
            h.ParentId is { } parent && !string.Equals(parent, h.Id, StringComparison.Ordinal) && _hardwareById.ContainsKey(parent);

        private void WriteHardware(HardwareInfo hardware)
        {
            _written.Add(hardware.Id);
            _w.WriteStartObject();
            Header(hardware.Name, "", "", "");
            _w.WriteString("HardwareId", LhmId(hardware.Id));
            _w.WriteString("ImageURL", TypeImageFolder + HardwareImage(hardware));
            _w.WriteStartArray("Children");
            if (_children.TryGetValue(hardware.Id, out var children))
            {
                foreach (var child in children)
                {
                    if (!_written.Contains(child.Id))
                    {
                        WriteHardware(child);
                    }
                }
            }

            if (_sensors.TryGetValue(hardware.Id, out var sensors))
            {
                // GroupBy keeps each group's sensors in catalog order; OrderBy is stable.
                foreach (var group in sensors.GroupBy(s => TypeName(s.Kind), StringComparer.Ordinal).OrderBy(g => Rank(g.Key)))
                {
                    _w.WriteStartObject();
                    Header(GroupText(group.Key), "", "", "");
                    _w.WriteString("ImageURL", TypeImageFolder + GroupImage(group.Key));
                    _w.WriteStartArray("Children");
                    foreach (var sensor in group)
                    {
                        WriteSensor(sensor);
                    }

                    _w.WriteEndArray();
                    _w.WriteEndObject();
                }
            }

            _w.WriteEndArray();
            _w.WriteEndObject();
        }

        private void WriteSensor(ExportSensor sensor)
        {
            _w.WriteStartObject();
            Header(
                sensor.Name,
                FormatValue(sensor.Kind, sensor.Min, _temperatureUnit, sensor.Unit),
                FormatValue(sensor.Kind, sensor.Value, _temperatureUnit, sensor.Unit),
                FormatValue(sensor.Kind, sensor.Max, _temperatureUnit, sensor.Unit));
            _w.WriteString("SensorId", LhmId(sensor.Id));
            _w.WriteString("Type", TypeName(sensor.Kind));
            _w.WriteString("ImageURL", "images/transparent.png");
            _w.WriteStartArray("Children");
            _w.WriteEndArray();
            _w.WriteEndObject();
        }

        private void Header(string text, string min, string value, string max)
        {
            _w.WriteNumber("id", _id++);
            _w.WriteString("Text", text);
            _w.WriteString("Min", min);
            _w.WriteString("Value", value);
            _w.WriteString("Max", max);
        }

        private static int Rank(string type)
        {
            var index = Array.IndexOf(TypeOrder, type);
            return index < 0 ? TypeOrder.Length : index;
        }

        private static void Add<T>(Dictionary<string, List<T>> map, string key, T item)
        {
            if (!map.TryGetValue(key, out var list))
            {
                list = [];
                map.Add(key, list);
            }

            list.Add(item);
        }
    }
}
