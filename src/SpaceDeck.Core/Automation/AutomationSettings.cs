using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using SpaceDeck.Core.Alerts;

namespace SpaceDeck.Core.Automation;

/// <summary>What makes an automation rule active.</summary>
public enum TriggerKind
{
    /// <summary>One of the listed programs is running.</summary>
    Process,

    /// <summary>A sensor is at or above the threshold for <see cref="AutomationRule.ForSeconds"/>.</summary>
    SensorAbove,

    /// <summary>A sensor is at or below the threshold for <see cref="AutomationRule.ForSeconds"/>.</summary>
    SensorBelow,

    /// <summary>The clock is between <see cref="AutomationRule.From"/> and <see cref="AutomationRule.To"/>.</summary>
    TimeOfDay,
}

/// <summary>"While X, use FanControl config Y." Rules are checked top to bottom; the first active one wins.</summary>
public sealed class AutomationRule
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Name { get; set; } = "";

    public bool Enabled { get; set; } = true;

    public TriggerKind Trigger { get; set; }

    /// <summary>Program names for <see cref="TriggerKind.Process"/>, with or without ".exe" (any case).</summary>
    public List<string> Processes { get; set; } = [];

    public string? SensorId { get; set; }

    /// <summary>In the sensor's base unit (°C, RPM, %…).</summary>
    public double Threshold { get; set; }

    /// <summary>How long a sensor condition must hold before the rule turns on — and stay false before it turns off.</summary>
    public int ForSeconds { get; set; } = 10;

    /// <summary>"HH:mm" local time; the window may cross midnight.</summary>
    public string? From { get; set; }

    public string? To { get; set; }

    /// <summary>FanControl config to switch to.</summary>
    public string Profile { get; set; } = "";

    /// <summary>Also record a session (Recordings page) while this rule is active.</summary>
    public bool Record { get; set; }

    /// <summary>It turns on at the same reading.</summary>
    public bool HasSameCondition(AutomationRule? other) =>
        other is not null && Trigger == other.Trigger && SensorId == other.SensorId && Threshold == other.Threshold && ForSeconds == other.ForSeconds;

    public bool IsSensorRule => Trigger is TriggerKind.SensorAbove or TriggerKind.SensorBelow;

    public AutomationRule Clone() => new()
    {
        Id = Id,
        Name = Name,
        Enabled = Enabled,
        Trigger = Trigger,
        Processes = [.. Processes],
        SensorId = SensorId,
        Threshold = Threshold,
        ForSeconds = ForSeconds,
        From = From,
        To = To,
        Profile = Profile,
        Record = Record,
        OtherKeys = OtherKeys,
    };

    /// <summary>Keys a newer version wrote that this one doesn't know: kept, and written back.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? OtherKeys { get; set; }
}

/// <summary>What to do while a sensor alert is active (fan profiles: temperature, fan and pump alerts only, see CoolingAlerts).</summary>
public sealed class AlertActions
{
    public string? WarningProfile { get; set; }

    public string? CriticalProfile { get; set; }

    public bool WarningSound { get; set; }

    public bool CriticalSound { get; set; } = true;

    /// <summary>Go back to the previous profile when the alert ends (otherwise stay on the alert profile).</summary>
    public bool RevertOnClear { get; set; } = true;

    /// <summary>Critical falls back to the warning profile: a critical alert is also a warning.</summary>
    public string? ProfileFor(AlertLevel level) => level switch
    {
        AlertLevel.Critical => Blank(CriticalProfile) ?? Blank(WarningProfile),
        AlertLevel.Warning => Blank(WarningProfile),
        _ => null,
    };

    public bool SoundFor(AlertLevel level) => level switch
    {
        AlertLevel.Critical => CriticalSound,
        AlertLevel.Warning => WarningSound,
        _ => false,
    };

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;

    /// <summary>Keys a newer version wrote that this one doesn't know: kept, and written back.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? OtherKeys { get; set; }
}

public sealed class AutomationSettings
{
    /// <summary>Rules on/off. Alert actions work either way.</summary>
    public bool Enabled { get; set; }

