using MessagePack;
using SpaceDeck.Core.Calculated;
using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Protocol;

/// <summary>
/// Messages exchanged between the collector service and UI clients over the named pipe.
/// Serialized with MessagePack as a union, so each frame says which message it carries.
/// </summary>
/// <remarks>
/// Union keys and <see cref="KeyAttribute"/> numbers are wire format: never renumber, only append.
/// Bump <see cref="ProtocolInfo.Version"/> on incompatible changes.
/// </remarks>
[Union(0, typeof(HelloMessage))]
[Union(1, typeof(CatalogMessage))]
[Union(2, typeof(ValuesMessage))]
[Union(3, typeof(HistoryRequest))]
[Union(4, typeof(HistoryResponse))]
[Union(5, typeof(SetConfigRequest))]
[Union(6, typeof(SourceStatusMessage))]
[Union(7, typeof(CollectorStatusMessage))]
[Union(8, typeof(ResetMinMaxRequest))]
[Union(9, typeof(ScreenFrameRequest))]
[Union(10, typeof(StabilityMessage))]
[Union(11, typeof(RestartSensorsRequest))]
[Union(12, typeof(RestartCoolerUsbRequest))]
[Union(13, typeof(CoolerRestartMessage))]
[Union(14, typeof(SetCalculatedRequest))]
public interface IProtocolMessage;

public static class ProtocolInfo
{
    /// <summary>
    /// 2: SetConfigRequest gained ControllersEnabled/Persist; CollectorStatusMessage added.
    /// 3: long history (HistoryRequest range/MaxPoints, HistoryResponse Min/Max/NextFrom), ResetMinMaxRequest,
    ///    CollectorStatusMessage StartedUnixMs/MinMaxResetUnixMs/DiskHistory.
    /// 4: ScreenFrameRequest and HardwareInfo.Screen (cooler screens, docs/SCREEN-PIPE.md).
    /// </summary>
    public const int Version = 4;

    /// <summary>First version with CollectorStatusMessage and SetConfigRequest Persist/ControllersEnabled.</summary>
    public const int SettingsVersion = 2;

    /// <summary>First version with long history (range/MaxPoints), ResetMinMaxRequest and the disk-history status.</summary>
    public const int LongHistoryVersion = 3;

    /// <summary>First version with cooler screens (HardwareInfo.Screen, ScreenFrameRequest).</summary>
    public const int ScreenVersion = 4;

    public const string PipeName = "SpaceDeck";
}

/// <summary>Server → client, first message after connecting.</summary>
[MessagePackObject]
public sealed record HelloMessage(
    [property: Key(0)] int ProtocolVersion,
    [property: Key(1)] string ServerVersion,
    [property: Key(2)] int PollIntervalMs) : IProtocolMessage;

/// <summary>Server → client: the sensor list. Sent after Hello and again whenever it changes.</summary>
[MessagePackObject]
public sealed record CatalogMessage(
    [property: Key(0)] SensorCatalog Catalog) : IProtocolMessage;

