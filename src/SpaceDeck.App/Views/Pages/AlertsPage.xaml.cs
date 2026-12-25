using System.Windows;
using System.Windows.Controls;
using SpaceDeck.App.ViewModels;

namespace SpaceDeck.App.Views.Pages;

public partial class AlertsPage : UserControl
{
    /// <summary>Below this the limits' first column is too small for the device beside the sensor's name.</summary>
    private const double RoomForDevice = 740;

    public static readonly DependencyProperty IsNarrowProperty =
        DependencyProperty.Register(nameof(IsNarrow), typeof(bool), typeof(AlertsPage), new PropertyMetadata(false));

    public AlertsPage()
    {
        InitializeComponent();
        SizeChanged += (_, e) => IsNarrow = e.NewSize.Width < RoomForDevice;
        IsVisibleChanged += (_, _) => (DataContext as AlertsViewModel)?.RefreshSounds();
    }

    /// <summary>The device stands below the whole row of limits.</summary>
    public bool IsNarrow
    {
        get => (bool)GetValue(IsNarrowProperty);
        set => SetValue(IsNarrowProperty, value);
    }
}
