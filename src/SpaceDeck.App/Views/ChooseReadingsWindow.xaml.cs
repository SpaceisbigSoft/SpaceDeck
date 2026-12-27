using System.Windows;
using SpaceDeck.App.Services;
using SpaceDeck.App.ViewModels;

namespace SpaceDeck.App.Views;

/// <summary>"Choose rows…" of one device on the Devices dashboard: all its readings by kind, each with a box.</summary>
public partial class ChooseReadingsWindow : Window
{
    public ChooseReadingsWindow(ChooseReadingsViewModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        DataContext = model;
        InitializeComponent();
        Appearance.Attach(this);
        MaxHeight = 760 * Appearance.Scale;
        DialogRoom.Fit(this, growsWithText: true);
        SourceInitialized += (_, _) => MaxHeight = Math.Min(MaxHeight, DialogRoom.Of(this).Height - 16);
    }

    private void Done_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