/// <summary>Server → client, every poll: values in catalog order. Compact by design.</summary>
/// <param name="Held">
/// The last numbers of sensors whose hardware read is late, null at all other places (and null when there are none). An app
/// that doesn't know this field shows <paramref name="Values"/>, which stay what they were for it: the last number again in the
/// first 2 s of a late read, then null.
/// </param>
[MessagePackObject]
public sealed record ValuesMessage(
    [property: Key(0)] int CatalogVersion,
    [property: Key(1)] long Sequence,
    [property: Key(2)] long TimestampUnixMs,
    [property: Key(3)] float?[] Values,
    [property: Key(4)] float?[] Min,
    [property: Key(5)] float?[] Max,
    [property: Key(6)] float?[]? Held = null) : IProtocolMessage
{
    /// <summary>The value here isn't new: the hardware read after it hasn't returned. Fine to show, but no proof of anything now.</summary>
    public bool IsRepeated(int index) => At(Held, index) is not null;

    /// <summary>What to show: the reading, or the last one while a read is late.</summary>
    public float? Shown(int index) => At(Held, index) ?? At(Values, index);

    /// <summary>What was read for this message, in catalog order: null where an earlier value is only shown again. For whatever records.</summary>
    public float?[] ReadValues() => Held is null ? Values : [.. Values.Select((v, i) => IsRepeated(i) ? null : v)];

    /// <summary>
    /// This message in place of one that never got delivered: a reading in that one is still news, so it isn't marked as
    /// repeated here. Without this a real reading followed at once by its repeat would never be seen as real.
    /// </summary>
    public ValuesMessage After(ValuesMessage? undelivered)
    {
        if (Held is null || undelivered is null || undelivered.CatalogVersion != CatalogVersion)
        {
            return this;
        }

        float?[]? values = null, held = null;
        for (var i = 0; i < Values.Length; i++)
        {
            if (IsRepeated(i) && !undelivered.IsRepeated(i) && At(undelivered.Values, i) is { } read)
            {
                values ??= [.. Values];
                held ??= [.. Held];
                (values[i], held[i]) = (read, null);
            }
        }

        return values is null ? this : this with { Values = values, Held = Array.Exists(held!, h => h is not null) ? held : null };
    }

    private static float? At(float?[]? array, int index) => array is not null && index < array.Length ? array[index] : null;
}

/// <summary>
/// Client → server: history of some sensors. Either the last <see cref="WindowSeconds"/>, or (v3) the range
/// <see cref="FromUnixMs"/>–<see cref="ToUnixMs"/>. With <see cref="MaxPoints"/> &gt; 0 the collector averages into at most
/// that many points (and fills Min/Max); 0 = every sample.
/// </summary>
[MessagePackObject]
public sealed record HistoryRequest(
    [property: Key(0)] int RequestId,
    [property: Key(1)] string[] SensorIds,
    [property: Key(2)] int WindowSeconds,
    [property: Key(3)] long? FromUnixMs = null,
    [property: Key(4)] long? ToUnixMs = null,
    [property: Key(5)] int MaxPoints = 0) : IProtocolMessage;

/// <summary>
/// Server → client: history samples, oldest first. <see cref="Values"/> is parallel to <see cref="HistoryRequest.SensorIds"/>.
/// <see cref="Min"/>/<see cref="Max"/> are set when samples were combined (per point). When the answer was too big for
/// one frame, <see cref="NextFromUnixMs"/> says where to continue.
/// </summary>
/// <param name="RowMs">What one row stands for: 0 = a sample, a minute or an hour. Null = several stored rows were combined
/// into a point, or the collector is older than 0.3.0.</param>
/// <param name="RowMinutes">With hourly rows: in how many minutes of each hour a sensor had readings, parallel to <see cref="Values"/>; 0 = not known.</param>
[MessagePackObject]
public sealed record HistoryResponse(
    [property: Key(0)] int RequestId,
    [property: Key(1)] long[] TimestampsUnixMs,
    [property: Key(2)] string[] SensorIds,
    [property: Key(3)] float?[][] Values,
    [property: Key(4)] float?[][]? Min = null,
    [property: Key(5)] float?[][]? Max = null,
    [property: Key(6)] long? NextFromUnixMs = null,
    [property: Key(7)] long? RowMs = null,
    [property: Key(8)] int[][]? RowMinutes = null) : IProtocolMessage;

/// <summary>Client → server (v3): restart min/max tracking for these sensors, or all when <see cref="SensorIds"/> is null.</summary>
[MessagePackObject]
public sealed record ResetMinMaxRequest(
    [property: Key(0)] string[]? SensorIds) : IProtocolMessage;

