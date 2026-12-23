using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using SpaceDeck.App.ViewModels;

namespace SpaceDeck.App.Views;

/// <summary>The dashboard page of the new look.</summary>
public partial class DashboardPage : UserControl
{
    public DashboardPage()
    {
        InitializeComponent();
    }

    private void Background_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { ContextMenu: { } menu } button || DataContext is not DashboardViewModel { Selected: { } dashboard })
        {
            return;
        }

        if (!dashboard.HasBackground)
        {
            dashboard.ChooseBackgroundCommand.Execute(null);
            return;
        }

        menu.DataContext = DataContext;
        menu.PlacementTarget = button;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }
}
