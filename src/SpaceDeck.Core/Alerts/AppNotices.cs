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

/// <summary>
/// The app state notices the notice bar shows when the collector is fine: active alerts, then paused automation.
/// Only state, never confirmations of something the user just did. Collector and sensor-source problems come first and
/// are decided by the app (they need service queries).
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
    /// Automation rules paused (after a profile was picked by hand, or a cancelled administrator prompt), when rules
    /// are in use; null otherwise. <paramref name="until"/>: the formatted end time, or null for "until resumed".
    /// </summary>
    public static AppNotice? ForPausedAutomation(bool holding, bool rulesInUse, string? until) =>
        holding && rulesInUse
            ? new(NoticeSeverity.Info, until is null ? "Automation rules are paused until you resume them." : $"Automation rules are paused until {until}.", "Resume")
            : null;

    /// <summary>A problem with the user's own files (settings not read or not saved), until the user closes it; null when none.</summary>
    public static AppNotice? ForStorage(string? problem) => problem is null ? null : new(NoticeSeverity.Warning, problem, "OK");

    /// <summary>The status entry (and catalog source) of FanControl's Lian Li plugin.</summary>
    private const string PluginSource = "lianli";

    /// <summary>
    /// The sensor source whose problem the notice bar shows: the most severe one, or null. The cooler screen pipe isn't
    /// a sensor source (its state is in Diagnostics), and a Lian Li plugin that never connected isn't a problem: most
    /// PCs have no such hardware.
    /// </summary>
    /// <param name="hardware">The catalog's hardware; it keeps the plugin's once it has connected.</param>
    public static SourceStatusEntry? SourceProblem(IEnumerable<SourceStatusEntry> sources, IEnumerable<HardwareInfo> hardware)
    {
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(hardware);
        return sources
            .Where(s => s.Status != SourceStatus.Ok && s.Source != ScreenPipeProtocol.StatusSource
                && !(s.Source == PluginSource && s.Status == SourceStatus.DeviceNotFound && !hardware.Any(h => h.Source == PluginSource)))
            .OrderBy(s => s.Status switch
            {
                SourceStatus.Error => 0,
                SourceStatus.DriverMissing => 1,
                SourceStatus.NotElevated => 2,
                _ => 3,
            })
            .FirstOrDefault();
    }

    /// <summary>The first notice that is set, in priority order (most important first); null when none.</summary>
    public static AppNotice? First(params AppNotice?[] notices)
    {
        ArgumentNullException.ThrowIfNull(notices);
        return notices.FirstOrDefault(n => n is not null);
    }
}
