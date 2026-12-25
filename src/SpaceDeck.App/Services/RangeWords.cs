using System.Globalization;
using SpaceDeck.Core.Dashboards;

namespace SpaceDeck.App.Services;

/// <summary>Says what a voltage's bar runs from and to (<see cref="SeenRange"/>).</summary>
internal static class RangeWords
{
    /// <summary>
    /// "the bar runs from 0.712 to 1.316 V, the lowest and highest seen"; for a rail that hardly changes "the bar runs from
    /// 1.189 to 1.252 V, the highest seen; lowest seen: 1.248 V".
    /// </summary>
    public static string Of(SeenRange range) => range.IsWidened
        ? $"the bar runs from {Volts(range.Start)} to {Volts(range.End)} V, the highest seen; lowest seen: {Volts(range.Lowest)} V"
        : $"the bar runs from {Volts(range.Start)} to {Volts(range.End)} V, the lowest and highest seen";

    public static string Sentence(SeenRange range) => $"T{Of(range)[1..]}.";

    private static string Volts(double value) => value.ToString("F3", CultureInfo.CurrentCulture);
}
