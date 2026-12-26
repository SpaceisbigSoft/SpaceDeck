using System.Globalization;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Protocol;

namespace SpaceDeck.Core.Cooling;

/// <summary>What "Cooler has stopped answering" shows.</summary>
public enum CoolerRestartView
{
    /// <summary>Nothing to show: the cooler answers, or there is none.</summary>
    Hidden,
    Offered,

    /// <summary>The button is there but can't be pressed; the text says why.</summary>
    Blocked,
    Asking,
    Working,
    AnsweringAgain,
    NoAnswer,
}

/// <param name="Message">The collector's latest; null from an older collector.</param>
/// <param name="IsSilentWithOlderCollector">An older collector says the cooler stopped answering.</param>
/// <param name="ChangesRefused">Why this app may change nothing, or null.</param>
/// <param name="IsAsking">The user pressed "Restart cooler USB…" and hasn't answered yet.</param>
/// <param name="IsSending">The request is on its way.</param>
/// <param name="SendProblem">Why it didn't go out, or null.</param>
public sealed record CoolerRestartInput(CoolerRestartMessage? Message, bool IsSilentWithOlderCollector = false, string? ChangesRefused = null,
    bool IsAsking = false, bool IsSending = false, string? SendProblem = null);

/// <param name="PrimaryText">The button that restarts (or asks); null when there is none.</param>
/// <param name="SecondaryText">"Cancel" or "Copy details"; null when there is none.</param>
/// <param name="IsPumpAlarm">The pump slowed down or can't be read since the restart: show it as critical.</param>
public sealed record CoolerRestartContent(CoolerRestartView View, string Title = "", string Body = "", string? PrimaryText = null,
    bool CanPressPrimary = false, string? SecondaryText = null, bool IsPumpAlarm = false);

/// <summary>The words for restarting the cooler's USB connection (Controls board of the 0.3.0 sheet).</summary>
public static class CoolerRestartText
{
    public const string AskButton = "Restart cooler USB…";
    public const string RestartButton = "Restart cooler USB";
    public const string WorkingButton = "Restarting…";
    public const string CancelButton = "Cancel";
    public const string CopyButton = "Copy details";
    public const string OlderCollector = "Update SpaceDeck's background service first.";

    /// <summary>The collector refused a press that reached it too late, and nothing else is in the way.</summary>
    public const string NotStarted = "The restart didn't start. Press the button again.";

    /// <summary>
    /// The panel has a repair to offer, or a reason why not now: not while the cooler answers, nor for one that can't be restarted.
    /// </summary>
    public static bool LeadsSomewhere(CoolerRestartMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return message.PumpAlarm != CoolerPumpAlarm.None
            || message.Stage is CoolerRestartStage.Working or CoolerRestartStage.StillNoAnswer or CoolerRestartStage.WindowsRefused
            || message.Block is not (CoolerRestartBlock.NoCooler or CoolerRestartBlock.Answering or CoolerRestartBlock.Unsupported);
    }

    /// <summary>Whether the panel leads somewhere now, with either collector.</summary>
    /// <param name="message">As in <see cref="CoolerRestartInput"/>.</param>
    public static bool HasPanel(CoolerRestartMessage? message, IEnumerable<SourceStatusEntry> sources) =>
        message is not null ? LeadsSomewhere(message) : sources.Any(SaysCoolerIsSilent);

    /// <summary>
    /// Collectors before 0.3.0 only say it in their source status (the words of 0.2.2 and 0.2.3, which won't change any more).
    /// </summary>
    public static bool SaysCoolerIsSilent(SourceStatusEntry source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return source is { Source: "lianli", Status: SourceStatus.Error, Message: { } message }
            && message.Contains("The cooler stopped answering", StringComparison.Ordinal);
    }

