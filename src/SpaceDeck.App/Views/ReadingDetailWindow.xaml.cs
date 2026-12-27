using System.Windows;
using System.ComponentModel;
using SpaceDeck.App.Controls;
using SpaceDeck.App.Services;
using SpaceDeck.App.ViewModels;

namespace SpaceDeck.App.Views;

/// <summary>One reading with a large graph, opened from the Devices dashboard. Its result is true when History is wanted.</summary>
public partial class ReadingDetailWindow : Window
{
    public ReadingDetailWindow(ReadingDetailViewModel model, bool hasHistory = false)
    {
        ArgumentNullException.ThrowIfNull(model);
        DataContext = model;
        InitializeComponent();
        Appearance.Attach(this);
        DialogRoom.Fit(this, growsWithText: true);
        HistoryButton.Visibility = hasHistory ? Visibility.Visible : Visibility.Collapsed;
        void TakeColour(object? sender, PropertyChangedEventArgs? e)
        {
            if (e?.PropertyName is null or nameof(ReadingDetailViewModel.LineBrush))
            {
                Resources[RangeChart.ColourKeyFor(0)] = model.LineBrush; // the chart takes its first line's colour from there
            }
        }

        TakeColour(null, null);
        model.PropertyChanged += TakeColour;
        Closed += (_, _) => model.PropertyChanged -= TakeColour;
        Loaded += (_, _) => Chart.Focus(); // the arrow keys read it out
    }

    private void History_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
