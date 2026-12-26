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
    /// <summary>The view model refuses the press this long; the button also takes no click, so it doesn't look pressed.</summary>
    private readonly DispatcherTimer _confirmPause = new() { Interval = CoolerRestartViewModel.ConfirmPause };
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
            _model.PanelRequested -= ShowIfWanted;
        }

        EndConfirmPause();
        _model = model;
        if (_model is not null)
        {
            _model.PropertyChanged += OnModelChanged;
            _model.PanelRequested += ShowIfWanted;
            ShowIfWanted(); // asked for before this panel was there
        }
    }

    // After the layout: the page may just have come up.
    private void ShowIfWanted() => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
    {
        if (_model?.TakePanelRequest() == true)
        {
            Show();
        }
    });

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