    /// <param name="time">Formats a time as the user wants it (with the date when it isn't today).</param>
    public static CoolerRestartContent Describe(CoolerRestartInput input, Func<DateTimeOffset, string> time,
        TemperatureUnit unit = TemperatureUnit.Celsius, IFormatProvider? culture = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(time);
        culture ??= CultureInfo.CurrentCulture;
        if (input.Message is not { } message)
        {
            return input.IsSilentWithOlderCollector
                ? new(CoolerRestartView.Blocked, "No coolant reading.", OlderCollector, AskButton)
                : new(CoolerRestartView.Hidden);
        }

        var content = Compose(input, message, time, unit, culture);
        return content.View is CoolerRestartView.Working or CoolerRestartView.AnsweringAgain or CoolerRestartView.NoAnswer
            ? WithPumpAlarm(content, message, culture)
            : content;
    }

    private static CoolerRestartContent Compose(CoolerRestartInput input, CoolerRestartMessage message, Func<DateTimeOffset, string> time,
        TemperatureUnit unit, IFormatProvider culture)
    {
        if (input.IsSending || message.Stage == CoolerRestartStage.Working)
        {
            return new(CoolerRestartView.Working, "Restarting the cooler's USB connection…", "Watching the pump header while it restarts.", WorkingButton);
        }

        if (message.Stage == CoolerRestartStage.AnsweringAgain)
        {
            return new(CoolerRestartView.AnsweringAgain, "The cooler is answering again.",
                message.CoolantCelsius is { } coolant ? $"Coolant is {Degrees(coolant, unit, culture)}." : "");
        }

        var canRestart = message.Block == CoolerRestartBlock.None && input.ChangesRefused is null;
        if (input.IsAsking && canRestart)
        {
            return new(CoolerRestartView.Asking, "Restart the cooler's USB connection?",
                "Coolant and the cooler screen stop for a few seconds." + BeforeRestart(message, culture),
                RestartButton, CanPressPrimary: true, CancelButton, IsPumpAlarm: message.PumpAlarm != CoolerPumpAlarm.None);
        }

        if (message.Stage is CoolerRestartStage.StillNoAnswer or CoolerRestartStage.WindowsRefused)
        {
            var body = message is { Stage: CoolerRestartStage.WindowsRefused, LastRun.StoppedBy: not CoolerRestartBlock.None and var stopped }
                // Without the numbers: they are today's, not those of that moment.
                ? "Windows refused, and SpaceDeck didn't try again. "
                    + Reason(new CoolerRestartMessage(stopped), time, unit, culture)
                    + " Shut the PC down fully, then start it again."
                : message.Stage == CoolerRestartStage.WindowsRefused
                ? "Windows couldn't restart its USB connection. Shut the PC down fully, then start it again."
                : "Shut the PC down fully, then start it again.";
            return new(CoolerRestartView.NoAnswer, "Still no answer from the cooler.", input.SendProblem ?? body,
                canRestart ? AskButton : null, canRestart, CopyButton);
        }

        if (message.Block is CoolerRestartBlock.NoCooler or CoolerRestartBlock.Answering)
        {
            return new(CoolerRestartView.Hidden);
        }

        var title = message.SilentSinceUnixMs is { } since
            ? $"No coolant reading since {time(DateTimeOffset.FromUnixTimeMilliseconds(since))}."
            : "No coolant reading.";
        if (message.Block != CoolerRestartBlock.None || input.ChangesRefused is not null)
        {
            return new(CoolerRestartView.Blocked, title,
                message.Block != CoolerRestartBlock.None ? Reason(message, time, unit, culture) : input.ChangesRefused!, AskButton);
        }

        return new(CoolerRestartView.Offered, title,
            input.SendProblem ?? (message.PumpRpm is { } rpm ? $"The motherboard's {Header(message)} reads {Rpm(rpm, culture)} RPM." : ""),
            AskButton, CanPressPrimary: true);
    }

