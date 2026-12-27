namespace SpaceDeck.Core.Model;

public enum ReadingStateKind
{
    /// <summary>Nothing to say: the value itself is shown (also for the poll or two a reading may be late).</summary>
    Live,

    /// <summary>A fan at 0 RPM that stopped on purpose: calm, not a problem.</summary>
    StoppedFan,

    /// <summary>The device is there but this sensor sends nothing.</summary>
    NoReading,

    /// <summary>Just started, restarted or woke up: the device may still turn up.</summary>
    Waiting,

    /// <summary>The device is gone.</summary>
    NotFound,

    /// <summary>The user switched off reading this kind of device (<see cref="Status.SwitchedOffGroups"/>): nothing to look for or to replace.</summary>
    SwitchedOff,

    /// <summary>A tile without a sensor.</summary>
    NotChosen,
}

/// <summary>
/// What a value, a tile or a section says in place of (or beside) its number. One wording each, everywhere: make them
/// with the methods here instead of writing the words again.
/// </summary>
/// <param name="Text">The full words, e.g. "No reading since 9:14 PM"; empty for <see cref="ReadingStateKind.Live"/>.</param>
/// <param name="Device">With <see cref="ReadingStateKind.NotFound"/> and <see cref="ReadingStateKind.SwitchedOff"/>: the missing device's short name ("RTX 3060 Ti"); null when it was never seen.</param>
public sealed record ReadingState(ReadingStateKind Kind, string Text, string? Device = null)
{
    public static ReadingState Live { get; } = new(ReadingStateKind.Live, "");

    public static ReadingState StoppedFan { get; } = new(ReadingStateKind.StoppedFan, "0 RPM, stopped");

    public static ReadingState NotChosen { get; } = new(ReadingStateKind.NotChosen, "No sensor chosen");

    /// <summary>No sensor list at all yet, so nothing to name.</summary>
    public static ReadingState WaitingForSensors { get; } = new(ReadingStateKind.Waiting, "Waiting for sensors…");

    /// <summary>There is a value to show (the text is an addition, not a replacement).</summary>
    public bool HasValue => Kind is ReadingStateKind.Live or ReadingStateKind.StoppedFan;

    /// <summary>"Choose another…" makes sense only for a device that is gone.</summary>
    public bool CanChooseAnother => Kind == ReadingStateKind.NotFound;

    /// <summary>The words for a narrow value column: "No reading", "Waiting", "Not found"; else <see cref="Text"/>.</summary>
    public string ShortText => Kind switch
    {
        ReadingStateKind.NoReading => "No reading",
        ReadingStateKind.Waiting => "Waiting",
        ReadingStateKind.NotFound => "Not found",
        _ => Text,
    };

    /// <summary>Below a <see cref="ShortText"/> that already says "No reading": "Since 9:14 PM"; else <see cref="Text"/>.</summary>
    public string SinceText => Kind == ReadingStateKind.NoReading ? "S" + Text["No reading s".Length..] : Text;

    /// <summary>On one line with the device: "Not found: RTX 3060 Ti"; else <see cref="Text"/>.</summary>
    public string TextWithDevice => Device is null ? Text : $"{Text}: {Device}";

    /// <param name="last">The sensor's last good value (local time); null when it had none since SpaceDeck started.</param>
    /// <param name="time">How the app writes a time of day.</param>
    public static ReadingState NoReading(DateTime? last, DateTime now, Func<DateTime, string> time) =>
        new(ReadingStateKind.NoReading, "No reading since " + (last is { } at ? Since(at, now, time) : "SpaceDeck started"));

    public static ReadingState WaitingFor(HardwareKind hardware) => new(ReadingStateKind.Waiting, $"Waiting for the {NameOf(hardware)}");

    /// <param name="device">The missing device's short name, or null.</param>
    public static ReadingState NotFound(string? device) =>
        new(ReadingStateKind.NotFound, "Not found", string.IsNullOrWhiteSpace(device) ? null : device);

    /// <param name="device">The device's short name, or null.</param>
    public static ReadingState SwitchedOff(string? device) =>
        new(ReadingStateKind.SwitchedOff, "Switched off", string.IsNullOrWhiteSpace(device) ? null : device);

    /// <summary>All readings stopped: "No readings since 9:14 PM".</summary>
    public static string NoReadingsSince(DateTime last, DateTime now, Func<DateTime, string> time) => "No readings since " + Since(last, now, time);

    /// <summary>The state of a sensor that is in the sensor list.</summary>
    /// <param name="settling">Within <see cref="DeviceWait.DurationMs"/> of a start, a collector restart or a wake.</param>
    /// <param name="stale">It had readings and missed several (<see cref="Alerts.SensorAdvisories.IsStale"/>).</param>
    public static ReadingState OfSensor(bool hasValue, bool settling, bool stale, DateTime? last, HardwareKind hardware, DateTime now, Func<DateTime, string> time) =>
        hasValue || (last is not null && !stale) ? Live // the second: only a poll or two late
        : settling ? WaitingFor(hardware)
        : NoReading(last, now, time);

    /// <summary>
    /// Several sensors shown as one device: live while any of them has a value, else what the first one says that knows
    /// the most (a time beats "since SpaceDeck started").
    /// </summary>
    public static ReadingState OfDevice(IReadOnlyList<(ReadingState State, DateTime? Last)> sensors)
    {
        ArgumentNullException.ThrowIfNull(sensors);
        return sensors.Count == 0 || sensors.Any(s => s.State.HasValue) ? Live : sensors.MaxBy(s => s.Last ?? DateTime.MinValue).State;
    }

    /// <summary>What kind of device a sensor or hardware id belongs to, when it isn't in the list any more to ask.</summary>
    public static HardwareKind KindOfId(string id)
    {
        ArgumentNullException.ThrowIfNull(id);
        bool Has(string part) => id.Contains(part, StringComparison.OrdinalIgnoreCase);
        return Has(":/gpu-") ? HardwareKind.Gpu
            : Has(":/intelcpu/") || Has(":/amdcpu/") || Has(":/genericcpu/") ? HardwareKind.Cpu
            : Has(":/ram") || Has(":/vram") || Has(":/memory") ? HardwareKind.Memory
            : Has(":/nvme/") || Has(":/ssd/") || Has(":/hdd/") ? HardwareKind.Storage
            : Has(":/nic/") ? HardwareKind.Network
            : Has(":/lpc/") || Has(":/motherboard") ? HardwareKind.Motherboard
            : Has(":/battery/") ? HardwareKind.Battery
            : id.StartsWith("lianli:", StringComparison.OrdinalIgnoreCase) ? HardwareKind.Cooler
            : HardwareKind.Other;
    }

    private static string Since(DateTime at, DateTime now, Func<DateTime, string> time) => Status.StatusNames.When(at, now, time);

    private static string NameOf(HardwareKind hardware) => hardware switch
    {
        HardwareKind.Gpu => "graphics card",
        HardwareKind.Cpu => "processor",
        HardwareKind.Memory => "memory",
        HardwareKind.Storage => "drive",
        HardwareKind.Network => "network adapter",
        HardwareKind.Cooler => "cooler",
        HardwareKind.Battery => "battery",
        HardwareKind.Psu => "power supply",
        HardwareKind.Motherboard or HardwareKind.SuperIo or HardwareKind.EmbeddedController => "motherboard",
        _ => "sensor",
    };
}
