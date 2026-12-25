using System.IO;
using SpaceDeck.Core.Calculated;
using SpaceDeck.Core.History;
using SpaceDeck.Core.Protocol;

namespace SpaceDeck.App.Services;

/// <summary>What <see cref="HistoryLoader.LoadAsync"/> found.</summary>
/// <param name="Data">A line per sensor asked for, in that order; without points when there is nothing.</param>
/// <param name="Limit">What of the range this collector can't give, for the user; null when nothing.</param>
/// <param name="Problem">Why nothing could be loaded, for the user; null when it worked.</param>
public sealed record HistoryLoad(HistoryRangeData Data, string? Limit, string? Problem);

/// <summary>
/// The History page's readings for any range of up to a year, from the collector, corrected as the app shows them. The latest
/// request wins. Calculated sensors are as the collector recorded them, and before that computed from their inputs.
/// </summary>
public sealed class HistoryLoader
{
    private readonly SensorStore _store;
    private readonly HistoryRangeLoader _loader;

    public HistoryLoader(SensorStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
        _loader = new HistoryRangeLoader(store.Client.RequestHistoryAsync);
    }

    /// <summary>Null when a newer request, <see cref="Cancel"/> or the token ended this one. Call from the UI thread.</summary>
    /// <param name="maxPoints">About how many points a line gets.</param>
    public async Task<HistoryLoad?> LoadAsync(
        IReadOnlyList<SensorItem> sensors, long fromUnixMs, long toUnixMs, int maxPoints = 600, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sensors);
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        fromUnixMs = Math.Max(fromUnixMs, toUnixMs - HistoryReach.YearMs);
        var sources = SourcesOf(_store, sensors);
        var status = _store.CollectorStatus;

        // Just connected, the status is still on its way: without it the last hour would look like all there is.
        if (_store.ConnectionState != ConnectionState.Connected || _store.CollectorProtocolVersion == 0
            || (status is null && _store.CollectorProtocolVersion >= ProtocolInfo.SettingsVersion))
        {
            _loader.Cancel();
            return new HistoryLoad(HistoryRangeLoader.Empty(sources, fromUnixMs, toUnixMs), null, "Not connected to the collector.");
        }

        var reach = HistoryReach.Of(_store.CollectorProtocolVersion, status?.DiskHistory == true, status?.HourlyHistory == true, status?.HistorySeconds ?? 3600);
        try
        {
            var data = await _loader.LoadAsync(sources, fromUnixMs, toUnixMs, maxPoints, reach, now, cancellationToken);
            return data is null ? null : new HistoryLoad(data, reach.Limit(fromUnixMs, now), null);
        }

        // ArgumentException: a malformed answer.
        catch (Exception ex) when (ex is InvalidOperationException or IOException or TimeoutException or ArgumentException or OperationCanceledException)
        {
            return new HistoryLoad(HistoryRangeLoader.Empty(sources, fromUnixMs, toUnixMs), null, "Couldn't load history from the collector.");
        }
    }

    /// <summary>Ends the request under way (the page was left).</summary>
    public void Cancel() => _loader.Cancel();

    /// <summary>
    /// How to get each sensor's values from stored ones. A calculated sensor's input that is missing right now (a device
    /// unplugged since) still has its history.
    /// </summary>
    internal static IReadOnlyList<HistorySource> SourcesOf(SensorStore store, IReadOnlyList<SensorItem> sensors)
    {
        var definitions = store.CalculatedSensors.ToDictionary(c => c.SensorId, StringComparer.Ordinal);
        return
        [
            .. sensors.Select(s => definitions.TryGetValue(s.Id, out var calculation)
                ? new HistorySource(s.Id, s.CorrectRaw, calculation.Clone(), [.. calculation.Inputs.Select(Input)], store.ColumnOf(calculation)?.StoredId())
                : new HistorySource(s.Id, s.CorrectRaw)),
        ];

        HistorySource Input(string id)
        {
            if (store.SensorsById.TryGetValue(id, out var item) && !CalculatedSensor.IsCalculated(id))
            {
                return new HistorySource(id, item.CorrectRaw);
            }

            var correction = store.Customizations.Get(id) is { HasCorrection: true } o ? o.Clone() : null;
            return new HistorySource(id, correction is null
                ? null
                : raw => [.. raw.Select(v => v is { } value ? (float)correction.Apply(value) : (float?)null)]);
        }
    }
}
