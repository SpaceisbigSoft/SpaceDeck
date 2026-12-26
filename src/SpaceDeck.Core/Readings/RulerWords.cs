using System.Globalization;
using SpaceDeck.Core.Formatting;

namespace SpaceDeck.Core.Readings;

/// <summary>What a screen reader says for a ruler: how full it is, and where its marks stand.</summary>
public static class RulerWords
{
    /// <summary>"69 % of the scale, limit at 85 %, peak at 81 %"; empty without a reading (the text beside it says why).</summary>
    /// <param name="position">The reading on the scale (0–1); NaN without one.</param>
    /// <param name="mark">The limit on the scale; NaN without one.</param>
    /// <param name="peak">The peak on the scale; NaN when it isn't shown.</param>
    public static string Of(double position, double mark = double.NaN, double peak = double.NaN) => Of(position, RulerMarks.Of([new(mark)]), peak);

    /// <summary>The same for up to two limits: "limits at 85 % and 95 %", "past the limit at 85 %, another at 95 %".</summary>
    public static string Of(double position, RulerMarks marks, double peak = double.NaN)
    {
        if (!double.IsFinite(position))
        {
            return "";
        }

        var passed = marks.All.Where(m => m.IsPassedBy(position)).Select(m => Percent(m.At)).ToList();
        var ahead = marks.All.Where(m => !m.IsPassedBy(position)).Select(m => Percent(m.At)).ToList();
        var words = $"{Percent(position)} of the scale" + (passed, ahead) switch
        {
            ([], []) => "",
            ([], [var only]) => $", limit at {only}",
            ([], _) => $", limits at {string.Join(" and ", ahead)}",
            (_, []) => $", past the limit at {string.Join(" and the one at ", passed)}",
            _ => $", past the limit at {passed[0]}, another at {ahead[0]}",
        };
        return double.IsFinite(peak) ? $"{words}, peak at {Percent(peak)}" : words;
    }

    /// <summary>"69 % of the way to its warning limit"; empty without a reading. Never 100 % before the limit: the number beside it says 99 too.</summary>
    /// <param name="share">The reading's share of its own limit; 1 = at or past it.</param>
    public static string OfShare(double share) =>
        !double.IsFinite(share) ? "" : share >= 1 ? "past its warning limit" : $"{Percent(Math.Min(share, 0.99))} of the way to its warning limit";

    /// <summary>"2.2 % above nominal", for a voltage's scale; empty without a reading.</summary>
    /// <param name="position">The reading on the scale (0–1); 0.5 is the nominal value.</param>
    /// <param name="nominal">That value in volts: −12 V has a longer scale.</param>
    public static string OfDeviation(double position, double nominal = 12)
    {
        if (!double.IsFinite(position))
        {
            return "";
        }

        var percent = Math.Round((position - 0.5) * 2 * VoltageRails.TolerancesOf(nominal).Critical * 100, 1);
        var amount = string.Create(CultureInfo.CurrentCulture, $"{Math.Abs(percent):0.0} %");
        return percent == 0 ? "at nominal"
            : position is <= 0 or >= 1 ? $"{amount} or more {(percent > 0 ? "above" : "below")} nominal" // the scale ends there
            : $"{amount} {(percent > 0 ? "above" : "below")} nominal";
    }

    private static string Percent(double share) => string.Create(CultureInfo.CurrentCulture, $"{share * 100:0} %");
}
