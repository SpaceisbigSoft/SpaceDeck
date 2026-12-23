using System.Windows;
using System.Windows.Input;
using SpaceDeck.App.ViewModels;

namespace SpaceDeck.App.Views.Pages;

/// <summary>One sensor's limits, from the "Limit…" button in its row: the same row as on the Alerts page.</summary>
public partial class SensorLimitWindow : Window
{
    public SensorLimitWindow(AlertRuleRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        DataContext = row;
        InitializeComponent();
        SpaceDeck.App.Services.Appearance.Attach(this);
        Loaded += (_, _) => First.Focus();
    }

    private void Done_Click(object sender, RoutedEventArgs e)
    {
        Done.Focus(); // Enter leaves the focus in the box, and a box saves when it is left
        if (DataContext is not AlertRuleRow { Error: not null })
        {
            Close();
        }
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Close();
        }
    }
}
