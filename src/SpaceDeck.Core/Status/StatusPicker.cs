using System.Globalization;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Cooling;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Status;

/// <summary>
/// Words the always-present status line, the sidebar's header, the menu's badge and the "Active now" rows. Worst first,
/// others counted. The calm line needs every shown sensor to deliver, so a lost reading always has its own line.
/// </summary>
public static class StatusPicker
{
    /// <summary>Waiting this long for the first reading is no start any more.</summary>
    public static readonly TimeSpan StartTakes = TimeSpan.FromSeconds(60);

    /// <summary>The plugin that reads Lian Li coolers.</summary>
    private const string PluginSource = "lianli";

    /// <summary>The separate process that reads the graphics cards; their sensors keep other ids.</summary>
    private const string GpuSource = "gpu";

    /// <summary>Everything read inside the collector itself (the graphics cards too, where they have no process of their own).</summary>
    private const string HardwareSource = "lhm";

    /// <summary>These problems cost no readings: history on disk, and the collector's own restarts.</summary>
    private static readonly string[] OtherSources = ["history", "collector"];

    private const string Service = "SpaceDeck’s background service";

    public static StatusReport Pick(StatusInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var all = input.Alerts
            .Where(a => a.Level != AlertLevel.Normal)
            .OrderByDescending(a => a.Level).ThenBy(a => a.IsOnlyShown)
            .ThenBy(a => a.IsLost) // what is hot now goes before what was
            .ThenBy(a => a.Since).ThenBy(a => a.Name, StringComparer.Ordinal)
            .ToList();

        // Counted is what has a mark on screen; one that is back within its limit has none.
        var alerts = all.Where(a => !a.IsHeld).ToList();
        var back = all.Where(a => a.IsHeld).ToList();

        // Without readings everything else on screen is old: one sentence, nothing counted.
        if (NoReadings(input) is { } none)
        {
            var isListed = none.Line.Severity != StatusSeverity.Critical || all.Exists(a => a.IsMonitoring);
            return new(none.Line, none.Header, Badge(alerts), Rows(input, alerts, back, isListed ? [] : [new(none.Line.Severity, none.Line.Text, none.Line.Action, "readings")]));
        }

        if (input.Replay is { } replay)
        {
            return new(
                new(StatusSeverity.Info, $"Replay of {replay}: recorded readings, not this PC."),
                new(StatusSeverity.Info, "Replay, not this PC"), Badge(alerts), Rows(input, alerts, back, []));
        }

        alerts.RemoveAll(a => a.IsMonitoring); // the readings are back; it clears within seconds
        var lost = Lost(input, alerts);
        var problems = Problems(input, lost);
        var listed = input.IsSettling || NotFound(input) is not { } missing ? problems : [.. problems, missing];
        return new(Line(input, alerts, back, lost, problems), Header(input, alerts, back, lost), Badge(alerts), Rows(input, alerts, back, listed));
    }

    /// <summary>Everything that is wrong, each with its button: the line and the header count nothing that isn't here.</summary>
    private static List<StatusAlertRow> Rows(StatusInput input, List<StatusAlert> alerts, List<StatusAlert> back, List<Problem> problems)
    {
        List<StatusAlertRow> Of(StatusSeverity severity) => [.. problems.Where(p => p.Severity == severity).Select(p => new StatusAlertRow(
            "problem:" + p.Key,
            severity switch { StatusSeverity.Critical => AlertLevel.Critical, StatusSeverity.Warning => AlertLevel.Warning, _ => AlertLevel.Normal },
            p.Text, "", p.Action, null))];
        return
        [
            .. alerts.Where(a => a.Level == AlertLevel.Critical).Select(a => Row(a, input)), // in the order of the line
            .. Of(StatusSeverity.Critical),
            .. Of(StatusSeverity.Warning),
            .. alerts.Where(a => a.Level != AlertLevel.Critical).Select(a => Row(a, input)),
            .. back.Select(a => Row(a, input)),
            .. Of(StatusSeverity.Info),
        ];
    }

