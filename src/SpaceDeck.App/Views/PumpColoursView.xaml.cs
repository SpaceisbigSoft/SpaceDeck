using System.Windows;
using System.Windows.Controls;
using SpaceDeck.App.ViewModels;

namespace SpaceDeck.App.Views;

/// <summary>Changes the colours of the ready-made display chosen (<see cref="PumpColoursViewModel"/>).</summary>
public partial class PumpColoursView : UserControl
{
    public PumpColoursView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Chooser.IsOpen = false; // another display was chosen
        Unloaded += (_, _) => Chooser.IsOpen = false;
    }

    private void OnSwatch(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        Chooser.Toggle(button, button.DataContext as PumpColour);
    }
}
