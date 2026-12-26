using System.Text.Json;
using System.Text.Json.Serialization;
using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Calculated;

/// <summary>How a calculated sensor combines its inputs. Wire format (<see cref="CalculatedColumn"/>): append only.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CalcOperation>))]
public enum CalcOperation
{
    Sum,
    Average,
    Min,
    Max,

    /// <summary>First input minus all the others (e.g. GPU hot spot − GPU core).</summary>
    Difference,
}

/// <param name="Value">What to show.</param>
/// <param name="ReadNow">With a repeated maximum or minimum: that of the inputs that were read now.</param>
/// <param name="IsRepeated">An input is only shown again: the result can raise an alert, but not end one.</param>
public readonly record struct MarkedResult(double? Value, double? ReadNow, bool IsRepeated)
{
    /// <summary>A number to keep: no input is held, or the highest (lowest) of those read now is the highest of all.</summary>
    public bool IsRead => Value is not null && (!IsRepeated || ReadNow == Value);
}

/// <summary>
/// A sensor the app computes from others: <c>op(inputs) × Factor + Offset</c>, e.g. CPU + GPU power, hot spot − core,
/// average case-fan speed. Lives in settings; shows up everywhere a sensor can (id <c>calc:&lt;Id&gt;</c>).
/// </summary>
public sealed class CalculatedSensor
{
    public const string IdPrefix = "calc:";

    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];

    public string Name { get; set; } = "Calculated";

    public CalcOperation Operation { get; set; }

    /// <summary>Input sensor ids, in order (order matters for <see cref="CalcOperation.Difference"/>).</summary>
    public List<string> Inputs { get; set; } = [];

    public double Factor { get; set; } = 1;

    public double Offset { get; set; }

    /// <summary>Kind and unit of the result (taken from the first input when created).</summary>
    public SensorKind Kind { get; set; } = SensorKind.Other;

    public string Unit { get; set; } = "";

    /// <summary>The id dashboards, alerts and history use.</summary>
    [JsonIgnore]
    public string SensorId => IdPrefix + Id;

    public static bool IsCalculated(string sensorId) =>
        sensorId?.StartsWith(IdPrefix, StringComparison.Ordinal) == true;

    public CalculatedSensor Clone() => new()
    {
        Id = Id,
        Name = Name,
        Operation = Operation,
        Inputs = [.. Inputs],
        Factor = Factor,
        Offset = Offset,
        Kind = Kind,
        Unit = Unit,
        OtherKeys = OtherKeys,
    };

    /// <summary>
    /// The result for these input values (null/NaN = no reading). Average/min/max use the inputs that have a
    /// reading; a sum and a difference need all of them, or a part would look like a real, lower total. Null when nothing can
    /// be computed.
    /// </summary>
    public static double? Evaluate(CalcOperation operation, IReadOnlyList<double?> values, double factor = 1, double offset = 0)
    {
        ArgumentNullException.ThrowIfNull(values);
        var present = values.Where(v => v is { } x && !double.IsNaN(x)).Select(v => v!.Value).ToList();
        double? result = operation switch
        {
            _ when values.Count == 0 => null,
            CalcOperation.Difference or CalcOperation.Sum when present.Count != values.Count => null,
            CalcOperation.Difference => present[0] - present.Skip(1).Sum(),
            _ when present.Count == 0 => null,
            CalcOperation.Sum => present.Sum(),
            CalcOperation.Average => present.Average(),
            CalcOperation.Min => present.Min(),
            CalcOperation.Max => present.Max(),
            _ => null,
        };

        return result is { } r ? (r * factor) + offset : null;
    }

    /// <summary>Without any one input there is no result; the other operations go on with the inputs they have.</summary>
    public bool NeedsAll => Operation is CalcOperation.Sum or CalcOperation.Difference;

    public double? Evaluate(IReadOnlyList<double?> values) => Evaluate(Operation, values, Factor, Offset);

    /// <summary>
    /// The result while some inputs are only shown again because their hardware read is late: then it is repeated too. Even when
    /// an input read now is the highest, a held one may have risen above it meanwhile.
    /// </summary>
    /// <param name="repeated">Which of <paramref name="values"/> aren't new.</param>
    public MarkedResult Evaluate(IReadOnlyList<double?> values, IReadOnlyList<bool> repeated)
    {
        ArgumentNullException.ThrowIfNull(repeated);
        var value = Evaluate(values);
        if (!repeated.Contains(true) || value is null)
        {
            return new MarkedResult(value, null, false);
        }

        double? read = Operation is CalcOperation.Min or CalcOperation.Max ? Evaluate([.. values.Select((v, i) => repeated[i] ? null : v)]) : null;
        return new MarkedResult(value, read, true);
    }

    /// <summary>There can be no result while these inputs have no reading.</summary>
    public bool IsWithout(Func<string, bool> isMissing) => NeedsAll ? Inputs.Exists(i => isMissing(i)) : Inputs.Count > 0 && Inputs.TrueForAll(i => isMissing(i));

    /// <summary>Keys a newer version wrote that this one doesn't know: kept, and written back.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? OtherKeys { get; set; }
}
