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

    public DataTemplate? Numbers { get; set; }

    public override DataTemplate? SelectTemplate(object item, DependencyObject container) => (item as SectionLookRow)?.Kind switch
    {
        SectionRowKind.Heading => Heading,
        SectionRowKind.Bar => Bar,
        SectionRowKind.Numbers => Numbers,
        _ => null,
    };
}

/// <summary>A hardware section in the new look, on a dashboard, in the sidebar or on a cooler screen.</summary>
public partial class SectionView : UserControl
{
    /// <summary>Below this there is no room for bars: the 2-column sidebar (160 px) has none, the 3-column one (246 px) has.</summary>
    private const double NarrowWidth = 200;

    /// <summary>What a row keeps for the symbol, the shortest bar and the number before a long name may have the rest.</summary>
    private const double BesideLabel = 13 + 3 + 39 + 8 + 66;

    /// <summary>What a column of peaks takes ("peak 1,259").</summary>
    private const double PeakColumn = 66;

    /// <summary>Shorter than this a name says nothing.</summary>
    private const double LeastLabel = 56;

    public static readonly DependencyProperty IsPlainProperty = DependencyProperty.Register(
        nameof(IsPlain), typeof(bool), typeof(SectionView), new PropertyMetadata(false));

    public static readonly DependencyProperty ShowsRepairsProperty = DependencyProperty.Register(
        nameof(ShowsRepairs), typeof(bool), typeof(SectionView), new PropertyMetadata(true));

    public static readonly DependencyProperty IsNarrowProperty = DependencyProperty.Register(
        nameof(IsNarrow), typeof(bool), typeof(SectionView), new PropertyMetadata(false));

    public static readonly DependencyProperty LabelRoomProperty = DependencyProperty.Register(
        nameof(LabelRoom), typeof(double), typeof(SectionView), new PropertyMetadata(double.PositiveInfinity));

    public SectionView()
    {
        InitializeComponent();
        Body.SizeChanged += (_, e) =>
        {
            if (e.WidthChanged)
            {
                Fit(e.NewSize.Width);
            }
        };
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

    /// <summary>The most a row's name may take; a longer one ends in "…" and is in its tooltip.</summary>
    public double LabelRoom
    {
        get => (double)GetValue(LabelRoomProperty);
        set => SetValue(LabelRoomProperty, value);
    }

    /// <summary>From the width the rows get, which never depends on what they show.</summary>
    private void Fit(double width)
    {
        IsNarrow = width < NarrowWidth;
        LabelRoom = Math.Max(LeastLabel, width - BesideLabel - ((DataContext as TileViewModel)?.Section?.Look.Rows.Any(r => r.HasPeak) == true ? PeakColumn : 0));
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