    private static StatusLine Line(StatusInput input, List<StatusAlert> alerts, List<StatusAlert> back, List<LostGroup> lost, List<Problem> problems)
    {
        // A gone graphics card can stay away for months: it is only named behind an alert or what the user started, and pushes neither out.
        var cards = problems.Where(p => p.IsCard).ToList();
        var bad = problems.Where(p => p.Severity >= StatusSeverity.Warning && !p.IsCard).ToList();
        var named = cards.Count == 0 ? "" : $" Graphics card{(cards.Count == 1 ? "" : "s")} not found: {List([.. cards.Select(p => p.Name)])}.";

        // Critical alerts first; a lost reading or another problem lasts and goes before warnings. Full memory and drives wait
        // until nothing else is to be said: they stay full for months.
        var firstAlert = alerts.Find(a => !a.IsSectionLimit);
        if (firstAlert is not null && (firstAlert.Level == AlertLevel.Critical || bad.Count == 0))
        {
            var others = alerts.Count - 1 + bad.Count;

            // A hot processor whose cooler has gone silent: the one tells what to do about the other, so it isn't just counted.
            var silent = firstAlert.Level == AlertLevel.Critical && !input.IsSettling && IsProcessorHeat(firstAlert, input)
                ? SilentCoolant(input, alerts, lost) : null;
            var cooler = silent is null ? "" : $" No {silent.Label} reading{(silent.Since is { } last ? $" since {When(last, input)}" : "")}.";
            others -= silent?.Counted ?? 0;
            var more = others == 0 ? "" : bad.Count == 0 ? $" {Count(others, "more alert")}." : $" {Count(others, "more problem")}.";
            return WithCards(new(
                firstAlert.Level == AlertLevel.Critical ? StatusSeverity.Critical : StatusSeverity.Warning,
                Sentence(firstAlert, input) + (firstAlert.IsLost ? "" : $" Since {When(firstAlert.Since, input)}.") + cooler + more,
                others == 0 ? silent?.Action ?? LooksAt(firstAlert, input) : new(StatusActionKind.ShowAll, "Show all")));
        }

        if (bad.Count > 0)
        {
            return First([.. bad, .. cards]);
        }

        // All that is left of them are those with a section's limit: counted behind everything that goes before them.
        var filling = alerts.Count == 0 ? "" : $" Also {Count(alerts.Count, "alert")}.";
        if (back.Find(a => !a.IsSectionLimit) is { } returned)
        {
            return WithCards(Back(returned, filling));
        }

        // From here nothing else is wrong. What isn't found is always named, also behind something the user started himself.
        var missing = input.IsSettling ? null : NotFound(input);
        var also = named + (missing is null ? "" : " " + missing.Text) + filling;
        if (input.Recording is { } recording)
        {
            return new(StatusSeverity.Info, $"Recording “{recording.Name}” since {When(recording.Since, input)}.{also}", new(StatusActionKind.StopRecording, "Stop recording"));
        }

        if (input.RulesPaused)
        {
            var until = input.PausedUntil is { } end ? $" until {When(end, input)}" : "";
            return new(StatusSeverity.Info, $"Automatic fan switching is paused{until}.{also}", new(StatusActionKind.Resume, "Resume"));
        }

        if (Awaited(input, lost) is { Count: > 0 } awaited)
        {
            return new(StatusSeverity.Waiting, $"Waiting for {List(awaited)}.{filling}");
        }

        // Not behind what isn't found, which can stay so for months: that is named along with it. A limit that doesn't work goes first.
        if (input.NewLimits is { } news && input.Blocked.Count == 0)
        {
            return new(StatusSeverity.Info, news + also + (problems.Find(p => !p.IsCard) is { } other ? " " + other.Text : ""), new(StatusActionKind.ShowLimits, "Show limits"));
        }

        if (cards.Count > 0)
        {
            return First(cards);
        }

        if ((missing ?? problems.FirstOrDefault()) is { } information)
        {
            return new(StatusSeverity.Info, information.Text + filling, information.Action);
        }

        if (alerts.Count > 0)
        {
            return new(
                alerts[0].Level == AlertLevel.Critical ? StatusSeverity.Critical : StatusSeverity.Warning,
                Sentence(alerts[0], input) + (alerts.Count == 1 ? "" : $" {Count(alerts.Count - 1, "more alert")}."),
                alerts.Count == 1 ? LooksAt(alerts[0], input) : new(StatusActionKind.ShowAll, "Show all"));
        }

        if (back.Count > 0)
        {
            return Back(back[0], "");
        }

        if (input.ServiceAge != 0)
        {
            return new(StatusSeverity.Info,
                input.ServiceAge < 0 ? $"{Service} is older than the app, so some features are off." : $"{Service} is newer than the app. Update SpaceDeck.",
                ShowChecks);
        }

        if (input.Sensors.Count == 0)
        {
            return new(StatusSeverity.Waiting, "No sensor has delivered a reading yet.", ShowChecks);
        }

        // "None past a limit" would claim too much where some have none, and more so when nothing has one.
        var sensors = input.Sensors.Count == 1 ? "1 sensor" : $"All {input.Sensors.Count.ToString("N0", input.Culture)} sensors";
        return new(StatusSeverity.Calm, $"{sensors} reading{WithinLimits(input)}.");

        // Where the whole line has no room, the alert's own words stay.
        StatusLine WithCards(StatusLine line) => cards.Count == 0 ? line : line with { Text = line.Text + named, ShortText = line.Text };

        StatusLine First(List<Problem> listed)
        {
            var more = alerts.Count == 0 && listed.Count == 1 ? ""
                : listed.Count == 1 ? $" Also {Count(alerts.Count, "alert")}."
                : $" {Count(alerts.Count + listed.Count - 1, "more problem")}.";
            var first = listed[0];
            return new(first.Severity, first.Text + more, first.Action, first.Second) { ShortText = first.ShortText is { } brief ? brief + more : null };
        }

        StatusLine Back(StatusAlert alert, string also) => new(StatusSeverity.Info, $"{Sentence(alert, input)} {WhyListed(alert)}{also}", ShowGraph(alert.SensorId));
    }

