using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;
using SpaceDeck.App.Themes;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Calculated;
using SpaceDeck.Core.Customization;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Protocol;
using SpaceDeck.Core.Replay;

namespace SpaceDeck.App.Services;

/// <summary>Per-sensor statistics of one recording, in the sensor's base unit.</summary>
public sealed record RecordingSensorStats(
    string Id,
    string Name,
    string Group,
    SensorKind Kind,
    string Unit,
    double? Min,
    double? Avg,
    double? Max,
    double WarningSeconds,
    double CriticalSeconds,
    string? OriginalName = null)
{
    /// <summary>The hardware's own name, to recognize the sensor by (older recordings only have the shown name).</summary>
    [JsonIgnore]
    public string KnownName => OriginalName ?? Name;
}

/// <summary>The summary saved next to a recording's CSV (<c>name.summary.json</c>).</summary>
public sealed class RecordingSummary
{
    public string Name { get; set; } = "";

    public DateTimeOffset Start { get; set; }

    public DateTimeOffset End { get; set; }

    public int Samples { get; set; }

    /// <summary>Started by an automation rule rather than by hand.</summary>
    public bool Automatic { get; set; }

    /// <summary>
    /// Written while recording, cleared when it is stopped. Still set in a saved recording that isn't running: the PC or
    /// SpaceDeck ended in the middle of it, and the summary is from at most 30 seconds before.
    /// </summary>
    public bool InProgress { get; set; }

    /// <summary>Nothing more could be written (disk full or gone) before it was stopped: the CSV misses the end.</summary>
    public bool Incomplete { get; set; }

    /// <summary>The CSV's file name (same folder). Read back from disk, so only its file-name part is ever used.</summary>
    public string CsvFile { get; set; } = "";

    public List<RecordingSensorStats> Sensors { get; set; } = [];

    [JsonIgnore]
    public string SummaryPath { get; set; } = "";

    [JsonIgnore]
    public string CsvPath => Path.Combine(Path.GetDirectoryName(SummaryPath) ?? "", Path.GetFileName(CsvFile));

    [JsonIgnore]
    public TimeSpan Duration => End - Start;
}

