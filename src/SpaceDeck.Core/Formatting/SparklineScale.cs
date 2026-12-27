using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Formatting;

/// <summary>
/// How tightly a sparkline may zoom in on its data. The vertical range spans at least <see cref="Minimum"/> (in the
/// sensor's base unit) and at least <see cref="Fraction"/> of the largest reading, so sensor jitter (a pump between
/// 2,900 and 2,980 rpm, a temperature stepping by half a degree) draws as a small wiggle while real changes still
/// fill the box. <see cref="Floor"/>: the lowest value the sensor can have (0 for speeds, loads, power); a widened
/// range is moved up rather than reach below it.
/// </summary>
public readonly record struct SparklineSpan(double Minimum, double Fraction, double? Floor)
{
    /// <summary>Fits the data tightly (no minimum span).</summary>
    public static SparklineSpan Tight => default;
}

/// <summary>Display-only rules for sparklines: minimum span per sensor kind and light smoothing. Stored data is never changed.</summary>
public static class SparklineScale
{
    /// <summary>The minimum span for a kind of sensor (base units: °C, RPM, %, W, MHz, V).</summary>
    public static SparklineSpan For(SensorKind kind) => kind switch
    {
        SensorKind.Temperature or SensorKind.TemperatureDifference => new(10, 0, null),

        // Fans and pumps: tach readings wobble by a step or two.
        SensorKind.Fan => new(300, 0.1, 0),
        SensorKind.Load or SensorKind.Control or SensorKind.Level or SensorKind.Humidity => new(25, 0, 0),
        SensorKind.Power => new(10, 0.2, 0),
        SensorKind.Clock => new(200, 0.1, 0),

        // About ±3 % around the reading, the scale of an ATX rail's tolerance.
        SensorKind.Voltage => new(0.05, 0.06, null),
        _ => SparklineSpan.Tight,
    };

    /// <summary>
    /// The range to draw for data between <paramref name="min"/> and <paramref name="max"/>: the data's own range,
    /// widened around its middle to the span's minimum when it is narrower (then moved up so it doesn't reach below
    /// the floor). Padding and the flat-line case are the caller's.
    /// </summary>
    public static (double Low, double High) Fit(double min, double max, SparklineSpan span)
    {
        double low = min, high = max;
        var minimum = Math.Max(span.Minimum, Math.Max(Math.Abs(low), Math.Abs(high)) * span.Fraction);
        if (minimum > 0 && high - low < minimum)
        {
            var middle = (low + high) / 2;
            low = middle - (minimum / 2);
            high = middle + (minimum / 2);
            if (span.Floor is { } floor && low < floor && min >= floor)
            {
                high += floor - low;
                low = floor;
            }
        }

        return (low, high);
    }

    /// <summary>
    /// <see cref="Fit"/> for a graph that redraws every second: with round ends, and the same ones as long as the readings stay
    /// inside and still fill a fair part of it. So the line moves with the reading, not with the scale.
    /// </summary>
    /// <param name="held">The range drawn last; null for the first time.</param>
    public static (double Low, double High) Steady((double Low, double High)? held, double min, double max, SparklineSpan span)
    {
        var (low, high) = Fit(min, max, span);
        if (high - low < Math.Max(1e-6, Math.Abs(high) * 1e-6))
        {
            var flat = Math.Max(1, Math.Abs(high) * 0.05); // nothing to go by: a flat line in the middle
            (low, high) = (low - flat, high + flat);
        }

        var step = RoundStep((high - low) / 4);
        var margin = (high - low) * 0.1; // a flat 60 °C must not lie on the graph's lowest line, as if it were nothing
        (low, high) = (low - margin, high + margin);
        (low, high) = (Math.Floor((low / step) + 1e-6) * step, Math.Ceiling((high / step) - 1e-6) * step);
        if (min >= 0)
        {
            low = Math.Max(0, low);
        }

        return held is { } h && min >= h.Low && max <= h.High && h.High - h.Low <= (high - low) * 2.5 ? h : (low, high);
    }

    /// <summary>The next of 1, 2, 5, 10, 20… from <paramref name="least"/> up.</summary>
    private static double RoundStep(double least)
    {
        var power = Math.Pow(10, Math.Floor(Math.Log10(least)));
        var digit = least / power;
        return power * (digit <= 1 ? 1 : digit <= 2 ? 2 : digit <= 5 ? 5 : 10);
    }

    /// <summary>
    /// Lowest and highest of smoothed readings, oldest first, for the scale; NaN when there are none. The newest doesn't
    /// count while there are others: it isn't smoothed yet, so a spike of one reading would squash the line for a second. One
    /// that lasts counts with the next reading.
    /// </summary>
    public static (float Min, float Max) RangeOf(ReadOnlySpan<float> smoothed)
    {
        var (min, max) = (float.NaN, float.NaN);
        for (var i = 0; i < smoothed.Length; i++)
        {
            if (!float.IsNaN(smoothed[i]) && (i < smoothed.Length - 1 || float.IsNaN(min)))
            {
                min = float.IsNaN(min) ? smoothed[i] : Math.Min(min, smoothed[i]);
                max = float.IsNaN(max) ? smoothed[i] : Math.Max(max, smoothed[i]);
            }
        }

        return (min, max);
    }

    /// <summary>
    /// Median-of-three smoothing for display: removes one-sample spikes and tach jitter but keeps steps. NaN is a gap;
    /// a point next to a gap, and the first and newest points, stay as they are (so the line ends at the current
    /// reading). <paramref name="result"/> must be at least as long as <paramref name="values"/>.
    /// </summary>
    public static void Smooth(ReadOnlySpan<float> values, Span<float> result)
    {
        if (result.Length < values.Length)
        {
            throw new ArgumentException("The result is shorter than the values.", nameof(result));
        }

        for (var i = 0; i < values.Length; i++)
        {
            var value = values[i];
            if (i == 0 || i == values.Length - 1 || float.IsNaN(value) || float.IsNaN(values[i - 1]) || float.IsNaN(values[i + 1]))
            {
                result[i] = value;
                continue;
            }

            result[i] = Median(values[i - 1], value, values[i + 1]);
        }
    }

    private static float Median(float a, float b, float c) => Math.Max(Math.Min(a, b), Math.Min(Math.Max(a, b), c));
}