/// <summary>
/// Client → server (v4): one picture for a hardware screen (<c>docs/SCREEN-PIPE.md</c>). <see cref="HardwareId"/> is a
/// catalog hardware id with a <see cref="HardwareInfo.Screen"/>; <see cref="Jpeg"/> is a baseline (SOF0) or progressive
/// (SOF2) JPEG with 1 or 3 components, of exactly that size, at most 256 KiB (any other frame type is refused:
/// <c>ScreenFrameRules.TryReadSize</c>). The collector keeps only the newest frame per screen, at most 30 a second, and
/// passes it on once; frames it can't use are dropped (counted in the source status), never answered.
/// </summary>
[MessagePackObject]
public sealed record ScreenFrameRequest(
    [property: Key(0)] string HardwareId,
    [property: Key(1)] byte[] Jpeg) : IProtocolMessage;

/// <summary>
/// Client → server (appended in 0.2.3 within v4): close and reopen the hardware sources (LibreHardwareMonitor and the GPU
/// reader) without restarting the service, as a sensor-group change does: picks up a driver installed later (PawnIO, the
/// GPU's) and a GPU reader that stopped. Send it only to a collector whose status has
/// <see cref="CollectorStatusMessage.CanRestartSensors"/>; taken only from a client that may change things (as
/// <see cref="SetConfigRequest"/>), never answered except by the refusal.
/// </summary>
[MessagePackObject]
public sealed record RestartSensorsRequest : IProtocolMessage;

/// <summary>
/// Client → server (appended in 0.3.0 within v4): the user pressed "Restart cooler USB". The collector checks everything
/// itself (<c>CoolerRestartRules</c>) and finds the device itself: the request names none. Send it only to a collector that
/// sent a <see cref="CoolerRestartMessage"/>; taken only from a client that may change things (as
/// <see cref="SetConfigRequest"/>). The answer is a fresh <see cref="CoolerRestartMessage"/>.
/// </summary>
/// <param name="SentUnixMs">When the user pressed. A press that is older than a few seconds when the collector gets to it, or that
/// doesn't say, is refused: a restart must not come as a surprise.</param>
[MessagePackObject]
public sealed record RestartCoolerUsbRequest([property: Key(0)] long? SentUnixMs = null) : IProtocolMessage;

/// <summary>
/// Client → server (appended after 0.3.0 within v4): what to work out at every reading and keep with the history, instead of
/// what was asked for before. Send it only to a collector whose status has <see cref="CollectorStatusMessage.CalculatedHistory"/>;
/// taken only from a client that may change things (as <see cref="SetConfigRequest"/>), never answered.
/// </summary>
[MessagePackObject]
public sealed record SetCalculatedRequest([property: Key(0)] CalculatedColumn[] Columns) : IProtocolMessage;

