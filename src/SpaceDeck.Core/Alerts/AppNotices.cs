using SpaceDeck.Core.Model;
using SpaceDeck.Core.Protocol;
using SpaceDeck.Core.Screens;

namespace SpaceDeck.Core.Alerts;

/// <summary>How a notice in the app-wide notice bar is marked (glyph and colour).</summary>
public enum NoticeSeverity
{
    Info,
    Warning,
    Critical,
}

/// <summary>One message for the app-wide notice bar.</summary>
/// <param name="ActionText">The bar's button ("View", "Resume"), or null for none.</param>
public sealed record AppNotice(NoticeSeverity Severity, string Text, string? ActionText);

/// <summary>What the notice bar shows (<see cref="AppNotices.Pick"/>).</summary>
public enum NoticeKind
{
    None,
    System,
    Storage,
    Alerts,
    PausedAutomation,

    /// <summary>Once after an update: default limits that are new on this PC (<see cref="Alerts.NewLimits"/>).</summary>
    NewLimits,

    /// <summary>Limits or rules go by another reading since a card was swapped.</summary>
    Swapped,
}

/// <summary>How much a collector or sensor-source problem matters next to the other notices.</summary>
public enum SystemNoticeRank
{
    /// <summary>The collector is stopped, missing or not connected: what is on screen, alerts included, is old.</summary>
    NoReadings,

    /// <summary>A replay plays: its alerts aren't about this PC, so the bar keeps saying so.</summary>
    Replay,

    /// <summary>Some sensors can't be read.</summary>
    Error,

    /// <summary>Only information about a working collector.</summary>
    Info,
}

/// <summary>
/// The notices of the notice bar and their order. Only state, never confirmations of something the user just did.
/// Collector problems are worded by the app (they need service queries).
/// </summary>
public static class AppNotices
{
    /// <summary>Active alerts as one notice ("CPU Package: critical alert", "3 alerts active, 1 critical"); null when none.</summary>
    public static AppNotice? ForAlerts(IReadOnlyList<(string Sensor, AlertLevel Level)> active)
    {
        ArgumentNullException.ThrowIfNull(active);
        var alerts = active.Where(a => a.Level != AlertLevel.Normal).ToList();
        if (alerts.Count == 0)
        {
            return null;
        }

        var critical = alerts.Count(a => a.Level == AlertLevel.Critical);
        var severity = critical > 0 ? NoticeSeverity.Critical : NoticeSeverity.Warning;
        if (alerts.Count == 1)
        {
            var only = alerts[0];
            return new(severity, $"{only.Sensor}: {(only.Level == AlertLevel.Critical ? "critical" : "warning")} alert.", "View");
        }

        var text = critical == 0 ? $"{alerts.Count} alerts active (warnings)."
            : critical == alerts.Count ? $"{alerts.Count} alerts active, all critical."
            : $"{alerts.Count} alerts active, {critical} critical.";
        return new(severity, text, "View");
    }

    /// <summary>
    /// A sensor-source problem or a swapped card with the active alerts added: such a problem (a cooler that stopped answering, history
    /// not saved) can last for hours, and the alerts must stay in view meanwhile. The problem keeps its button.
    /// </summary>
    /// <param name="swapped">An undecided card swap (<see cref="ForSwapped"/>) beside a problem: its button is there when the problem has none.</param>
    public static AppNotice WithAlerts(AppNotice problem, AppNotice? alerts, AppNotice? swapped = null)
    {
        ArgumentNullException.ThrowIfNull(problem);
        var others = new[] { alerts, swapped }.OfType<AppNotice>().ToList();
        return others.Count == 0
            ? problem
            : new(
                (NoticeSeverity)Math.Max((int)problem.Severity, others.Max(o => (int)o.Severity)),
                $"{problem.Text} Also: {string.Join(' ', others.Select(o => o.Text))}",
                problem.ActionText ?? swapped?.ActionText);
    }

    /// <summary>
    /// Automation rules paused (after a profile was picked by hand, or a cancelled administrator prompt), when rules
    /// are in use; null otherwise. <paramref name="until"/>: the formatted end time, or null for "until resumed".
    /// </summary>
    public static AppNotice? ForPausedAutomation(bool holding, bool rulesInUse, string? until) =>
        holding && rulesInUse
            ? new(NoticeSeverity.Info, until is null ? "Automation rules are paused until you resume them." : $"Automation rules are paused until {until}.", "Resume")
            : null;

