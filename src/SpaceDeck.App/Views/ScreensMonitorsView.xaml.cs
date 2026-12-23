using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using SpaceDeck.App.ViewModels;

namespace SpaceDeck.App.Views;

public partial class ScreensMonitorsView : UserControl
{
    public ScreensMonitorsView()
    {
        InitializeComponent();
        Loaded += (_, _) => (DataContext as OtherMonitorsViewModel)?.Refresh();
    }

    /// <summary>A menu of the dashboards; picking one opens its window.</summary>
    private void OpenButton_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not OtherMonitorsViewModel model)
        {
            return;
        }

        var menu = new ContextMenu { PlacementTarget = OpenButton, Placement = PlacementMode.Bottom };
        foreach (var dashboard in model.Dashboards)
        {
            // A TextBlock: in a plain header an underscore in the name would mark an access key.
            menu.Items.Add(new MenuItem { Header = new TextBlock { Text = dashboard.Name }, Command = model.OpenCommand, CommandParameter = dashboard.Id });
        }

        if (menu.Items.Count == 0)
        {
            menu.Items.Add(new MenuItem { Header = "There is no dashboard yet", IsEnabled = false });
        }

        menu.IsOpen = true;
    }
}
