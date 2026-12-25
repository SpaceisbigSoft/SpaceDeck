using System.Text.Json;
using SpaceDeck.Core.Calculated;
using SpaceDeck.Core.Storage;

namespace SpaceDeck.Collector.Storage;

/// <summary>
/// The calculated sensors kept with the history: two more columns each (<see cref="CalculatedColumn.StoredId"/>,
/// <see cref="CalculatedColumn.RecordedIdOf"/>), after the catalog's sensors. What the app asked for last is in
/// <c>calculated.json</c> in the history folder, so it goes on before the app starts. Poll thread, except <see cref="Request"/>.
/// </summary>
internal sealed class CalculatedColumns
{
    private readonly string _path;
    private readonly Dictionary<string, int> _index = new(StringComparer.Ordinal);
    private CalculatedColumn[] _columns;
    private CalculatedColumn[]? _requested;

    public CalculatedColumns(string directory)
    {
        _path = Path.Combine(directory, "calculated.json");
        _columns = Load(_path);
    }

    /// <summary>Taken over at the next reading. Any thread.</summary>
    public void Request(CalculatedColumn[]? columns) => Interlocked.Exchange(ref _requested, Usable(columns));

    /// <summary>True when a request changed the columns since the last call.</summary>
    public bool TakeChange()
    {
        if (Interlocked.Exchange(ref _requested, null) is not { } requested || Ids(requested).SequenceEqual(Ids(_columns)))
        {
            return false;
        }

        _columns = requested;
        try
        {
            SafeJsonFile.WriteAtomic(_path, JsonSerializer.Serialize(requested));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // They are recorded all the same; the app asks again when it next connects.
        }

        return true;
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
    public float?[] With(float?[] values)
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
