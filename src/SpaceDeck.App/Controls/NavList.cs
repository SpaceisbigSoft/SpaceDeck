using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using SpaceDeck.App.ViewModels;

namespace SpaceDeck.App.Controls;

/// <summary>
/// The new look's menu and tab strips: a ListBox whose rows have a name for screen readers (<see cref="NamePath"/>) and, in
/// the menu, their place: a gap above a group, Settings at the bottom (the panel is a DockPanel).
/// </summary>
public sealed class NavList : ListBox
{
    /// <summary>Icons only: each row says its name in a tooltip.</summary>
    public static readonly DependencyProperty IsNarrowProperty = DependencyProperty.Register(
        nameof(IsNarrow), typeof(bool), typeof(NavList), new PropertyMetadata(false, (d, _) => ((NavList)d).NameRows()));

    /// <summary>The space above a row that starts a group; the rows' own is in Ui.MenuRow.</summary>
    private static readonly Thickness GroupMargin = new(0, 15, 0, 1);

    public bool IsNarrow
    {
        get => (bool)GetValue(IsNarrowProperty);
        set => SetValue(IsNarrowProperty, value);
    }

    /// <summary>The item's property that says its name.</summary>
    public string NamePath { get; set; } = "Name";

    protected override void PrepareContainerForItemOverride(DependencyObject element, object item)
    {
        base.PrepareContainerForItemOverride(element, item);
        if (element is not FrameworkElement row)
        {
            return;
        }

        row.SetBinding(AutomationProperties.NameProperty, new Binding(NamePath) { Source = item });
        SetToolTip(row, item);
        if (item is MenuPage page)
        {
            DockPanel.SetDock(row, page.IsAtBottom ? Dock.Bottom : Dock.Top);
            if (page.StartsGroup)
            {
                row.Margin = GroupMargin;
            }
        }
    }

    private void NameRows()
    {
        foreach (var item in Items)
        {
            if (ItemContainerGenerator.ContainerFromItem(item) is FrameworkElement row)
            {
                SetToolTip(row, item);
            }
        }
    }

    private void SetToolTip(FrameworkElement row, object item)
    {
        if (IsNarrow)
        {
            row.SetBinding(ToolTipProperty, new Binding(NamePath) { Source = item });
        }
        else
        {
            row.ClearValue(ToolTipProperty);
        }
    }
}
