using System.Globalization;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Protocol;

namespace SpaceDeck.Core.Status;

/// <summary>How the status line is marked: check, ring, ring, triangle, octagon.</summary>
public enum StatusSeverity
{
    /// <summary>Every shown sensor delivers and nothing is past a limit.</summary>
    Calm,

    /// <summary>The first readings aren't there yet.</summary>
    Waiting,
    Info,
    Warning,
    Critical,
}

/// <summary>What a status button does.</summary>
public enum StatusActionKind
{
    /// <summary>The chart of <see cref="StatusAction.SensorId"/>.</summary>
    ShowGraph,

    /// <summary>The Alerts page.</summary>
    ShowAll,
    StartService,

    /// <summary>The panel for a cooler that stopped answering.</summary>
    Fix,

    /// <summary>The automation rules take over again.</summary>
    Resume,

    /// <summary>Closes a message about the user's own files.</summary>
    Dismiss,
    GetPawnIo,

    /// <summary>The page with the service and driver checks.</summary>
    ShowChecks,
    StopRecording,

    /// <summary>No more reminders about <see cref="StatusAction.SensorId"/> until its alert has cleared.</summary>
    Silence,

    /// <summary>The dashboard <see cref="StatusAction.DashboardId"/>, where a tile's sensor or device isn't found.</summary>
    ShowDashboard,

    /// <summary>On that dashboard, which is open: the list of cards or processors to take instead of the one that isn't found.</summary>
    ChooseDevice,

    /// <summary>Takes the tiles of the graphics card <see cref="StatusAction.Device"/>, which isn't found, off that dashboard. Asks first.</summary>
    RemoveTiles,

    /// <summary>The limits of <see cref="StatusAction.SensorId"/>; only the Warnings tile offers it (<see cref="WarningTexts"/>).</summary>
    EditLimit,

    /// <summary>The calculated sensor <see cref="StatusAction.SensorId"/>, where another sensor can take the place of one that isn't found.</summary>
    ReplaceInput,

    /// <summary>The Alerts page with its limits; the notice about new ones is over then.</summary>
    ShowLimits,

    /// <summary>The list of settings that go by another reading since a card was swapped (<see cref="StatusInput.Swapped"/>).</summary>
    CheckSwap,
}

/// <summary>A button beside a message.</summary>
public sealed record StatusAction(StatusActionKind Kind, string Text, string? SensorId = null, string? DashboardId = null)
{
    /// <summary>The missing graphics card it is about (<see cref="StatusMissing.CardId"/>), or null.</summary>
    public string? Device { get; init; }

    /// <summary>It repairs what the message is about: the one kind of button that is drawn filled.</summary>
    public bool IsRepair => Kind is StatusActionKind.StartService or StatusActionKind.Fix or StatusActionKind.GetPawnIo;

    /// <summary>It opens a page of the main window, which may be hidden.</summary>
    public bool LeadsToAPage => Kind is StatusActionKind.ShowGraph or StatusActionKind.ShowAll or StatusActionKind.Fix or StatusActionKind.ShowChecks
        or StatusActionKind.ShowDashboard or StatusActionKind.ChooseDevice or StatusActionKind.RemoveTiles or StatusActionKind.ShowLimits;
}

/// <summary>A message with its mark and its button; only a graphics card that isn't found can have a second one.</summary>
public sealed record StatusLine(StatusSeverity Severity, string Text, StatusAction? Action = null, StatusAction? Second = null)
{
    /// <summary>The same in fewer words, for where the buttons leave too little room; null = there is none.</summary>
    public string? ShortText { get; init; }
}

/// <summary>The menu's mark on Alerts: "1 warning", "2 critical".</summary>
public sealed record StatusBadge(AlertLevel Level, string Text);

/// <summary>One alert or other problem on the Alerts page, under "Active now".</summary>
/// <param name="SensorId">The alert's sensor; for another problem a key of its own.</param>
/// <param name="Detail">The small line under it: since when, and what a button does or why there is none.</param>
/// <param name="State">Shown instead of a button ("Silenced until it clears"), or null.</param>
public sealed record StatusAlertRow(string SensorId, AlertLevel Level, string Text, string Detail, StatusAction? Action, string? State)
{
    /// <summary>Only the first sentence of <see cref="Detail"/>, "Since 9:12 PM.", where the whole doesn't fit; empty when it says none.</summary>
    public string Since { get; init; } = "";

    /// <summary>
    /// The chart, beside a button that silences or "Silenced until it clears": the worst rows have the way to the curve too.
    /// Null where <see cref="Action"/> is that button already, or there is no curve.
    /// </summary>
    public StatusAction? Graph { get; init; }

    /// <summary>For the symbol: what is neither a warning nor critical has the ring of information.</summary>
    public StatusSeverity Mark => Level switch
    {
        AlertLevel.Critical => StatusSeverity.Critical,
        AlertLevel.Warning => StatusSeverity.Warning,
        _ => StatusSeverity.Info,
    };
}

