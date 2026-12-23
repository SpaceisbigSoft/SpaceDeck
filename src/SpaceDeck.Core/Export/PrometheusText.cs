using System.Globalization;
using System.Text;
using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Export;

/// <summary>
/// <c>/metrics</c> in Prometheus' text exposition format (version 0.0.4): one gauge,
/// <c>spacedeck_sensor_value</c>, with a series per sensor, labelled with the sensor's id, hardware, name, type and
/// unit, e.g. <c>spacedeck_sensor_value{id="lhm:/intelcpu/0/temperature/0",hardware="…",name="CPU Package",type="temperature",unit="celsius"} 45</c>.
/// </summary>
/// <remarks>
/// Values are in base units, as Prometheus recommends: degrees Celsius whatever the app shows, hertz (not MHz), bytes
/// (Data is GiB and SmallData MiB in LHM), joules, and percentages as 0–1 ratios. Sensors without a reading are left
/// out rather than reported as NaN, and a repeated id is written once (Prometheus rejects duplicate series).
/// </remarks>
public static class PrometheusText
{
    /// <summary>The Content-Type Prometheus expects for this format.</summary>
    public const string ContentType = "text/plain; version=0.0.4; charset=utf-8";

    public const string MetricName = "spacedeck_sensor_value";

    /// <summary>1 while readings come in, 0 when they stopped: lets an alert fire instead of seeing a flat line.</summary>
    public const string UpMetricName = "spacedeck_up";

    public const string LastUpdateMetricName = "spacedeck_last_update_timestamp_seconds";

    /// <summary>
    /// <see cref="Build(IReadOnlyList{HardwareInfo}, IReadOnlyList{ExportSensor})"/> followed by
    /// <see cref="UpMetricName"/> and, once a reading has come in, <see cref="LastUpdateMetricName"/> (Unix seconds).
    /// </summary>
    public static string Build(IReadOnlyList<HardwareInfo> hardware, IReadOnlyList<ExportSensor> sensors, bool up, DateTimeOffset? lastUpdate)
    {
        var text = new StringBuilder(Build(hardware, sensors));
        text.Append("# HELP ").Append(UpMetricName)
            .Append(" 1 while SpaceDeck gets readings from its collector, 0 when they stopped or the collector isn't connected.\n");
        text.Append("# TYPE ").Append(UpMetricName).Append(" gauge\n");
        text.Append(UpMetricName).Append(up ? " 1\n" : " 0\n");
        if (lastUpdate is { } last)
        {
            text.Append("# HELP ").Append(LastUpdateMetricName).Append(" When the last reading was taken, in Unix seconds.\n");
            text.Append("# TYPE ").Append(LastUpdateMetricName).Append(" gauge\n");
            text.Append(LastUpdateMetricName).Append(' ')
                .Append(FormatNumber(last.ToUnixTimeMilliseconds() / 1000d)).Append('\n');
        }

        return text.ToString();
    }

    /// <summary>The metrics text for <paramref name="sensors"/>, in their order; hardware names come from <paramref name="hardware"/>.</summary>
    public static string Build(IReadOnlyList<HardwareInfo> hardware, IReadOnlyList<ExportSensor> sensors)
    {
        ArgumentNullException.ThrowIfNull(hardware);
        ArgumentNullException.ThrowIfNull(sensors);
        var hardwareNames = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var h in hardware)
        {
            hardwareNames.TryAdd(h.Id, h.Name);
        }