    /// <summary>", none past a limit"; where not every sensor has one, how many do.</summary>
    private static string WithinLimits(StatusInput input)
    {
        var limited = input.Sensors.Count(s => s.HasLimit);
        return !SaysWithinLimits(input) ? ""
            : limited == input.Sensors.Count ? ", none past a limit"
            : limited == 1 ? ", the one with a limit is within it"
            : $", none of the {limited.ToString("N0", input.Culture)} with a limit is past it";
    }

    /// <summary>A cooler that sends no coolant temperature any more, and how many of the counted problems that is.</summary>
    private sealed record SilentCooler(string Label, DateTime? Since, int Counted, StatusAction? Action);

    private static SilentCooler? SilentCoolant(StatusInput input, List<StatusAlert> alerts, List<LostGroup> lost)
    {
        if (lost.Find(g => g.IsCooler && g.Coolant is not null && g.Severity == StatusSeverity.Warning) is { } group)
        {
            return new(group.Label, group.Since, 1, ActionFor(group, input));
        }

        // It was past its limit when it went silent: then its alert says so, and the cooler's pump and fans are lost beside it.
        foreach (var alert in alerts.Where(a => a.IsLost))
        {
            if (input.Sensors.FirstOrDefault(s => s.Id == alert.SensorId) is { HardwareKind: HardwareKind.Cooler } sensor
                && StatusNames.IsCoolant(sensor.Kind, sensor.OriginalName) && SeverityOf(sensor, input) == StatusSeverity.Warning)
            {
                var others = lost.Count(g => g.First.HardwareId == sensor.HardwareId && g.Severity == StatusSeverity.Warning);
                return new(sensor.Name == sensor.OriginalName ? "coolant" : sensor.Name, alert.LastReading, 1 + others, CanFix(sensor, input) ? Fix : ShowChecks);
            }
        }

        return null;
    }

    /// <summary>A temperature of the processor itself.</summary>
    private static bool IsProcessorHeat(StatusAlert alert, StatusInput input) =>
        alert.Kind == SensorKind.Temperature && input.Sensors.Any(s => s.Id == alert.SensorId && s.HardwareKind == HardwareKind.Cpu);

    /// <summary>Some reading has a limit, and none was marked in the last minute, however shortly.</summary>
    private static bool SaysWithinLimits(StatusInput input) => !input.HasUncountedMarks && input.Sensors.Any(s => s.HasLimit);

    /// <summary>Everything but alerts and what isn't found, worst first. A graphics card that isn't found is in it: that is a warning.</summary>
    private static List<Problem> Problems(StatusInput input, List<LostGroup> lost)
    {
        var problems = new List<Problem>();
        if (input.Storage is { } storage)
        {
            problems.Add(new(StatusSeverity.Warning, storage, new(StatusActionKind.Dismiss, "OK"), "storage"));
        }

        if (input.Swapped is { } swapped)
        {
            problems.Add(new(StatusSeverity.Warning, swapped, new(StatusActionKind.CheckSwap, "Check…"), "swapped"));
        }

        if (!input.IsSettling)
        {
            problems.AddRange(lost.Select(g => new Problem(g.Severity, Sentence(g, input), ActionFor(g, input), g.First.HardwareId)));
            problems.AddRange(Gone(input).Where(IsLostCard).GroupBy(m => m.CardId, StringComparer.Ordinal)
                .OrderByDescending(g => g.Any(m => m.DashboardId == input.OpenDashboardId)).Select(g => LostCard([.. g], input)));

            // Information, as with "Not found": but nobody would notice that a warning can't come any more.
            problems.AddRange(input.Blocked.Select(b => new Problem(StatusSeverity.Info, $"{b.Name} has no value, so its limits and rules don’t work. {b.Why}",
                b.NotFound.Count > 0 ? new(StatusActionKind.ReplaceInput, "Replace…", b.SensorId)
                    : b.SwitchedOff.Count > 0 ? ShowChecks : null, b.SensorId)));
        }

        if (SwitchedOff(input) is { Count: > 0 } off)
        {
            problems.Add(new(StatusSeverity.Info,
                $"Not read, because {List([.. off.Select(m => m.SwitchedOff!).Distinct(StringComparer.Ordinal)])} are switched off: {List(Names(off))}.",
                ShowChecks, "switched off"));
        }

        problems.AddRange(SourceProblems(input, lost));
        return [.. problems.OrderByDescending(p => p.Severity)]; // keeps the order of equal ones
    }

    /// <summary>A device that may simply be asleep or switched off needs no button.</summary>
    private static StatusAction? ActionFor(LostGroup group, StatusInput input) =>
        group.IsCooler ? group.Severity == StatusSeverity.Warning && CanFix(group.First, input) ? Fix : ShowChecks
        : group.Severity == StatusSeverity.Warning ? ShowChecks
        : null;

