using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using SpaceDeck.App.Controls;
using SpaceDeck.App.ViewModels;

namespace SpaceDeck.App.Views;

/// <summary>The main window's content in the new look.</summary>
public partial class MainShell : UserControl
{
    /// <summary>Below this the menu shows icons only, so the dashboard's twelve columns keep their room.</summary>
    internal const double NarrowBelow = 1080;

    private static readonly DependencyPropertyKey IsNarrowKey = DependencyProperty.RegisterReadOnly(
        nameof(IsNarrow), typeof(bool), typeof(MainShell), new PropertyMetadata(false));

    public static readonly DependencyProperty IsNarrowProperty = IsNarrowKey.DependencyProperty;

    public MainShell()
    {
        InitializeComponent();
        SizeChanged += (_, e) => SetValue(IsNarrowKey, e.NewSize.Width < NarrowBelow);
    }

    public bool IsNarrow => (bool)GetValue(IsNarrowProperty);

    // Re-read FanControl's saved configs each time the picker opens, so new configs show up without a restart.
    private void FanProfiles_DropDownOpened(object? sender, EventArgs e) => (DataContext as MainViewModel)?.RefreshFanProfiles();

    private void DashboardMore_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { ContextMenu: { } menu } button)
        {
            menu.PlacementTarget = button;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        }
    }

    /// <summary>The menu is for the open dashboard: a right-click on another tab opens that one first. None beside the tabs.</summary>
    private void Tabs_ContextMenuOpening(object sender, ContextMenuEventArgs e) =>
        e.Handled = !(sender is NavList tabs && e.OriginalSource is DependencyObject source && OpenTabOf(tabs, source));

    internal static bool OpenTabOf(NavList tabs, DependencyObject source)
    {
        if (ItemsControl.ContainerFromElement(tabs, source) is not ListBoxItem tab)
        {
            return false;
        }

        tabs.SelectedItem = tabs.ItemContainerGenerator.ItemFromContainer(tab);
        return true;
    }

    private void Live_Click(object sender, RoutedEventArgs e) => (DataContext as MainViewModel)?.Open("diagnostics");
}
