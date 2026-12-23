using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;
using SpaceDeck.App.Themes;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Model;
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

    /// <summary>Longer gaps (app suspended, collector restarted) don't count as time in a level.</summary>
    private const long MaxStepMs = 10_000;

    private readonly SensorStore _store;
    private StreamWriter? _writer;
    private string[] _ids = [];
    private Stats[] _stats = [];
    private RecordingSummary? _current;
    private long _lastTime;
    private DateTime _lastFlush;
    private readonly StringBuilder _line = new();

    [ObservableProperty]
    private bool _isRecording;

    [ObservableProperty]
    private string _statusText = "";

    public RecordingService(SensorStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
        store.ValuesApplied += OnValues;
    }

    /// <summary>The name a recording gets when the user gave none.</summary>
    public const string Unnamed = "Recording";

    public static string Directory => Path.Combine(AppSettings.Directory, "recordings");

    /// <summary>The recording that is running, or null.</summary>
    public (string Name, DateTimeOffset Since)? Running => IsRecording && _current is { } current ? (current.Name, current.Start) : null;

    /// <summary>The current recording was started by automation (and automation may stop it).</summary>
    public bool IsAutomatic => _current?.Automatic == true;

    /// <summary>The user stopped an automatic recording: automation shouldn't start another until its rule ends.</summary>
    public bool AutomaticStoppedByUser { get; set; }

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
        try
        {
            System.IO.Directory.CreateDirectory(Directory);
            var (csv, summaryPath) = RecordingFiles.Create(Directory, baseName);
            _writer = new StreamWriter(csv, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            _writer.WriteLine(string.Join(",", new[] { "Time" }.Concat(sensors.Select(s => HistoryExport.Escape(HistoryExport.ColumnName(s))))));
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
            _writer?.Dispose();
            _writer = null;
            return $"Couldn't start recording: {ex.Message}";
        }

        _ids = [.. sensors.Select(s => s.Id)];
        _stats = [.. sensors.Select(s => new Stats(s))];
        _lastTime = 0;
        _lastFlush = DateTime.UtcNow;
        _ = SaveSummary(_current); // a crash from here on still leaves the recording in the list
        IsRecording = true;
        StatusText = $"Recording “{title}”…";
        return null;
    }

    /// <summary>Stops and saves the summary. Returns it (null if nothing was recording).</summary>
    public RecordingSummary? Stop()
    {
        if (!IsRecording || _current is not { } summary)
        {
            return null;
        }

        IsRecording = false;
        string? lostEnd = null;
        try
        {
            _writer?.Dispose(); // flushes
        }
        catch (IOException ex)
        {
            lostEnd = ex.Message; // disk full or gone: keep what was written
        }

        _writer = null;
        summary.End = DateTimeOffset.Now;
        summary.InProgress = false;
        summary.Sensors = [.. _stats.Select(s => s.ToRecord())];
        _current = null;
        if (SaveSummary(summary) is { } problem)
        {
            StatusText = $"Couldn't save the summary: {problem}";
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
        _store.ValuesApplied -= OnValues;
    }

    public static string Format(TimeSpan duration) =>
        duration.TotalHours >= 1 ? $"{(int)duration.TotalHours} h {duration.Minutes} min"
        : duration.TotalMinutes >= 1 ? $"{duration.Minutes} min {duration.Seconds} s"
        : $"{duration.Seconds} s";

    private void OnValues(long timestampUnixMs)
    {
        if (!IsRecording || _writer is null || _current is null)
        {
            return;
        }

        var gap = _lastTime == 0 ? 0 : timestampUnixMs - _lastTime;
        var step = gap is < 0 or > MaxStepMs ? 0 : gap;
        _lastTime = timestampUnixMs;
        _line.Clear().Append(HistoryExport.Time(timestampUnixMs));
        for (var i = 0; i < _ids.Length; i++)
        {
            // Look up each time: a new catalog replaces the SensorItem objects.
            var sensor = _store.SensorsById.TryGetValue(_ids[i], out var s) ? s : null;
            var value = sensor?.Value;
            _line.Append(',').Append(HistoryExport.Cell(value));
            _stats[i].Add(value, sensor is null ? ValueLevel.Normal : LevelOf(sensor, SkinManager.NewLook), step);
        }

        var save = false;
        try
        {
            _writer.WriteLine(_line.ToString());
            if (DateTime.UtcNow - _lastFlush > SaveEvery)
            {
                // Past Windows' own cache too: a blue screen loses what is still in it.
                _writer.Flush();
                (_writer.BaseStream as FileStream)?.Flush(flushToDisk: true);
                _lastFlush = DateTime.UtcNow;
                save = true;
            }
        }
        catch (IOException ex)
        {
            StatusText = $"Recording stopped: {ex.Message}";
            Stop();
            return;
        }

        _current.Samples++;
        _current.End = DateTimeOffset.Now;
        if (save)
        {
            _current.Sensors = [.. _stats.Select(s => s.ToRecord())];
            _ = SaveSummary(_current); // failed: the next one may do better, and stopping says so
        }

        StatusText = $"Recording “{_current.Name}” · {Format(_current.Duration)}";
    }

    /// <summary>
    /// The level the dashboards show. The new look has no limits for a temperature without a rule, but gives a processor
    /// core the processor's (<see cref="ReadingStates.LimitsFrom"/>); the classic look colours both from 80 and 90 °C.
    /// </summary>
    internal static ValueLevel LevelOf(SensorItem sensor, bool newLook)
    {
        if (!newLook || sensor.Rule is not null || sensor.Kind != SensorKind.Temperature)
        {
            return sensor.Level;
        }

        return ReadingStates.LimitsFrom(sensor) is { Rule: { Enabled: true } rule, IsRuleArmed: true } && sensor.Value is { } value && float.IsFinite(value)
            ? rule.Classify(value) switch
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

    /// <summary>Running statistics for one sensor.</summary>
    private sealed class Stats(SensorItem sensor)
    {
        private readonly string _id = sensor.Id;
        private readonly string _name = sensor.Name;
        private readonly string _originalName = sensor.OriginalName;
        private readonly string _group = sensor.GroupName;
        private readonly SensorKind _kind = sensor.Kind;
        private readonly string _unit = sensor.Unit;
        private double _min = double.NaN;
        private double _max = double.NaN;
        private double _sum;
        private int _count;
        private long _warningMs;
        private long _criticalMs;

        public void Add(float? value, ValueLevel level, long stepMs)
        {
            if (value is { } v && !float.IsNaN(v))
            {
                _min = double.IsNaN(_min) ? v : Math.Min(_min, v);
                _max = double.IsNaN(_max) ? v : Math.Max(_max, v);
                _sum += v;
                _count++;
            }

            if (level == ValueLevel.Critical)
            {
                _criticalMs += stepMs;
            }
            else if (level == ValueLevel.Warning)
            {
                _warningMs += stepMs;
            }
        }

        public RecordingSensorStats ToRecord() => new(
            _id,
            _name,
            _group,
            _kind,
            _unit,
            _count == 0 ? null : _min,
            _count == 0 ? null : _sum / _count,
            _count == 0 ? null : _max,
            _warningMs / 1000.0,
            _criticalMs / 1000.0,
            _originalName);
    }
}
