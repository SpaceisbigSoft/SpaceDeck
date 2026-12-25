using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using SpaceDeck.App.ViewModels;

namespace SpaceDeck.App.Views;

/// <summary>"Choose rows…" of a section tile (new look). The tile behind it changes along; Cancel puts it back.</summary>
public partial class ChooseRowsWindow : Window
{
    private readonly ChooseRowsViewModel _model;

    public ChooseRowsWindow(ChooseRowsViewModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        _model = model;
        DataContext = model;
        InitializeComponent();
        Services.Appearance.Attach(this);
        var room = SystemParameters.WorkArea;
        Width = Math.Min(Width * Services.Appearance.Scale, room.Width);
        MaxHeight = Math.Min(760 * Services.Appearance.Scale, room.Height - 16);
        SourceInitialized += (_, _) =>
        {
            // The monitor it opens on may be a small one.
            var here = Services.DialogRoom.Of(this);
            (MinWidth, MinHeight) = (Math.Min(MinWidth, here.Width), Math.Min(MinHeight, here.Height));
            (Width, MaxHeight) = (Math.Min(Width, here.Width), Math.Min(MaxHeight, here.Height));
        };
    }

    private void Up_Click(object sender, RoutedEventArgs e) => Move(sender, up: true);

    private void Down_Click(object sender, RoutedEventArgs e) => Move(sender, up: false);

    private void Move(object sender, bool up)
    {
        if (sender is FrameworkElement { DataContext: ChooseRow row })
        {
            _model.Move(row, up);
            KeepFocus(row, up ? "Up" : "Down", up ? "Down" : "Up");
        }
    }

    private void Big_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ChooseRow row })
        {
            KeepFocus(row, "Big");
        }
    }

    private void Done_Click(object sender, RoutedEventArgs e) => DialogResult = true;

    /// <summary>A row that moved takes the focus along: on the same button, or the other one where that is off now.</summary>
    private void KeepFocus(ChooseRow row, params string[] tags) => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
    {
        if (List.ItemContainerGenerator.ContainerFromItem(row) is { } line)
        {
            var parts = Parts(line).ToList();
            tags.Select(t => parts.FirstOrDefault(p => t.Equals(p.Tag) && p.IsEnabled)).FirstOrDefault(p => p is not null)?.Focus();
        }
    });

    private static IEnumerable<Control> Parts(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is Control { Tag: string } part and not TextBox)
            {
                yield return part;
            }

            foreach (var below in Parts(child))
            {
                yield return below;
            }
        }
    }
}
