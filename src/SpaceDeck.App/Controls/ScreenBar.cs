using System.Windows;
using System.Windows.Media;
using SpaceDeck.Core.Readings;

namespace SpaceDeck.App.Controls;

/// <summary>
/// The bar under a number on a cooler screen: a line, a thicker lit part, and one mark where the limit is. Past the limit
/// the bar is cut open at the mark, so that both the limit and how far it was passed stay visible.
/// </summary>
public sealed class ScreenBar : FrameworkElement
{
    /// <summary>The reading's place, 0–1; NaN = no reading.</summary>
    public static readonly DependencyProperty PositionProperty = Register(nameof(Position), double.NaN);

    /// <summary>The limit's place, 0–1; NaN = none.</summary>
    public static readonly DependencyProperty MarkProperty = Register(nameof(Mark), double.NaN);

    public static readonly DependencyProperty StateProperty = Register(nameof(State), BarState.Normal);
    public static readonly DependencyProperty LineHeightProperty = Register(nameof(LineHeight), 4d);
    public static readonly DependencyProperty BarHeightProperty = Register(nameof(BarHeight), 12d);
    public static readonly DependencyProperty CriticalHeightProperty = Register(nameof(CriticalHeight), 20d);
    public static readonly DependencyProperty FillProperty = Register<Brush?>(nameof(Fill), null);

    private static readonly DependencyProperty TrackProperty = Register<Brush?>("Track", null);
    private static readonly DependencyProperty InkProperty = Register<Brush?>("Ink", null);
    private static readonly DependencyProperty FullLoadProperty = Register<Brush?>("FullLoad", null);
    private static readonly DependencyProperty WarningProperty = Register<Brush?>("Warning", null);
    private static readonly DependencyProperty CriticalProperty = Register<Brush?>("Critical", null);

    public ScreenBar()
    {
        SetResourceReference(TrackProperty, "Skin.Track");
        SetResourceReference(InkProperty, "Skin.Text");
        SetResourceReference(FullLoadProperty, "Skin.FullLoad.Quiet");
        SetResourceReference(WarningProperty, "Skin.Warning");
        SetResourceReference(CriticalProperty, "Skin.Critical");
    }

    public double Position
    {
        get => (double)GetValue(PositionProperty);
        set => SetValue(PositionProperty, value);
    }

    public double Mark
    {
        get => (double)GetValue(MarkProperty);
        set => SetValue(MarkProperty, value);
    }

    public BarState State
    {
        get => (BarState)GetValue(StateProperty);
        set => SetValue(StateProperty, value);
    }

    public double LineHeight
    {
        get => (double)GetValue(LineHeightProperty);
        set => SetValue(LineHeightProperty, value);
    }

    public double BarHeight
    {
        get => (double)GetValue(BarHeightProperty);
        set => SetValue(BarHeightProperty, value);
    }

    public double CriticalHeight
    {
        get => (double)GetValue(CriticalHeightProperty);
        set => SetValue(CriticalHeightProperty, value);
    }

    public Brush? Fill
    {
        get => (Brush?)GetValue(FillProperty);
        set => SetValue(FillProperty, value);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var width = ActualWidth;
        if (width <= 0 || ActualHeight <= 0)
        {
            return;
        }

        var mark = LineHeight; // the mark is as wide as the line is high
        var filled = double.IsNaN(Position) ? 0 : Math.Clamp(Position, 0, 1) * width;
        var brush = (Brush?)GetValue(State switch
        {
            BarState.Critical => CriticalProperty,
            BarState.Warning => WarningProperty,
            BarState.FullLoad => FullLoadProperty,
            _ => FillProperty,
        });
        var tall = State == BarState.Critical ? CriticalHeight : BarHeight;
        if (double.IsNaN(Mark) || width <= mark)
        {
            Draw(brush, 0, filled, tall);
            Draw((Brush?)GetValue(TrackProperty), filled, width, LineHeight);
            return;
        }

        var markX = Math.Clamp(Mark, 0, 1) * (width - mark);
        if (Position >= Mark)
        {
            // At least a mark's width of colour shows beyond the limit.
            filled = Math.Min(width, Math.Max(filled, markX + (2 * mark)));
            Draw(brush, 0, markX, tall);
            Draw(brush, markX + mark, filled, tall);
            Draw((Brush?)GetValue(TrackProperty), filled, width, LineHeight);
            return;
        }

        filled = Math.Min(filled, markX);
        Draw(brush, 0, filled, tall);
        Draw((Brush?)GetValue(TrackProperty), filled, width, LineHeight);
        Draw((Brush?)GetValue(InkProperty), markX, markX + mark, ActualHeight);

        void Draw(Brush? with, double from, double to, double high)
        {
            if (to > from)
            {
                var height = Math.Min(high, ActualHeight);
                dc.DrawRectangle(with, null, new Rect(from, (ActualHeight - height) / 2, to - from, height));
            }
        }
    }

    private static DependencyProperty Register<T>(string name, T value) => DependencyProperty.Register(name, typeof(T), typeof(ScreenBar),
        new FrameworkPropertyMetadata(value, FrameworkPropertyMetadataOptions.AffectsRender));
}
