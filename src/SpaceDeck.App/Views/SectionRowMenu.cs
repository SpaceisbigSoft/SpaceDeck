using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SpaceDeck.App.ViewModels;

namespace SpaceDeck.App.Views;

/// <summary>
/// Right-click items for a dashboard tile, shared by the dashboard page, dashboard windows and the sidebar: hide the
/// clicked section row, show hidden rows again, reset a section's learned bar maximums, edit the tile.
/// </summary>
public static class SectionRowMenu
{
    /// <summary>The tile (and section row, if any) under a right-clicked element.</summary>
    public static (TileViewModel? Tile, SectionRow? Row) Find(object? originalSource)
    {
        TileViewModel? tile = null;
        SectionRow? row = null;
        string? partRow = null;
        for (var element = originalSource as DependencyObject; element is not null;
             element = element is Visual ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element))
        {
            if (element is FrameworkElement fe)
            {
                row ??= fe.DataContext as SectionRow ?? (fe.DataContext as SectionLookRow)?.Row;
                partRow ??= fe.DataContext switch
                {
                    PartRow part => part.Key,
                    HeadroomRow { Key.Length: > 0 } headroom => headroom.Key,
                    QuietReading quiet => quiet.Key,

                    // Cores are hidden by their kind: one of them alone would leave a gap in the numbers.
                    PartCoreGroup cores => cores.Key,
                    HeadroomCores cores => cores.Group.Key,
                    QuietCore core => core.GroupKey,
                    _ => null,
                };
                if (fe.DataContext is TileViewModel t)
                {
                    tile = t;
                    row ??= partRow is null ? null : t.Section?.RowOf(partRow);
                    break;
                }
            }
        }

        return (tile, row);
    }

    /// <summary>
    /// Text for a menu header with its underscores doubled: sensor, row and dashboard names are user or hardware text,
    /// and a single "_" would otherwise become an access key and disappear ("VIN_3" showing as "VIN3").
    /// </summary>
    public static string MenuText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.Replace("_", "__", StringComparison.Ordinal);
    }

    /// <summary>Menu items for the tile/row; empty when nothing useful applies.</summary>
    public static IReadOnlyList<Control> Items(DashboardDocumentViewModel dashboard, TileViewModel tile, SectionRow? row)
    {
        ArgumentNullException.ThrowIfNull(dashboard);
        ArgumentNullException.ThrowIfNull(tile);
        var items = new List<Control>();
        if (tile.Type == Core.Dashboards.WidgetType.Section || tile.HasTitle)
        {
            var rename = new MenuItem { Header = $"Rename heading \u201C{MenuText(tile.Title)}\u201D…" };
            rename.Click += (_, _) => dashboard.RenameTitle(tile);
            items.Add(rename);
        }

        if (row is not null)
        {
            var hide = new MenuItem { Header = $"Hide “{MenuText(row.Label)}”" };
            hide.Click += (_, _) => dashboard.SetRowHidden(tile, row.Key, hidden: true);
            items.Add(hide);
        }

        if (tile.Spec.HiddenRows is { Count: > 0 } hidden)
        {
            var show = new MenuItem { Header = "Show hidden row" };
            foreach (var key in hidden.ToList())
            {
                var label = tile.Spec.Labels?.GetValueOrDefault(key) is { Length: > 0 } custom ? custom : key;
                var item = new MenuItem { Header = MenuText(label) };
                item.Click += (_, _) => dashboard.SetRowHidden(tile, key, hidden: false);
                show.Items.Add(item);
            }

            if (hidden.Count > 1)
            {
                show.Items.Add(new Separator());
                var all = new MenuItem { Header = "Show all" };
                all.Click += (_, _) => dashboard.ShowAllRows(tile);
                show.Items.Add(all);
            }

            items.Add(show);
        }

        if (tile.Section is { } section && section.LearnedSensorIds() is { Count: > 0 } learned)
        {
            var reset = new MenuItem
            {
                Header = "Reset learned maximums…",
                ToolTip = "Learn the bars' 100 % again: fans' full speed, power's and other bars' highest held level. FanControl calibrations stay.",
            };
            reset.Click += (_, _) => dashboard.ResetLearnedMaximums(section, learned);
            items.Add(reset);
        }

        if (tile.Section is not null && Themes.SkinManager.NewLook)
        {
            var choose = new MenuItem { Header = "Choose rows…" };
            choose.Click += (_, _) => dashboard.ChooseRowsCommand.Execute(tile);
            items.Add(choose);
        }

        var edit = new MenuItem { Header = tile.Type == Core.Dashboards.WidgetType.Section ? "Edit this section…" : "Edit this tile…" };
        edit.Click += (_, _) => dashboard.EditTileCommand.Execute(tile);
        items.Add(edit);
        return items;
    }
}
