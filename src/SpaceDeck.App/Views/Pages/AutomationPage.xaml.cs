using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using SpaceDeck.App.ViewModels;

namespace SpaceDeck.App.Views.Pages;

public partial class AutomationPage : UserControl
{
    public AutomationPage()
    {
        InitializeComponent();
    }

    /// <summary>A rule that moved takes the focus along: on the same button, or the other one where that is off now.</summary>
    private void Move_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: AutomationRuleRow row, Tag: string pressed })
        {
            return;
        }

        // The command runs after this event.
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (RuleList.ItemContainerGenerator.ContainerFromItem(row) is { } line)
            {
                var arrows = Buttons(line).Where(b => b.Tag is string && b.IsEnabled).ToList();
                (arrows.Find(b => pressed.Equals(b.Tag)) ?? arrows.FirstOrDefault())?.Focus();
            }
        });
    }

    private static IEnumerable<Button> Buttons(DependencyObject root) =>
        Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(root)).Select(i => VisualTreeHelper.GetChild(root, i))
            .SelectMany(child => child is Button button ? [button] : Buttons(child));
}