    /// <summary>
    /// The end of the question. Only the user knows whether the cooler's pump is on that header (a case fan would pass every
    /// check too), and what the pump did during the last restart mustn't be forgotten over it.
    /// </summary>
    private static string BeforeRestart(CoolerRestartMessage message, IFormatProvider culture)
    {
        var it = message.LastRun?.PumpHeader is { } name && name != message.PumpHeader ? $"The {name} header" : "It";
        var last = message.PumpAlarm switch
        {
            CoolerPumpAlarm.None => "",
            CoolerPumpAlarm.NoReading => $" {it} couldn't be read for a while after the last restart.",
            _ => message.LastRun?.PumpLowestRpm is { } lowest ? $" {it} dropped to {Rpm(lowest, culture)} RPM during the last restart." : $" {it} slowed down during the last restart.",
        };
        return message.PumpRpm is { } rpm
            ? $" The motherboard's {Header(message)} reads {Rpm(rpm, culture)} RPM.{last} Go on only if the cooler's pump is connected to that header."
            : "";
    }

    /// <summary>"Pump Fan header": what the number is from. Never "the pump": only the header's name says so.</summary>
    private static string Header(CoolerRestartMessage message) => message.PumpHeader is { } name ? $"{name} header" : "pump header";

    private static string AlarmHeader(CoolerRestartMessage message) => message.LastRun?.PumpHeader is { } name ? $"{name} header" : Header(message);

    private static string Reason(CoolerRestartMessage message, Func<DateTimeOffset, string> time, TemperatureUnit unit, IFormatProvider culture)
    {
        var minimum = $"Restarting needs the motherboard's {Header(message)} at {Rpm((int)CoolerRestartRules.MinPumpRpm, culture)} RPM or more";
        var available = message.AvailableAtUnixMs is { } at ? $" Available again at {time(DateTimeOffset.FromUnixTimeMilliseconds(at))}." : "";
        return message.Block switch
        {
            CoolerRestartBlock.SilentTooShort => string.Create(culture,
                $"You can restart it once it hasn't answered for {CoolerRestartRules.SilentAtLeast.TotalMinutes:0} minutes."),
            CoolerRestartBlock.NotSeenByWindows => "Windows doesn't see the cooler. Check its USB cable.",
            CoolerRestartBlock.Unsupported => "SpaceDeck can't restart this cooler.",
            CoolerRestartBlock.SeveralCoolers => "There is more than one cooler, and SpaceDeck can't tell which one to restart.",
            CoolerRestartBlock.PumpNoReading when message is { PumpHeader: null, PumpElsewhere: not null } =>
                "This motherboard has no header named for a pump, so SpaceDeck can't tell whether the pump runs and can't restart the cooler."
                    + " Shut the PC down fully, then start it again.",
            CoolerRestartBlock.PumpNoReading => "Restarting needs the pump speed from the motherboard, and there is no reading.",
            CoolerRestartBlock.PumpSlow when message.PumpElsewhere is { } other =>
                $"The motherboard's {Header(message)} reads 0 RPM, so SpaceDeck can't tell whether the pump runs. If the pump is connected to another header,"
                    + $" such as {other}, SpaceDeck can't restart the cooler: shut the PC down fully, then start it again.",
            CoolerRestartBlock.PumpSlow when message.PumpRpm is { } rpm => $"{minimum}. It reads {Rpm(rpm, culture)}.",
            CoolerRestartBlock.PumpSlow => $"{minimum}.",
            CoolerRestartBlock.PumpNotSteady => string.Create(culture, $"{minimum} for {CoolerRestartRules.PumpSteadyFor.TotalSeconds:0} seconds."),
            CoolerRestartBlock.CpuNoReading => "Restarting needs the CPU temperature, and there is no reading.",
            CoolerRestartBlock.CpuHot => $"Restarting needs the CPU below {Degrees(CoolerRestartRules.MaxCpuCelsius, unit, culture)}."
                + (message.CpuCelsius is { } cpu ? $" It is at {Degrees(cpu, unit, culture)}. Close programs that keep it busy and wait a moment." : ""),
            CoolerRestartBlock.Running => "Windows is still working on the last restart.",
            CoolerRestartBlock.TooSoon => $"Just restarted.{available}",
            CoolerRestartBlock.TooManyToday => $"Restarted {CoolerRestartRules.PerDay} times in 24 hours.{available}",
            CoolerRestartBlock.NotAllowed => "SpaceDeck was closed, or its user is no longer the one at this PC's screen.",
            CoolerRestartBlock.PcJustStarted => string.Create(culture,
                $"The PC has just started. SpaceDeck waits {CoolerRestartRules.MinInterval.TotalMinutes:0} minutes before another restart.{available}"),
            CoolerRestartBlock.ClockUnsure => "The PC's clock was changed, so SpaceDeck can't tell how often it restarted the cooler in the last 24 hours."
                + $" Check the date and time in Windows and leave the PC on.{available}",
            CoolerRestartBlock.CannotRecord => "SpaceDeck can't read or save when it last restarted the cooler, so it won't do it now."
                + @" Free some disk space and wait a minute. If that doesn't help, delete C:\ProgramData\SpaceDeck\cooler-usb-restarts.txt, then restart the PC.",
            CoolerRestartBlock.CannotReadTimes => "SpaceDeck can't read when it last restarted the cooler, so it won't do it now."
                + " It keeps trying to read that. If this stays, restart the PC.",
            _ => "The cooler can't be restarted right now.", // a reason only a newer collector knows
        };
    }