    /// <summary>Profile when no rule is active; null = go back to the one in use before a rule switched.</summary>
    public string? DefaultProfile { get; set; }

    /// <summary>Minimum time between automatic switches (alerts ignore it).</summary>
    public int CooldownSeconds { get; set; } = 30;

    /// <summary>After you pick a profile yourself, rules pause this long. 0 = until you resume them.</summary>
    public int HoldMinutes { get; set; } = 60;

    public List<AutomationRule> Rules { get; set; } = [];

    public AlertActions Alerts { get; set; } = new();

    /// <summary>Saved engine state: the profile to go back to (the user's own choice), so a restart while a rule's
    /// profile is active still returns to it.</summary>
    public string? BaselineProfile { get; set; }

    /// <summary>Saved engine state: an active manual pause (<see cref="DateTimeOffset.MaxValue"/> = until resumed).</summary>
    public DateTimeOffset? HoldUntil { get; set; }

    /// <summary>Keys a newer version wrote that this one doesn't know: kept, and written back.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? OtherKeys { get; set; }
}

/// <summary>Daily time windows like 22:00–07:00.</summary>
public static class TimeWindow
{
    private static readonly string[] Formats = ["H:mm", "HH:mm", "h:mm tt", "h:mmtt", "h tt", "htt"];

    /// <summary>"22:30" (how times are saved), "10:30 PM", or a time as Windows writes it.</summary>
    /// <param name="culture">Whose own form is taken too; null = the user's.</param>
    public static bool TryParse(string? text, out TimeOnly time, CultureInfo? culture = null)
    {
        // Windows writes the space before AM and PM in several ways.
        var plain = text?.Trim().Replace('\u202F', ' ').Replace('\u00A0', ' ');
        if (TimeOnly.TryParseExact(plain, Formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out time))
        {
            return true;
        }

        culture ??= CultureInfo.CurrentCulture;
        string[] own = [culture.DateTimeFormat.ShortTimePattern, "h:mm tt"];
        return TimeOnly.TryParseExact(plain, own, culture, DateTimeStyles.None, out time)
            || TimeOnly.TryParseExact(text?.Trim(), own, culture, DateTimeStyles.None, out time);
    }

    /// <summary>The form times are saved in, whatever was typed or is shown.</summary>
    public static string Saved(TimeOnly time) => time.ToString("HH:mm", CultureInfo.InvariantCulture);

    /// <summary>
    /// A saved time in the clock format the user chose. Stays as saved where that text couldn't be read back as the same
    /// time (a language without words for AM and PM).
    /// </summary>
    public static string? Shown(string? saved, Func<DateTime, string> time, CultureInfo? culture = null)
    {
        ArgumentNullException.ThrowIfNull(time);
        if (!TryParse(saved, out var at, culture))
        {
            return saved;
        }

        var text = time(DateTime.Today.Add(at.ToTimeSpan()));
        return TryParse(text, out var back, culture) && back == at ? text : saved;
    }

    /// <summary>From inclusive, to exclusive; crosses midnight when <paramref name="to"/> is earlier. Equal = empty.</summary>
    public static bool Contains(TimeOnly from, TimeOnly to, TimeOnly now) =>
        from < to ? now >= from && now < to
        : from > to && (now >= from || now < to);

    public static bool Contains(string? from, string? to, TimeOnly now) =>
        TryParse(from, out var f) && TryParse(to, out var t) && Contains(f, t, now);
}

/// <summary>Program names compared the way Windows shows them, ignoring ".exe", folders and case.</summary>
public static class ProcessNames
{
    public static string Normalize(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var n = name.Trim().Trim('"');
        var slash = n.LastIndexOfAny(['\\', '/']);
        if (slash >= 0)
        {
            n = n[(slash + 1)..];
        }

        if (n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            n = n[..^4];
        }

        return n.ToUpperInvariant();
    }

    /// <summary>"game.exe, other" → ["game.exe", "other"] (comma, semicolon or new line).</summary>
    public static List<string> Split(string? text) =>
        [.. (text ?? "").Split([',', ';', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)];
}
