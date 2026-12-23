using System.Windows;
using SpaceDeck.App.Services;
using SpaceDeck.App.ViewModels;

namespace SpaceDeck.App.Views;

/// <summary>"New dashboard" in the new look: a name, and what to start with.</summary>
public partial class NewDashboardWindow : Window
{
    public NewDashboardWindow(NewDashboardViewModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        MaxHeight = SystemParameters.WorkArea.Height;
        DataContext = model;
        InitializeComponent();
        Appearance.Attach(this);
        Width = Math.Min(Width * Appearance.Scale, SystemParameters.WorkArea.Width); // or larger text cuts the row of styles off
        SourceInitialized += (_, _) => MaxHeight = RoomOnMonitor();
        Loaded += (_, _) =>
        {
            NameBox.Focus();
            NameBox.SelectAll();
        };
    }

    /// <summary>Height without the taskbar on the monitor this opens on, in this window's units.</summary>
    private double RoomOnMonitor()
    {
        var monitor = Owner is { IsVisible: true } owner && PresentationSource.FromVisual(owner) is not null
            ? owner.PointToScreen(new Point(owner.ActualWidth / 2, owner.ActualHeight / 2))
            : new Point(Left, Top);
        var room = Monitors.All().FirstOrDefault(m => monitor.X >= m.Bounds.Left && monitor.X < m.Bounds.Right && monitor.Y >= m.Bounds.Top && monitor.Y < m.Bounds.Bottom);
        return room is null ? SystemParameters.WorkArea.Height : Math.Max(360, room.WorkArea.Height / Monitors.ScaleOf(room));
    }

    private void Create_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
