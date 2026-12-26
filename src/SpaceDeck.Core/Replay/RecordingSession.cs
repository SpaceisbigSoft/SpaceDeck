using System.Threading.Channels;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Calculated;
using SpaceDeck.Core.Customization;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Protocol;

namespace SpaceDeck.Core.Replay;

/// <summary>
/// What turns the collector's raw values into the recorded ones: the user's corrections, the calculated sensors and the
/// limits, by sensor id. Never changed once handed over: the recording's thread reads it.
/// </summary>
public sealed record RecordingRules(
    IReadOnlyDictionary<string, SensorOverride> Corrections,
    IReadOnlyDictionary<string, CalculatedSensor> Calculations,
    IReadOnlyDictionary<string, Func<float?, AlertLevel>> Levels)
{
    public static RecordingRules None { get; } = new(
        new Dictionary<string, SensorOverride>(), new Dictionary<string, CalculatedSensor>(), new Dictionary<string, Func<float?, AlertLevel>>());
}

/// <summary>One sensor's statistics in a recording so far; null without a reading.</summary>
public sealed record RecordedRange(double? Min, double? Avg, double? Max, double WarningSeconds, double CriticalSeconds);

/// <summary>A recording so far.</summary>
/// <param name="Sensors">In the order of the recorded ids.</param>
/// <param name="Problem">Why writing ended before the recording did (disk full or gone); null = nothing is missing.</param>
public sealed record RecordingProgress(int Samples, IReadOnlyList<RecordedRange> Sensors, string? Problem);

/// <summary>
/// Writes a running recording on a thread of its own: every catalog and every set of readings goes in as the collector
/// sends it, and comes out in that order. So a busy window or a slow disk delays rows but never loses one.
/// </summary>
public sealed class RecordingSession
{
    /// <summary>Longer gaps (app suspended, collector restarted) don't count as time in a level.</summary>
    private const long MaxStepMs = 10_000;

    private readonly IReadOnlyList<string> _ids;
    private readonly TextWriter _writer;
    private readonly Func<long, IReadOnlyList<float?>, string> _line;
    private readonly Action _toDisk;
    private readonly Action<RecordingProgress, bool> _save;
    private readonly TimeSpan _saveEvery;
    private readonly Stats[] _stats;
    private readonly float?[] _values;
    private readonly Channel<object> _queue = Channel.CreateUnbounded<object>(new UnboundedChannelOptions { SingleReader = true });
    private readonly Task _worker;
    private readonly Dictionary<string, int> _index = new(StringComparer.Ordinal);
    private readonly List<double?> _inputs = [];
    private readonly List<bool> _repeated = [];
    private int _catalogVersion = -1;
    private int _samples;
    private long _lastTime;
    private long _lastSave = Environment.TickCount64;
    private volatile string? _problem;
    private volatile RecordingRules _rules;
    private volatile RecordingProgress? _saved;

    /// <param name="ids">The recorded sensors, in the order of the columns.</param>
    /// <param name="writer">Where the rows go; closed by <see cref="Finish"/>.</param>
    /// <param name="line">One row from a time (Unix ms) and the values in the order of <paramref name="ids"/>.</param>
    /// <param name="toDisk">Brings what was written past the system's own cache; called every <paramref name="saveEvery"/>.</param>
    /// <param name="save">Saves the statistics so far: at once, every <paramref name="saveEvery"/>, and with true at the end. On the
    /// recording's thread; must not throw.</param>
    public RecordingSession(
        IReadOnlyList<string> ids,
        RecordingRules rules,
        TextWriter writer,
        Func<long, IReadOnlyList<float?>, string> line,
        Action toDisk,
        Action<RecordingProgress, bool> save,
        TimeSpan saveEvery)
    {
        ArgumentNullException.ThrowIfNull(ids);
        _ids = ids;
        _rules = rules;
        _writer = writer;
        _line = line;
        _toDisk = toDisk;
        _save = save;
        _saveEvery = saveEvery;
        _stats = [.. ids.Select(_ => new Stats())];
        _values = new float?[ids.Count];
        _worker = Task.Run(RunAsync);
    }

    /// <summary>The corrections, calculations and limits from now on. Set from any thread.</summary>
    public RecordingRules Rules
    {
        get => _rules;
        set => _rules = value;
    }

    /// <summary>Why nothing more is written (disk full or gone); null while all is well.</summary>
    public string? Problem => _problem;

    /// <summary>The sensor list the readings after it belong to.</summary>
    public void Add(SensorCatalog catalog) => _queue.Writer.TryWrite(catalog);

    public void Add(ValuesMessage values) => _queue.Writer.TryWrite(values);