    private static CoolerRestartContent WithPumpAlarm(CoolerRestartContent content, CoolerRestartMessage message, IFormatProvider culture) => message.PumpAlarm switch
    {
        CoolerPumpAlarm.None => content,
        CoolerPumpAlarm.NoReading => content with
        {
            Title = $"The {AlarmHeader(message)} can't be read since the restart.",
            Body = "Check the pump now. If you can't tell that it runs, shut the PC down.",
            IsPumpAlarm = true,
        },
        _ => content with
        {
            Title = message.LastRun?.PumpLowestRpm is { } lowest ? $"The {AlarmHeader(message)} dropped to {Rpm(lowest, culture)} RPM." : $"The {AlarmHeader(message)} slowed down.",
            Body = "Check the pump now. If it doesn't speed up again, shut the PC down.",
            IsPumpAlarm = true,
        },
    };

    /// <summary>The text of "Copy details": plain facts for a report, with no serial number.</summary>
    public static string Details(CoolerRestartMessage message, string appVersion, string? collectorVersion)
    {
        ArgumentNullException.ThrowIfNull(message);
        var c = CultureInfo.InvariantCulture;
        var lines = new List<string>
        {
            $"SpaceDeck {appVersion}, background service {collectorVersion ?? "unknown"}",
            $"Cooler USB restart: {message.Stage}",
        };
        if (message.SilentSinceUnixMs is { } since)
        {
            lines.Add($"Not answering since: {Stamp(since)}");
        }

        if ((message.LastRun?.PumpHeader ?? message.PumpHeader) is { } header)
        {
            lines.Add($"Pump header: {header}");
        }

        if (message.LastRun is { } run)
        {
            lines.Add($"Started: {Stamp(run.StartedUnixMs)}");
            lines.Add(string.Create(c, $"Tries: {run.Attempts}, Windows' answer: {(run.ExitCode is { } code ? code.ToString(c) : "none")}"));
            if (run.StoppedBy != CoolerRestartBlock.None)
            {
                lines.Add($"Not tried again because: {run.StoppedBy}");
            }

            lines.Add(string.Create(c, $"Pump: {Value(run.PumpBeforeRpm)} RPM before, lowest {Value(run.PumpLowestRpm)} RPM since"));
        }

        if (message.PumpAlarm != CoolerPumpAlarm.None)
        {
            lines.Add($"Pump alarm: {message.PumpAlarm}");
        }

        return string.Join(Environment.NewLine, lines);

        string Value(int? rpm) => rpm?.ToString(c) ?? "no reading";
        string Stamp(long ms) => DateTimeOffset.FromUnixTimeMilliseconds(ms).ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss zzz", c);
    }

    private static string Rpm(int rpm, IFormatProvider culture) => rpm.ToString("N0", culture);

    private static string Degrees(float celsius, TemperatureUnit unit, IFormatProvider culture) => unit == TemperatureUnit.Fahrenheit
        ? string.Create(culture, $"{UnitFormatter.CelsiusToFahrenheit(celsius):0} °F")
        : string.Create(culture, $"{celsius:0} °C");
}
