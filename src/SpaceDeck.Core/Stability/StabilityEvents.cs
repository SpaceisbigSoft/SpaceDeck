using System.Globalization;
using SpaceDeck.Core.Protocol;

namespace SpaceDeck.Core.Stability;

/// <summary>
/// Kernel-Power 41: "The system has rebooted without cleanly shutting down first", logged early in the start after an
/// unexpected shutdown. See https://learn.microsoft.com/troubleshoot/windows-client/performance/event-id-41-restart.
/// </summary>
/// <param name="Time">When it was logged (the next start, not the crash).</param>
/// <param name="BugCheckCode">The stop code (0 = no blue screen: power loss, reset, held power button, hard hang).</param>
/// <param name="Parameters">The four stop code parameters.</param>
/// <param name="PowerButtonTimestamp">Non-zero when the power button was held to force the PC off.</param>
/// <param name="SleepInProgress">Non-zero when it happened while entering sleep or hibernation.</param>
public sealed record KernelPowerEvent(
    DateTimeOffset Time,
    long RecordId,
    uint BugCheckCode,
    ulong[] Parameters,
    ulong PowerButtonTimestamp,
    bool LongPowerButtonPress,
    int SleepInProgress)
{
    public bool PowerButtonHeld => PowerButtonTimestamp != 0 || LongPowerButtonPress;
}

/// <summary>BugCheck 1001 ("The computer has rebooted from a bugcheck"), logged once the dump is saved.</summary>
/// <param name="DumpPath">Where the dump was saved; null when the event names none.</param>
public sealed record BugCheckEvent(DateTimeOffset Time, uint Code, ulong[] Parameters, string? DumpPath);

/// <summary>EventLog 6008: "The previous system shutdown at {time} on {date} was unexpected."</summary>
/// <param name="Text">That sentence, with Windows' own (local) time and date.</param>
public sealed record DirtyShutdownEvent(DateTimeOffset Time, string Text);

/// <summary>Turns System log events (<see cref="SystemEvent"/>) into the records the stability features use.</summary>
public static class StabilityEvents
{
    public const string KernelPowerProvider = "Microsoft-Windows-Kernel-Power";
    public const string BugCheckProvider = "Microsoft-Windows-WER-SystemErrorReporting";
    public const string EventLogProvider = "EventLog";
    public const string WheaProvider = "Microsoft-Windows-WHEA-Logger";

    /// <summary>Kernel-Power: the system rebooted without cleanly shutting down first.</summary>
    public const int KernelPowerUnexpected = 41;

    /// <summary>BugCheck (WER-SystemErrorReporting): the computer has rebooted from a bugcheck.</summary>
    public const int BugCheckSaved = 1001;

    /// <summary>EventLog: the previous system shutdown was unexpected.</summary>
    public const int DirtyShutdown = 6008;

    /// <summary>EventLog: the event log service was stopped (a clean shutdown or restart).</summary>
    public const int CleanStop = 6006;

    /// <summary>
    /// XPath for <c>EventLogQuery</c> on the System log: these providers' events (and ids, when given) from the last
    /// <paramref name="days"/> days.
    /// </summary>
    public static string Query(string provider, int? eventId, int days)
    {
        var ms = (long)TimeSpan.FromDays(Math.Max(1, days)).TotalMilliseconds;
        var id = eventId is { } e ? string.Create(CultureInfo.InvariantCulture, $" and EventID={e}") : "";
        return string.Create(CultureInfo.InvariantCulture, $"*[System[Provider[@Name='{provider}']{id} and TimeCreated[timediff(@SystemTime) <= {ms}]]]");
    }

    /// <summary>XPath for every event of a provider (a live watch, no time limit).</summary>
    public static string LiveQuery(string provider) => $"*[System[Provider[@Name='{provider}']]]";

