using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SpaceDeck.App.ViewModels;

namespace SpaceDeck.App.Views;

/// <summary>Changes the colours of the ready-made display chosen (<see cref="PumpColoursViewModel"/>).</summary>
public partial class PumpColoursView : UserControl
{
    private Button? _swatch;
    private int _closedAt;

    public PumpColoursView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Chooser.IsOpen = false; // another display was chosen
        Unloaded += (_, _) => Chooser.IsOpen = false;
    }

    private void OnSwatch(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        if (button == _swatch && Environment.TickCount - _closedAt is >= 0 and < 250)
        {
            return; // the same press has just closed it
        }

        _swatch = button;
        ((FrameworkElement)Chooser.Child).DataContext = button.DataContext as PumpColour;
        Chooser.PlacementTarget = button;
        Chooser.IsOpen = true;
    }

    private void OnOpened(object? sender, EventArgs e) => HueSlider.Focus();

    private void OnClosed(object? sender, EventArgs e)
    {
        _closedAt = Environment.TickCount;
        if (Keyboard.FocusedElement is null || Chooser.Child.IsKeyboardFocusWithin)
        {
            _swatch?.Focus();
        }
    }

    private void OnChooserKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Chooser.IsOpen = false;
            _swatch?.Focus();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && HexBox.IsKeyboardFocusWithin)
        {
            TakeHex();
            e.Handled = true;
        }
    }

    private void OnHexLeft(object sender, KeyboardFocusChangedEventArgs e) => TakeHex();

    /// <summary>What isn't a colour gives way to the one there is.</summary>
    private void TakeHex()
    {
        if (HexBox.GetBindingExpression(TextBox.TextProperty) is { } binding)
        {
            binding.UpdateSource();
            binding.UpdateTarget();
        }
    }
}
