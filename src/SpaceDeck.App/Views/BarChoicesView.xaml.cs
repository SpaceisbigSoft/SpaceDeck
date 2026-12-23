using System.Windows;
using System.Windows.Controls;

namespace SpaceDeck.App.Views;

/// <summary>The new look's choices for a section's bars, in the tile editor and the sidebar builder.</summary>
public partial class BarChoicesView : UserControl
{
    public static readonly DependencyProperty HeadingProperty = DependencyProperty.Register(
        nameof(Heading), typeof(string), typeof(BarChoicesView), new PropertyMetadata("Bars in this section"));

    public BarChoicesView() => InitializeComponent();

    public string Heading
    {
        get => (string)GetValue(HeadingProperty);
        set => SetValue(HeadingProperty, value);
    }
}
