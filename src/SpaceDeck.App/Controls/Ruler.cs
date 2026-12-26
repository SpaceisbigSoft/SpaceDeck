using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Media;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Readings;

namespace SpaceDeck.App.Controls;

/// <summary>What <see cref="Ruler"/> and <see cref="DeviationRuler"/> share: the state's colours and drawing in device pixels.</summary>
public abstract class RulerBase : AnimatedValueElement, IPixelGridElement
{
    public static readonly DependencyProperty StateProperty = DependencyProperty.Register(
        nameof(State), typeof(BarState), typeof(RulerBase),
        new FrameworkPropertyMetadata(BarState.Normal, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FullLoadFillProperty = RegisterBrush(nameof(FullLoadFill), Brushes.Blue);

    /// <summary><see cref="FullLoadFill"/> on dashboards (<see cref="FullLoadTone"/>).</summary>
    private static readonly DependencyProperty QuietFullLoadFillProperty = RegisterBrush("QuietFullLoadFill", Brushes.Blue);

    public static readonly DependencyProperty WarningFillProperty = RegisterBrush(nameof(WarningFill), Brushes.Orange);

    public static readonly DependencyProperty CriticalFillProperty = RegisterBrush(nameof(CriticalFill), Brushes.Red);

    static RulerBase() =>
        MaximumProperty.OverrideMetadata(typeof(RulerBase), new FrameworkPropertyMetadata(1d, FrameworkPropertyMetadataOptions.AffectsRender));

    protected RulerBase()
    {
        SetResourceReference(TrackProperty, "Skin.Track");
        SetResourceReference(FullLoadFillProperty, "Skin.FullLoad");
        SetResourceReference(QuietFullLoadFillProperty, "Skin.FullLoad.Quiet");
        SetResourceReference(WarningFillProperty, "Skin.Warning");
        SetResourceReference(CriticalFillProperty, "Skin.Critical");
        PixelGrid.Follow(this);
    }

    /// <summary>The bar's or marker's colour. <see cref="AnimatedValueElement.Fill"/> is the normal one.</summary>
    public BarState State
    {
        get => (BarState)GetValue(StateProperty);
        set => SetValue(StateProperty, value);
    }

    public Brush FullLoadFill
    {
        get => (Brush)GetValue(FullLoadFillProperty);
        set => SetValue(FullLoadFillProperty, value);
    }

    public Brush WarningFill
    {
        get => (Brush)GetValue(WarningFillProperty);
        set => SetValue(WarningFillProperty, value);
    }

    public Brush CriticalFill
    {
        get => (Brush)GetValue(CriticalFillProperty);
        set => SetValue(CriticalFillProperty, value);
    }

    protected override void OnInitialized(EventArgs e)
    {
        base.OnInitialized(e);
        SkinDefault.Follow(this, FillProperty, "Skin.Fill"); // a tile's own colour comes from its template
    }

    double IPixelGridElement.DrawnUnit => _drawnUnit;

    private double _drawnUnit;

    /// <summary>
    /// A straight bar: a processor's cores change by a degree every second, less than a pixel on their short bars, and easing
    /// that would redraw the whole window 30 times a second all day.
    /// </summary>
    protected override double TravelLength => ActualWidth;

    protected Brush BrushOf(BarState state) => state switch
    {
        BarState.Critical => CriticalFill,
        BarState.Warning => WarningFill,
        BarState.FullLoad => FullLoadTone.GetIsStrong(this) ? FullLoadFill : (Brush)GetValue(QuietFullLoadFillProperty),
        _ => Fill,
    };

    protected override void OnRender(DrawingContext dc)
    {
        _drawnUnit = PixelGrid.UnitOf(this);
        var width = (int)Math.Floor((ActualWidth * _drawnUnit) + 0.01);
        if (width < 1 || ActualHeight <= 0)
        {
            return;
        }

        PixelGrid.Begin(dc, _drawnUnit);
        Draw(dc, width, (int)Math.Round(ActualHeight * _drawnUnit / 2), _drawnUnit);
        PixelGrid.End(dc);
    }

    /// <summary>Draws in device pixels.</summary>
    /// <param name="middle">The line's middle, from the top.</param>
    protected abstract void Draw(DrawingContext dc, int width, int middle, double unit);

    /// <summary>A bar around the middle; <paramref name="height"/> is even (<see cref="PixelGrid.Even"/>).</summary>
    protected static void Box(DrawingContext dc, Brush brush, int from, int to, int middle, int height)
    {
        if (to > from)
        {
            dc.DrawRectangle(brush, null, new Rect(from, middle - (height / 2), to - from, height));
        }
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        PixelGrid.RedrawLater(this);
    }

    /// <summary>What a screen reader says for it (<see cref="RulerWords"/>); a view may give it a name of its own instead.</summary>
    protected abstract string Words { get; }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    /// <summary>Left out while there is nothing to say.</summary>
    private sealed class Peer(RulerBase owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Image;

        protected override string GetNameCore() => base.GetNameCore() is { Length: > 0 } own ? own : owner.Words;

        protected override bool IsControlElementCore() => GetNameCore().Length > 0;

        protected override bool IsContentElementCore() => GetNameCore().Length > 0;
    }

    private protected static DependencyProperty RegisterBrush(string name, Brush fallback) => DependencyProperty.Register(
        name, typeof(Brush), typeof(RulerBase), new FrameworkPropertyMetadata(fallback, FrameworkPropertyMetadataOptions.AffectsRender));
}

/// <summary>
/// The new look's bar: a 2 px line for the whole scale with a tick at its end, the reading as a 6 px bar on it (10 px when
/// critical, so the state doesn't show by colour alone) and a mark for each limit, which never moves.
/// <see cref="AnimatedValueElement.Value"/> is the reading's share of the scale (<see cref="ReadingScale.PositionOf"/>).
/// </summary>
public class Ruler : RulerBase
{
    /// <summary>Past the limit, at least this much bar shows beyond the mark.</summary>
    private const double Beyond = 4;

    public static readonly DependencyProperty MarkProperty = DependencyProperty.Register(
        nameof(Mark), typeof(double), typeof(Ruler),
        new FrameworkPropertyMetadata(double.NaN, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty CriticalMarkProperty = DependencyProperty.Register(
        nameof(CriticalMark), typeof(double), typeof(Ruler),
        new FrameworkPropertyMetadata(double.NaN, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty MarkBrushProperty = DependencyProperty.Register(
        nameof(MarkBrush), typeof(Brush), typeof(Ruler),
        new FrameworkPropertyMetadata(Brushes.Black, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty CriticalThicknessProperty = DependencyProperty.Register(
        nameof(CriticalThickness), typeof(double), typeof(Ruler),
        new FrameworkPropertyMetadata(10d, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsMeasure));

    static Ruler() => ThicknessProperty.OverrideMetadata(typeof(Ruler), new FrameworkPropertyMetadata(
        6d, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsMeasure));

    public Ruler() => SetResourceReference(MarkBrushProperty, "Skin.Text");

    /// <summary>The limit's share of the scale (<see cref="ReadingScale.Mark"/>); NaN = no mark.</summary>
    public double Mark
    {
        get => (double)GetValue(MarkProperty);
        set => SetValue(MarkProperty, value);
    }

    /// <summary>The critical limit's share of the scale (<see cref="ReadingScale.CriticalMark"/>); NaN = no second mark.</summary>
    public double CriticalMark
    {
        get => (double)GetValue(CriticalMarkProperty);
        set => SetValue(CriticalMarkProperty, value);
    }

    public Brush MarkBrush
    {
        get => (Brush)GetValue(MarkBrushProperty);
        set => SetValue(MarkBrushProperty, value);
    }

    public double CriticalThickness
    {
        get => (double)GetValue(CriticalThicknessProperty);
        set => SetValue(CriticalThicknessProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 100 : 0, Math.Max(Thickness, CriticalThickness));

    protected override string Words => RulerWords.Of(Value, Mark, critical: CriticalMark);

    /// <summary>The room a marker on the line takes (<see cref="PeakRuler"/>): the line is cut there. Empty = none.</summary>
    protected virtual RulerPiece MarkerAt(int width, RulerGeometry geometry, double unit) => default;

    /// <summary>Draws that marker; the limit's mark comes after it, on top.</summary>
    protected virtual void DrawMarker(DrawingContext dc, RulerPiece at, int middle, double unit)
    {
    }

    protected override void Draw(DrawingContext dc, int width, int middle, double unit)
    {
        var markWidth = PixelGrid.Even(2, unit);
        var geometry = RulerGeometry.Of(width, markWidth, Math.Max(4, (int)Math.Round(Beyond * unit)), Fraction, Mark, CriticalMark);
        var barHeight = PixelGrid.Even(State == BarState.Critical ? CriticalThickness : Thickness, unit);

        // The line shows in the slit where a mark cuts the bar, so it is cut there too.
        var line = PixelGrid.Even(2, unit);
        var slit = geometry is { IsPast: true, Mark: { } at } ? at : width;
        var secondSlit = geometry is { IsPastSecond: true, SecondMark: { } next } ? next : width;
        var marker = MarkerAt(width, geometry, unit);
        Line(0, slit);
        Line(slit + markWidth, secondSlit);
        Line(secondSlit + markWidth, width);
        Box(dc, Track, Math.Max(0, width - line), width, middle, PixelGrid.Even(8, unit));

        foreach (var piece in geometry.Bar)
        {
            Box(dc, BrushOf(State), piece.From, piece.To, middle, barHeight);
        }

        if (marker.To > marker.From)
        {
            DrawMarker(dc, marker, middle, unit);
        }

        LimitMark(geometry.Mark, geometry.IsPast);
        LimitMark(geometry.SecondMark, geometry.IsPastSecond);

        void LimitMark(int? place, bool isPast)
        {
            if (place is not { } mark)
            {
                return;
            }

            if (!isPast)
            {
                Box(dc, MarkBrush, mark, mark + markWidth, middle, PixelGrid.Even(14, unit));
                return;
            }

            var tick = Math.Max(3, (int)Math.Round(4 * unit));
            var reach = (barHeight / 2) + Math.Max(1, (int)Math.Round(unit));
            dc.DrawRectangle(MarkBrush, null, new Rect(mark, middle - reach - tick, markWidth, tick));
            dc.DrawRectangle(MarkBrush, null, new Rect(mark, middle + reach, markWidth, tick));
        }

        void Line(int from, int to)
        {
            if (marker.To <= marker.From)
            {
                Box(dc, Track, from, to, middle, line);
                return;
            }

            Box(dc, Track, from, Math.Min(to, marker.From), middle, line);
            Box(dc, Track, Math.Max(from, marker.To), to, middle, line);
        }
    }
}

/// <summary>
/// The new look's scale for a voltage: a line from −8 % to +8 % of its nominal value (−12 V: 15 %), thin ticks
/// where it warns (5 %; −12 V: 10 %) and a marker at the reading.
/// <see cref="AnimatedValueElement.Value"/> is the share of that scale, 0.5 = nominal (<see cref="ReadingScale.PositionOf"/>).
/// </summary>
public sealed class DeviationRuler : RulerBase
{
    private const double MarkerHeight = 14;

    public static readonly DependencyProperty ShowsNominalProperty = DependencyProperty.Register(
        nameof(ShowsNominal), typeof(bool), typeof(DeviationRuler),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>A thin tick at the nominal value, where no "0" is printed below the scale.</summary>
    public bool ShowsNominal
    {
        get => (bool)GetValue(ShowsNominalProperty);
        set => SetValue(ShowsNominalProperty, value);
    }

    public static readonly DependencyProperty NominalProperty = DependencyProperty.Register(
        nameof(Nominal), typeof(double), typeof(DeviationRuler),
        new FrameworkPropertyMetadata(12d, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>The rail's nominal voltage: it says how far the scale and the ticks reach (<see cref="VoltageRails.TolerancesOf"/>).</summary>
    public double Nominal
    {
        get => (double)GetValue(NominalProperty);
        set => SetValue(NominalProperty, value);
    }

    protected override string Words => RulerWords.OfDeviation(Value, Nominal);

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 100 : 0, MarkerHeight);

    protected override void Draw(DrawingContext dc, int width, int middle, double unit)
    {
        var line = PixelGrid.Even(2, unit);
        var tick = PixelGrid.Even(8, unit);
        Box(dc, Track, 0, width, middle, line);
        Box(dc, Track, 0, Math.Min(line, width), middle, tick);
        Box(dc, Track, Math.Max(0, width - line), width, middle, tick);
        if (ShowsNominal)
        {
            Box(dc, Track, width / 2, (width / 2) + PixelGrid.Whole(1, unit), middle, tick);
        }

        var (warning, critical) = VoltageRails.TolerancesOf(Nominal);
        var reach = (int)Math.Round(warning / critical * width / 2);
        var thin = PixelGrid.Whole(1, unit);
        Box(dc, Track, (width / 2) - reach, (width / 2) - reach + thin, middle, tick);
        Box(dc, Track, (width / 2) + reach - thin, (width / 2) + reach, middle, tick);

        var fraction = Fraction;
        var marker = PixelGrid.Even(4, unit);
        if (double.IsNaN(fraction) || width < marker)
        {
            return;
        }

        var from = Math.Clamp((int)Math.Round((fraction * width) - (marker / 2.0)), 0, width - marker);
        Box(dc, BrushOf(State), from, from + marker, middle, PixelGrid.Even(MarkerHeight, unit));
    }
}
