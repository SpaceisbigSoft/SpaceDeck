using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using SpaceDeck.App.Services;
using SpaceDeck.Core.Readings;

namespace SpaceDeck.App.Controls;

/// <summary>
/// What the Headroom style's track and ring share: a reading on a scale from zero, with its lowest and highest value and its
/// limits, all as shares of the scale (0–1, NaN = none). Set <see cref="Reading"/> and it follows that; or set the parts.
/// </summary>
public abstract class EnvelopeElement : AnimatedValueElement, IPixelGridElement
{
    public static readonly DependencyProperty ReadingProperty = DependencyProperty.Register(
        nameof(Reading), typeof(ReadingBar), typeof(EnvelopeElement),
        new FrameworkPropertyMetadata(null, (d, e) => ((EnvelopeElement)d).Follow(e.OldValue as ReadingBar, e.NewValue as ReadingBar)));

    public static readonly DependencyProperty StateProperty = Register(nameof(State), BarState.Normal);

    public static readonly DependencyProperty MarkProperty = Register(nameof(Mark), double.NaN);

    public static readonly DependencyProperty CriticalMarkProperty = Register(nameof(CriticalMark), double.NaN);

    public static readonly DependencyProperty LowPositionProperty = Register(nameof(LowPosition), double.NaN);

    public static readonly DependencyProperty PeakPositionProperty = Register(nameof(PeakPosition), double.NaN);

    public static readonly DependencyProperty LabelSizeProperty = Register(nameof(LabelSize), 12d);

    private static readonly DependencyProperty GroundBrushProperty = Register<Brush>("GroundBrush", Brushes.Black);
    private static readonly DependencyProperty EdgeBrushProperty = Register<Brush>("EdgeBrush", Brushes.Gray);
    private static readonly DependencyProperty SlitBrushProperty = Register<Brush>("SlitBrush", Brushes.Black);
    private static readonly DependencyProperty PeakBrushProperty = Register<Brush>("PeakBrush", Brushes.White);
    private static readonly DependencyProperty LabelBrushProperty = Register<Brush>("LabelBrush", Brushes.LightGray);
    private static readonly DependencyProperty FullLoadBrushProperty = Register<Brush>("FullLoadBrush", Brushes.RoyalBlue);
    private static readonly DependencyProperty WarningBrushProperty = Register<Brush>("WarningBrush", Brushes.Orange);
    private static readonly DependencyProperty WarningZoneProperty = Register<Brush>("WarningZone", Brushes.SaddleBrown);
    private static readonly DependencyProperty WarningTextBrushProperty = Register<Brush>("WarningTextBrush", Brushes.Khaki);
    private static readonly DependencyProperty CriticalBrushProperty = Register<Brush>("CriticalBrush", Brushes.Red);
    private static readonly DependencyProperty CriticalZoneProperty = Register<Brush>("CriticalZone", Brushes.DarkRed);

    private static readonly Typeface Face = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    static EnvelopeElement() =>
        MaximumProperty.OverrideMetadata(typeof(EnvelopeElement), new FrameworkPropertyMetadata(1d, FrameworkPropertyMetadataOptions.AffectsRender));

    protected EnvelopeElement()
    {
        SetResourceReference(GroundBrushProperty, "Headroom.Track");
        SetResourceReference(EdgeBrushProperty, "Headroom.TrackEdge");
        SetResourceReference(SlitBrushProperty, "Headroom.Background");
        SetResourceReference(PeakBrushProperty, "Headroom.Text");
        SetResourceReference(LabelBrushProperty, "Headroom.TextFaint");
        SetResourceReference(FullLoadBrushProperty, "Headroom.FullLoad");
        SetResourceReference(WarningBrushProperty, "Headroom.Warning");
        SetResourceReference(WarningZoneProperty, "Headroom.WarningZone");
        SetResourceReference(WarningTextBrushProperty, "Headroom.WarningText");
        SetResourceReference(CriticalBrushProperty, "Headroom.Critical");
        SetResourceReference(CriticalZoneProperty, "Headroom.CriticalZone");
        PixelGrid.Follow(this);
    }

    /// <summary>The reading to follow; it then sets everything else here.</summary>
    public ReadingBar? Reading
    {
        get => (ReadingBar?)GetValue(ReadingProperty);
        set => SetValue(ReadingProperty, value);
    }

    public BarState State
    {
        get => (BarState)GetValue(StateProperty);
        set => SetValue(StateProperty, value);
    }

    /// <summary>The first limit: the warning, or the critical one when there is no warning.</summary>
    public double Mark
    {
        get => (double)GetValue(MarkProperty);
        set => SetValue(MarkProperty, value);
    }

    public double CriticalMark
    {
        get => (double)GetValue(CriticalMarkProperty);
        set => SetValue(CriticalMarkProperty, value);
    }

