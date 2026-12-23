using System.Windows;
using System.Windows.Media;
using SpaceDeck.Core.Readings;

namespace SpaceDeck.App.Controls;

/// <summary>What <see cref="Ruler"/> and <see cref="DeviationRuler"/> share: the state's colours and drawing in device pixels.</summary>
public abstract class RulerBase : AnimatedValueElement, IPixelGridElement
{
    public static readonly DependencyProperty StateProperty = DependencyProperty.Register(
        nameof(State), typeof(BarState), typeof(RulerBase),
        new FrameworkPropertyMetadata(BarState.Normal, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FullLoadFillProperty = RegisterBrush(nameof(FullLoadFill), Brushes.Blue);

    public static readonly DependencyProperty WarningFillProperty = RegisterBrush(nameof(WarningFill), Brushes.Orange);

    public static readonly DependencyProperty CriticalFillProperty = RegisterBrush(nameof(CriticalFill), Brushes.Red);

    static RulerBase() =>
        MaximumProperty.OverrideMetadata(typeof(RulerBase), new FrameworkPropertyMetadata(1d, FrameworkPropertyMetadataOptions.AffectsRender));

    protected RulerBase()
    {
        SetResourceReference(FillProperty, "Skin.Fill");
        SetResourceReference(TrackProperty, "Skin.Track");
        SetResourceReference(FullLoadFillProperty, "Skin.FullLoad");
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

    double IPixelGridElement.DrawnUnit => _drawnUnit;

    private double _drawnUnit;

    protected Brush BrushOf(BarState state) => state switch
    {
        BarState.Critical => CriticalFill,
        BarState.Warning => WarningFill,
        BarState.FullLoad => FullLoadFill,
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

    private protected static DependencyProperty RegisterBrush(string name, Brush fallback) => DependencyProperty.Register(
        name, typeof(Brush), typeof(RulerBase), new FrameworkPropertyMetadata(fallback, FrameworkPropertyMetadataOptions.AffectsRender));
}

/// <summary>
/// The new look's bar: a 2 px line for the whole scale with a tick at its end, the reading as a 6 px bar on it (10 px when
/// critical, so the state doesn't show by colour alone) and one mark for the limit, which never moves.
/// <see cref="AnimatedValueElement.Value"/> is the reading's share of the scale (<see cref="ReadingScale.PositionOf"/>).
/// </summary>
public sealed class Ruler : RulerBase
{
    /// <summary>Past the limit, at least this much bar shows beyond the mark.</summary>
    private const double Beyond = 4;

    public static readonly DependencyProperty MarkProperty = DependencyProperty.Register(
        nameof(Mark), typeof(double), typeof(Ruler),
        new FrameworkPropertyMetadata(double.NaN, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty MarkBrushProperty = DependencyProperty.Register(
        nameof(MarkBrush), typeof(Brush), typeof(Ruler),
        new FrameworkPropertyMetadata(Brushes.Black, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty CriticalThicknessProperty = DependencyProperty.Register(
        nameof(CriticalThickness), typeof(double), typeof(Ruler),
        new FrameworkPropertyMetadata(10d, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty TopOnlyProperty = DependencyProperty.Register(
        nameof(TopOnly), typeof(bool), typeof(Ruler),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty WarnFromProperty = DependencyProperty.Register(
        nameof(WarnFrom), typeof(double), typeof(Ruler),
        new FrameworkPropertyMetadata(0.8, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty CriticalFromProperty = DependencyProperty.Register(
        nameof(CriticalFrom), typeof(double), typeof(Ruler),
        new FrameworkPropertyMetadata(0.9, FrameworkPropertyMetadataOptions.AffectsRender));

    static Ruler() => ThicknessProperty.OverrideMetadata(typeof(Ruler), new FrameworkPropertyMetadata(
        6d, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsMeasure));

    public Ruler() => SetResourceReference(MarkBrushProperty, "Skin.Text");

    /// <summary>The limit's share of the scale (<see cref="ReadingScale.Mark"/>); NaN = no mark.</summary>
    public double Mark
    {
        get => (double)GetValue(MarkProperty);
        set => SetValue(MarkProperty, value);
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

    /// <summary>Only the bar's top end shows the state (<see cref="BarDecision.TopOnly"/>): what lies past the shares below.</summary>
    public bool TopOnly
    {
        get => (bool)GetValue(TopOnlyProperty);
        set => SetValue(TopOnlyProperty, value);
    }

    /// <summary>With <see cref="TopOnly"/>: the share of the scale from which the warning colour starts.</summary>
    public double WarnFrom
    {
        get => (double)GetValue(WarnFromProperty);
        set => SetValue(WarnFromProperty, value);
    }

    /// <summary>With <see cref="TopOnly"/>: the share from which the critical colour (or full load) starts.</summary>
    public double CriticalFrom
    {
        get => (double)GetValue(CriticalFromProperty);
        set => SetValue(CriticalFromProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 100 : 0, Math.Max(Thickness, CriticalThickness));

    protected override void Draw(DrawingContext dc, int width, int middle, double unit)
    {
        var markWidth = PixelGrid.Even(2, unit);
        var geometry = RulerGeometry.Of(width, markWidth, Math.Max(4, (int)Math.Round(Beyond * unit)), Fraction, Mark,
            new BarDecision(State, TopOnly), WarnFrom, CriticalFrom);
        var barHeight = PixelGrid.Even(State == BarState.Critical ? CriticalThickness : Thickness, unit);

        // The line shows in the slit where the mark cuts the bar, so it is cut there too.
        var line = PixelGrid.Even(2, unit);
        var slit = geometry is { IsPast: true, Mark: { } at } ? at : width;
        Box(dc, Track, 0, slit, middle, line);
        Box(dc, Track, slit + markWidth, width, middle, line);
        Box(dc, Track, Math.Max(0, width - line), width, middle, PixelGrid.Even(8, unit));

        foreach (var piece in geometry.Bar)
        {
            Box(dc, BrushOf(piece.State), piece.From, piece.To, middle, barHeight);
        }

        if (geometry.Mark is not { } mark)
        {
            return;
        }

        if (!geometry.IsPast)
        {
            Box(dc, MarkBrush, mark, mark + markWidth, middle, PixelGrid.Even(14, unit));
            return;
        }

        var tick = Math.Max(3, (int)Math.Round(4 * unit));
        var reach = (barHeight / 2) + Math.Max(1, (int)Math.Round(unit));
        dc.DrawRectangle(MarkBrush, null, new Rect(mark, middle - reach - tick, markWidth, tick));
        dc.DrawRectangle(MarkBrush, null, new Rect(mark, middle + reach, markWidth, tick));
    }
}

/// <summary>
/// The new look's scale for a voltage: a line from −8 % to +8 % of its nominal value and a marker at the reading.
/// <see cref="AnimatedValueElement.Value"/> is the share of that scale, 0.5 = nominal (<see cref="ReadingScale.PositionOf"/>).
/// </summary>
public sealed class DeviationRuler : RulerBase
{
    private const double MarkerHeight = 14;

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 100 : 0, MarkerHeight);

    protected override void Draw(DrawingContext dc, int width, int middle, double unit)
    {
        var line = PixelGrid.Even(2, unit);
        var tick = PixelGrid.Even(8, unit);
        Box(dc, Track, 0, width, middle, line);
        Box(dc, Track, 0, Math.Min(line, width), middle, tick);
        Box(dc, Track, Math.Max(0, width - line), width, middle, tick);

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