    /// <summary>
    /// "Not found: System Fan #5." Information, no warning: the user may have taken the device out himself. A graphics card has
    /// a warning of its own (<see cref="LostCard"/>) once it is gone for good. On the dashboard that shows it the button chooses another card; for a single sensor there is none, the tile has its own.
    /// </summary>
    private static Problem? NotFound(StatusInput input)
    {
        var gone = Gone(input).Where(m => !IsLostCard(m)).ToList();
        if (gone.Count == 0)
        {
            return null;
        }

        var here = gone.Where(m => m.DashboardId == input.OpenDashboardId).ToList();
        var action = here.Count == 0 ? new StatusAction(StatusActionKind.ShowDashboard, "Show dashboard", DashboardId: gone[0].DashboardId)
            : here.Find(m => m.Device is not null) is { } device
                ? new(StatusActionKind.ChooseDevice, device.Device == HardwareKind.Cpu ? "Choose processor…" : "Choose card…", DashboardId: device.DashboardId) { Device = device.CardId }
            : null;
        return new(StatusSeverity.Info, $"Not found: {List(Names(gone))}.", action, "missing");
    }

    /// <summary>Not one that dropped out a moment ago: a driver that starts again must not flash a warning.</summary>
    private static bool IsLostCard(StatusMissing missing) => missing is { CardId: not null, IsJustGone: false };

    /// <summary>
    /// "Graphics card not found: RTX 3060 Ti. 5 tiles have no readings." A card that vanishes by itself is a fault worth seeing. On a
    /// dashboard with its tiles these are counted and have the buttons; elsewhere all are, and the button leads there.
    /// </summary>
    private static Problem LostCard(List<StatusMissing> card, StatusInput input)
    {
        var (name, id) = (card[0].Name, card[0].CardId);
        var here = card.Where(m => m.DashboardId == input.OpenDashboardId).ToList();
        var counted = here.Count > 0 ? here : card;
        var whole = Tiles(counted.Where(m => m.IsWholeTile));
        List<StatusAction> actions = here.Count == 0
            ? [new(StatusActionKind.ShowDashboard, "Show dashboard", DashboardId: (card.Find(m => m.IsWholeTile) ?? card[0]).DashboardId) { Device = id }] // where its tiles can be removed
            : [];
        if (here.Exists(m => m.Device == HardwareKind.Gpu))
        {
            actions.Add(new(StatusActionKind.ChooseDevice, "Choose card…", DashboardId: here[0].DashboardId) { Device = id });
        }

        if (here.Count > 0 && whole > 0)
        {
            actions.Add(new(StatusActionKind.RemoveTiles, "Remove its tiles…", DashboardId: here[0].DashboardId) { Device = id });
        }

        var tiles = whole > 0 ? $"{Count(whole, "tile")} {(whole == 1 ? "has" : "have")} no readings."
            : $"Readings are missing in {Count(Tiles(counted), "tile")}." + (actions.Count == 0 ? " Change that in “Edit layout”." : "");
        return new(StatusSeverity.Warning, $"Graphics card not found: {name}. {tiles}", actions.ElementAtOrDefault(0), "card:" + id)
        {
            Second = actions.ElementAtOrDefault(1), IsCard = true, Name = name,
            ShortText = $"{name} not found. " + (whole > 0 ? $"{Count(whole, "tile")} empty." : tiles),
        };

        static int Tiles(IEnumerable<StatusMissing> missing) => missing.Select(m => (m.DashboardId, m.TileId)).Distinct().Count();
    }

    private static List<string> MissingNames(StatusInput input) => Names(Gone(input));

    private static List<string> Names(List<StatusMissing> missing) => [.. missing.Select(m => m.Name).Distinct(StringComparer.Ordinal)];

    private static List<StatusMissing> Gone(StatusInput input) => [.. input.Missing.Where(m => m.SwitchedOff is null)];

    /// <summary>Not looked for: the user switched it off, and nothing has to be chosen in its place.</summary>
    private static List<StatusMissing> SwitchedOff(StatusInput input) => [.. input.Missing.Where(m => m.SwitchedOff is not null)];

    /// <summary>What is still waited for after a start or a wake.</summary>
    private static List<string> Awaited(StatusInput input, List<LostGroup> lost) => !input.IsSettling ? []
        : [.. lost.Select(g => DisplayNames.Short(g.First.HardwareName)).Concat(MissingNames(input)).Distinct(StringComparer.Ordinal)];

    /// <summary>"A", "A and B", "A, B and 2 more".</summary>
    private static string List(List<string> names) => names.Count switch
    {
        1 => names[0],
        2 => $"{names[0]} and {names[1]}",
        _ => string.Create(CultureInfo.InvariantCulture, $"{names[0]}, {names[1]} and {names.Count - 2} more"),
    };