/// <summary>
/// Server → client (appended in 0.3.0 within v4): whether the cooler's USB connection may be restarted now, and how the last
/// restart went. Sent after Hello and when it changes; an older collector never sends it.
/// </summary>
/// <param name="Block">Why a restart is refused now, or <see cref="CoolerRestartBlock.None"/>. What this one client may do is
/// <see cref="CollectorStatusMessage.ChangesRefused"/>.</param>
/// <param name="Stage">The last restart, until the cooler has answered for a while.</param>
/// <param name="SilentSinceUnixMs">Since when the cooler hasn't answered; null while it does.</param>
/// <param name="PumpRpm">The motherboard's pump header; null when there is no reading (also while a jump of its speed waits to be
/// confirmed), or nothing to decide.</param>
/// <param name="CpuCelsius">The hottest CPU reading; null as above.</param>
/// <param name="AvailableAtUnixMs">When a time limit ends (<see cref="CoolerRestartBlock.TooSoon"/>, <see cref="CoolerRestartBlock.TooManyToday"/>,
/// <see cref="CoolerRestartBlock.PcJustStarted"/>, <see cref="CoolerRestartBlock.ClockUnsure"/>).</param>
/// <param name="PumpAlarm">What the pump did since the last restart started.</param>
/// <param name="CoolantCelsius">The coolant, once the cooler answers again.</param>
/// <param name="PumpHeader">The name of the header <paramref name="PumpRpm"/> is from; null when the board has none named for a
/// pump, or nothing to decide. Whether the cooler's pump is on it isn't known: say what the header reads, not what the pump does.</param>
/// <param name="PumpElsewhere">Another header that turns, when the pump header has read 0 rpm all along or there is none; else null.</param>
[MessagePackObject]
public sealed record CoolerRestartMessage(
    [property: Key(0)] CoolerRestartBlock Block,
    [property: Key(1)] CoolerRestartStage Stage = CoolerRestartStage.None,
    [property: Key(2)] long? SilentSinceUnixMs = null,
    [property: Key(3)] int? PumpRpm = null,
    [property: Key(4)] int? CpuCelsius = null,
    [property: Key(5)] long? AvailableAtUnixMs = null,
    [property: Key(6)] CoolerPumpAlarm PumpAlarm = CoolerPumpAlarm.None,
    [property: Key(7)] float? CoolantCelsius = null,
    [property: Key(8)] CoolerRestartRun? LastRun = null,
    [property: Key(9)] string? PumpHeader = null,
    [property: Key(10)] string? PumpElsewhere = null) : IProtocolMessage;

/// <param name="Attempts">How often Windows was asked (again only when it refused).</param>
/// <param name="ExitCode">Windows' last answer (0 = restarted); null while it hasn't given one.</param>
/// <param name="StoppedBy">Windows refused, and this check no longer held before the next try; else <see cref="CoolerRestartBlock.None"/>.</param>
/// <param name="PumpHeader">The header the lowest speed or the pump alarm is from; with several, not always the one shown now.</param>
[MessagePackObject]
public sealed record CoolerRestartRun(
    [property: Key(0)] long StartedUnixMs,
    [property: Key(1)] int Attempts,
    [property: Key(2)] int? ExitCode,
    [property: Key(3)] int? PumpBeforeRpm,
    [property: Key(4)] int? PumpLowestRpm,
    [property: Key(5)] CoolerRestartBlock StoppedBy = CoolerRestartBlock.None,
    [property: Key(6)] string? PumpHeader = null);

/// <summary>Why the cooler's USB connection may not be restarted. Wire format: append only.</summary>
public enum CoolerRestartBlock
{
    None,

    /// <summary>No plugin is connected that reports on a cooler.</summary>
    NoCooler,

    /// <summary>The cooler answers, or was only just lost: nothing to restart.</summary>
    Answering,
    SilentTooShort,
    NotSeenByWindows,
    Unsupported,
    SeveralCoolers,
    PumpNoReading,
    PumpSlow,
    PumpNotSteady,
    CpuNoReading,
    CpuHot,
    Running,
    TooSoon,
    TooManyToday,
    CannotRecord,

    /// <summary>Only in <see cref="CoolerRestartRun.StoppedBy"/>: the client that asked may no longer change things, or is gone.</summary>
    NotAllowed,

    /// <summary>The PC started less than 10 minutes ago and the last restart was before that: only the clock knows how long.</summary>
    PcJustStarted,

    /// <summary>As <see cref="TooManyToday"/>, but the PC's clock contradicts the times that were written down.</summary>
    ClockUnsure,

    /// <summary>As <see cref="CannotRecord"/>, but the file with the times just can't be opened at the moment; it is tried again.</summary>
    CannotReadTimes,
}

/// <summary>How the last restart of the cooler's USB connection went. Wire format: append only.</summary>
public enum CoolerRestartStage
{
    None,
    Working,
    AnsweringAgain,
    StillNoAnswer,

    /// <summary>Windows didn't restart the device.</summary>
    WindowsRefused,
}

/// <summary>What the pump did during and after a restart. Wire format: append only.</summary>
public enum CoolerPumpAlarm
{
    None,
    Slow,
    NoReading,
}

