using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using SpaceDeck.App.Themes;
using SpaceDeck.App.ViewModels;
using SpaceDeck.Core.Dashboards;

namespace SpaceDeck.App.Views;

/// <summary>A section as a dashboard group for one part of the PC (<see cref="PartLook"/>).</summary>
public partial class PartView : UserControl
{
    public static readonly DependencyProperty IsPlainProperty = DependencyProperty.Register(
        nameof(IsPlain), typeof(bool), typeof(PartView), new PropertyMetadata(false));

    public static readonly DependencyProperty ShowsRepairsProperty = DependencyProperty.Register(
        nameof(ShowsRepairs), typeof(bool), typeof(PartView), new PropertyMetadata(true));

    private static readonly DependencyPropertyKey SizesKey = ReadOnly(nameof(Sizes), PartFit.For(492, default));
    private static readonly DependencyPropertyKey BigMarginKey = ReadOnly(nameof(BigMargin), new Thickness(0, 0, 24, 12));
    private static readonly DependencyPropertyKey BigOverhangKey = ReadOnly(nameof(BigOverhang), new Thickness(0, 6, -24, 0));
    private static readonly DependencyPropertyKey CoreNumberWidthKey = ReadOnly(nameof(CoreNumberWidth), 18d);
    private static readonly DependencyPropertyKey CoreTextWidthKey = ReadOnly(nameof(CoreTextWidth), 28d);
    private static readonly DependencyPropertyKey HeadingNoteKey = ReadOnly(nameof(HeadingNote), "");
    private static readonly DependencyPropertyKey HasPeakHeadingKey = ReadOnly(nameof(HasPeakHeading), false);

    public static readonly DependencyProperty SizesProperty = SizesKey.DependencyProperty;
    public static readonly DependencyProperty BigMarginProperty = BigMarginKey.DependencyProperty;
    public static readonly DependencyProperty BigOverhangProperty = BigOverhangKey.DependencyProperty;
    public static readonly DependencyProperty CoreNumberWidthProperty = CoreNumberWidthKey.DependencyProperty;
    public static readonly DependencyProperty CoreTextWidthProperty = CoreTextWidthKey.DependencyProperty;
    public static readonly DependencyProperty HeadingNoteProperty = HeadingNoteKey.DependencyProperty;
    public static readonly DependencyProperty HasPeakHeadingProperty = HasPeakHeadingKey.DependencyProperty;

    public PartView()
    {
        InitializeComponent();
        Body.SizeChanged += (_, e) =>
        {
            if (e.WidthChanged)
            {
                Fit();
            }
        };
        DataContextChanged += (_, e) =>
        {
            // The rows of Cooling and the scale's note (its unit) can change while the tile stays. Weak: the tile outlives views.
            if ((e.OldValue as TileViewModel)?.Section?.Part is { } old)
            {
                PropertyChangedEventManager.RemoveHandler(old, OnPartChanged, string.Empty);
            }

            if ((e.NewValue as TileViewModel)?.Section?.Part is { } part)
            {
                PropertyChangedEventManager.AddHandler(part, OnPartChanged, string.Empty);
            }

            Fit();
        };
    }