    private static StatusLine Header(StatusInput input, List<StatusAlert> alerts, List<StatusAlert> back, List<LostGroup> lost)
    {
        var critical = alerts.Count(a => a.Level == AlertLevel.Critical);
        var warnings = alerts.Count - critical;
        var costly = SourceProblems(input, lost).Where(p => p.CostsReadings).Select(p => p.Severity).DefaultIfEmpty(StatusSeverity.Calm).Max();
        if (critical == 0 && costly == StatusSeverity.Critical)
        {
            return new(StatusSeverity.Critical, "Some readings missing");
        }

        var awaited = Awaited(input, lost);
        List<LostGroup> silent = input.IsSettling ? [] : lost;
        var problems = silent.Count(g => g.Severity == StatusSeverity.Warning);
        var notFound = input.IsSettling ? [] : MissingNames(input);
        if (alerts.Count > 0)
        {
            var parts = new List<string>();
            if (critical > 0)
            {
                parts.Add($"{critical} critical");
            }

            if (warnings > 0)
            {
                parts.Add(Count(warnings, "warning"));
            }

            if (problems + notFound.Count is > 0 and var missing)
            {
                parts.Add($"{missing} missing");
            }

            return new(critical > 0 ? StatusSeverity.Critical : StatusSeverity.Warning, string.Join(", ", parts));
        }

        if (problems > 0)
        {
            return new(StatusSeverity.Warning, problems + notFound.Count == 1 ? silent[0].Short : $"{problems + notFound.Count} missing");
        }

        // Limits that go by another reading: "within limits" says nothing then.
        if (input.Swapped is not null)
        {
            return new(StatusSeverity.Warning, "Check your settings");
        }

        if (awaited.Count > 0)
        {
            return new(StatusSeverity.Waiting, "Waiting for readings");
        }

        if (notFound.Count > 0)
        {
            return new(Gone(input).Exists(IsLostCard) ? StatusSeverity.Warning : StatusSeverity.Info, notFound.Count == 1 ? $"Not found: {notFound[0]}" : $"{notFound.Count} not found");
        }

        if (!input.IsSettling && input.Blocked.Count > 0)
        {
            return new(StatusSeverity.Info, input.Blocked.Count == 1 ? $"{input.Blocked[0].Name}: no value" : $"{input.Blocked.Count} without a value");
        }

        if (silent.Count > 0)
        {
            return new(StatusSeverity.Info, silent.Count == 1 ? silent[0].Short : $"{silent.Count} without readings");
        }

        if (costly != StatusSeverity.Calm)
        {
            return new(costly, "Some readings missing");
        }

        if (Names(SwitchedOff(input)) is { Count: > 0 } off)
        {
            return new(StatusSeverity.Info, off.Count == 1 ? $"Switched off: {off[0]}" : $"{off.Count} switched off");
        }

        // Not "All within limits" beside a line that says what was past one a moment ago.
        return back.Count > 0 && !input.HasFreshMarks ? new(StatusSeverity.Info, "Back within limits")
            : input.Sensors.Count == 0 ? new(StatusSeverity.Waiting, "Waiting for readings")
            : new(StatusSeverity.Calm, SaysWithinLimits(input) ? "All within limits" : "All sensors reading");
    }

    /// <summary>The line and header while there are no readings at all; null when there are.</summary>
    private static (StatusLine Line, StatusLine Header)? NoReadings(StatusInput input)
    {
        if (input.HasReadings && !input.IsStale)
        {
            return null;
        }

        if (WhyNoReadings(input) is not { } reason)
        {
            return (new(StatusSeverity.Waiting, input.Replay is null ? "Starting: waiting for the first readings." : "Starting the replay."),
                new(StatusSeverity.Waiting, "Waiting for readings"));
        }

        var since = input.IsStale && input.StaleSince is { } last ? $" since {When(last, input)}" : "";
        return (new(StatusSeverity.Critical, $"No readings{since}. {reason.Text}", reason.Action), new(StatusSeverity.Critical, $"No readings{since}"));
    }

    /// <summary>What keeps the readings away, or null while the app has only just started.</summary>
    private static (string Text, StatusAction? Action)? WhyNoReadings(StatusInput input)
    {
        if (input.Replay is not null)
        {
            return input.Refused is { } failed ? (failed, null) : input.IsStale ? ("The replay has stopped.", null) : null;
        }

        var overdue = input.IsStale || input.WaitingFor >= StartTakes;
        if (input.IsConnected)
        {
            return overdue ? ($"{Service} is running but sends none.", ShowChecks) : null;
        }

        if (input.Refused is { } refused)
        {
            return (refused, ShowChecks);
        }

        if (input.Service == StatusService.NotInstalled)
        {
            return ($"{Service} isn’t installed.", ShowChecks);
        }

        if (input.Service == StatusService.Stopped)
        {
            var text = input.StartProblem is { } problem ? $"{Service} didn’t start: {problem}"
                : input.HasReadings ? $"{Service} has stopped."
                : $"{Service} isn’t running.";
            return (text, new(StatusActionKind.StartService, "Start service"));
        }

        return overdue ? ($"{Service} isn’t answering.", ShowChecks) : null;
    }

    private static StatusBadge? Badge(List<StatusAlert> alerts)
    {
        if (alerts.Count == 0)
        {
            return null;
        }

        var level = alerts.Max(a => a.Level);
        var count = alerts.Count(a => a.Level == level);
        return new(level, level == AlertLevel.Critical ? $"{count} critical" : Count(count, "warning"));
    }