    /// <summary>Kernel-Power 41, or null when the event is something else.</summary>
    public static KernelPowerEvent? KernelPower(SystemEvent? e)
    {
        if (e is null || e.EventId != KernelPowerUnexpected || !e.Provider.Equals(KernelPowerProvider, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        // BugcheckCode is decimal (159 = 0x9F); the parameters are hex ("0x3"). Either form is accepted for each.
        var code = (uint)(ParseNumber(e.Named("BugcheckCode")) ?? 0);
        ulong[] parameters =
        [
            ParseNumber(e.Named("BugcheckParameter1")) ?? 0,
            ParseNumber(e.Named("BugcheckParameter2")) ?? 0,
            ParseNumber(e.Named("BugcheckParameter3")) ?? 0,
            ParseNumber(e.Named("BugcheckParameter4")) ?? 0,
        ];
        var longPress = string.Equals(e.Named("LongPowerButtonPressDetected"), "true", StringComparison.OrdinalIgnoreCase);
        return new KernelPowerEvent(
            e.TimeCreated,
            e.RecordId,
            code,
            parameters,
            ParseNumber(e.Named("PowerButtonTimestamp")) ?? 0,
            longPress,
            (int)Math.Min(ParseNumber(e.Named("SleepInProgress")) ?? 0, int.MaxValue));
    }

    /// <summary>BugCheck 1001, or null when the event is something else or names no stop code.</summary>
    public static BugCheckEvent? BugCheck(SystemEvent? e)
    {
        if (e is null || e.EventId != BugCheckSaved || !e.Provider.Equals(BugCheckProvider, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        // param1: "0x0000009f (0x0000000000000003, 0xffffc00b1e2f4060, 0xfffff8034a2a7750, 0xffffc00b2cfa8010)"
        // param2: the dump file. param3: the report id.
        var text = e.At(0);
        if (text is null)
        {
            return null;
        }

        var open = text.IndexOf('(', StringComparison.Ordinal);
        var close = text.LastIndexOf(')');
        if (ParseNumber(open > 0 ? text[..open] : text) is not { } code || code > uint.MaxValue)
        {
            return null;
        }

        var parameters = new ulong[4];
        if (open > 0 && close > open)
        {
            var parts = text[(open + 1)..close].Split(',');
            for (var i = 0; i < parameters.Length && i < parts.Length; i++)
            {
                parameters[i] = ParseNumber(parts[i]) ?? 0;
            }
        }

        var dump = e.At(1)?.Trim();
        return new BugCheckEvent(e.TimeCreated, (uint)code, parameters, string.IsNullOrEmpty(dump) ? null : dump);
    }

    /// <summary>EventLog 6008, or null when the event is something else.</summary>
    public static DirtyShutdownEvent? Dirty(SystemEvent? e)
    {
        if (e is null || e.EventId != DirtyShutdown || !e.Provider.Equals(EventLogProvider, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var time = Clean(e.At(0));
        var date = Clean(e.At(1));
        var text = time.Length > 0 && date.Length > 0
            ? $"The previous system shutdown at {time} on {date} was unexpected."
            : "The previous system shutdown was unexpected.";
        return new DirtyShutdownEvent(e.TimeCreated, text);
    }

    /// <summary>
    /// True for a WHEA-Logger event that isn't an error: Windows also logs notes under this name, on some PCs event 3
    /// (a boot record) at every start. They have level 4 (information) or none; errors have 1 to 3. The ids known to
    /// report an error count whatever their level.
    /// </summary>
    public static bool IsWheaNote(SystemEvent? e) =>
        e is not null && e.Provider.Equals(WheaProvider, StringComparison.OrdinalIgnoreCase)
        && e.Level is not (1 or 2 or 3) && e.EventId is not (17 or 18 or 19 or 20 or 46 or 47);

    /// <summary>
    /// A WHEA-Logger error, decoded; null for any other event and for a note (<see cref="IsWheaNote"/>). <paramref name="description"/> is the event's message (<c>FormatDescription()</c>);
    /// its "Component:", "Error Source:" and "Error Type:" lines are used when present (English Windows), otherwise the
    /// event id and the numeric error source.
    /// </summary>
    public static WheaEventInfo? Whea(SystemEvent? e, string? description)
    {
        if (e is null || !e.Provider.Equals(WheaProvider, StringComparison.OrdinalIgnoreCase) || IsWheaNote(e))
        {
            return null;
        }

        var lines = (description ?? "").Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var component = ValueAfter(lines, "Reported by component:") ?? ValueAfter(lines, "Component:") ?? ComponentOf(e.EventId);
        var source = ValueAfter(lines, "Error Source:") ?? ErrorSourceName(ParseNumber(e.Named("ErrorSource")));
        var type = ValueAfter(lines, "Error Type:");

        string? details = ValueAfter(lines, "Primary Device Name:");
        if (details is null)
        {
            var apic = ValueAfter(lines, "Processor APIC ID:") ?? e.Named("ApicId");
            var bank = e.Named("MCABank");
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(apic))
            {
                parts.Add($"APIC ID {apic.Trim()}");
            }

            if (!string.IsNullOrWhiteSpace(bank))
            {
                parts.Add($"MCA bank {bank.Trim()}");
            }

            details = parts.Count > 0 ? string.Join(" · ", parts) : null;
        }

        // Level 1 (critical) / 2 (error): a fatal error (event 18 and friends); 3 (warning): corrected. Without one of
        // these levels the id decides.
        var fatal = e.Level is 1 or 2 || (e.Level is not 3 && e.EventId is (18 or 20 or 46));
        return new WheaEventInfo(e.TimeUnixMs, e.EventId, fatal, component, source, type, details, e.RecordId);
    }

    /// <summary>The usual component of a WHEA-Logger event id, when its message isn't available.</summary>
    public static string ComponentOf(int eventId) => eventId switch
    {
        17 => "PCI Express",
        18 or 19 => "Processor",
        47 => "Memory",
        _ => "Hardware",
    };

    /// <summary>WHEA_ERROR_SOURCE_TYPE in words.</summary>
    public static string ErrorSourceName(ulong? type) => type switch
    {
        0 => "Machine Check Exception",
        1 => "Corrected Machine Check",
        2 => "Corrected Platform Error",
        3 => "Non-maskable interrupt",
        4 => "PCI Express (AER)",
        5 or 12 => "Generic",
        6 => "INIT",
        7 => "Boot error",
        8 or 13 => "SCI generic",
        14 => "Baseboard management controller",
        15 => "Persistent memory",
        16 => "Device driver",
        null => "Unknown source",
        { } other => string.Create(CultureInfo.InvariantCulture, $"Source type {other}"),
    };

    /// <summary>A decimal or 0x-hex number ("159", "0x9F", " 0x0000000000000003 "), or null.</summary>
    public static ulong? ParseNumber(string? text)
    {
        var t = text?.Trim();
        if (string.IsNullOrEmpty(t))
        {
            return null;
        }

        if (t.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            return ulong.TryParse(t.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var hex) ? hex : null;
        }

        return ulong.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? value : null;
    }

    private static string? ValueAfter(string[] lines, string prefix)
    {
        foreach (var line in lines)
        {
            if (line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                var value = line[prefix.Length..].Trim();
                return value.Length > 0 ? value : null;
            }
        }

        return null;
    }

    /// <summary>Windows puts left-to-right marks (U+200E) around the parts of a date; they'd show as boxes.</summary>
    private static string Clean(string? text) =>
        (text ?? "").Replace("‎", "", StringComparison.Ordinal).Replace("‏", "", StringComparison.Ordinal).Trim();
}
