using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SpaceDeck.App.Controls;
using SpaceDeck.App.Services;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Status;

namespace SpaceDeck.App.ViewModels;

/// <summary>One thing that is wrong, as the "Warnings" tile shows it.</summary>
public sealed partial class ActiveWarning(string key) : ObservableObject
{
    internal string Key { get; } = key;

    [ObservableProperty]
    private string _text = "";

    /// <summary>Since when, and what silencing does.</summary>
    [ObservableProperty]
    private string _detail = "";

    /// <summary>Beside its buttons in a narrow tile: just since when.</summary>
    [ObservableProperty]
    private string _shortDetail = "";

    [ObservableProperty]
    private string _hardware = "";

    [ObservableProperty]
    private StatusSeverity _mark;

    /// <summary>In place of a button: "Silenced until it clears".</summary>
    [ObservableProperty]
    private string _stateText = "";

    private IReadOnlyList<StatusAction> _actions = [];

    /// <summary>Its buttons. The list is only replaced when it changes, or a button would lose the keyboard every second.</summary>
    public IReadOnlyList<StatusAction> Actions
    {
        get => _actions;
        internal set
        {
            if (!_actions.SequenceEqual(value))
            {
                _actions = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(MainAction));
            }
        }
    }

    /// <summary>The first of them, where there is room for only one; null without any.</summary>
    public StatusAction? MainAction => _actions.Count > 0 ? _actions[0] : null;
}

/// <summary>
/// The "Warnings" tile: the rows of "Active now" (<see cref="StatusLineService.Alerts"/>), so it can't say anything else than
/// the status line and the Alerts page do.
/// </summary>
public sealed partial class ActiveWarningsTile : ObservableObject, IDisposable
{
    /// <summary>The status needs the dashboards, so tiles can be there before it: they find it here once it is.</summary>
    private static (StatusLineService Status, Action<StatusAction> Run, Action<SensorItem> EditLimit, Func<string?>? LimitsWithoutSensor)? _source;

    private static event Action? Attached;

    private readonly SensorStore _store;
    private readonly ObservableCollection<ActiveWarning> _shown = [];
    private StatusLineService? _status;
    private int _fits = 3;

    [ObservableProperty]
    private ActiveWarning? _first;

    /// <summary>Which warnings there are and about how long, also those left out, in any order (<see cref="Controls.FitPanel.ItemsKey"/>).</summary>
    [ObservableProperty]
    private string _listed = "";

    [ObservableProperty]
    private int _count;

    [ObservableProperty]
    private bool _hasWarnings;

    [ObservableProperty]
    private string _calmText = "";

    [ObservableProperty]
    private StatusSeverity _calmMark = StatusSeverity.Waiting;

    [ObservableProperty]
    private StatusSeverity _mark;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMore))]
    private string _moreText = "";

    public ActiveWarningsTile(SensorStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
        Shown = new(_shown);
        Room = new FitRoom(takesMost: false, fits => Fits = fits); // "2 more" must count what any view leaves out
        Attached += Follow;
        Follow();
    }

    /// <summary>Call once at startup, and again for another store (tests).</summary>
    /// <param name="run">Does what a button says (<see cref="MainViewModel.RunStatusActionCommand"/>).</param>
    /// <param name="editLimit">Opens the limits of a sensor.</param>
    /// <param name="limitsWithoutSensor">The Alerts page's sentence about limits that can't warn, or null.</param>
    public static void Attach(StatusLineService status, Action<StatusAction> run, Action<SensorItem> editLimit, Func<string?>? limitsWithoutSensor = null)
    {
        ArgumentNullException.ThrowIfNull(status);
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(editLimit);
        _source = (status, run, editLimit, limitsWithoutSensor);
        Attached?.Invoke();
    }

    /// <summary>As many as fit, worst first.</summary>
    public ReadOnlyObservableCollection<ActiveWarning> Shown { get; }

    public bool HasMore => MoreText.Length > 0;

    /// <summary>Where the views say how many they have room for.</summary>
    public FitRoom Room { get; }

    /// <summary>How many are listed at most (<see cref="Room"/>).</summary>
    public int Fits
    {
        get => _fits;
        set
        {
            if (value > 0 && value != _fits)
            {
                _fits = value;
                Refresh();
                OnPropertyChanged();
            }
        }
    }

    public void Dispose()
    {
        Attached -= Follow;
        Leave();
    }

    private void Follow()
    {
        if (_source?.Status != _status)
        {
            Leave();
            _status = _source?.Status;
            if (_status is not null)
            {
                _status.Refreshed += Refresh;
                _status.AddViewer();
            }
        }

        Refresh();
    }

    private void Leave()
    {
        if (_status is not null)
        {
            _status.Refreshed -= Refresh;
            _status.RemoveViewer();
            _status = null;
        }
    }

    internal void Refresh()
    {
        IReadOnlyList<StatusAlertItem> rows = _status is null ? [] : [.. _status.Alerts];
        Listed = string.Join('\n', rows.Select(r => WarningTexts.LayoutKey(r.Row)).Order(StringComparer.Ordinal));
        KeyedRows.Sync(_shown, [.. rows.Take(_fits)], row => row.Key, item => item.SensorId, item => new ActiveWarning(item.SensorId), Update);
        First = _shown.FirstOrDefault();
        Count = rows.Count;
        HasWarnings = rows.Count > 0;
        Mark = First?.Mark ?? StatusSeverity.Calm;
        MoreText = WarningTexts.More(rows.Count, _shown.Count);

        var calm = _status is null ? new StatusLine(StatusSeverity.Waiting, "Waiting for sensors.") : WarningTexts.Calm(_status.Line);
        if (rows.Count == 0 && calm.Severity == StatusSeverity.Calm && _source?.LimitsWithoutSensor?.Invoke() is { } unwatched)
        {
            calm = new(StatusSeverity.Info, unwatched); // not "nothing": a limit can't warn
        }

        CalmText = calm.Text;
        CalmMark = calm.Severity;
    }

    private void Update(ActiveWarning warning, StatusAlertItem item)
    {
        var row = item.Row;
        var sensor = _store.SensorsById.GetValueOrDefault(row.SensorId);

        // A core has the processor's limit (ReadingStates.LimitsFrom); memory and drives have theirs from a section.
        var limits = sensor is null ? null : sensor.Rule is null ? ReadingStates.LimitsFrom(sensor) : sensor;
        warning.Text = row.Text;
        warning.Detail = row.Detail;
        warning.ShortDetail = row.Since.Length > 0 ? row.Since : row.Detail;
        warning.Hardware = item.Hardware is { Length: > 0 } hardware ? DisplayNames.Short(hardware) : "";
        warning.Mark = row.Mark;
        warning.StateText = row.State ?? "";
        warning.Actions = WarningTexts.ActionsOf(row, sensor?.Id, limits?.Rule is { Enabled: true, HasLimits: true } ? limits.Id : null);
    }

    [RelayCommand]
    private void Run(StatusAction? action)
    {
        if (action is null || _source is not { } source)
        {
            return;
        }

        if (action.Kind != StatusActionKind.EditLimit)
        {
            source.Run(action);
        }
        else if (action.SensorId is { } id && _store.SensorsById.TryGetValue(id, out var sensor))
        {
            source.EditLimit(sensor);
        }
    }

    [RelayCommand]
    private void ShowAll() => Run(new StatusAction(StatusActionKind.ShowAll, "Show all"));
}
