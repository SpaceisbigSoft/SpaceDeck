using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Screens;

namespace SpaceDeck.App.Services;

/// <summary>
/// Fills a ready-made cooler display (<see cref="PumpDisplayModel"/>) from the live sensors: the ones the built-in cooler
/// dashboard shows, with the limits and scales of <see cref="ReadingStates"/>. UI thread.
/// </summary>
public static class PumpDisplaySource
{
    /// <summary>What the display says now; null while there is no sensor for it.</summary>
    /// <param name="coolerHardwareId">The screen's hardware id: its own coolant and pump come first.</param>
    public static PumpDisplayModel? Of(SensorStore store, string? coolerHardwareId)
    {
        ArgumentNullException.ThrowIfNull(store);
        var picks = DefaultDashboard.PickForCooler(store.Sensors, coolerHardwareId);
        PumpDisplayReading? Read(ScreenSensor? pick) => pick is not null && store.SensorsById.TryGetValue(pick.Id, out var sensor)
            ? new PumpDisplayReading(ReadingStates.FactsOf(sensor), sensor.Value, sensor.Max, sensor.State.HasValue ? "" : sensor.State.Text)
            : null;
        return PumpDisplayModel.Of(Read(picks.Cpu), Read(picks.Gpu), Read(picks.Coolant), Read(picks.Pump), Stopped(store), store.Display.TemperatureUnit);
    }

    /// <summary>"No readings since 9:14 PM" while every reading is stopped, in the same words in both looks; else null.</summary>
    public static string? Stopped(SensorStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        return !store.IsStale ? null
            : store.StaleSince?.LocalDateTime is { } since ? ReadingState.NoReadingsSince(since, DateTime.Now, t => Appearance.Time(t))
            : "No readings";
    }
}
