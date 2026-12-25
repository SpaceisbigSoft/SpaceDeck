using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using MessagePack;

namespace SpaceDeck.Core.Calculated;

/// <summary>
/// The part of a calculated sensor the collector works out at every reading and keeps with its history: the operation on the
/// corrected inputs. The sensor's own factor, offset and correction are applied when the history is read, so changing
/// those keeps it.
/// </summary>
/// <param name="Inputs">Sensor ids of the collector, in order.</param>
/// <param name="Scales">The user's correction of each input, parallel to <paramref name="Inputs"/>.</param>
/// <param name="Offsets">As <paramref name="Scales"/>.</param>
[MessagePackObject]
public sealed record CalculatedColumn(
    [property: Key(0)] CalcOperation Operation,
    [property: Key(1)] string[] Inputs,
    [property: Key(2)] double[] Scales,
    [property: Key(3)] double[] Offsets)
{
    /// <summary>Most the collector keeps at once.</summary>
    public const int MaxColumns = 32;

    private const int MaxInputs = 64;
    private const int MaxIdLength = 512;

    /// <summary>Checked by the collector: it comes from a client or a file.</summary>
    [IgnoreMember]
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsValid =>
        Enum.IsDefined(Operation)
        && Inputs is { Length: > 0 and <= MaxInputs } && Array.TrueForAll(Inputs, i => i is { Length: > 0 and <= MaxIdLength })
        && Scales?.Length == Inputs.Length && Array.TrueForAll(Scales, double.IsFinite)
        && Offsets?.Length == Inputs.Length && Array.TrueForAll(Offsets, double.IsFinite);

    /// <summary>
    /// The history column of the results. Made from everything they depend on: after a change the values go to another column, so
    /// old and new ones never mix.
    /// </summary>
    public string StoredId()
    {
        var text = new StringBuilder(Operation.ToString());
        for (var i = 0; i < Inputs.Length; i++)
        {
            text.Append(CultureInfo.InvariantCulture, $"\n{Inputs[i]}\t{Scales[i]:R}\t{Offsets[i]:R}");
        }

        return "spacedeck:calculated/" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())).AsSpan(0, 12));
    }

    /// <summary>
    /// The column that has a value whenever the collector worked the results out (1 = there was one, 0 = inputs were missing). It
    /// tells "no result" from "not recorded then".
    /// </summary>
    public static string RecordedIdOf(string storedId) => storedId + "/recorded";

    /// <summary>The result for the inputs' uncorrected readings, as the app works out the live value.</summary>
    public float? Evaluate(Func<string, float?> reading)
    {
        ArgumentNullException.ThrowIfNull(reading);
        var values = new double?[Inputs.Length];
        for (var i = 0; i < values.Length; i++)
        {
            values[i] = reading(Inputs[i]) is { } v && !float.IsNaN(v) ? (float)((v * Scales[i]) + Offsets[i]) : null;
        }

        return CalculatedSensor.Evaluate(Operation, values) is { } result && float.IsFinite((float)result) ? (float)result : null;
    }
}
