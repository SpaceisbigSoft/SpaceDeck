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

    /// <summary>Two numbers' columns, and three.</summary>
    public DataTemplate? Two { get; set; }

    public DataTemplate? Three { get; set; }

    public override DataTemplate? SelectTemplate(object item, DependencyObject container) => (item as SectionLookRow)?.Kind switch
    {
        SectionRowKind.Heading => Heading,
        SectionRowKind.Bar => Bar,
        SectionRowKind.Numbers => ((SectionLookRow)item).ColumnCount switch { 1 => Number, 2 => Two, _ => Three },
        _ => null,
    };
}

/// <summary>A hardware section in the new look, on a dashboard, in the sidebar or on a cooler screen.</summary>
public partial class SectionView : UserControl
{
    /// <summary>Below this there is no room for bars: the 2-column sidebar (160 px) has none, the 3-column one (246 px) has.</summary>
    private const double NarrowWidth = 200;

    /// <summary>What a row keeps for the symbol, the shortest bar and the number before a long name may have the rest.</summary>
    private const double BesideLabel = 6 + 13 + 3 + 39 + 8 + 66;

    /// <summary>What a row of numbers keeps beside its name and them: the symbol with its space, and the space before each number.</summary>
    private const double BesideNumbers = 6 + 13;

    private const double NumberGap = 8;

    /// <summary>The usual sidebar's rows (3 columns). There a name gets as much as "System Fan #2" needs; what a wider one has more goes to longer names first.</summary>
    private static readonly double UsualWidth = (3 * Core.Dashboards.GridLayout.ColumnPitchPx) - Core.Dashboards.GridLayout.GapPx;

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

    public static readonly DependencyProperty NumberRoomProperty = DependencyProperty.Register(
        nameof(NumberRoom), typeof(int), typeof(SectionView), new PropertyMetadata(3));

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

        // Another font or text size; never a reading.
        LongestName.SizeChanged += (_, _) => Fit();
        TwoNumbers.SizeChanged += (_, _) => Fit();
        ThirdNumber.SizeChanged += (_, _) => Fit();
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

    /// <summary>How many numbers have room beside the names' whole column; a row with more takes the room from its own name.</summary>
    public int NumberRoom
    {
        get => (int)GetValue(NumberRoomProperty);
        set => SetValue(NumberRoomProperty, value);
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

    /// <summary>From the width the rows get and the font, never from what they show.</summary>
    private void Fit()
    {
        var width = Body.ActualWidth;
        if (width <= 0)
        {
            return; // not laid out yet
        }

        IsNarrow = width < NarrowWidth;
        var most = Math.Max(LeastLabel, width - BesideLabel);
        var usual = Math.Ceiling(LongestName.ActualWidth);
        LabelRoom = SharesColumns && usual > 0 ? Math.Min(most, usual + Math.Max(0, width - UsualWidth)) : most;
        var two = Math.Min(LabelRoom, usual) + BesideNumbers + (2 * NumberGap) + TwoNumbers.ActualWidth;
        NumberRoom = width >= two + NumberGap + ThirdNumber.ActualWidth ? 3 : width >= two ? 2 : 1;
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