/// <summary>Everything the picker says about one moment.</summary>
/// <param name="Header">The sidebar's first line, in short words.</param>
/// <param name="Alerts">Everything that is wrong now, worst first, then the oldest: alerts, readings past a limit, and the other problems.</param>
public sealed record StatusReport(StatusLine Line, StatusLine Header, StatusBadge? Badge, IReadOnlyList<StatusAlertRow> Alerts);

/// <summary>What Windows says about the collector's service.</summary>
public enum StatusService
{
    Unknown,
    Running,
    Stopped,
    NotInstalled,
}

/// <summary>One shown sensor that has delivered readings.</summary>
/// <param name="Name">As sentences use it: <see cref="StatusNames.For"/>, or the user's own name for it.</param>
/// <param name="Value">The reading in the base unit; null when there is none right now.</param>
/// <param name="IsLost">Its readings stopped, judged by the age of the last one.</param>
/// <param name="LastReading">When the last one came, if known (local time).</param>
/// <param name="HasLimit">It has a limit: an alert rule, or the one of memory and drives.</param>
public sealed record StatusSensor(
    string Id,
    string HardwareId,
    string HardwareName,
    HardwareKind HardwareKind,
    SensorKind Kind,
    string OriginalName,
    string Name,
    float? Value,
    bool IsLost,
    DateTime? LastReading,
    bool HasLimit);

/// <summary>One reading past a limit, in warning or critical, with an alert or without (<see cref="LimitWatch"/>).</summary>
/// <param name="Value">The reading, or the last known one when <paramref name="IsLost"/>.</param>
/// <param name="Since">Since when it has been at least at this level.</param>
/// <param name="IsHeld">
/// Back within its limit for the moment, so nothing on screen is marked: it keeps coming back (<see cref="AlertSpells"/>), or
/// its alert isn't over yet. Listed, not counted.
/// </param>
/// <param name="IsMonitoring">The "Monitoring stopped" alert: about no sensor at all.</param>
public sealed record StatusAlert(
    string SensorId,
    string Name,
    SensorKind Kind,
    AlertLevel Level,
    double? Value,
    AlertRule? Rule,
    DateTime Since,
    bool IsSilenced = false,
    bool IsLost = false,
    DateTime? LastReading = null,
    bool IsHeld = false,
    bool IsMonitoring = false)
{
    /// <summary>The level of its alert (Normal = none now); null = the same as <see cref="Level"/>.</summary>
    public AlertLevel? Raised { get; init; }

    /// <summary>It has no alert and never notifies: memory, drives, a single core, a tile's own limit.</summary>
    public bool IsOnlyShown { get; init; }

    /// <summary>
    /// Past the limit every memory and drive has, not one the user set: a drive can be so for months. Counted and listed, but
    /// named in the line only when there is nothing else to say, and without a "since" (it would be the app's start).
    /// </summary>
    public bool IsSectionLimit { get; init; }

    /// <summary>
    /// Still marked and counted, but the reading has been a little inside its limit for some seconds (<see cref="ReadingFacts.Held"/>):
    /// the sentence says "back at".
    /// </summary>
    public bool IsJustBack { get; init; }

    /// <summary>Stands for all cores of the processor that are past its limit.</summary>
    public bool IsOneOfTheCores { get; init; }

    /// <summary>Used memory in GB or MB: all there is of it. Its limits are then percentages of this.</summary>
    public double? Total { get; init; }

    internal bool CanSilence => !IsSilenced && !IsOnlyShown && (Raised ?? Level) == AlertLevel.Critical;
}

/// <summary>A tile or section whose sensor or device isn't there.</summary>
/// <param name="Name">What is missing, as a sentence uses it: "RTX 3060 Ti", or the sensor's name.</param>
/// <param name="DashboardId">Where it is shown.</param>
/// <param name="Device">A graphics card or processor that another one of this PC can stand in for; else null.</param>
public sealed record StatusMissing(string Name, string DashboardId, HardwareKind? Device = null)
{
    /// <summary>It isn't read because these are switched off ("graphics cards", <see cref="SwitchedOffGroup.Name"/>); null = it is gone.</summary>
    public string? SwitchedOff { get; init; }

    /// <summary>The tile, for counting: one can miss several sensors.</summary>
    public string? TileId { get; init; }

    /// <summary>
    /// It is a graphics card, and this says which: two can have the same name. That one is a warning, everything else that is
    /// gone (null) only information.
    /// </summary>
    public string? CardId { get; init; }

    /// <summary>With <see cref="CardId"/>: the tile shows nothing but this card.</summary>
    public bool IsWholeTile { get; init; }

    /// <summary>With <see cref="CardId"/>: it was there a moment ago (<see cref="DeviceWait.DurationMs"/>) and may come back, so no warning yet.</summary>
    public bool IsJustGone { get; init; }
}