    private void OnPartChanged(object? sender, PropertyChangedEventArgs e)
    {
        // The worst state can change with every reading and decides no size.
        if (e.PropertyName != nameof(PartLook.State))
        {
            Fit();
        }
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

    public PartFit Sizes => (PartFit)GetValue(SizesProperty);

    /// <summary>The space after and below each big number; the list reaches out by it, so the last one ends with the rows.</summary>
    public Thickness BigMargin => (Thickness)GetValue(BigMarginProperty);

    public Thickness BigOverhang => (Thickness)GetValue(BigOverhangProperty);

    public double CoreNumberWidth => (double)GetValue(CoreNumberWidthProperty);

    /// <summary>Holds a core's symbol in its place: the room of three digits, or of a clock where there are no temperatures.</summary>
    public double CoreTextWidth => (double)GetValue(CoreTextWidthProperty);

    /// <summary>The device and what the bars have in common, after the heading.</summary>
    public string HeadingNote => (string)GetValue(HeadingNoteProperty);

    /// <summary>The peaks stand alone in their column, so it has a heading.</summary>
    public bool HasPeakHeading => (bool)GetValue(HasPeakHeadingProperty);

    /// <summary>From the width it gets and what it lists, which never depend on the readings.</summary>
    private void Fit()
    {
        if (DataContext is not TileViewModel { Section.Part: { } part } || Body.ActualWidth <= 0)
        {
            return;
        }

        var text = SkinManager.Double("Skin.Size.Body", 14) / 14;
        var number = Math.Ceiling(18 * SkinManager.Double("Skin.Size.Small", 12) / 12);
        var cores = part.CoreGroups.SelectMany(g => g.Cores).ToList();
        var degrees = Math.Ceiling(WidthOf(cores.Count > 0 && cores.All(c => c.Temperature is null) ? "5,888" : "212°"));
        var content = new PartContent(part.Big.Count, cores.Count > 0, part.Rows.Any(r => r.ShowsBar), part.ScaleNote.Length > 0);
        var sizes = PartFit.For(Body.ActualWidth, content, Math.Min(48, Math.Round(SkinManager.Double("Skin.Size.Hero", 52) * 0.85)), number + degrees + 12, text);

        SetValue(CoreNumberWidthKey, number);
        SetValue(CoreTextWidthKey, degrees);
        SetValue(BigMarginKey, new Thickness(0, 0, sizes.BigGap, sizes.BigBottom));
        SetValue(BigOverhangKey, part.Big.Count == 0 ? default : new Thickness(0, sizes.BigTop, -sizes.BigGap, 0));
        SetValue(HasPeakHeadingKey, sizes is { HasPeaks: true, IsWide: false } && (cores.Count > 0 || part.Rows.Any(r => r.ShowsPeak)));
        string[] notes = [.. new[] { part.DeviceName, part.ScaleNote }.Where(n => n.Length > 0)];
        SetValue(HeadingNoteKey, string.Concat(notes.Select(n => "\u2002" + n)));
        HeadingText.ToolTip = string.Join(", ", notes.Prepend(part.PartName));
        if (sizes != Sizes)
        {
            SetValue(SizesKey, sizes); // an equal one is another object: every row would bind to it again
        }
    }

    private double WidthOf(string text)
    {
        var body = TryFindResource("Skin.Font.Body") as FontFamily ?? FontFamily;
        var strong = TryFindResource("Skin.Weight.Strong") is FontWeight weight ? weight : FontWeights.SemiBold;
        // A text block, as the cores have: FormattedText can't have tabular digits, and Segoe UI's "1" is narrower without them.
        var block = new TextBlock { Text = text, FontFamily = body, FontWeight = strong, FontSize = SkinManager.Double("Skin.Size.Row", 13) };
        Typography.SetNumeralAlignment(block, FontNumeralAlignment.Tabular);
        TextOptions.SetTextFormattingMode(block, TextOptions.GetTextFormattingMode(this));
        block.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return block.DesiredSize.Width;
    }

    /// <summary>With nothing to scroll here the wheel is the page's: these groups fill most of a dashboard.</summary>
    private void OnWheel(object sender, MouseWheelEventArgs e)
    {
        if (Scroller.ScrollableHeight > 0 || VisualTreeHelper.GetParent(this) is not UIElement parent)
        {
            return;
        }

        e.Handled = true;
        parent.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent, Source = this });
    }

    private static DependencyPropertyKey ReadOnly<T>(string name, T value) =>
        DependencyProperty.RegisterReadOnly(name, typeof(T), typeof(PartView), new PropertyMetadata(value));
}

/// <summary>"Peak 1.242" as it stands in a row: "peak 1.242"; with the parameter "bare" just "1.242", under a heading.</summary>
public sealed class PeakWordsConverter : IValueConverter
{
    private const string Word = "Peak ";

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is not string text || !text.StartsWith(Word, StringComparison.OrdinalIgnoreCase) ? value ?? ""
        : parameter is "bare" ? text[Word.Length..]
        : "peak " + text[Word.Length..];

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}