    /// <summary>
    /// Writes what is still waiting, closes the file, saves the statistics a last time and returns them. A disk that takes longer
    /// than <paramref name="patience"/> isn't waited for: then they are those last saved, and the rest goes on without the caller.
    /// </summary>
    public RecordingProgress Finish(TimeSpan patience)
    {
        _queue.Writer.TryComplete();
        return _worker.Wait(patience) ? Progress()
            : (_saved ?? new RecordingProgress(0, [.. _ids.Select(_ => new RecordedRange(null, null, null, 0, 0))], null)) with { Problem = "the disk doesn't answer" };
    }

    private async Task RunAsync()
    {
        Save(isFinal: false); // a crash from here on still leaves the recording in the list
        await foreach (var item in _queue.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            if (_problem is null)
            {
                Try(() => Take(item));
            }
        }

        Try(_writer.Dispose);
        Save(isFinal: true);
    }

    private void Save(bool isFinal)
    {
        var progress = Progress();
        _save(progress, isFinal);
        _saved = progress;
    }

    private void Try(Action write)
    {
        try
        {
            write();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ObjectDisposedException)
        {
            _problem ??= ex.Message; // disk full or gone: keep what was written
        }
    }

    private void Take(object item)
    {
        if (item is SensorCatalog catalog)
        {
            _catalogVersion = catalog.Version;
            _index.Clear();
            for (var i = 0; i < catalog.Sensors.Count; i++)
            {
                _index.TryAdd(catalog.Sensors[i].Id, i);
            }
        }
        else if (item is ValuesMessage values && values.CatalogVersion == _catalogVersion && _index.Count > 0)
        {
            Write(values);
        }
    }

    private void Write(ValuesMessage message)
    {
        var rules = _rules;
        var read = message.ReadValues(); // not what is only shown again
        for (var i = 0; i < _ids.Count; i++)
        {
            _values[i] = ValueOf(_ids[i], message, read, rules);
        }

        _writer.WriteLine(_line(message.TimestampUnixMs, _values));

        // Counted once it is out of the writer's buffer: a row that didn't make it isn't in the summary either.
        _writer.Flush();
        var gap = _lastTime == 0 ? 0 : message.TimestampUnixMs - _lastTime;
        var step = gap is < 0 or > MaxStepMs ? 0 : gap;
        _lastTime = message.TimestampUnixMs;
        _samples++;
        for (var i = 0; i < _ids.Count; i++)
        {
            _stats[i].Add(_values[i], rules.Levels.TryGetValue(_ids[i], out var level) ? level(_values[i]) : AlertLevel.Normal, step);
        }

        if (Environment.TickCount64 - _lastSave >= _saveEvery.TotalMilliseconds)
        {
            _toDisk();
            _lastSave = Environment.TickCount64;
            Save(isFinal: false);
        }
    }

    /// <summary>As the app shows it (SensorItem.Update, SensorStore.UpdateCalculated).</summary>
    private float? ValueOf(string id, ValuesMessage message, float?[] read, RecordingRules rules)
    {
        float? value;
        if (rules.Calculations.TryGetValue(id, out var calculation))
        {
            _inputs.Clear();
            _repeated.Clear();
            foreach (var input in calculation.Inputs)
            {
                var isKnown = _index.TryGetValue(input, out var at);
                _inputs.Add(isKnown ? Corrected(input, message.Shown(at), rules) : null);
                _repeated.Add(isKnown && message.IsRepeated(at));
            }

            value = calculation.Evaluate(_inputs, _repeated) is { IsRepeated: false, Value: { } v } && double.IsFinite(v) ? (float)v : null;
        }
        else
        {
            value = Raw(id, read);
        }

        return Corrected(id, value, rules);
    }

    private float? Raw(string id, float?[] raw) => _index.TryGetValue(id, out var at) && at < raw.Length ? raw[at] : null;

    private static float? Corrected(string id, float? value, RecordingRules rules) =>
        value is { } v && !float.IsNaN(v) && rules.Corrections.TryGetValue(id, out var correction) ? (float)correction.Apply(v) : value;

    private RecordingProgress Progress() => new(_samples, [.. _stats.Select(s => s.ToRange())], _problem);

    /// <summary>Running statistics for one sensor.</summary>
    private sealed class Stats
    {
        private double _min = double.NaN;
        private double _max = double.NaN;
        private double _sum;
        private int _count;
        private long _warningMs;
        private long _criticalMs;

        public void Add(float? value, AlertLevel level, long stepMs)
        {
            if (value is { } v && !float.IsNaN(v))
            {
                _min = double.IsNaN(_min) ? v : Math.Min(_min, v);
                _max = double.IsNaN(_max) ? v : Math.Max(_max, v);
                _sum += v;
                _count++;
            }

            if (level == AlertLevel.Critical)
            {
                _criticalMs += stepMs;
            }
            else if (level == AlertLevel.Warning)
            {
                _warningMs += stepMs;
            }
        }

        public RecordedRange ToRange() => new(
            _count == 0 ? null : _min,
            _count == 0 ? null : _sum / _count,
            _count == 0 ? null : _max,
            _warningMs / 1000.0,
            _criticalMs / 1000.0);
    }
}
