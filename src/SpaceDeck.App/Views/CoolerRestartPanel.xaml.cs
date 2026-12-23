using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using SpaceDeck.App.ViewModels;
using SpaceDeck.Core.Cooling;

namespace SpaceDeck.App.Views;

/// <summary>The panel that restarts the cooler's USB connection.</summary>
public partial class CoolerRestartPanel : UserControl
{
    /// <summary>The confirming button stands where the asking one was: a double click or a held Enter must not press both.</summary>
    private static readonly TimeSpan ConfirmPause = TimeSpan.FromMilliseconds(700);

    private readonly DispatcherTimer _confirmPause = new() { Interval = ConfirmPause };
    private CoolerRestartViewModel? _model;

    public CoolerRestartPanel()
    {
        InitializeComponent();
        _confirmPause.Tick += (_, _) => EndConfirmPause();
        Loaded += (_, _) => Watch(DataContext as CoolerRestartViewModel);
        Unloaded += (_, _) => Watch(null); // the view model lives as long as the app
        DataContextChanged += (_, _) => Watch(IsLoaded ? DataContext as CoolerRestartViewModel : null);
    }

    /// <summary>Brings the panel into sight and gives it the keyboard; its button is one Tab away, never pressed by accident.</summary>
    public void Show()
    {
        BringIntoView();
        Focus();
    }

    private void Watch(CoolerRestartViewModel? model)
    {
        if (_model is not null)
        {
            _model.PropertyChanged -= OnModelChanged;
        }

        EndConfirmPause();
        _model = model;
        if (_model is not null)
        {
            _model.PropertyChanged += OnModelChanged;
        }
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(CoolerRestartViewModel.View))
        {
            return;
        }

        if (_model?.View != CoolerRestartView.Asking)
        {
            EndConfirmPause();
            if (SecondaryButton.IsKeyboardFocused)
            {
                Focus(); // "Cancel" is about to go away
            }

            return;
        }

        var hadKeyboard = PrimaryButton.IsKeyboardFocused;
        PrimaryButton.IsHitTestVisible = false;
        _confirmPause.Stop();
        _confirmPause.Start();
        if (hadKeyboard)
        {
            // Once "Cancel" is there: the bindings are updated right after this.
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => SecondaryButton.Focus());
        }
    }

    private void EndConfirmPause()
    {
        _confirmPause.Stop();
        PrimaryButton.IsHitTestVisible = true;
    }
}
