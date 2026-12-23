using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using SpaceDeck.App.ViewModels;

namespace SpaceDeck.App.Views;

/// <summary>The tile editor of the new look, inside <see cref="TileEditorWindow"/>.</summary>
public partial class TileEditorView : UserControl
{
    public TileEditorView()
    {
        InitializeComponent();

        // The lists are longer than the window: open them where the tile's own kind and sensor are.
        Loaded += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (Kinds.SelectedItem is { } kind)
            {
                Kinds.ScrollIntoView(kind);
            }

            ShowFirstChosen();
        });
    }

    /// <summary>The list makes only the groups and rows in view: first to the group, then to the row in it.</summary>
    private void ShowFirstChosen()
    {
        if (DataContext is not TileEditorViewModel { NeedsSensors: true } model || model.Chosen.FirstOrDefault() is not { } sensor || model.View.Groups is not { } groups)
        {
            return;
        }

        var row = model.Rows.FirstOrDefault(r => r.Sensor == sensor);
        var group = groups.OfType<CollectionViewGroup>().FirstOrDefault(g => row is not null && g.Items.Contains(row));
        if (group is null || PanelIn(Sensors) is not { } panel)
        {
            return;
        }

        var index = groups.IndexOf(group);
        panel.BringIndexIntoViewPublic(index);
        Sensors.UpdateLayout();
        if (Sensors.ItemContainerGenerator.ContainerFromIndex(index) is { } container)
        {
            PanelIn(container)?.BringIndexIntoViewPublic(group.Items.IndexOf(row));
        }
    }

    private static VirtualizingPanel? PanelIn(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if ((child as VirtualizingPanel ?? PanelIn(child)) is { } found)
            {
                return found;
            }
        }

        return null;
    }
}