/// <summary>
/// Records sessions while the app runs: every reading of every visible sensor goes to a CSV in
/// <c>%AppData%\SpaceDeck\recordings</c>, and stopping writes a summary (min/avg/max, time spent in warning/critical).
/// The readings come straight from the collector and are written on a thread of their own (<see cref="RecordingSession"/>), so a
/// busy window loses none and a slow disk stops nothing.
/// Started by hand on the Recordings page or automatically by an automation rule.
/// </summary>
public sealed partial class RecordingService : ObservableObject, IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    /// <summary>How often the CSV and the summary reach the disk while recording: what a crash can cost.</summary>
    private static readonly TimeSpan SaveEvery = TimeSpan.FromSeconds(30);

    /// <summary>How long stopping waits for a disk that doesn't answer: the window stands still meanwhile.</summary>
    private static readonly TimeSpan StopPatience = TimeSpan.FromSeconds(5);

    private readonly SensorStore _store;
    private readonly Lock _gate = new();
    private RecordingSession? _session;
    private RecordingSensorStats[] _sensors = [];
    private RecordingSummary? _current;
    private SaveResult _saveResult = new();

    [ObservableProperty]
    private bool _isRecording;

    [ObservableProperty]
    private string _statusText = "";

    public RecordingService(SensorStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
        store.ValuesApplied += OnApplied;
        store.Client.CatalogReceived += OnCatalog;
        store.Client.ValuesReceived += OnValues;
    }

    /// <summary>The name a recording gets when the user gave none.</summary>
    public const string Unnamed = "Recording";

    public static string Directory => Path.Combine(AppSettings.Directory, "recordings");

    /// <summary>The recording that is running, or null.</summary>
    public (string Name, DateTimeOffset Since)? Running => IsRecording && _current is { } current ? (current.Name, current.Start) : null;

    /// <summary>The current recording was started by automation (and automation may stop it).</summary>
    public bool IsAutomatic => _current?.Automatic == true;

    private readonly AutomaticRecordingGate _gateForRules = new();

    /// <summary>
    /// Automation may start a recording: not until its rule ends after the user stopped one, and not for some minutes after
    /// one that couldn't be written.
    /// </summary>
    public bool MayStartAutomatically => _gateForRules.MayStart(Environment.TickCount64);

    /// <summary>No rule that records is on any more.</summary>
    public void RuleEnded() => _gateForRules.RuleEnded();

    /// <summary><see cref="Stop"/>, by the user: an automatic recording isn't started again before its rule ends.</summary>
    public RecordingSummary? StopByUser()
    {
        _gateForRules.StoppedByUser(IsAutomatic);
        return Stop();
    }

    /// <summary>Raised after a recording is finished or deleted.</summary>
    public event Action? RecordingsChanged;

    /// <summary>Starts recording; does nothing if one is running. Returns an error message, or null.</summary>
    public string? Start(string? name, bool automatic = false)
    {
        if (IsRecording)
        {
            return null;
        }

        var sensors = _store.Sensors.Where(s => !s.IsHidden).ToList();
        if (sensors.Count == 0)
        {
            return "No sensors yet: wait until SpaceDeck is connected.";
        }

        var start = DateTimeOffset.Now;
        var title = string.IsNullOrWhiteSpace(name) ? Unnamed : name.Trim();
        var baseName = $"{start:yyyy-MM-dd HHmmss} {Safe(title)}";
        StreamWriter? writer = null;
        FileStream? csv = null;
        try
        {
            System.IO.Directory.CreateDirectory(Directory);
            (csv, var summaryPath) = RecordingFiles.Create(Directory, baseName);
            writer = new StreamWriter(csv, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            writer.WriteLine(string.Join(",", new[] { "Time" }.Concat(sensors.Select(s => HistoryExport.Escape(HistoryExport.ColumnName(s))))));
            writer.Flush(); // a full disk says so now, not after the first reading
            _current = new RecordingSummary
            {
                Name = title,
                Start = start,
                End = start,
                Automatic = automatic,
                InProgress = true,
                CsvFile = Path.GetFileName(csv.Name),
                SummaryPath = summaryPath,
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (csv is not null)
            {
                RecordingFiles.Discard(writer, csv);
            }

            _gateForRules.Failed(Environment.TickCount64);
            return $"Couldn't start recording: {ex.Message}";
        }

        _sensors = [.. sensors.Select(s => new RecordingSensorStats(s.Id, s.Name, s.GroupName, s.Kind, s.Unit, null, null, null, 0, 0, s.OriginalName))];
        var saved = _saveResult = new SaveResult(); // its own: an earlier recording's last save may still be on its way
        var line = new StringBuilder();
        var (first, columns) = (_current, _sensors);
        var session = new RecordingSession(
            [.. columns.Select(s => s.Id)],
            RulesNow(),
            writer,
            (time, values) =>
            {
                line.Clear().Append(HistoryExport.Time(time));
                foreach (var value in values)
                {
                    line.Append(',').Append(HistoryExport.Cell(value));
                }

                return line.ToString();
            },
            () => csv.Flush(flushToDisk: true), // past Windows' own cache too: a blue screen loses what is still in it
            (progress, isFinal) => saved.Problem = SaveSummary(Summary(first, columns, progress, inProgress: !isFinal)), // stopping says what the last one said
            SaveEvery);
        lock (_gate)
        {
            // The list first; one that arrives meanwhile waits for this lock and comes after it.
            if (_store.Client.LastCatalog is { } catalog)
            {
                session.Add(catalog);
            }

            _session = session;
        }

        IsRecording = true;
        StatusText = $"Recording “{title}”…";
        return null;
    }

    /// <summary>Why a recording's summary was last not saved; null = it was.</summary>
    private sealed class SaveResult
    {
        private volatile string? _problem;

        public string? Problem
        {
            get => _problem;
            set => _problem = value;
        }
    }

    /// <summary>Stops and saves the summary. Returns it (null if nothing was recording).</summary>
    public RecordingSummary? Stop()
    {
        if (!IsRecording || _current is not { } current || _session is not { } session)
        {
            return null;
        }

        IsRecording = false;
        lock (_gate)
        {
            _session = null;
        }

        var result = session.Finish(StopPatience); // what is still waiting (mostly nothing), and the summary
        var lostEnd = result.Problem;
        var summary = Summary(current, _sensors, result, inProgress: false);
        _current = null;
        if (_saveResult.Problem is { } problem)
        {
            StatusText = lostEnd is null ? $"Couldn't save the summary: {problem}" : $"The end of the CSV is missing ({lostEnd}), and the summary couldn't be saved: {problem}";
        }
        else if (!StatusText.StartsWith("Recording stopped", StringComparison.Ordinal))
        {
            StatusText = lostEnd is null
                ? $"Saved “{summary.Name}” ({Format(summary.Duration)})."
                : $"Saved, but the end of the CSV is missing: {lostEnd}";
        }

        RecordingsChanged?.Invoke();
        return summary;
    }

    /// <summary>
    /// Writes a summary by way of a temporary file that is on the disk before it replaces the old one, so a crash in the
    /// middle leaves the last good one. Returns the problem, or null.
    /// </summary>
    private static string? SaveSummary(RecordingSummary summary)
    {
        try
        {
            var temp = summary.SummaryPath + ".tmp";
            using (var file = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(file, summary, JsonOptions);
                file.Flush(flushToDisk: true);
            }

            File.Move(temp, summary.SummaryPath, overwrite: true);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ex.Message;
        }
    }

    /// <summary>All saved recordings, newest first, without the one that is running.</summary>
    public List<RecordingSummary> List()
    {
        var result = new List<RecordingSummary>();
        if (!System.IO.Directory.Exists(Directory))
        {
            return result;
        }

        foreach (var path in System.IO.Directory.EnumerateFiles(Directory, "*.summary.json"))
        {
            try
            {
                if (JsonSerializer.Deserialize<RecordingSummary>(File.ReadAllText(path), JsonOptions) is { } summary
                    && !(summary.InProgress && string.Equals(path, _current?.SummaryPath, StringComparison.OrdinalIgnoreCase)))
                {
                    summary.SummaryPath = path;
                    summary.Sensors ??= [];
                    summary.CsvFile ??= ""; // "CsvFile": null would make CsvPath throw (Delete)
                    result.Add(summary);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                // Skip damaged summaries.
            }
        }

        return [.. result.OrderByDescending(r => r.Start)];
    }

    public void Delete(RecordingSummary summary)
    {
        ArgumentNullException.ThrowIfNull(summary);
        foreach (var (path, extension) in new[] { (summary.CsvPath, ".csv"), (summary.SummaryPath, ".json") })
        {
            // The CSV name comes from the summary JSON (CsvPath keeps it in this folder): only ever delete the
            // recording's own files, so an edited summary can't make Delete remove another recording's CSV or some other file.
            if (!path.EndsWith(extension, StringComparison.OrdinalIgnoreCase)
                || (extension == RecordingFiles.CsvExtension && !RecordingFiles.IsOwnCsv(summary.SummaryPath, path)))
            {
                continue;
            }

            try
            {
                File.Delete(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Leave it; the list shows what's left.
            }
        }

        RecordingsChanged?.Invoke();
    }

    public void Dispose()
    {
        Stop();
        _store.ValuesApplied -= OnApplied;
        _store.Client.CatalogReceived -= OnCatalog;
        _store.Client.ValuesReceived -= OnValues;
    }

    public static string Format(TimeSpan duration) =>
        duration.TotalHours >= 1 ? $"{(int)duration.TotalHours} h {duration.Minutes} min"
        : duration.TotalMinutes >= 1 ? $"{duration.Minutes} min {duration.Seconds} s"
        : $"{duration.Seconds} s";

    // On the pipe's thread, before the window's own copy drops readings that came too fast for it.
    private void OnCatalog(SensorCatalog catalog)
    {
        lock (_gate)
        {
            _session?.Add(catalog);
        }
    }

    private void OnValues(ValuesMessage values)
    {
        lock (_gate)
        {
            _session?.Add(values with { Values = values.ReadValues() }); // not what is only shown again
        }
    }

    /// <summary>UI thread: hands over what may have changed (limits, corrections, calculated sensors) and shows how it goes.</summary>
    private void OnApplied(long timestampUnixMs)
    {
        if (_session is not { } session || _current is not { } current)
        {
            return;
        }

        if (session.Problem is { } problem)
        {
            _gateForRules.Failed(Environment.TickCount64); // or a rule would start the next one within a second
            StatusText = $"Recording stopped: {problem}";
            Stop();
            return;
        }

        session.Rules = RulesNow();
        StatusText = $"Recording “{current.Name}” · {Format(DateTimeOffset.Now - current.Start)}";
    }

    /// <summary>The corrections, calculated sensors and limits of the recorded sensors, as they are now.</summary>
    private RecordingRules RulesNow()
    {
        var corrections = new Dictionary<string, SensorOverride>(StringComparer.Ordinal);
        var calculations = new Dictionary<string, CalculatedSensor>(StringComparer.Ordinal);
        var levels = new Dictionary<string, Func<float?, AlertLevel>>(StringComparer.Ordinal);
        var recorded = _sensors.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var calculation in _store.CalculatedSensors.Where(c => recorded.Contains(c.SensorId)))
        {
            calculations[calculation.SensorId] = calculation.Clone();
        }

        foreach (var id in recorded.Concat(calculations.Values.SelectMany(c => c.Inputs)))
        {
            if (_store.Customizations.Get(id) is { HasCorrection: true } correction)
            {
                corrections[id] = correction.Clone();
            }
        }

        foreach (var id in recorded)
        {
            // Looked up each time: a new catalog replaces the SensorItem objects.
            if (_store.SensorsById.TryGetValue(id, out var sensor))
            {
                var level = LevelRule(sensor, SkinManager.NewLook);
                levels[id] = value => (AlertLevel)(int)level(value);
            }
        }

        return new RecordingRules(corrections, calculations, levels);
    }

    private static RecordingSummary Summary(RecordingSummary of, RecordingSensorStats[] sensors, RecordingProgress progress, bool inProgress) => new()
    {
        Name = of.Name,
        Start = of.Start,
        End = DateTimeOffset.Now,
        Samples = progress.Samples,
        Automatic = of.Automatic,
        InProgress = inProgress,
        Incomplete = progress.Problem is not null,
        CsvFile = of.CsvFile,
        SummaryPath = of.SummaryPath,
        Sensors =
        [
            .. sensors.Zip(progress.Sensors, (s, r) => s with
            {
                Min = r.Min, Avg = r.Avg, Max = r.Max, WarningSeconds = r.WarningSeconds, CriticalSeconds = r.CriticalSeconds,
            }),
        ],
    };

    /// <summary>
    /// The level the dashboards show. The new look has no limits for a temperature without a rule, but gives a processor
    /// core the processor's (<see cref="ReadingStates.LimitsFrom"/>); the classic look colours both from 80 and 90 °C.
    /// </summary>
    internal static ValueLevel LevelOf(SensorItem sensor, bool newLook) => LevelRule(sensor, newLook)(sensor.Value);

    /// <summary><see cref="LevelOf"/> for any value, by the limits as they are now. For use on any thread.</summary>
    private static Func<float?, ValueLevel> LevelRule(SensorItem sensor, bool newLook)
    {
        if (!newLook || sensor.Rule is not null || sensor.Kind != SensorKind.Temperature)
        {
            return sensor.LevelRule();
        }

        if (ReadingStates.LimitsFrom(sensor) is not { Rule: { Enabled: true } shared, IsRuleArmed: true })
        {
            return _ => ValueLevel.Normal;
        }

        var rule = shared.Clone();
        return value => value is { } v && float.IsFinite(v)
            ? rule.Classify(v) switch
            {
                AlertLevel.Critical => ValueLevel.Critical,
                AlertLevel.Warning => ValueLevel.Warning,
                _ => ValueLevel.Normal,
            }
            : ValueLevel.Normal;
    }

    private static string Safe(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray());
        return cleaned.Length > 60 ? cleaned[..60] : cleaned;
    }
}
