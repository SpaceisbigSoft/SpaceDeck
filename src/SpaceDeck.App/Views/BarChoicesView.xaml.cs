using System.Windows;
using System.Windows.Controls;

namespace SpaceDeck.App.Views;

/// <summary>The new look's choices for a section's bars, in the tile editor and the sidebar builder.</summary>
public partial class BarChoicesView : UserControl
{
    public static readonly DependencyProperty HeadingProperty = DependencyProperty.Register(
        nameof(Heading), typeof(string), typeof(BarChoicesView), new PropertyMetadata("Bars in this section"));

    public static readonly DependencyProperty HasStylesProperty = DependencyProperty.Register(
        nameof(HasStyles), typeof(bool), typeof(BarChoicesView), new PropertyMetadata(true));

    public BarChoicesView() => InitializeComponent();

    public string Heading
    {
        get => (string)GetValue(HeadingProperty);
        set => SetValue(HeadingProperty, value);
    }

    /// <summary>Offers the four bar styles; off for a group with big numbers, whose bars are always solid.</summary>
    public bool HasStyles
    {
        get => (bool)GetValue(HasStylesProperty);
        set => SetValue(HasStylesProperty, value);
    }
}
