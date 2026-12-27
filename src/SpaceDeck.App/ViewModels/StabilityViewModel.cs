using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SpaceDeck.App.Services;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Protocol;
using SpaceDeck.Core.Stability;

namespace SpaceDeck.App.ViewModels;

/// <summary>One WHEA event in the logbook list.</summary>
public sealed record WheaRow(string When, string Severity, bool IsFatal, string Component, string Source, string? Detail);

/// <summary>WHEA events on one day.</summary>
public sealed record WheaDayRow(string Day, string Counts, bool HasFatal);

/// <summary>One sensor in a crash report: its last value and its range over the minutes before the crash.</summary>
public sealed record CrashSensorRow(string Name, string Hardware, string Last, string Max, string Min, string Average);

/// <summary>One crash report, collapsed to its cause and time; the rest shows when expanded.</summary>
public sealed record CrashRow(
    string Cause,
    string When,
    string? Highlights,
    string? Meaning,
    IReadOnlyList<string> Facts,
    IReadOnlyList<CrashSensorRow> Sensors,
    string? SensorNote,
    string? SensorCaption);

/// <summary>
/// Stability page: the WHEA logbook (the hours since the last one, errors per day, the newest events) and the crash reports the
/// collector wrote after unexpected shutdowns. Everything comes from the collector (<see cref="StabilityMessage"/>).
/// </summary>
public sealed partial class StabilityViewModel : ObservableObject
{
    private readonly SensorStore _store;
    private readonly DispatcherTimer _clock;

    /// <summary>The reports (and temperature unit) the crash rows were built from, so expanded rows stay open.</summary>
    private string _crashSignature = "";

    /// <summary>When the collector was last known to read the System log; null when it never was since the app started.</summary>
    private long? _lastReadUnixMs;

    [ObservableProperty]
    private string? _statusText;

    [ObservableProperty]
    private bool _statusIsProblem;

    [ObservableProperty]
    private bool _hasData;

    [ObservableProperty]
    private string _cleanText = "";

    [ObservableProperty]
    private string _cleanDetail = "";

    [ObservableProperty]
    private string _countsText = "";

    public StabilityViewModel(SensorStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
        store.PropertyChanged += OnStoreChanged;

        // The hours move on by themselves.
        _clock = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        _clock.Tick += (_, _) => UpdateClean();
        _clock.Start();
        Rebuild();
    }

    public ObservableCollection<WheaDayRow> Days { get; } = [];

    public ObservableCollection<WheaRow> WheaEvents { get; } = [];

    public ObservableCollection<CrashRow> Crashes { get; } = [];

    public bool HasNoWhea => WheaEvents.Count == 0;

    public bool HasNoCrashes => Crashes.Count == 0;

    /// <summary>Where the collector keeps the reports (readable by every user).</summary>
    public static string ReportFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SpaceDeck", "crash-reports");

    [RelayCommand]
    private void OpenFolder()
    {
        if (Directory.Exists(ReportFolder))
        {
            CollectorServiceStatus.OpenUrl(ReportFolder);
        }
    }