/// <summary>A calculated sensor with a limit or a fan rule on it that has no value, as one of its sensors gives none.</summary>
/// <param name="NotFound">The names of those that aren't there at all: others can take their place.</param>
/// <param name="Silent">The names of those that are there and give no reading.</param>
public sealed record StatusBlocked(string SensorId, string Name, IReadOnlyList<string> NotFound, IReadOnlyList<string> Silent)
{
    /// <summary>The names of those that aren't read because they are switched off: nothing has to take their place.</summary>
    public IReadOnlyList<string> SwitchedOff { get; init; } = [];

    /// <summary>"No value. Not found: GPU Power."</summary>
    public string Reason => $"No value. {Why}";

    internal string Why => string.Join(' ', new[] { Say("Not found", NotFound), Say("Switched off", SwitchedOff), Say("No reading", Silent) }.Where(s => s.Length > 0));

    private static string Say(string what, IReadOnlyList<string> names) => names.Count == 0 ? "" : $"{what}: {string.Join(", ", names)}.";
}

/// <summary>The state the picker words. Times are local.</summary>
public sealed record StatusInput
{
    public required DateTime Now { get; init; }

    /// <summary>A clock time in the format the user chose ("9:14 PM", "21:14").</summary>
    public required Func<DateTime, string> Time { get; init; }

    public CultureInfo Culture { get; init; } = CultureInfo.CurrentCulture;

    public TemperatureUnit TemperatureUnit { get; init; }

    /// <summary>Some reading has come in since the app started.</summary>
    public bool HasReadings { get; init; }

    /// <summary>The readings stopped (<see cref="ReadingFreshness"/>). Being connected doesn't count, only their age.</summary>
    public bool IsStale { get; init; }

    /// <summary>When the last reading came, while <see cref="IsStale"/>.</summary>
    public DateTime? StaleSince { get; init; }

    /// <summary>Only used to say why there are no readings.</summary>
    public bool IsConnected { get; init; }

    public StatusService Service { get; init; }

    /// <summary>Why the connection was refused (another program answered), or null.</summary>
    public string? Refused { get; init; }

    /// <summary>Why "Start service" didn't work, or null.</summary>
    public string? StartProblem { get; init; }

    /// <summary>How long the app has waited for its first reading.</summary>
    public TimeSpan WaitingFor { get; init; }

    /// <summary>The replay's name, or null for this PC's own readings.</summary>
    public string? Replay { get; init; }

    /// <summary>The sensors the user can see that have delivered readings, without those switched off; calculated ones only repeat those.</summary>
    public IReadOnlyList<StatusSensor> Sensors { get; init; } = [];

    public IReadOnlyList<StatusAlert> Alerts { get; init; } = [];

    /// <summary><see cref="LimitWatch.HasUncounted"/>: then nothing may claim that all is within its limits.</summary>
    public bool HasUncountedMarks { get; init; }

    /// <summary><see cref="LimitWatch.HasUncountedNow"/>: then nothing may be called back within its limits either.</summary>
    public bool HasFreshMarks { get; init; }

    /// <summary>What dashboards and the sidebar show without a reading: not found (or waited for, while <see cref="IsSettling"/>), or switched off.</summary>
    public IReadOnlyList<StatusMissing> Missing { get; init; } = [];

    /// <summary>Calculated sensors whose limits and rules don't work now.</summary>
    public IReadOnlyList<StatusBlocked> Blocked { get; init; } = [];

    /// <summary>What an update changed about the limits (<see cref="Alerts.NewLimits.Text"/>), until the user has looked; else null.</summary>
    public string? NewLimits { get; init; }

    /// <summary>The dashboard the main window shows now; null on another page.</summary>
    public string? OpenDashboardId { get; init; }

    /// <summary>The first half minute after a start, a restart or a wake (<see cref="DeviceWait"/>): what is silent is waited for.</summary>
    public bool IsSettling { get; init; }

    /// <summary>From <see cref="AppNotices.SourceProblems"/>.</summary>
    public IReadOnlyList<SourceStatusEntry> Sources { get; init; } = [];

    /// <summary>A problem with the user's own files, or null.</summary>
    public string? Storage { get; init; }

    /// <summary>Since a card was swapped, limits or rules go by another reading (<see cref="Customization.SwapNotice"/>); null = none.</summary>
    public string? Swapped { get; init; }

    /// <summary>The background service is older (below 0) or newer (above 0) than the app.</summary>
    public int ServiceAge { get; init; }

    /// <summary>The collector's word on a cooler that stopped answering; null from an older one.</summary>
    public CoolerRestartMessage? CoolerRestart { get; init; }

    /// <summary>Automation rules are in use and paused.</summary>
    public bool RulesPaused { get; init; }

    /// <summary>When the pause ends; null = when the user resumes them.</summary>
    public DateTime? PausedUntil { get; init; }

    /// <summary>The running recording, or null.</summary>
    public (string Name, DateTime Since)? Recording { get; init; }
}