    private static StatusAlertRow Row(StatusAlert alert, StatusInput input)
    {
        var text = Sentence(alert, input);

        // Those sentences already say since when there is no reading.
        var since = alert.IsMonitoring || alert.IsLost || alert.IsSectionLimit ? "" : $"Since {When(alert.Since, input)}. ";
        var level = alert.IsHeld ? AlertLevel.Normal : alert.Level; // no mark here either
        if (alert.IsSilenced)
        {
            return new(alert.SensorId, level, text, (since + (alert.IsHeld ? WhyListed(alert) : "")).TrimEnd(), null, "Silenced until it clears") { Since = since.TrimEnd(), Graph = alert.IsMonitoring ? null : ShowGraph(alert.SensorId) };
        }

        // Only critical alerts are repeated, so only those can be silenced.
        var action = alert.CanSilence ? new(StatusActionKind.Silence, "Silence until it clears", alert.SensorId)
            : alert.IsMonitoring ? null
            : LooksAt(alert, input);
        var detail = alert.IsHeld ? WhyListed(alert)
            : alert.IsOneOfTheCores ? "Stands for all cores. Sends no notifications."
            : alert.IsOnlyShown ? "Sends no notifications."
            : alert.CanSilence ? "Silencing stops reminders. The mark stays."
            : alert.Level == AlertLevel.Warning ? "Warnings send no reminders."
            : ""; // critical for a moment only: no alert yet
        return new(alert.SensorId, level, text, (since + detail).TrimEnd(), action, null) { Since = since.TrimEnd(), Graph = alert.CanSilence && !alert.IsMonitoring ? ShowGraph(alert.SensorId) : null };
    }

    /// <summary>Why a reading within its limit is still in the list.</summary>
    private static string WhyListed(StatusAlert alert) =>
        alert.Raised is > AlertLevel.Normal ? "Its alert ends once it is clearly back." : "It keeps coming back.";

    /// <summary>The chart; for a cooler's reading that stopped the panel that can bring it back.</summary>
    private static StatusAction LooksAt(StatusAlert alert, StatusInput input) =>
        alert.IsLost && input.Sensors.FirstOrDefault(s => s.Id == alert.SensorId) is { HardwareKind: HardwareKind.Cooler } sensor
            && SeverityOf(sensor, input) == StatusSeverity.Warning && CanFix(sensor, input)
            ? Fix : ShowGraph(alert.SensorId);

    private static string Sentence(StatusAlert alert, StatusInput input)
    {
        if (alert.IsMonitoring)
        {
            return input.StaleSince is { } stale ? $"No readings since {When(stale, input)}." : "No readings.";
        }

        var value = alert.Value is not { } v || !double.IsFinite(v) ? null
            : alert.Total is { } total ? $"{Percent(v, total, input)} ({ReadingText.Memory(alert.Kind, v, total, input.Culture)})" // its limit is in percent
            : Value(alert.Kind, v, input);
        var limit = Limit(alert, input);
        if (alert.IsLost)
        {
            var since = alert.LastReading is { } last ? $" since {When(last, input)}" : "";
            return $"No {alert.Name} reading{since}." + (value is null ? "" : $" It was {value}{limit}.");
        }

        return value is null ? $"{alert.Name}: no reading." : $"{alert.Name} is {(alert.IsHeld || alert.IsJustBack ? "back at " : "")}{value}{limit}.";
    }

    /// <summary>", warns at 95", ", critical at or below 200": the limit it is past; empty when the rule has none for this level.</summary>
    private static string Limit(StatusAlert alert, StatusInput input)
    {
        var critical = alert.Level == AlertLevel.Critical;
        var above = critical ? alert.Rule?.CriticalAbove : alert.Rule?.WarningAbove;
        var below = critical ? alert.Rule?.CriticalBelow : alert.Rule?.WarningBelow;
        if (above is { } a && below is { } b && alert.Value is { } v)
        {
            // A rail with limits on both sides: the nearer one (the reading may be just back inside it).
            var isHigh = Math.Abs(v - a) <= Math.Abs(v - b);
            above = isHigh ? a : null;
            below = isHigh ? null : b;
        }

        return above is { } high ? $", {(critical ? "critical from" : "warns at")} {Number(high)}"
            : below is { } low ? $", {(critical ? "critical at or below" : "warns at or below")} {Number(low)}"
            : "";

        // Used memory in GB: its limits are set in percent.
        string Number(double limit) => alert.Total is { } total ? Percent(limit, total, input) : LimitValue(alert.Kind, limit, input);
    }

    private static string Percent(double part, double total, StatusInput input) => (part / total * 100).ToString("0", input.Culture) + " %";

    private static string Value(SensorKind kind, double value, StatusInput input) => kind switch
    {
        // Whole numbers: the sentence is read at a glance, the tile has the decimals.
        SensorKind.Temperature or SensorKind.TemperatureDifference or SensorKind.Load or SensorKind.Control or SensorKind.Level or SensorKind.Humidity
            or SensorKind.Power => UnitFormatter.Format(kind, (float)value, decimals: 0, input.TemperatureUnit, input.Culture),
        SensorKind.Voltage => UnitFormatter.Format(kind, (float)value, Math.Abs(value) < 2 ? 3 : 2, input.TemperatureUnit, input.Culture),
        _ => UnitFormatter.Format(kind, (float)value, input.TemperatureUnit, input.Culture),
    };

