using SpaceDeck.App.Services;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Status;

namespace SpaceDeck.App.ViewModels;

/// <summary>
/// The names on a device's card, which has the device in its heading: "Temperature" instead of "CPU package". The user's own
/// name always wins, and two readings of one group never have the same.
/// </summary>
internal static class DeviceCardNames
{
    public static IReadOnlyList<DeviceCardReading> Label(IReadOnlyList<SensorItem> sensors)
    {
        var names = sensors.Select(NameOf).ToList();
        return [.. sensors.Select((s, i) => new DeviceCardReading(s, names.Count(n => n == names[i]) == 1 ? names[i] : s.PickerName))];
    }

    internal static string NameOf(SensorItem sensor) =>
        sensor.IsRenamed || sensor.HardwareId == "calc" ? sensor.Name
        : DeviceCards.ShortCoreName(sensor.OriginalName) is { } core ? core
        : sensor.AutomaticName != sensor.OriginalName ? sensor.AutomaticName // a memory stick by its slot
        : Known(sensor.HardwareKind, sensor.Kind, sensor.OriginalName) ?? Plain(sensor);

    private static string? Known(HardwareKind hardware, SensorKind kind, string name) => (hardware, kind, name) switch
    {
        (HardwareKind.Cpu, SensorKind.Temperature, "CPU Package" or "Core (Tctl/Tdie)" or "Core (Tdie)" or "Core (Tctl)") => "Temperature",
        (HardwareKind.Cpu, SensorKind.Temperature, "Core Max") => "Hottest core",
        (HardwareKind.Cpu, SensorKind.Temperature, "Core Average") => "Core average",
        (HardwareKind.Cpu, SensorKind.Temperature, "CCDs Max (Tdie)") => "Hottest CCD",
        (HardwareKind.Cpu, SensorKind.Temperature, "CCDs Average (Tdie)") => "CCD average",
        (HardwareKind.Cpu, SensorKind.Load, "CPU Total") => "Load",
        (HardwareKind.Cpu, SensorKind.Load, "CPU Core Max") => "Busiest core",
        (HardwareKind.Cpu, SensorKind.Power, "CPU Package" or "Package") => "Power",
        (HardwareKind.Cpu, SensorKind.Voltage, "CPU Core" or "Core (SVI2 TFN)" or "Core (SVI2)" or "Vcore") => "Vcore",
        (HardwareKind.Cpu, SensorKind.Clock, "Cores (Average)") => "Average clock",
        (HardwareKind.Gpu, SensorKind.Temperature, "GPU Core") => "Temperature",
        (HardwareKind.Gpu, SensorKind.Temperature, "GPU Hot Spot") => "Hot spot",
        (HardwareKind.Gpu, SensorKind.Temperature, "GPU Memory Junction" or "GPU Memory") => "Memory",
        (HardwareKind.Gpu, SensorKind.Load, "GPU Core") => "Load",
        (HardwareKind.Gpu, SensorKind.Load, "GPU Memory") => "Memory used",
        (HardwareKind.Gpu, SensorKind.Power, "GPU Package" or "GPU Power" or "GPU Core") => "Power",
        (HardwareKind.Gpu, SensorKind.Clock, "GPU Core") => "Clock",
        (HardwareKind.Gpu, SensorKind.Clock, "GPU Memory") => "Memory clock",
        (HardwareKind.Gpu, SensorKind.Fan, "GPU Fan" or "GPU") => "Fan",
        (HardwareKind.Gpu, SensorKind.Voltage, "GPU Core") => "Voltage",
        (HardwareKind.Memory, SensorKind.Load, "Memory") => "Used",
        (HardwareKind.Memory, SensorKind.Data, "Memory Used") => "In use",
        (HardwareKind.Memory, SensorKind.Data, "Memory Available") => "Available",
        (HardwareKind.Storage, SensorKind.Load, "Used Space") => "Used space",
        (HardwareKind.Storage, SensorKind.Throughput, "Read Rate") => "Read",
        (HardwareKind.Storage, SensorKind.Throughput, "Write Rate") => "Write",
        (HardwareKind.Network, SensorKind.Throughput, "Download Speed") => "Download",
        (HardwareKind.Network, SensorKind.Throughput, "Upload Speed") => "Upload",
        _ => null,
    };

    private static string Plain(SensorItem sensor)
    {
        var name = StatusNames.InList(sensor.OriginalName, sensor.Kind, sensor.HardwareKind);
        return sensor.HardwareKind == HardwareKind.Gpu && name.StartsWith("GPU ", StringComparison.Ordinal) && name.Length > 4
            ? char.ToUpperInvariant(name[4]) + name[5..] : name;
    }
}
