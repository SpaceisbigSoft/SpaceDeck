using System.Windows;
using System.Windows.Controls;
using SpaceDeck.App.Services;
using SpaceDeck.App.ViewModels;

namespace SpaceDeck.App.Views;

/// <summary>"Colors…" of the Devices dashboard: one colour per kind of reading, or one for all.</summary>
public partial class ReadingColoursWindow : Window
{
    public ReadingColoursWindow(ReadingColoursViewModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        DataContext = model;
        InitializeComponent();
        Appearance.Attach(this);
        MaxHeight = 840 * Appearance.Scale;
        DialogRoom.Fit(this, growsWithText: true);
        SourceInitialized += (_, _) => MaxHeight = Math.Min(MaxHeight, DialogRoom.Of(this).Height - 16);
    }

    private void Done_Click(object sender, RoutedEventArgs e) => DialogResult = true;

    private void Own_Click(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        Chooser.Toggle(button, (button.DataContext as ReadingColourRow)?.Own);
    }
}
