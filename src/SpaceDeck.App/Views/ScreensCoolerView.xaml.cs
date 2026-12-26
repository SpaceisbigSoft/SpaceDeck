using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using SpaceDeck.App.ViewModels;

namespace SpaceDeck.App.Views;

public partial class ScreensCoolerView : UserControl
{
    /// <summary>Narrower, the displays need the whole width; a small preview then stays above them.</summary>
    private const double WideFrom = 740;

    /// <summary>Lower, that small one would leave less than two rows of displays; the preview is then only the one beside "Use this screen".</summary>
    private const double HighFrom = 440;

    /// <summary>The height of the small preview with its margins, as in the XAML.</summary>
    private const int SmallPreview = 128;

    private static readonly DependencyPropertyKey IsWideKey = DependencyProperty.RegisterReadOnly(
        nameof(IsWide), typeof(bool), typeof(ScreensCoolerView), new PropertyMetadata(false));

    public static readonly DependencyProperty IsWideProperty = IsWideKey.DependencyProperty;

    private static readonly DependencyPropertyKey RoomAboveKey = DependencyProperty.RegisterReadOnly(
        nameof(RoomAbove), typeof(int), typeof(ScreensCoolerView), new PropertyMetadata(0));

    public static readonly DependencyProperty RoomAboveProperty = RoomAboveKey.DependencyProperty;

    private CoolerScreenPageViewModel? _model;

    public ScreensCoolerView()
    {
        InitializeComponent();
        SizeChanged += (_, e) =>
        {
            SetValue(IsWideKey, e.NewSize.Width >= WideFrom);
            SetValue(RoomAboveKey, e.NewSize.Width < WideFrom && e.NewSize.Height >= HighFrom ? SmallPreview : 0);
        };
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

    /// <summary>What the small preview above the displays takes on a narrow page; 0 while there is none.</summary>
    public int RoomAbove => (int)GetValue(RoomAboveProperty);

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