/// <summary>
/// Client → server: change collector settings. Null fields are left unchanged. With <see cref="Persist"/> the
/// collector also writes the result to collector.json, so it survives a restart.
/// <see cref="MemoryTemperaturesEnabled"/> and <see cref="GpuEnabled"/> were appended after 0.3.0, still protocol 4: an older
/// collector skips them (it doesn't send them in its status either, so the app shows no switch).
/// </summary>
[MessagePackObject]
public sealed record SetConfigRequest(
    [property: Key(0)] int? PollIntervalMs,
    [property: Key(1)] bool? StorageEnabled,
    [property: Key(2)] bool? NetworkEnabled,
    [property: Key(3)] bool? ControllersEnabled = null,
    [property: Key(4)] bool Persist = false,
    [property: Key(5)] bool? MemoryTemperaturesEnabled = null,
    [property: Key(6)] bool? GpuEnabled = null) : IProtocolMessage;

/// <summary>
/// Server → client: the collector's current settings and how it's running. Sent after Hello and after every
/// settings change. <see cref="ConfigError"/> is set when saving collector.json failed, and in the answer to a
/// request this client may not make. <see cref="ChangesRefused"/> (appended in 0.2, still protocol 4: older clients
/// skip it, older collectors never send it) is per client: null when this client may change collector settings, reset
/// min/max and send cooler screen pictures; otherwise why not, for the user (<c>docs/PROTOCOL.md</c>, Permissions).
/// <see cref="CanRestartSensors"/> (appended in 0.2.3, still protocol 4) is true from a collector that takes
/// <see cref="RestartSensorsRequest"/>; older ones never send it, so the app hides its button.
/// <see cref="HourlyHistory"/> (appended in 0.3.0, still protocol 4) is true from a collector that answers history requests
/// from its hourly files too, up to a year; others, early 0.3.0 builds among them, only reach back as far as their minutes.
/// <see cref="MemoryTemperaturesEnabled"/> and <see cref="GpuEnabled"/> (appended after 0.3.0, still protocol 4) are null from an
/// older collector, which can't switch them.
/// <see cref="CalculatedHistory"/> (appended after 0.3.0, still protocol 4) is true from a collector that takes
/// <see cref="SetCalculatedRequest"/>.
/// </summary>
[MessagePackObject]
public sealed record CollectorStatusMessage(
    [property: Key(0)] int PollIntervalMs,
    [property: Key(1)] bool StorageEnabled,
    [property: Key(2)] bool NetworkEnabled,
    [property: Key(3)] bool ControllersEnabled,
    [property: Key(4)] int HistorySeconds,
    [property: Key(5)] bool IsService,
    [property: Key(6)] bool IsElevated,
    [property: Key(7)] string ConfigPath,
    [property: Key(8)] string? ConfigError,
    [property: Key(9)] long StartedUnixMs = 0,
    [property: Key(10)] long? MinMaxResetUnixMs = null,
    [property: Key(11)] bool DiskHistory = false,
    [property: Key(12)] string? ChangesRefused = null,
    [property: Key(13)] bool CanRestartSensors = false,
    [property: Key(14)] bool HourlyHistory = false,
    [property: Key(15)] bool? MemoryTemperaturesEnabled = null,
    [property: Key(16)] bool? GpuEnabled = null,
    [property: Key(17)] bool CalculatedHistory = false) : IProtocolMessage;

/// <summary>Server → client: health of each source, so the UI can show "PawnIO missing" etc.</summary>
[MessagePackObject]
public sealed record SourceStatusMessage(
    [property: Key(0)] SourceStatusEntry[] Sources) : IProtocolMessage;

[MessagePackObject]
public sealed record SourceStatusEntry(
    [property: Key(0)] string Source,
    [property: Key(1)] SourceStatus Status,
    [property: Key(2)] string? Message);