    /// <summary>Default limits that came with an update (<see cref="NewLimits.Text"/>), until the user looks at them; null when none.</summary>
    public static AppNotice? ForNewLimits(string? text) => text is null ? null : new(NoticeSeverity.Info, text, "Show limits");

    /// <summary>A problem with the user's own files (settings not read or not saved), until the user closes it; null when none.</summary>
    public static AppNotice? ForStorage(string? problem) => problem is null ? null : new(NoticeSeverity.Warning, problem, "OK");

    /// <summary>Settings that go by another reading since a card was swapped (<see cref="Customization.SwapNotice"/>), until the user decided; null when none.</summary>
    public static AppNotice? ForSwapped(string? text) => text is null ? null : new(NoticeSeverity.Warning, text, "Check…");

    /// <summary>The status entry (and catalog source) of FanControl's Lian Li plugin.</summary>
    private const string PluginSource = "lianli";

    /// <summary>
    /// The sensor source whose problem the notice bar shows: the most severe one, or null. The cooler screen pipe isn't
    /// a sensor source (its state is in Diagnostics), and a Lian Li plugin that never connected isn't a problem: most
    /// PCs have no such hardware.
    /// </summary>
    /// <param name="hardware">The catalog's hardware; it keeps the plugin's once it has connected.</param>
    public static SourceStatusEntry? SourceProblem(IEnumerable<SourceStatusEntry> sources, IEnumerable<HardwareInfo> hardware) =>
        SourceProblems(sources, hardware).FirstOrDefault();

    /// <summary>All problems <see cref="SourceProblem"/> picks from, most severe first.</summary>
    public static IReadOnlyList<SourceStatusEntry> SourceProblems(IEnumerable<SourceStatusEntry> sources, IEnumerable<HardwareInfo> hardware)
    {
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(hardware);
        return [.. sources
            .Where(s => s.Status != SourceStatus.Ok && s.Source != ScreenPipeProtocol.StatusSource
                && !(s.Source == PluginSource && s.Status == SourceStatus.DeviceNotFound && !hardware.Any(h => h.Source == PluginSource)))
            .OrderBy(s => s.Status switch
            {
                SourceStatus.Error => 0,
                SourceStatus.DriverMissing => 1,
                SourceStatus.NotElevated => 2,
                _ => 3,
            })];
    }

    /// <summary>
    /// What the notice bar shows, most important first: no readings at all (anything else on screen is old then),
    /// critical alerts, the user's files, sensor-source errors, a swapped card, warnings, information, paused rules, new limits. An alert's level has
    /// its own debounce and hysteresis (<see cref="AlertTracker"/>), so the bar doesn't flip with a reading at its limit.
    /// </summary>
    /// <param name="system">The collector or sensor-source problem there is, or null.</param>
    /// <param name="alerts">The highest active alert level.</param>
    /// <param name="newLimits">An update brought limits the user hasn't looked at.</param>
    /// <param name="swapped">
    /// There is a <see cref="ForSwapped"/>: alerts may be about the wrong reading. It can stay undecided for days, so it comes after an
    /// error (a cooler that stopped answering) and is shown <see cref="WithAlerts"/>.
    /// </param>
    public static NoticeKind Pick(SystemNoticeRank? system, bool storage, AlertLevel alerts, bool paused, bool newLimits = false, bool swapped = false) =>
        system == SystemNoticeRank.NoReadings ? NoticeKind.System
        : alerts == AlertLevel.Critical && system != SystemNoticeRank.Replay ? NoticeKind.Alerts
        : storage ? NoticeKind.Storage
        : system is SystemNoticeRank.Replay or SystemNoticeRank.Error ? NoticeKind.System
        : swapped ? NoticeKind.Swapped
        : alerts != AlertLevel.Normal ? NoticeKind.Alerts
        : system is not null ? NoticeKind.System
        : paused ? NoticeKind.PausedAutomation
        : newLimits ? NoticeKind.NewLimits
        : NoticeKind.None;
}