    /// <summary>The limit as it was typed, with its unit: a voltage's sentence has two numbers.</summary>
    private static string LimitValue(SensorKind kind, double limit, StatusInput input)
    {
        if (kind is SensorKind.Throughput or SensorKind.TimeSpan)
        {
            return UnitFormatter.Format(kind, (float)limit, input.TemperatureUnit, input.Culture); // the unit scales by itself
        }

        var shown = input.TemperatureUnit != TemperatureUnit.Fahrenheit ? limit
            : kind == SensorKind.Temperature ? (limit * 9 / 5) + 32
            : kind == SensorKind.TemperatureDifference ? limit * 9 / 5
            : limit;
        return $"{shown.ToString("#,0.###", input.Culture)} {UnitFormatter.UnitOf(kind, input.TemperatureUnit)}".TrimEnd();
    }

    /// <summary>
    /// Lost readings, one entry per device: a cooler that stops takes its coolant, pump and fan readings along, and that is
    /// one problem. A sensor with an alert is left to its alert, which then says that the reading is gone.
    /// </summary>
    private static List<LostGroup> Lost(StatusInput input, List<StatusAlert> alerts)
    {
        var alerting = alerts.Select(a => a.SensorId).ToHashSet(StringComparer.Ordinal);
        return [.. input.Sensors
            .GroupBy(s => s.HardwareId, StringComparer.Ordinal)
            .Select(g => (All: g.Count(), Lost: g.Where(s => s.IsLost && !alerting.Contains(s.Id)).ToList()))
            .Where(g => g.Lost.Count > 0)
            .Select(g => new LostGroup(g.Lost, g.Lost.Count == g.All, SeverityOf(g.Lost[0], input)))
            .OrderByDescending(g => g.Severity)
            .ThenBy(g => g.Coolant is not null ? 0 : g.First.HardwareKind switch
            {
                HardwareKind.Cooler => 1,
                HardwareKind.Cpu => 2,
                HardwareKind.Gpu => 3,
                _ => 4,
            })];
    }

    /// <summary>
    /// How bad it is that a device went silent. Drives sleep, a laptop's second graphics card is switched off, network
    /// adapters and batteries come and go: only information, unless the collector says that something is wrong. The
    /// processor, the board, the memory and a cooler are always there while the PC runs.
    /// </summary>
    private static StatusSeverity SeverityOf(StatusSensor sensor, StatusInput input)
    {
        bool Says(string source, SourceStatus status) => input.Sources.Any(s => s.Source == source && s.Status == status);
        return sensor.HardwareKind switch
        {
            HardwareKind.Cpu or HardwareKind.Motherboard or HardwareKind.SuperIo or HardwareKind.EmbeddedController or HardwareKind.Memory
                or HardwareKind.Psu => StatusSeverity.Warning,

            // FanControl was closed: the plugin is gone, not the cooler.
            HardwareKind.Cooler => IsOfPlugin(sensor) && Says(PluginSource, SourceStatus.DeviceNotFound) ? StatusSeverity.Info : StatusSeverity.Warning,
            HardwareKind.Gpu => Says(GpuSource, SourceStatus.Error) || Says(HardwareSource, SourceStatus.Error) ? StatusSeverity.Warning : StatusSeverity.Info,
            _ => StatusSeverity.Info,
        };
    }

    private static bool IsOfPlugin(StatusSensor sensor) => sensor.HardwareId.StartsWith(PluginSource + ":", StringComparison.Ordinal);

    private static string Sentence(LostGroup group, StatusInput input)
    {
        var since = group.Since is { } last ? $" since {When(last, input)}" : "";
        if (group.Coolant is not null)
        {
            return $"No {group.Label} reading{since}.{Pump(input)}";
        }

        // One reading can be all a drive has: a device that is silent as a whole may be asleep.
        var asleep = !group.IsWhole || group.Severity != StatusSeverity.Info ? "" : group.First.HardwareKind switch
        {
            HardwareKind.Storage => " It may be asleep.",
            HardwareKind.Gpu => " It may be switched off to save power.",
            _ => "",
        };
        return group.Lost.Count == 1 ? $"No {group.Label} reading{since}.{asleep}"
            : group.IsWhole ? $"No readings from {group.First.HardwareName}{since}.{asleep}"
            : $"No reading from {group.Lost.Count} sensors of {group.First.HardwareName}{since}.";
    }

    /// <summary>
    /// What the board's pump header reads, a hint whether water still moves. Only a hint: a case fan can be on that header, so
    /// it never says that the pump runs. By the hardware's own name for it, as <see cref="Cooling.CoolerRestartText"/> has it. Said only from a reading that is there now.
    /// </summary>
    private static string Pump(StatusInput input) =>
        input.Sensors.FirstOrDefault(s => !s.IsLost && s.Value >= 1 && StatusNames.IsPumpHeader(s.Kind, s.HardwareKind, s.OriginalName, s.Name)) is { Value: { } rpm } header
            ? $" The motherboard’s {header.OriginalName} header reads {Value(SensorKind.Fan, rpm, input)}."
            : "";

