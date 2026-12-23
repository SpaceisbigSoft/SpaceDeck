using System.Windows.Controls;
using System.Windows.Threading;
using SpaceDeck.App.ViewModels;

namespace SpaceDeck.App.Views;

public partial class ScreensCoolerView : UserControl
{
    private CoolerScreenPageViewModel? _model;

    public ScreensCoolerView()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            Unwatch();
            _model = DataContext as CoolerScreenPageViewModel;
            if (_model is not null)
            {
                _model.RestartPanelRequested += ShowRestartPanel;
                ShowRestartPanel(); // asked for before this view was there
            }
        };
        Unloaded += (_, _) => Unwatch();
    }

    private void Unwatch()
    {
        if (_model is not null)
        {
            _model.RestartPanelRequested -= ShowRestartPanel;
            _model = null;
        }
    }

    // After the layout: the page may just have come up.
    private void ShowRestartPanel() => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
    {
        if (_model?.TakeRestartPanelRequest() == true)
        {
            RestartPanel.Show();
        }
    });
}
