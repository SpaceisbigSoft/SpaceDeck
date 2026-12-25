using System.Text.Json;
using System.Text.Json.Serialization;

namespace SpaceDeck.Core.Storage;

/// <summary>
/// Lets a file with a number too big for its type (1e999 reads as infinity) be saved again: JSON has no infinity, so
/// writing one would throw. Read and written as "not set" instead; where a number has to be, written as 0 (what reads it
/// decides what an endless one means: a size goes back to normal).
/// </summary>
public static class FiniteNumbers
{
    public static void AddTo(JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Converters.Add(new Doubles());
        options.Converters.Add(new OptionalDoubles());
        options.Converters.Add(new Floats());
    }

    private sealed class Doubles : JsonConverter<double>
    {
        public override double Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.GetDouble();

        public override void Write(Utf8JsonWriter writer, double value, JsonSerializerOptions options) =>
            writer.WriteNumberValue(double.IsFinite(value) ? value : 0);
    }

    private sealed class OptionalDoubles : JsonConverter<double?>
    {
        public override double? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            reader.TokenType != JsonTokenType.Null && reader.GetDouble() is var number && double.IsFinite(number) ? number : null;

        public override void Write(Utf8JsonWriter writer, double? value, JsonSerializerOptions options)
        {
            if (value is { } number && double.IsFinite(number))
            {
                writer.WriteNumberValue(number);
            }
            else
            {
                writer.WriteNullValue();
            }
        }
    }

    private sealed class Floats : JsonConverter<float>
    {
        public override float Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.GetSingle();

        public override void Write(Utf8JsonWriter writer, float value, JsonSerializerOptions options) =>
            writer.WriteNumberValue(float.IsFinite(value) ? value : 0);
    }
}
