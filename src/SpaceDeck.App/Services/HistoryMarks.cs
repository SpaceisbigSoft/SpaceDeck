using System.Collections.Specialized;
using System.IO;
using SpaceDeck.App.ViewModels;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.History;

namespace SpaceDeck.App.Services;

/// <summary>What the History page marks on its charts (alerts past their limit, crashes, recordings, switches of the fan profile), and the ranges to jump to.</summary>
public sealed class HistoryMarks
{
    private readonly AlertService _alerts;
    private readonly SensorStore _store;
    private readonly RecordingsViewModel _recordings;

    private readonly string _switchesPath = Path.Combine(AppSettings.Directory, "fan-profile-switches.log");
    private string? _lastProfile;

    /// <param name="fans">Its switches are noted from now on; null = none are.</param>
    public HistoryMarks(AlertService alerts, SensorStore store, RecordingsViewModel recordings, FanProfileService? fans = null)
    {
        ArgumentNullException.ThrowIfNull(alerts);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(recordings);
        _alerts = alerts;
        _store = store;
        _recordings = recordings;
        alerts.AlertRecorded += ChangeSoon; // it is only on the list of active alerts after this
        if (fans is not null && !AppMode.IsReplay)
        {
            _lastProfile = fans.LastProfile;
            fans.ProfileSwitched += name =>
            {
                if (name != _lastProfile)
                {
                    _lastProfile = name;
                    LogFiles.Append(_switchesPath, ProfileSwitches.Line(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), name) + Environment.NewLine, 200_000);
                    ChangeSoon();
                }
            };
        }

        store.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(SensorStore.Stability) or nameof(SensorStore.TemperatureUnit))
            {
                Changed?.Invoke();
            }
        };
        recordings.Recorder.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(RecordingService.IsRecording))
            {
                Changed?.Invoke();
            }
        };
        recordings.Items.CollectionChanged += (_, e) =>
        {
            // The list is filled anew row by row: once, at its end.
            if (e.Action != NotifyCollectionChangedAction.Add)
            {
                ChangeSoon();
            }
        };
    }

    /// <summary>Tells once, when what is going on now is over.</summary>
    private void ChangeSoon()
    {
        if (!_isChanging)
        {
            _isChanging = true;
            _dispatcher.BeginInvoke(() =>
            {
                _isChanging = false;
                Changed?.Invoke();
            });
        }
    }

    private bool _isChanging;
    private readonly System.Windows.Threading.Dispatcher _dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher; // the UI thread's

    /// <summary>The marks or <see cref="Presets"/> are others now. UI thread.</summary>
    public event Action? Changed;

    /// <summary>Everything that touches the range, oldest first, not cut to it. Call from the UI thread.</summary>
    public async Task<IReadOnlyList<HistoryMark>> LoadAsync(long fromUnixMs, long toUnixMs, CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var unit = _store.TemperatureUnit;
        var active = _alerts.Active.Select(a => a.Sensor.Id).ToHashSet(StringComparer.Ordinal);

        // The old text log has names only. A name two sensors share stays without a sensor.
        var ids = _store.Sensors.GroupBy(s => (s.Name, s.GroupName)).Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.First().Id);
        var others = HistoryMarkList.Crashes(_store.Stability)
            .Concat(Recordings(now).Select(r => new HistoryMark(HistoryMarkKind.Recording, r.FromUnixMs, r.ToUnixMs, r.Name)))
            .ToList();
        var (past, switches) = await Task.Run(() => (_alerts.Past.Read(now), Switches(fromUnixMs, toUnixMs)), cancellationToken);
        var alerts = PastAlerts.Combine(past.Select(e => e.SensorId is null && ids.TryGetValue((e.Name, e.Group), out var id) ? e with { SensorId = id } : e), active, now);
        return HistoryMarkList.Within(alerts.Select(a => HistoryMarkList.Alert(a, unit)).Concat(others).Concat(switches), fromUnixMs, toUnixMs);
    }

    private IReadOnlyList<HistoryMark> Switches(long fromUnixMs, long toUnixMs)
    {
        try
        {
            return File.Exists(_switchesPath) ? ProfileSwitches.Marks(File.ReadLines(_switchesPath), fromUnixMs, toUnixMs) : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return []; // marks are optional
        }
    }

    /// <summary>"Last night", then each recording, newest first. Call from the UI thread.</summary>
    public IReadOnlyList<HistoryPreset> Presets() =>
        [HistoryPresets.LastNight(DateTimeOffset.Now, TimeZoneInfo.Local, t => Appearance.Time(t)), .. Recordings(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())];

    private IEnumerable<HistoryPreset> Recordings(long nowUnixMs)
    {
        if (_recordings.Recorder.Running is { } running)
        {
            var row = new RecordingRow(new RecordingSummary { Name = running.Name, Start = running.Since, End = DateTimeOffset.Now }, running.Name, "", "", "", HasAlerts: false);
            yield return Preset(row, nowUnixMs);
        }

        foreach (var row in _recordings.Items)
        {
            yield return Preset(row, row.Summary.End.ToUnixTimeMilliseconds());
        }

        static HistoryPreset Preset(RecordingRow row, long to)
        {
            var from = row.Summary.Start.ToUnixTimeMilliseconds();
            return new HistoryPreset(row.ShownTitle, row.Period, from, Math.Max(from, to), HistoryMarkKind.Recording); // the clock was set back meanwhile
        }
    }
}