/// <summary>
/// Server → client: the stability logbook (WHEA hardware errors from the Windows System log) and the crash reports the
/// collector made after unexpected shutdowns. Sent after Hello once the collector has it, and again when it changes (a
/// new WHEA event, a report completed), at most every few seconds. Appended in 0.2 within protocol 4: older clients
/// skip the unknown message, older collectors never send it (<c>docs/PROTOCOL.md</c>).
/// </summary>
/// <param name="BootUnixMs">When Windows last started.</param>
/// <param name="LogbookFromUnixMs">How far back the logbook reaches: 30 days, or less when the System log is younger or
/// holds more WHEA events than the collector reads.</param>
/// <param name="WheaThisBoot">WHEA events since Windows started.</param>
/// <param name="WheaInLogbook">WHEA events since <paramref name="LogbookFromUnixMs"/>.</param>
/// <param name="LastWheaUnixMs">The newest WHEA event, or null when there is none in the logbook.</param>
/// <param name="LastUnexpectedShutdownUnixMs">When Windows logged the newest unexpected shutdown (Kernel-Power 41, at the
/// start after it), or null when there is none in the logbook.</param>
/// <param name="WheaPerDay">WHEA events per local day, newest day first; days without events are left out.</param>
/// <param name="RecentWhea">The newest WHEA events, newest first (at most 200).</param>
/// <param name="CrashReports">Crash reports, newest first (at most 20).</param>
/// <param name="Problem">Why the System log couldn't be read (null when it could), for the user.</param>
/// <param name="Scanning">True until the first read of the System log has finished.</param>
[MessagePackObject]
public sealed record StabilityMessage(
    [property: Key(0)] long BootUnixMs,
    [property: Key(1)] long LogbookFromUnixMs,
    [property: Key(2)] int WheaThisBoot,
    [property: Key(3)] int WheaInLogbook,
    [property: Key(4)] long? LastWheaUnixMs,
    [property: Key(5)] long? LastUnexpectedShutdownUnixMs,
    [property: Key(6)] WheaDayCount[] WheaPerDay,
    [property: Key(7)] WheaEventInfo[] RecentWhea,
    [property: Key(8)] CrashReport[] CrashReports,
    [property: Key(9)] string? Problem,
    [property: Key(10)] bool Scanning) : IProtocolMessage;

/// <summary>WHEA events on one local day.</summary>
/// <param name="Day">The local date, <c>yyyy-MM-dd</c>.</param>
[MessagePackObject]
public sealed record WheaDayCount(
    [property: Key(0)] string Day,
    [property: Key(1)] int Corrected,
    [property: Key(2)] int Fatal);

/// <summary>One WHEA-Logger event, decoded.</summary>
/// <param name="Component">"Processor Core", "PCI Express Root Port", "Memory"… (the event's own words where Windows gives them).</param>
/// <param name="ErrorSource">"Corrected Machine Check", "Advanced Error Reporting (PCI Express)"…</param>
/// <param name="ErrorType">"Cache Hierarchy Error", "Internal parity error"… when the event says; null otherwise.</param>
/// <param name="Details">The device or processor it came from ("PCI\VEN_10DE&amp;DEV_2684…", "APIC ID 4"), when known.</param>
/// <param name="RecordId">The System log's record number (unique per event).</param>
[MessagePackObject]
public sealed record WheaEventInfo(
    [property: Key(0)] long TimeUnixMs,
    [property: Key(1)] int EventId,
    [property: Key(2)] bool IsFatal,
    [property: Key(3)] string Component,
    [property: Key(4)] string ErrorSource,
    [property: Key(5)] string? ErrorType,
    [property: Key(6)] string? Details,
    [property: Key(7)] long RecordId);

