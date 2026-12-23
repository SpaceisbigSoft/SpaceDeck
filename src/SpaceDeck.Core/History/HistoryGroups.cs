using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.History;

/// <summary>What <see cref="HistoryGroups"/> needs to know of a sensor.</summary>
/// <param name="IsSteady">It moves within a narrow range (coolant): alone on a chart, its scale fits the readings.</param>
public readonly record struct HistoryGroupMember(SensorKind Kind, string Unit, bool IsSteady = false);

/// <summary>One chart of the History page.</summary>
/// <param name="Kind">The unit of its scale.</param>
/// <param name="Places">Its sensors' places in the page's list.</param>
/// <param name="ZoomsScale">The scale fits the readings instead of starting at 0.</param>
public sealed record HistoryGroup(string Title, SensorKind Kind, IReadOnlyList<int> Places, bool ZoomsScale);

/// <summary>Sorts the chosen sensors into one chart per unit: temperatures, load, power, fans, clocks, voltages, others.</summary>
public static class HistoryGroups
{
    private const int Others = 6;

    public static IReadOnlyList<HistoryGroup> Of(IReadOnlyList<HistoryGroupMember> sensors)
    {
        ArgumentNullException.ThrowIfNull(sensors);
        return
        [
            .. sensors.Select((sensor, place) => (sensor, place))
                .GroupBy(s => (Order: OrderOf(s.sensor.Kind), Kind: OrderOf(s.sensor.Kind) < Others ? default : s.sensor.Kind, Unit: OrderOf(s.sensor.Kind) < Others ? "" : s.sensor.Unit))
                .OrderBy(g => g.Key.Order).ThenBy(g => g.Key.Kind).ThenBy(g => g.Key.Unit, StringComparer.Ordinal)
                .Select(g => new HistoryGroup(
                    TitleOf(g.Key.Order, [.. g.Select(s => s.sensor)]),
                    g.First().sensor.Kind,
                    [.. g.Select(s => s.place)],
                    g.Key.Order == 5 || g.All(s => s.sensor.IsSteady || s.sensor.Kind == SensorKind.TemperatureDifference))),
        ];
    }

    private static int OrderOf(SensorKind kind) => kind switch
    {
        SensorKind.Temperature => 0,
        SensorKind.Load or SensorKind.Control or SensorKind.Level or SensorKind.Humidity => 1, // all of them 0 to 100 %
        SensorKind.Power => 2,
        SensorKind.Fan => 3,
        SensorKind.Clock => 4,
        SensorKind.Voltage => 5,
        _ => Others,
    };

    private static string TitleOf(int order, IReadOnlyList<HistoryGroupMember> sensors)
    {
        switch (order)
        {
            case 0:
                return "Temperatures";
            case 1:
                var kinds = sensors.Select(s => s.Kind).Distinct().ToList();
                return kinds.Count > 1 ? "Load and other percentages" : SensorWords.For(kinds[0]);
            case 2:
                return "Power";
            case 3:
                return "Fans";
            case 4:
                return "Clocks";
            case 5:
                return "Voltages";
            default:
                var (kind, unit) = (sensors[0].Kind, sensors[0].Unit);
                return unit.Length == 0 ? SensorWords.For(kind) : $"{SensorWords.For(kind)} ({unit})"; // gigabytes and megabytes are both "Data"
        }
    }
}