    public double LowPosition
    {
        get => (double)GetValue(LowPositionProperty);
        set => SetValue(LowPositionProperty, value);
    }

    public double PeakPosition
    {
        get => (double)GetValue(PeakPositionProperty);
        set => SetValue(PeakPositionProperty, value);
    }

    public double LabelSize
    {
        get => (double)GetValue(LabelSizeProperty);
        set => SetValue(LabelSizeProperty, value);
    }

    double IPixelGridElement.DrawnUnit => DrawnUnit;

    /// <summary>Set in OnRender: device pixels per layout unit.</summary>
    protected double DrawnUnit { get; set; }

    /// <summary>The words for the scale of <see cref="Reading"/>.</summary>
    protected EnvelopeWords Words { get; private set; } = EnvelopeWords.None;

    protected Brush GroundBrush => (Brush)GetValue(GroundBrushProperty);

    protected Brush EdgeBrush => (Brush)GetValue(EdgeBrushProperty);

    protected Brush SlitBrush => (Brush)GetValue(SlitBrushProperty);

    protected Brush PeakBrush => (Brush)GetValue(PeakBrushProperty);

    protected Brush LabelBrush => (Brush)GetValue(LabelBrushProperty);

    protected Brush WarningBrush => (Brush)GetValue(WarningBrushProperty);

    protected Brush WarningZone => (Brush)GetValue(WarningZoneProperty);

    protected Brush WarningTextBrush => (Brush)GetValue(WarningTextBrushProperty);

    protected Brush CriticalBrush => (Brush)GetValue(CriticalBrushProperty);

    protected Brush CriticalZone => (Brush)GetValue(CriticalZoneProperty);

    protected Brush StateBrush => State switch
    {
        BarState.Critical => CriticalBrush,
        BarState.Warning => WarningBrush,
        BarState.FullLoad => (Brush)GetValue(FullLoadBrushProperty),
        _ => HeadroomScope.GetHue(this) ?? Fill,
    };

    protected static DependencyProperty Register<T>(string name, T fallback) => DependencyProperty.Register(
        name, typeof(T), typeof(EnvelopeElement), new FrameworkPropertyMetadata(fallback, FrameworkPropertyMetadataOptions.AffectsRender));

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        PixelGrid.RedrawLater(this);
        InvalidateVisual();
    }

    /// <summary>A text, made again only when it changed: the bar is drawn several times on its way to a new reading.</summary>
    protected FormattedText TextOf(ref FormattedText? made, string text, Brush brush, double size)
    {
        var pixels = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        if (made is null || made.Text != text || made.PixelsPerDip != pixels || made.MaxTextHeight != size * 2)
        {
            made = new FormattedText(text, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Face, size, brush, pixels)
            {
                MaxTextHeight = size * 2, // also remembers the size it was made for
            };
        }

        made.SetForegroundBrush(brush);
        return made;
    }

    private void Follow(ReadingBar? from, ReadingBar? to)
    {
        // Weakly: a tile's readings outlive the views that a look or layout change makes for them.
        if (from is not null)
        {
            PropertyChangedEventManager.RemoveHandler(from, OnReadingChanged, "");
        }

        if (to is null)
        {
            Words = EnvelopeWords.None;
            Value = Mark = CriticalMark = LowPosition = PeakPosition = double.NaN;
            State = BarState.Normal;
            InvalidateVisual();
            return;
        }

        PropertyChangedEventManager.AddHandler(to, OnReadingChanged, "");
        Take(to, null);
    }

    private void OnReadingChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (Reading is { } reading)
        {
            Take(reading, e.PropertyName);
        }
    }

    /// <param name="changed">The property that changed; null = take all.</param>
    private void Take(ReadingBar reading, string? changed)
    {
        switch (changed)
        {
            case nameof(ReadingBar.Position):
                Value = reading.Position;
                return;
            case nameof(ReadingBar.State):
                State = reading.State;
                return;
            case nameof(ReadingBar.LowPosition):
                LowPosition = reading.LowPosition;
                return;
            case nameof(ReadingBar.PeakPosition):
                PeakPosition = reading.PeakPosition;
                return;
            case null or nameof(ReadingBar.Mark) or nameof(ReadingBar.CriticalMark) or nameof(ReadingBar.IsDeviation) or nameof(ReadingBar.MinimumText)
                or nameof(ReadingBar.HalfText) or nameof(ReadingBar.MaximumText) or nameof(ReadingBar.Maximum) or nameof(ReadingBar.ShortLimitText):
                Mark = reading.Mark;
                CriticalMark = reading.CriticalMark;
                Words = EnvelopeWords.Of(reading);
                InvalidateVisual();
                break;
            default:
                return;
        }

        if (changed is null)
        {
            Value = reading.Position;
            State = reading.State;
            LowPosition = reading.LowPosition;
            PeakPosition = reading.PeakPosition;
        }
    }
}