/// <summary>
/// What the collector found out about one unexpected shutdown. Stored as JSON in
/// <c>%ProgramData%\SpaceDeck\crash-reports</c> and sent in <see cref="StabilityMessage"/>.
/// </summary>
/// <param name="Id">Unique per Kernel-Power 41 event: <c>yyyyMMdd-HHmmss-recordId</c> (UTC).</param>
/// <param name="LoggedUnixMs">When Windows logged the unexpected shutdown (Kernel-Power 41, early in the next start).</param>
/// <param name="LastReadingUnixMs">The last sensor reading SpaceDeck saved before the crash: the crash came within a few
/// seconds after it. Null when there are no readings from before the crash.</param>
/// <param name="Cause">One line for the user: the blue screen, a held power button, or a sudden power loss.</param>
/// <param name="BugCheckCode">The stop code; 0 when Windows recorded none (power loss, reset, held power button).</param>
/// <param name="BugCheckName">E.g. "WHEA_UNCORRECTABLE_ERROR", when the code is a known one.</param>
/// <param name="BugCheckMeaning">The stop code in plain English, when known.</param>
/// <param name="BugCheckParameters">The four stop code parameters (all 0 without a blue screen).</param>
/// <param name="ParameterNotes">What each parameter means for this code ("" where unknown); four entries.</param>
/// <param name="PowerButtonHeld">The power button was held to force the PC off (Kernel-Power 41 PowerButtonTimestamp).</param>
/// <param name="DumpWritten">A memory dump was found; false when none was; null while Windows may still write it.</param>
/// <param name="DumpPath">The dump file, when known.</param>
/// <param name="ShutdownText">Windows' own words from event 6008 ("The previous system shutdown at … was unexpected.").</param>
/// <param name="WheaNearby">WHEA events from an hour before the crash until shortly after the next start (a fatal one is
/// logged at the start after it).</param>
/// <param name="SensorWindowSeconds">The span <paramref name="Sensors"/> summarize, ending at <paramref name="LastReadingUnixMs"/>.</param>
/// <param name="Sensors">Last value, min, max and average of temperatures, power, voltages, clocks, loads and fans over
/// that span; empty when SpaceDeck has no readings from before the crash.</param>
/// <param name="SensorNote">Why <paramref name="Sensors"/> is empty, for the user.</param>
/// <param name="CreatedUnixMs">When the report was (last) written.</param>
[MessagePackObject]
public sealed record CrashReport(
    [property: Key(0)] string Id,
    [property: Key(1)] long LoggedUnixMs,
    [property: Key(2)] long? LastReadingUnixMs,
    [property: Key(3)] string Cause,
    [property: Key(4)] uint BugCheckCode,
    [property: Key(5)] string? BugCheckName,
    [property: Key(6)] string? BugCheckMeaning,
    [property: Key(7)] ulong[] BugCheckParameters,
    [property: Key(8)] string[] ParameterNotes,
    [property: Key(9)] bool PowerButtonHeld,
    [property: Key(10)] bool? DumpWritten,
    [property: Key(11)] string? DumpPath,
    [property: Key(12)] string? ShutdownText,
    [property: Key(13)] int WheaNearby,
    [property: Key(14)] int SensorWindowSeconds,
    [property: Key(15)] CrashSensorPeak[] Sensors,
    [property: Key(16)] string? SensorNote,
    [property: Key(17)] long CreatedUnixMs);

/// <summary>One sensor over the minutes before a crash (values in the sensor's canonical unit, see <see cref="SensorKind"/>).</summary>
/// <param name="MaxAtUnixMs">When <paramref name="Max"/> was read.</param>
[MessagePackObject]
public sealed record CrashSensorPeak(
    [property: Key(0)] string Id,
    [property: Key(1)] string Name,
    [property: Key(2)] string Hardware,
    [property: Key(3)] SensorKind Kind,
    [property: Key(4)] float? Last,
    [property: Key(5)] float? Min,
    [property: Key(6)] float? Max,
    [property: Key(7)] float? Average,
    [property: Key(8)] long? MaxAtUnixMs);