        var text = new StringBuilder();
        text.Append("# HELP ").Append(MetricName)
            .Append(" Current sensor reading in the base unit named by the unit label (temperatures in degrees Celsius, percentages as 0-1 ratios).\n");
        text.Append("# TYPE ").Append(MetricName).Append(" gauge\n");
        var written = new HashSet<string>(StringComparer.Ordinal);
        foreach (var sensor in sensors)
        {
            if (sensor.Value is not { } value || !float.IsFinite(value) || !written.Add(sensor.Id))
            {
                continue;
            }

            var (type, unit, scale) = BaseUnit(sensor.Kind, sensor.Unit);
            text.Append(MetricName)
                .Append("{id=\"").Append(EscapeLabel(sensor.Id))
                .Append("\",hardware=\"").Append(EscapeLabel(hardwareNames.GetValueOrDefault(sensor.HardwareId, sensor.HardwareId)))
                .Append("\",name=\"").Append(EscapeLabel(sensor.Name))
                .Append("\",type=\"").Append(type)
                .Append("\",unit=\"").Append(EscapeLabel(unit))
                .Append("\"} ").Append(FormatNumber(ToDouble(value) * scale))
                .Append('\n');
        }

        return text.ToString();
    }

    /// <summary>
    /// The type label, the base unit and the factor from the sensor's canonical unit (<see cref="Formatting.Units"/>)
    /// to it. <paramref name="unit"/> (the sensor's own unit text) is used only for <see cref="SensorKind.Other"/>.
    /// </summary>
    public static (string Type, string Unit, double Scale) BaseUnit(SensorKind kind, string unit = "") => kind switch
    {
        SensorKind.Voltage => ("voltage", "volts", 1d),
        SensorKind.Current => ("current", "amperes", 1d),
        SensorKind.Power => ("power", "watts", 1d),
        SensorKind.Clock => ("clock", "hertz", 1e6),
        SensorKind.Temperature => ("temperature", "celsius", 1d),
        SensorKind.Load => ("load", "ratio", 0.01),
        SensorKind.Frequency => ("frequency", "hertz", 1d),
        SensorKind.Fan => ("fan", "rpm", 1d),
        SensorKind.Flow => ("flow", "liters_per_hour", 1d),
        SensorKind.Control => ("control", "ratio", 0.01),
        SensorKind.Level => ("level", "ratio", 0.01),
        SensorKind.Factor => ("factor", "", 1d),
        SensorKind.Data => ("data", "bytes", 1024d * 1024 * 1024),
        SensorKind.SmallData => ("small_data", "bytes", 1024d * 1024),
        SensorKind.Throughput => ("throughput", "bytes_per_second", 1d),
        SensorKind.TimeSpan => ("time_span", "seconds", 1d),
        SensorKind.Energy => ("energy", "joules", 3.6), // 1 mWh = 3.6 J
        SensorKind.Noise => ("noise", "decibels_a", 1d),
        SensorKind.Humidity => ("humidity", "ratio", 0.01),
        SensorKind.Timing => ("timing", "", 1d), // SPD timings mix nanoseconds and clock cycles
        SensorKind.TemperatureDifference => ("temperature_difference", "celsius", 1d),
        _ => ("other", unit, 1d),
    };

    /// <summary>A label value with backslash, double quote and line feed escaped, as the format requires.</summary>
    public static string EscapeLabel(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.AsSpan().IndexOfAny('\\', '"', '\n') < 0)
        {
            return value;
        }

        var escaped = new StringBuilder(value.Length + 8);
        foreach (var c in value)
        {
            switch (c)
            {
                case '\\':
                    escaped.Append(@"\\");
                    break;
                case '"':
                    escaped.Append("\\\"");
                    break;
                case '\n':
                    escaped.Append(@"\n");
                    break;
                default:
                    escaped.Append(c);
                    break;
            }
        }

        return escaped.ToString();
    }

    /// <summary>
    /// A sample value: up to 15 significant digits, which hides the binary noise of scaling (12.5 % → 0.125, not
    /// 0.12500000000000003) while keeping every digit a sensor reports.
    /// </summary>
    internal static string FormatNumber(double value) => value.ToString("G15", CultureInfo.InvariantCulture);

    /// <summary>The float's shortest decimal form as a double (45.04f → 45.04, not 45.040000915527344).</summary>
    private static double ToDouble(float value) =>
        double.Parse(value.ToString("R", CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture);
}
