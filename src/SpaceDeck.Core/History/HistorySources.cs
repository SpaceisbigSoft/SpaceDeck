using SpaceDeck.Core.Calculated;
using SpaceDeck.Core.Protocol;

namespace SpaceDeck.Core.History;

/// <summary>A sensor to load history of, and how to get its values from what the collector stored.</summary>
/// <param name="Correct">The user's correction of raw values; null = none.</param>
/// <param name="Calculation">For a calculated sensor, which the collector doesn't know: how to compute it.</param>
/// <param name="Inputs">The calculation's inputs, in its order.</param>
public sealed record HistorySource(
    string SensorId,
    Func<float?[], float?[]>? Correct = null,
    CalculatedSensor? Calculation = null,
    IReadOnlyList<HistorySource>? Inputs = null);

/// <summary>The sensors of one load: which ids the collector is asked for, and their values out of its answers.</summary>
public sealed class HistorySources
{
    private readonly IReadOnlyList<HistorySource> _sources;
    private readonly Dictionary<string, int> _index = new(StringComparer.Ordinal);

    public HistorySources(IReadOnlyList<HistorySource> sources)
    {
        ArgumentNullException.ThrowIfNull(sources);
        _sources = sources;
        foreach (var id in sources.SelectMany(s => s.Calculation is null ? [s.SensorId] : (s.Inputs ?? []).Where(i => i.Calculation is null).Select(i => i.SensorId)))
        {
            _index.TryAdd(id, _index.Count);
        }

        Ids = [.. _index.Keys];
    }

    /// <summary>The ids to ask for: calculated sensors by their inputs, each once.</summary>
    public string[] Ids { get; }

    public int Count => _sources.Count;

    public bool IsCalculated(int column) => _sources[column].Calculation is not null;

    /// <summary>
    /// The answer as rows with one column per sensor. A missing or short column is "no reading". A calculated value needs
    /// every input: a sum of the ones that are there would look like a real, lower reading. Its lowest and highest are its
    /// value: the inputs' own extremes needn't have come at the same moment.
    /// </summary>
    public HistoryTable Read(HistoryResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        var rows = response.TimestampsUnixMs?.Length ?? 0;
        var columns = _sources.Select(s => Column(s, response, rows)).ToArray();
        var table = new HistoryTable(columns.Length, withRange: true);
        for (var r = 0; r < rows; r++)
        {
            var (values, lows, highs) = (new float[columns.Length], new float[columns.Length], new float[columns.Length]);
            for (var c = 0; c < columns.Length; c++)
            {
                var value = values[c] = columns[c].Values[r];
                var (a, b) = (Or(columns[c].Min[r], value), Or(columns[c].Max[r], value));

                // A correction with a negative scale swaps them.
                (lows[c], highs[c]) = (Math.Min(a, b), Math.Max(a, b));
            }

            table.Add(response.TimestampsUnixMs![r], values, lows, highs);
        }

        return table;
    }

    /// <summary>
    /// In how many minutes of its hour each row's sensors had readings (0 = not known), or null when the answer doesn't say.
    /// A calculated sensor has as many as the input with the fewest.
    /// </summary>
    public IReadOnlyList<int[]>? ReadMinutes(HistoryResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        if (response.RowMinutes is not { } minutes)
        {
            return null;
        }

        return [.. Enumerable.Range(0, response.TimestampsUnixMs?.Length ?? 0).Select(r => _sources.Select(s => Of(s, r)).ToArray())];

        int Of(HistorySource source, int row) =>
            source.Calculation is not null ? (source.Inputs ?? []).Where(i => i.Calculation is null).Select(i => Of(i, row)).DefaultIfEmpty(0).Min()
            : _index[source.SensorId] is var column && column < minutes.Length && row < minutes[column]?.Length ? minutes[column][row] : 0;
    }

    private static float Or(float value, float other) => float.IsNaN(value) ? other : value;

    private (float[] Values, float[] Min, float[] Max) Column(HistorySource source, HistoryResponse response, int rows)
    {
        if (source.Calculation is not { } calculation)
        {
            var at = _index[source.SensorId];
            return (Get(response.Values, at), Get(response.Min, at), Get(response.Max, at));
        }

        var result = new float[rows];
        Array.Fill(result, float.NaN);
        var inputs = source.Inputs ?? [];
        if (inputs.Count > 0 && inputs.Count == calculation.Inputs.Count && inputs.All(i => i.Calculation is null))
        {
            var parts = inputs.Select(i => Column(i, response, rows).Values).ToArray();
            var values = new double?[parts.Length];
            for (var r = 0; r < rows; r++)
            {
                for (var i = 0; i < parts.Length; i++)
                {
                    values[i] = float.IsNaN(parts[i][r]) ? null : parts[i][r];
                }

                if (Array.TrueForAll(values, v => v is not null) && calculation.Evaluate(values) is { } value && double.IsFinite(value))
                {
                    result[r] = (float)value;
                }
            }
        }

        result = Corrected(source, [.. result.Select(v => float.IsNaN(v) ? (float?)null : v)], rows);
        return (result, result, result);

        float[] Get(float?[][]? all, int column) => Corrected(source, all is not null && column < all.Length ? all[column] ?? [] : [], rows);
    }

    private static float[] Corrected(HistorySource source, float?[] raw, int rows)
    {
        var values = source.Correct?.Invoke(raw) ?? raw;
        var result = new float[rows];
        for (var r = 0; r < rows; r++)
        {
            result[r] = r < values.Length && values[r] is { } v && float.IsFinite(v) ? v : float.NaN;
        }

        return result;
    }
}
