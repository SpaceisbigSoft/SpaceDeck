using System.Globalization;
using System.Windows;
using System.Windows.Data;
using SpaceDeck.App.ViewModels;

namespace SpaceDeck.App.Views;

/// <summary>Add or edit a calculated sensor.</summary>
public partial class CalculatedSensorWindow : Window
{
    public CalculatedSensorWindow(CalculatedSensorViewModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        DataContext = model;
        InitializeComponent();
        SpaceDeck.App.Services.Appearance.Attach(this);
        model.RequestClose += () => DialogResult = true;
    }
}

/// <summary>
/// "Make A" beside an input (the row's input, the first input, the new look, whether the order matters): in the new look not on
/// the row that is A already, and nowhere when it would change nothing.
/// </summary>
public sealed class MakeFirstVisibleConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object? parameter, CultureInfo culture) =>
        values is [_, _, true, false] || (values is [{ } row, var first, true, _] && ReferenceEquals(row, first)) ? Visibility.Collapsed : Visibility.Visible;

    public object[] ConvertBack(object value, Type[] targetTypes, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