    /// <summary>
    /// What the collector reports about its sources, without what the lost readings already say. As severe as the classic
    /// notice bar has them: an error or a missing driver is critical, the rest is information.
    /// </summary>
    private static IEnumerable<Problem> SourceProblems(StatusInput input, List<LostGroup> lost)
    {
        foreach (var source in input.Sources)
        {
            // Not opened yet is part of starting.
            if (source.Status is SourceStatus.Ok or SourceStatus.NotOpened
                || (source.Source == PluginSource && input.Sensors.Any(s => s.IsLost && IsOfPlugin(s))) // also one its own alert speaks for
                || (source.Source == GpuSource && lost.Exists(g => g.First.HardwareKind == HardwareKind.Gpu)))
            {
                continue;
            }

            var costsReadings = !OtherSources.Contains(source.Source, StringComparer.Ordinal);
            if (source.Status == SourceStatus.DriverMissing)
            {
                // The collector's words for a driver that is there but doesn't run: "… is installed but Stopped."
                yield return source.Message?.Contains("is installed", StringComparison.OrdinalIgnoreCase) == true
                    ? new(StatusSeverity.Critical, "The PawnIO driver isn’t running, so motherboard and CPU readings are missing.", ShowChecks, source.Source, costsReadings)
                    : new(StatusSeverity.Critical, "The PawnIO driver isn’t installed, so motherboard and CPU readings are missing.",
                        new(StatusActionKind.GetPawnIo, "Get PawnIO"), source.Source, costsReadings);
                continue;
            }

            yield return new(
                source.Status == SourceStatus.Error ? StatusSeverity.Critical : StatusSeverity.Info,
                SourceWords.Of(source),
                source is { Source: PluginSource, Status: SourceStatus.Error } && HasRestartPanel(input) ? Fix : ShowChecks,
                source.Source, costsReadings);
        }
    }

    private static StatusAction Fix { get; } = new(StatusActionKind.Fix, "Fix…");

    /// <summary>Only the plugin's cooler can be repaired from here, and "Fix…" must never lead to a page without a repair.</summary>
    private static bool CanFix(StatusSensor sensor, StatusInput input) => IsOfPlugin(sensor) && HasRestartPanel(input);

    private static bool HasRestartPanel(StatusInput input) => CoolerRestartText.HasPanel(input.CoolerRestart, input.Sources);

    private static StatusAction ShowChecks { get; } = new(StatusActionKind.ShowChecks, "Show checks");

    private static StatusAction ShowGraph(string sensorId) => new(StatusActionKind.ShowGraph, "Show graph", sensorId);

    private static string When(DateTime moment, StatusInput input) => StatusNames.When(moment, input.Now, input.Time, input.Culture);

    private static string Count(int count, string what) => string.Create(CultureInfo.InvariantCulture, $"{count} {what}{(count == 1 ? "" : "s")}");

    /// <param name="Key">Stays the same while the text changes: for its row.</param>
    private sealed record Problem(StatusSeverity Severity, string Text, StatusAction? Action, string Key, bool CostsReadings = false)
    {
        public StatusAction? Second { get; init; }

        public string? ShortText { get; init; }

        /// <summary>With <see cref="IsCard"/>: the card's.</summary>
        public string Name { get; init; } = "";

        /// <summary>A graphics card that isn't found.</summary>
        public bool IsCard { get; init; }
    }

    /// <summary>The lost sensors of one device. IsWhole: it delivers nothing any more.</summary>
    private sealed record LostGroup(List<StatusSensor> Lost, bool IsWhole, StatusSeverity Severity)
    {
        public StatusSensor First => Lost[0];

        public StatusSensor? Coolant { get; } = Lost.Find(s => StatusNames.IsCoolant(s.Kind, s.OriginalName));

        public bool IsCooler => First.HardwareKind == HardwareKind.Cooler;

        /// <summary>When the device's last reading came.</summary>
        public DateTime? Since => Coolant is { } coolant ? coolant.LastReading : Lost.Max(s => s.LastReading);

        /// <summary>The sensor inside a sentence: "coolant", unless the user named it.</summary>
        public string Label => Coolant is not { } coolant ? First.Name : coolant.Name == coolant.OriginalName ? "coolant" : coolant.Name;

        /// <summary>For the narrow sidebar: "Coolant: no reading", "GPU: no readings".</summary>
        public string Short => Coolant is not null ? $"{(Label == "coolant" ? "Coolant" : Label)}: no reading"
            : Lost.Count == 1 ? $"{First.Name}: no reading"
            : First.HardwareKind switch
            {
                HardwareKind.Cpu => "CPU: no readings",
                HardwareKind.Gpu => "GPU: no readings",
                HardwareKind.Memory => "RAM: no readings",
                HardwareKind.Cooler => "Cooler: no readings",
                HardwareKind.Storage => "Drive: no readings",
                HardwareKind.Network => "Network: no readings",
                HardwareKind.Motherboard or HardwareKind.SuperIo or HardwareKind.EmbeddedController => "Motherboard: no readings",
                _ => "1 missing",
            };
    }
}
