using System.Windows;
using System.Windows.Controls;
using SpaceDeck.App.ViewModels;

namespace SpaceDeck.App.Views;

/// <summary>Which rows of a section show a bar and a number.</summary>
public partial class RowBarsView : UserControl
{
    public static readonly DependencyProperty IsFullProperty = DependencyProperty.Register(
        nameof(IsFull), typeof(bool), typeof(RowBarsView), new PropertyMetadata(true, (d, _) => ((RowBarsView)d).Choose()));

    public RowBarsView()
    {
        InitializeComponent();
        Choose();
    }

    /// <summary>With every row, its name and whether it is shown; otherwise only the rows that can have a bar, without a heading.</summary>
    public bool IsFull
    {
        get => (bool)GetValue(IsFullProperty);
        set => SetValue(IsFullProperty, value);
    }

    private void Choose()
    {
        Heading.Visibility = IsFull ? Visibility.Visible : Visibility.Collapsed;
        Hint.Visibility = Heading.Visibility;
        List.ItemTemplate = (DataTemplate)Resources[IsFull ? "Full" : "Short"];
        List.SetBinding(ItemsControl.ItemsSourceProperty, IsFull ? nameof(SectionRowChoices.Rows) : nameof(SectionRowChoices.BarRows));
    }
}
