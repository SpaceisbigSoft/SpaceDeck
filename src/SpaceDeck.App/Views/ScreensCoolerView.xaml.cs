using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using SpaceDeck.App.ViewModels;

namespace SpaceDeck.App.Views;

public partial class ScreensCoolerView : UserControl
{
    /// <summary>Narrower, the displays need the whole width; the preview is then only the one above, beside "Use this screen".</summary>
    private const double WideFrom = 740;

    private static readonly DependencyPropertyKey IsWideKey = DependencyProperty.RegisterReadOnly(
        nameof(IsWide), typeof(bool), typeof(ScreensCoolerView), new PropertyMetadata(false));

    public static readonly DependencyProperty IsWideProperty = IsWideKey.DependencyProperty;

    private CoolerScreenPageViewModel? _model;

    public ScreensCoolerView()
    {
        InitializeComponent();
        SizeChanged += (_, e) => SetValue(IsWideKey, e.NewSize.Width >= WideFrom);
        Loaded += (_, _) =>
        {
            Unwatch();
            _model = DataContext as CoolerScreenPageViewModel;
            if (_model is not null)
            {
                _model.RestartPanelRequested += ShowRestartPanel;
                ShowRestartPanel(); // asked for before this view was there
                foreach (var screen in _model.Screens.Screens)
                {
                    screen.ShowChosenGroup();
                }
            }
        };
        Unloaded += (_, _) => Unwatch();
    }

    /// <summary>There is room for a preview beside the displays.</summary>
    public bool IsWide => (bool)GetValue(IsWideProperty);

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
