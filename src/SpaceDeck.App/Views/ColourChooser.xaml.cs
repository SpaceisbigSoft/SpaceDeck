using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using SpaceDeck.App.ViewModels;

namespace SpaceDeck.App.Views;

/// <summary>Hue, saturation, brightness, ready-made colours and a hex box for one <see cref="PumpColour"/>, below the button that shows it.</summary>
public partial class ColourChooser : Popup
{
    private Button? _swatch;
    private int _closedAt;

    public ColourChooser() => InitializeComponent();

    /// <summary>Opens for the button's colour; the press that has just closed it opens nothing.</summary>
    public void Toggle(Button button, PumpColour? colour)
    {
        if (button == _swatch && Environment.TickCount - _closedAt is >= 0 and < 250)
        {
            return;
        }

        _swatch = button;
        ((FrameworkElement)Child).DataContext = colour;
        PlacementTarget = button;
        IsOpen = true;
    }

    private void OnOpened(object? sender, EventArgs e) => HueSlider.Focus();

    private void OnClosed(object? sender, EventArgs e)
    {
        _closedAt = Environment.TickCount;
        if (Keyboard.FocusedElement is null || Child.IsKeyboardFocusWithin)
        {
            _swatch?.Focus();
        }
    }

    private void OnChooserKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            IsOpen = false;
            _swatch?.Focus();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && Keyboard.FocusedElement is not Button) // it must not press the Done button of a window around it
        {
            if (HexBox.IsKeyboardFocusWithin)
            {
                TakeHex();
            }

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
