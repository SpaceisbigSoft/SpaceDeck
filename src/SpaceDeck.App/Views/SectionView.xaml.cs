using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SpaceDeck.App.ViewModels;

namespace SpaceDeck.App.Views;

/// <summary>Picks a section row's template by its <see cref="SectionLookRow.Kind"/>.</summary>
public sealed class SectionRowTemplates : DataTemplateSelector
{
    public DataTemplate? Heading { get; set; }

    public DataTemplate? Bar { get; set; }

    /// <summary>One number at the right edge.</summary>
    public DataTemplate? Number { get; set; }

    /// <summary>Several numbers in columns.</summary>
    public DataTemplate? Numbers { get; set; }

    public override DataTemplate? SelectTemplate(object item, DependencyObject container) => (item as SectionLookRow)?.Kind switch
    {
        SectionRowKind.Heading => Heading,
        SectionRowKind.Bar => Bar,
        SectionRowKind.Numbers => ((SectionLookRow)item).IsInColumns ? Numbers : Number,
        _ => null,
    };
}

/// <summary>
/// A row's name and its symbol: as wide as the names' column (the first child, which is never seen, belongs to its size
/// group), or narrower when the row's numbers leave less.
/// </summary>
public sealed class NameCell : Panel
{
    /// <summary>The symbol with the space after it, as in the rows with a bar.</summary>
    private const double Symbol = 13;

    protected override Size MeasureOverride(Size availableSize)
    {
        InternalChildren[0].Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var name = NameWidth(availableSize.Width);
        InternalChildren[1].Measure(new Size(name, availableSize.Height));
        InternalChildren[2].Measure(new Size(Symbol, availableSize.Height));
        return new Size(Math.Min(name + Symbol, availableSize.Width), Math.Max(InternalChildren[1].DesiredSize.Height, InternalChildren[2].DesiredSize.Height));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var name = NameWidth(finalSize.Width);
        InternalChildren[0].Arrange(new Rect(InternalChildren[0].DesiredSize));
        InternalChildren[1].Arrange(new Rect(0, 0, name, finalSize.Height));
        InternalChildren[2].Arrange(new Rect(name, 0, Symbol, finalSize.Height));
        return finalSize;
    }

    private double NameWidth(double room) => Math.Max(0, Math.Min(InternalChildren[0].DesiredSize.Width, room - Symbol));
}

/// <summary>A hardware section in the new look, on a dashboard, in the sidebar or on a cooler screen.</summary>
public partial class SectionView : UserControl
{
    /// <summary>Below this there is no room for bars: the 2-column sidebar (160 px) has none, the 3-column one (246 px) has.</summary>
    private const double NarrowWidth = 200;

    /// <summary>What a row keeps for the symbol, the shortest bar and the number before a long name may have the rest.</summary>
    private const double BesideLabel = 6 + 13 + 3 + 39 + 8 + 66;

    /// <summary>The usual sidebar's rows (3 columns). There a name gets as much as "System Fan #2" needs; what a wider one has more goes to longer names first.</summary>
    private static readonly double UsualWidth = (3 * Core.Dashboards.GridLayout.ColumnPitchPx) - Core.Dashboards.GridLayout.GapPx;

    /// <summary>The same without the number, with the least a bar may have beside a very long one ("100.5 of 128 GB").</summary>
    private const double BesideLabelAndNumber = 6 + 13 + 3 + 24;

    /// <summary>Shorter than this a name says nothing.</summary>
    private const double LeastLabel = 56;

    public static readonly DependencyProperty IsPlainProperty = DependencyProperty.Register(
        nameof(IsPlain), typeof(bool), typeof(SectionView), new PropertyMetadata(false));

    public static readonly DependencyProperty ShowsRepairsProperty = DependencyProperty.Register(
        nameof(ShowsRepairs), typeof(bool), typeof(SectionView), new PropertyMetadata(true));

    public static readonly DependencyProperty IsNarrowProperty = DependencyProperty.Register(
        nameof(IsNarrow), typeof(bool), typeof(SectionView), new PropertyMetadata(false));

    public static readonly DependencyProperty SharesColumnsProperty = DependencyProperty.Register(
        nameof(SharesColumns), typeof(bool), typeof(SectionView), new PropertyMetadata(false, (d, _) => ((SectionView)d).Share()));

    public static readonly DependencyProperty LabelRoomProperty = DependencyProperty.Register(
        nameof(LabelRoom), typeof(double), typeof(SectionView), new PropertyMetadata(double.PositiveInfinity));

    public SectionView()
    {
        InitializeComponent();
        Body.SizeChanged += (_, e) =>
        {
            if (e.WidthChanged)
            {
                Fit();
            }
        };

        LongestName.SizeChanged += (_, _) => Fit(); // another font
        BarNumbers.SizeChanged += (_, _) => Fit(); // it never depends on the names, so this ends
    }

    /// <summary>Without the skin's tile frame: the sidebar.</summary>
    public bool IsPlain
    {
        get => (bool)GetValue(IsPlainProperty);
        set => SetValue(IsPlainProperty, value);
    }

    /// <summary>Offers a button for a missing device (nobody can click on a cooler screen).</summary>
    public bool ShowsRepairs
    {
        get => (bool)GetValue(ShowsRepairsProperty);
        set => SetValue(ShowsRepairsProperty, value);
    }

    /// <summary>Too narrow for bars.</summary>
    public bool IsNarrow
    {
        get => (bool)GetValue(IsNarrowProperty);
        set => SetValue(IsNarrowProperty, value);
    }

    /// <summary>The columns are the same in all sections around it (the sidebar), not only in this one: its bars start and end where theirs do.</summary>
    public bool SharesColumns
    {
        get => (bool)GetValue(SharesColumnsProperty);
        set => SetValue(SharesColumnsProperty, value);
    }

    /// <summary>The most a row's name may take; a longer one ends in "…" and is in its tooltip.</summary>
    public double LabelRoom
    {
        get => (double)GetValue(LabelRoomProperty);
        set => SetValue(LabelRoomProperty, value);
    }

    /// <summary>Without a scope of its own the sections use the one around them.</summary>
    private void Share()
    {
        Grid.SetIsSharedSizeScope(Body, !SharesColumns);
        Fit();
    }

    /// <summary>From the width the rows get, the font and the room kept for the numbers, never from what a row shows at the moment.</summary>
    private void Fit()
    {
        var width = Body.ActualWidth;
        if (width <= 0)
        {
            return; // not laid out yet
        }

        IsNarrow = width < NarrowWidth;
        var most = Math.Max(LeastLabel, Math.Min(width - BesideLabel, width - BesideLabelAndNumber - BarNumbers.ActualWidth));
        var usual = Math.Ceiling(LongestName.ActualWidth);
        LabelRoom = SharesColumns && usual > 0 ? Math.Min(most, usual + Math.Max(0, width - UsualWidth)) : most;
    }

    private void Choose_Click(object sender, RoutedEventArgs e)
    {
        for (DependencyObject? parent = this; parent is not null; parent = VisualTreeHelper.GetParent(parent))
        {
            if (parent is DashboardCanvas canvas)
            {
                canvas.ChooseDevice((Button)sender);
                return;
            }
        }
    }
}
