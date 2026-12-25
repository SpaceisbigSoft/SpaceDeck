using System.Windows;
using SpaceDeck.App.Services;
using SpaceDeck.App.ViewModels;

namespace SpaceDeck.App.Views;

/// <summary>"New dashboard" in the new look: a name, and what to start with.</summary>
public partial class NewDashboardWindow : Window
{
    public NewDashboardWindow(NewDashboardViewModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        MaxHeight = SystemParameters.WorkArea.Height;
        DataContext = model;
        InitializeComponent();
        Appearance.Attach(this);
        Width = Math.Min(Width * Appearance.Scale, SystemParameters.WorkArea.Width);
        SourceInitialized += (_, _) => MaxHeight = Math.Max(360, DialogRoom.Of(this).Height);
        Loaded += (_, _) =>
        {
            NameBox.Focus();
            NameBox.SelectAll();
        };
    }

    private void Create_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
