using SpaceDeck.Core.Calculated;
using SpaceDeck.Core.Protocol;

namespace SpaceDeck.Core.History;

/// <summary>A sensor to load history of, and how to get its values from what the collector stored.</summary>
/// <param name="Correct">The user's correction of raw values; null = none.</param>
/// <param name="Calculation">For a calculated sensor, which the collector doesn't know: how to compute it.</param>
/// <param name="Inputs">The calculation's inputs, in its order.</param>
/// <param name="StoredId">The column a collector after 0.3.0 keeps the calculation's results in (<see cref="CalculatedColumn.StoredId"/>); null = none.</param>
public sealed record HistorySource(
    string SensorId,
    Func<float?[], float?[]>? Correct = null,
    CalculatedSensor? Calculation = null,
    IReadOnlyList<HistorySource>? Inputs = null,
    string? StoredId = null);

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

        // Last: an answer with too many ids is cut at the end, and without these the inputs still give a value.
        foreach (var id in sources.Where(s => s.Calculation is not null).Select(s => s.StoredId).OfType<string>())
        {
            _index.TryAdd(id, _index.Count);
            _index.TryAdd(CalculatedColumn.RecordedIdOf(id), _index.Count);
        }

        Ids = [.. _index.Keys];
    }

    /// <summary>The ids to ask for: calculated sensors by their inputs, each once.</summary>
    public string[] Ids { get; }

    public int Count => _sources.Count;

    public bool IsCalculated(int column) => _sources[column].Calculation is not null;

    /// <summary>
    /// The answer as rows with one column per sensor. A missing or short column is "no reading". A calculated value is
    /// the one the collector recorded. Where it recorded none, it is worked out from the inputs' values, with missing ones treated as
    /// live (<see cref="CalculatedSensor.Evaluate(IReadOnlyList{double?})"/>); its lowest and highest are then its value, as the inputs' own
    /// extremes needn't have come at the same moment. An hour recorded in part is worked out as a whole, with the recorded extremes.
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
    /// A calculated sensor has its own number where it was recorded, else that of the input with the fewest; where it needs only one
    /// input, with the most.
    /// </summary>
    public IReadOnlyList<int[]>? ReadMinutes(HistoryResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        if (response.RowMinutes is null)
        {
            return null;
        }

        return [.. Enumerable.Range(0, response.TimestampsUnixMs?.Length ?? 0).Select(r => _sources.Select(s => Of(s, r)).ToArray())];

        int Of(HistorySource source, int row) =>
            source.Calculation is not { } calculation ? At(source.SensorId, row)
            : IsRecorded(source, response, row) ? At(source.StoredId!, row)
            : InputMinutes(source, response, row) is not { Length: > 0 } inputs ? 0
            : calculation.NeedsAll ? inputs.Min() : inputs.Max();

        int At(string id, int row) => MinutesAt(response, id, row);
    }

    /// <summary>Which calculated values (by row, then sensor) are the ones the collector recorded; the others are worked out from their inputs.</summary>
    public IReadOnlyList<bool[]> ReadRecorded(HistoryResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        return [.. Enumerable.Range(0, response.TimestampsUnixMs?.Length ?? 0).Select(r => _sources.Select(s => IsRecorded(s, response, r)).ToArray())];
    }

    private bool IsRecorded(HistorySource source, HistoryResponse response, int row) => RecordedShare(source, response, row) == Recorded.All;

    private enum Recorded
    {
        None,

        /// <summary>The recording began (or paused) within this hour: the inputs have readings in more of its minutes.</summary>
        Part,
        All,
    }

    private Recorded RecordedShare(HistorySource source, HistoryResponse response, int row)
    {
        if (source is not { Calculation: not null, StoredId: { } id } || !HasValue(response, CalculatedColumn.RecordedIdOf(id), row))
        {
            return Recorded.None;
        }

        var minutes = MinutesAt(response, CalculatedColumn.RecordedIdOf(id), row);
        return minutes > 0 && InputMinutes(source, response, row).Any(m => m > minutes) ? Recorded.Part : Recorded.All;
    }

    /// <summary>In how many minutes each input that has a value had readings; not known counts as the whole hour, as everywhere.</summary>
    private int[] InputMinutes(HistorySource source, HistoryResponse response, int row) =>
    [
        .. (source.Inputs ?? []).Where(i => i.Calculation is null && HasValue(response, i.SensorId, row))
            .Select(i => MinutesAt(response, i.SensorId, row) is > 0 and < 60 and var minutes ? minutes : 60),
    ];

    /// <summary>0 = not known.</summary>
    private int MinutesAt(HistoryResponse response, string id, int row) =>
        _index[id] is var column && column < response.RowMinutes?.Length && row < response.RowMinutes[column]?.Length ? response.RowMinutes[column][row] : 0;

    private bool HasValue(HistoryResponse response, string id, int row) =>
        _index[id] is var column && column < response.Values?.Length && row < response.Values[column]?.Length
        && response.Values[column][row] is { } value && !float.IsNaN(value);

    private static float Or(float value, float other) => float.IsNaN(value) ? other : value;

    private (float[] Values, float[] Min, float[] Max) Column(HistorySource source, HistoryResponse response, int rows)
    {
        if (source.Calculation is not { } calculation)
        {
            var at = _index[source.SensorId];
            return (Get(response.Values, at), Get(response.Min, at), Get(response.Max, at));
        }

        var result = new float?[rows];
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

                if (calculation.Evaluate(values) is { } value && double.IsFinite(value))
                {
                    result[r] = (float)value;
                }
            }
        }

        var (lows, highs) = (WithRecorded(response.Min), WithRecorded(response.Max));
        for (var r = 0; r < rows; r++)
        {
            if (result[r] is { } whole && RecordedShare(source, response, r) == Recorded.Part)
            {
                // The average is the whole hour's; what the recorded part reached is real.
                float?[] reached = [whole, RecordedAt(response.Min, r), RecordedAt(response.Max, r)];
                (lows[r], highs[r]) = (reached.Min(), reached.Max());
            }
        }

        return (Corrected(source, WithRecorded(response.Values), rows), Corrected(source, lows, rows), Corrected(source, highs, rows));

        float[] Get(float?[][]? all, int column) => Corrected(source, all is not null && column < all.Length ? all[column] ?? [] : [], rows);

        float? RecordedAt(float?[][]? all, int row) =>
            _index[source.StoredId!] is var column && column < all?.Length && row < all[column]?.Length && all[column][row] is { } v
                ? (float)((v * calculation.Factor) + calculation.Offset)
                : null;

        float?[] WithRecorded(float?[][]? all)
        {
            var values = (float?[])result.Clone();
            for (var r = 0; r < rows; r++)
            {
                if (IsRecorded(source, response, r))
                {
                    // Also when there is none: the inputs were never there together, whatever their averages say.
                    values[r] = RecordedAt(all, r);
                }
            }

            return values;
        }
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
