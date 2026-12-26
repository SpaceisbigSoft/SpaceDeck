using System.ComponentModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SpaceDeck.App.Services;
using SpaceDeck.App.Themes;
using SpaceDeck.Core.Cooling;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Protocol;

namespace SpaceDeck.App.ViewModels;

/// <summary>
/// "Cooler has stopped answering": the button that restarts the cooler's USB connection, its question, and how it went. All
/// words come from <see cref="CoolerRestartText"/>; the collector decides whether it may happen and does it.
/// </summary>
public sealed partial class CoolerRestartViewModel : ObservableObject, IDisposable
{
    /// <summary>
    /// The confirming button stands where the asking one was: a double click, a held Enter, or a quick Tab and Enter must not
    /// press both. The button takes nothing for this long after the question came up.
    /// </summary>
    internal static readonly TimeSpan ConfirmPause = TimeSpan.FromMilliseconds(700);

    private readonly SensorStore _store;
    private readonly TimeProvider _time;
    private long _askedAt;
    private bool _panelWanted;
    private bool _isAsking;
    private bool _isSending;
    private string? _sendProblem;

    /// <summary>What to show: texts, buttons and state in one value.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(View))]
    [NotifyPropertyChangedFor(nameof(IsVisible))]
    [NotifyCanExecuteChangedFor(nameof(PrimaryCommand))]
    [NotifyCanExecuteChangedFor(nameof(SecondaryCommand))]
    private CoolerRestartContent _content = new(CoolerRestartView.Hidden);

    public CoolerRestartViewModel(SensorStore store, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
        _time = time ?? TimeProvider.System;
        store.PropertyChanged += OnStorePropertyChanged;
        store.CoolerRestartReceived += () =>
        {
            if (_isSending && store.CoolerRestart is { Block: CoolerRestartBlock.None, Stage: not (CoolerRestartStage.Working or CoolerRestartStage.AnsweringAgain) })
            {
                _sendProblem = CoolerRestartText.NotStarted; // it waited too long; a start that follows takes this away again
            }

            _isSending = false; // the collector's answer, or news that counts more than waiting for it
            Refresh();
        };
        SkinManager.NewLookChanged += OnNewLookChanged; // the new look words it as its status line does
        Refresh();
    }

    /// <summary>Lets go of the look, which outlives it.</summary>
    public void Dispose() => SkinManager.NewLookChanged -= OnNewLookChanged;

    public CoolerRestartView View => Content.View;

    public bool IsVisible => Content.View != CoolerRestartView.Hidden;

    /// <summary>The panel should come into sight (<see cref="TakePanelRequest"/>).</summary>
    public event Action? PanelRequested;

    /// <summary>The classic notice bar's "Fix…". Open the page with the panel first.</summary>
    public void RequestPanel()
    {
        _panelWanted = true;
        PanelRequested?.Invoke();
    }

    /// <summary>True once per request: also for a panel that is only made after it.</summary>
    internal bool TakePanelRequest()
    {
        var wanted = _panelWanted;
        _panelWanted = false;
        return wanted;
    }

    /// <summary>"Restart cooler USB…" asks first; "Restart cooler USB" under the question does it.</summary>
    [RelayCommand(CanExecute = nameof(CanPressPrimary))]
    private async Task PrimaryAsync()
    {
        if (View == CoolerRestartView.Asking && _time.GetElapsedTime(_askedAt) < ConfirmPause)
        {
            return;
        }

        _sendProblem = null;
        if (View != CoolerRestartView.Asking)
        {
            _askedAt = _time.GetTimestamp();
            _isAsking = true;
            Refresh();
            return;
        }

        _isAsking = false;
        _isSending = true;
        Refresh();
        if (await _store.RestartCoolerUsbAsync() is { } problem)
        {
            _isSending = false;
            _sendProblem = problem;
            Refresh();
        }
    }

    private bool CanPressPrimary() => Content.CanPressPrimary;

    /// <summary>"Cancel" or "Copy details", as <see cref="CoolerRestartContent.SecondaryText"/> says.</summary>
    [RelayCommand(CanExecute = nameof(CanPressSecondary))]
    private void Secondary()
    {
        if (View == CoolerRestartView.Asking)
        {
            _isAsking = false;
            Refresh();
        }
        else if (DetailsText() is { } details)
        {
            try
            {
                Clipboard.SetText(details);
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                // Another program holds the clipboard; pressing again usually works.
            }
        }
    }

    private bool CanPressSecondary() => Content.SecondaryText is not null;

    internal string? DetailsText() => _store.CoolerRestart is { } message
        ? CoolerRestartText.Details(message, typeof(CoolerRestartViewModel).Assembly.GetName().Version?.ToString(3) ?? "?", _store.ServerVersion)
        : null;

    private void OnNewLookChanged(object? sender, EventArgs e) => Refresh();

    private void OnStorePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(SensorStore.CollectorStatus):
                // Also raised for the answer to a refused request, which then carries the reason.
                _isSending &= _store.CollectorChangesRefused is null;
                Refresh();
                break;

            case nameof(SensorStore.ConnectionState):
                _isSending = false;
                _isAsking = false;
                _sendProblem = null;
                Refresh();
                break;

            case nameof(SensorStore.CoolerRestart) or nameof(SensorStore.SourceStatuses) or nameof(SensorStore.TemperatureUnit):
                Refresh();
                break;
        }
    }

    private void Refresh()
    {
        if (AppMode.IsReplay || _store.ConnectionState != ConnectionState.Connected)
        {
            Content = new CoolerRestartContent(CoolerRestartView.Hidden);
            return;
        }

        var content = CoolerRestartText.Describe(
            new CoolerRestartInput(_store.CoolerRestart, IsSilentWithOlderCollector(), _store.CollectorChangesRefused, _isAsking, _isSending, _sendProblem),
            Time, _store.TemperatureUnit);
        if (content.View is not (CoolerRestartView.Asking or CoolerRestartView.Working))
        {
            _isAsking = false; // the question went away by itself (the pump slowed, the cooler answered): ask anew
        }

        if (content.View is CoolerRestartView.Hidden or CoolerRestartView.Working)
        {
            _sendProblem = null;
        }

        Content = content with { Title = LookWords.Of(content.Title), Body = LookWords.Of(content.Body) };
    }

    private bool IsSilentWithOlderCollector() => _store.CoolerRestart is null
        && _store.SourceStatuses.Any(CoolerRestartText.SaysCoolerIsSilent);

    private static string Time(DateTimeOffset at) => Core.Status.StatusNames.When(at.LocalDateTime, DateTime.Now, t => Appearance.Time(t));
}
