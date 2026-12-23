using System.Windows.Controls;
using System.Windows.Threading;
using SpaceDeck.App.ViewModels;

namespace SpaceDeck.App.Views;

public partial class SettingsTroubleshootingView : UserControl
{
    private DiagnosticsViewModel? _model;

    public SettingsTroubleshootingView()
    {
        InitializeComponent();
        Loaded += (_, _) => UpdateVisibility();
        Unloaded += (_, _) => UpdateVisibility();
        IsVisibleChanged += (_, _) => UpdateVisibility();
    }

    /// <summary>
    /// The checks run only while they are on screen. Said a moment later: the main window sets the same flag for the classic
    /// Diagnostics page on the same occasions, and this view knows better.
    /// </summary>
    private void UpdateVisibility() => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
    {
        _model = (DataContext as SettingsPageViewModel)?.Diagnostics ?? _model; // no DataContext any more once it is gone
        var visible = IsLoaded && IsVisible;
        if (_model is not null && _model.IsPageVisible != visible)
        {
            _model.IsPageVisible = visible; // true runs the checks again, so only on a change
        }
    });
}
