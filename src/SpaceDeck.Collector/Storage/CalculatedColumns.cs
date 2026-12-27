using System.Text.Json;
using SpaceDeck.Core.Calculated;
using SpaceDeck.Core.Protocol;
using SpaceDeck.Core.Storage;

namespace SpaceDeck.Collector.Storage;

/// <summary>
/// The calculated sensors kept with the history: two more columns each (<see cref="CalculatedColumn.StoredId"/>,
/// <see cref="CalculatedColumn.RecordedIdOf"/>), after the catalog's sensors. What the app asked for last is in
/// <c>calculated.json</c> in the history folder, so it goes on before the app starts. Poll thread, except <see cref="Request"/>.
/// </summary>
internal sealed class CalculatedColumns
{
    /// <summary>How soon a list that couldn't be saved is tried again.</summary>
    internal static readonly TimeSpan SaveAgainAfter = TimeSpan.FromMinutes(1);

    private readonly string _path;
    private readonly TimeProvider _time;
    private readonly Dictionary<string, int> _index = new(StringComparer.Ordinal);
    private CalculatedColumn[] _columns;
    private CalculatedColumn[]? _requested;
    private long? _unsavedSince; // when saving the columns failed last; null once the file has them

    public CalculatedColumns(string directory, TimeProvider? time = null)
    {
        _time = time ?? TimeProvider.System;
        _path = Path.Combine(directory, "calculated.json");
        _columns = Load(_path);
    }

    /// <summary>Taken over at the next reading. Any thread.</summary>
    public void Request(CalculatedColumn[]? columns) => Interlocked.Exchange(ref _requested, Usable(columns));

    /// <summary>True when a request changed the columns since the last call.</summary>
    public bool TakeChange()
    {
        var requested = Interlocked.Exchange(ref _requested, null);
        if (requested is null || Ids(requested).SequenceEqual(Ids(_columns)))
        {
            if (_unsavedSince is { } failed && (requested is not null || _time.GetElapsedTime(failed) >= SaveAgainAfter))
            {
                Save();
            }

            return false;
        }

        _columns = requested;
        Save();
        return true;
    }

    private void Save()
    {
        try
        {
            SafeJsonFile.WriteAtomic(_path, JsonSerializer.Serialize(_columns));
            _unsavedSince = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // They are recorded all the same, and saved later: the next start must not go on with the old ones.
            _unsavedSince = _time.GetTimestamp();
        }
    }

    /// <summary>The columns to store for a catalog with these sensors.</summary>
    public string[] SetSensors(string[] ids)
    {
        _index.Clear();
        for (var i = 0; i < ids.Length; i++)
        {
            _index.TryAdd(ids[i], i);
        }

        return [.. ids, .. Ids(_columns).SelectMany(id => new[] { id, CalculatedColumn.RecordedIdOf(id) })];
    }

    /// <summary>One reading with the results after it, in the order of <see cref="SetSensors"/>.</summary>
    /// <param name="message">What <paramref name="values"/> are from: a result that also rests on a number only shown again is no result.</param>
    public float?[] With(float?[] values, ValuesMessage? message = null)
    {
        if (_columns.Length == 0)
        {
            return values;
        }

        var row = new float?[values.Length + (2 * _columns.Length)];
        values.CopyTo(row, 0);
        for (var c = 0; c < _columns.Length; c++)
        {
            var result = _columns[c].Evaluate(id => _index.TryGetValue(id, out var i) && i < values.Length ? values[i] : null);
            if (message?.Held is not null && result != _columns[c].Evaluate(id => _index.TryGetValue(id, out var i) ? message.Shown(i) : null))
            {
                result = null; // the highest of those that were read may not be the highest
            }

            row[values.Length + (2 * c)] = result;
            row[values.Length + (2 * c) + 1] = result is null ? 0 : 1;
        }

        return row;
    }

    private static IEnumerable<string> Ids(CalculatedColumn[] columns) => columns.Select(c => c.StoredId());

    private static CalculatedColumn[] Usable(CalculatedColumn[]? columns) =>
        [.. (columns ?? []).Where(c => c is { IsValid: true }).DistinctBy(c => c.StoredId()).OrderBy(c => c.StoredId(), StringComparer.Ordinal).Take(CalculatedColumn.MaxColumns)];

    private static CalculatedColumn[] Load(string path)
    {
        try
        {
            return File.Exists(path) ? Usable(JsonSerializer.Deserialize<CalculatedColumn[]>(File.ReadAllText(path))) : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return []; // the app sends them again
        }
    }
}