    private void OnStoreChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SensorStore.Stability) or nameof(SensorStore.ConnectionState)
            or nameof(SensorStore.TemperatureUnit))
        {
            Rebuild();
        }
    }

    private void Rebuild()
    {
        var stability = _store.Stability;
        HasData = stability is not null;
        (StatusText, StatusIsProblem) = stability switch
        {
            _ when AppMode.IsReplay => ("A replay has no stability logbook: it shows recorded readings, not this PC.", false),
            _ when _store.ConnectionState != ConnectionState.Connected => ("Waiting for the collector…", false),
            null => ("The collector hasn't sent a stability logbook. If this stays, the collector is older than this app: update it (run scripts\\Install-Collector.ps1 again, or reinstall SpaceDeck).", false),
            { Problem: { } problem } => (problem, true),
            { Scanning: true } => ("Reading the Windows System log…", false),
            _ => ((string?)null, false),
        };

        if (stability is null)
        {
            Days.Clear();
            WheaEvents.Clear();
            Crashes.Clear();
            _crashSignature = "";
            CleanText = "";
            CleanDetail = "";
            CountsText = "";
            NotifyLists();
            return;
        }

        UpdateClean();

        Days.Clear();
        foreach (var day in stability.WheaPerDay.Take(14))
        {
            var label = DateOnly.TryParseExact(day.Day, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                ? DayOf(date.ToDateTime(TimeOnly.MinValue))
                : day.Day;
            var counts = day.Fatal > 0 ? $"{day.Corrected} corrected, {day.Fatal} fatal" : $"{day.Corrected} corrected";
            Days.Add(new WheaDayRow(label, counts, day.Fatal > 0));
        }

        WheaEvents.Clear();
        foreach (var e in stability.RecentWhea.Take(50))
        {
            var source = e.ErrorType is { } type ? $"{e.ErrorSource} · {type}" : e.ErrorSource;
            WheaEvents.Add(new WheaRow(When(e.TimeUnixMs), e.IsFatal ? "Fatal" : "Corrected", e.IsFatal, e.Component, source, e.Details));
        }

        var unit = _store.TemperatureUnit;
        var signature = string.Join("|", stability.CrashReports.Select(r => $"{r.Id}:{r.CreatedUnixMs}")) + $"|{unit}";
        if (signature != _crashSignature)
        {
            _crashSignature = signature;
            Crashes.Clear();
            foreach (var report in stability.CrashReports)
            {
                Crashes.Add(Describe(report, unit));
            }
        }

        NotifyLists();
    }

    /// <summary>"37 hours since the last hardware error" and the counts; re-run every minute.</summary>
    private void UpdateClean()
    {
        var stability = _store.Stability;
        if (stability is null || stability.Scanning)
        {
            CleanText = stability is null ? "" : "…";
            CleanDetail = "";
            CountsText = "";
            return;
        }

        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var since = StabilityText.CleanSinceUnixMs(stability);
        var connected = _store.ConnectionState == ConnectionState.Connected;
        _lastReadUnixMs = StabilityText.CleanUntilUnixMs(stability, connected, _lastReadUnixMs, now);
        if (_lastReadUnixMs is not { } until)
        {
            CleanText = "Not known";
            CleanDetail = "Windows' System log can't be read at the moment, so hardware errors and crashes may be missing here.";
            CountsText = "";
            return;
        }

        CleanText = StabilityText.Headline(stability, until) + (connected && stability.Problem is null ? "" : $", as of {When(until)}");

        var whea = stability.LastWheaUnixMs ?? long.MinValue;
        var crash = stability.LastUnexpectedShutdownUnixMs ?? long.MinValue;
        CleanDetail = !StabilityText.HasIncidents(stability) || since == stability.LogbookFromUnixMs
            ? $"No WHEA errors or unexpected shutdowns in Windows' System log since {When(stability.LogbookFromUnixMs)} (as far back as it goes)."
            : whea >= crash
                ? $"Since the last WHEA hardware error, {When(whea)}."
                : $"Since the last unexpected shutdown (logged at the start after it), {When(crash)}.";

        CountsText = $"WHEA errors this Windows session: {stability.WheaThisBoot} · since {When(stability.LogbookFromUnixMs)}: {stability.WheaInLogbook}";
    }

    private void NotifyLists()
    {
        OnPropertyChanged(nameof(HasNoWhea));
        OnPropertyChanged(nameof(HasNoCrashes));
    }

    private static CrashRow Describe(CrashReport report, TemperatureUnit unit)
    {
        var when = report.LastReadingUnixMs is { } last
            ? $"Crashed just after {When(last)} (SpaceDeck's last reading) · logged at the next start, {When(report.LoggedUnixMs)}"
            : $"Logged at the start after it, {When(report.LoggedUnixMs)}";

        var facts = new List<string>();
        if (report.BugCheckCode != 0)
        {
            facts.Add($"Stop code: {BugChecks.Title(report.BugCheckCode)}");
            for (var i = 0; i < report.BugCheckParameters.Length; i++)
            {
                var note = i < report.ParameterNotes.Length && report.ParameterNotes[i].Length > 0 ? $" — {report.ParameterNotes[i]}" : "";
                facts.Add(string.Create(CultureInfo.InvariantCulture, $"Parameter {i + 1}: 0x{report.BugCheckParameters[i]:X}") + note);
            }
        }

        facts.Add(report.PowerButtonHeld ? "Power button: held to force the PC off" : "Power button: not held");
        facts.Add(report.DumpWritten switch
        {
            true => $"Memory dump: {report.DumpPath ?? "written"}",
            false when report.BugCheckCode == 0 => "Memory dump: none (no blue screen, so nothing to dump)",
            false => "Memory dump: none found (dumps may be off, or the page file too small)",
            null => "Memory dump: Windows may still be saving it…",
        });
        if (report.ShutdownText is { } text)
        {
            facts.Add($"Windows: {text}");
        }

        facts.Add(report.WheaNearby == 0
            ? "WHEA errors around the crash: none"
            : $"WHEA errors around the crash: {report.WheaNearby} (from an hour before until just after the next start)");

        var sensors = CrashReports.MeasuredSensors(report).Select(s => new CrashSensorRow(
            s.Name,
            s.Hardware,
            UnitFormatter.Format(s.Kind, s.Last, unit),
            UnitFormatter.Format(s.Kind, s.Max, unit),
            UnitFormatter.Format(s.Kind, s.Min, unit),
            UnitFormatter.Format(s.Kind, s.Average, unit))).ToList();
        var caption = sensors.Count == 0 ? null : $"The last {Math.Max(1, report.SensorWindowSeconds / 60)} minutes before the crash: last value, highest, lowest and average.";
        return new CrashRow(report.Cause, when, CrashReports.Highlights(report, unit), report.BugCheckMeaning, facts, sensors, sensors.Count == 0 ? report.SensorNote : null, caption);
    }

    /// <summary>"Sat, Dec 5, 9:14 PM".</summary>
    internal static string When(long unixMs)
    {
        var local = DateTimeOffset.FromUnixTimeMilliseconds(unixMs).LocalDateTime;
        return $"{DayOf(local)}, {Appearance.Time(local)}";
    }

    private static string DayOf(DateTime day) => DateWords.Short(day, DateTime.Now, CultureInfo.CurrentCulture, weekday: true);
}
