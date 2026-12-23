using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using SpaceDeck.App.Services;
using SpaceDeck.App.ViewModels;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Readings;

namespace SpaceDeck.App.Controls;

/// <summary>
/// Every core of a processor as a column from zero to its temperature, with a white line at its highest and the processor's
/// limits across. Any number of cores; the kinds stand apart and are named below.
/// </summary>
public sealed class HeadroomCoreChart : EnvelopeElement
{
    public static readonly DependencyProperty GroupsProperty = DependencyProperty.Register(
        nameof(Groups), typeof(IReadOnlyList<HeadroomCores>), typeof(HeadroomCoreChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, e) => ((HeadroomCoreChart)d).Follow(e.OldValue as IReadOnlyList<HeadroomCores>, e.NewValue as IReadOnlyList<HeadroomCores>)));

    public static readonly DependencyProperty SecondHueProperty = DependencyProperty.Register(
        nameof(SecondHue), typeof(Brush), typeof(HeadroomCoreChart), new FrameworkPropertyMetadata(Brushes.Plum, FrameworkPropertyMetadataOptions.AffectsRender));

    private readonly Dictionary<(string Text, Brush Brush, double Pixels), FormattedText> _texts = [];

    public HeadroomCoreChart() => SetResourceReference(SecondHueProperty, "Headroom.ECore");

    public IReadOnlyList<HeadroomCores>? Groups
    {
        get => (IReadOnlyList<HeadroomCores>?)GetValue(GroupsProperty);
        set => SetValue(GroupsProperty, value);
    }

    /// <summary>The E-cores' colour.</summary>
    public Brush SecondHue
    {
        get => (Brush)GetValue(SecondHueProperty);
        set => SetValue(SecondHueProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 200 : 0, double.IsInfinity(availableSize.Height) ? 94 : 0);

    protected override void OnRender(DrawingContext drawingContext)
    {
        DrawnUnit = PixelGrid.UnitOf(this);
        var unit = DrawnUnit;
        var groups = (Groups ?? []).Select(g => (Group: g, Bars: g.Cores.Where(c => c.Temperature is not null).ToList())).Where(g => g.Bars.Count > 0).ToList();
        if (groups.Count == 0 || groups[0].Bars[0].Temperature is not { } scale || !double.IsFinite(scale.Maximum))
        {
            return;
        }

        var words = EnvelopeWords.Of(scale);
        var degrees = scale.Format((float)scale.Minimum);
        var zero = Text(Bare(degrees), LabelBrush);
        var half = Text(Bare(scale.Format((float)((scale.Minimum + scale.Maximum) / 2))), LabelBrush);
        var limitText = words.Warning.Length == 0 ? null : Text(words.Warning[(words.Warning.IndexOf(' ', StringComparison.Ordinal) + 1)..], words.IsCriticalOnly ? CriticalBrush : WarningTextBrush);
        var column = Math.Ceiling(Math.Max(zero.Width, Math.Max(half.Width, limitText?.Width ?? 0))) + 6;
        var width = (int)Math.Floor((ActualWidth - column) * unit);
        var top = (int)Math.Round(7 * unit);
        var height = (int)Math.Floor((ActualHeight - 16) * unit) - top;
        var cores = groups.Sum(g => g.Bars.Count);
        if (width < cores * 2 || height < 10)
        {
            return;
        }

        int Y(double share) => top + height - (int)Math.Round(Math.Clamp(share, 0, 1) * height);
        var line = PixelGrid.Whole(1, unit);
        PixelGrid.PushCorner(drawingContext);
        drawingContext.PushTransform(new TranslateTransform(Math.Round(column * unit) / unit, 0));
        drawingContext.PushTransform(new ScaleTransform(1 / unit, 1 / unit));
        void Box(Brush brush, int left, int from, int boxWidth, int to) => drawingContext.DrawRectangle(brush, null, new Rect(left, from, Math.Max(1, boxWidth), Math.Max(0, to - from)));

        Box(EdgeBrush, 0, top - line, width, top + height + line);
        Box(GroundBrush, line, top, width - (2 * line), top + height);
        if (double.IsFinite(scale.Mark))
        {
            Box(words.IsCriticalOnly ? CriticalZone : WarningZone, line, top, width - (2 * line), Y(scale.Mark));
        }

        if (double.IsFinite(scale.CriticalMark))
        {
            Box(CriticalZone, line, top, width - (2 * line), Y(scale.CriticalMark));
        }

        Box(EdgeBrush, line, Y(0.5), width - (2 * line), Y(0.5) + line);

        // Every core gets the same room, and the kinds stand one core's room apart.
        var room = (width - (2.0 * line)) / (cores + groups.Count - 1);
        var bar = Math.Max(1, (int)Math.Round(room * 0.68));
        var place = 0.0;
        var names = new List<(HeadroomCores Group, double Middle, double Width, Brush Brush)>();
        foreach (var (group, bars) in groups)
        {
            var hue = group.IsSecond ? SecondHue : HeadroomScope.GetHue(this) ?? Fill;
            names.Add((group, (place + (bars.Count / 2.0)) * room / unit, bars.Count * room / unit, hue));
            foreach (var core in bars)
            {
                var reading = core.Temperature!;
                var left = line + (int)Math.Round((place + 0.5) * room) - (bar / 2);
                place++;
                if (double.IsFinite(reading.Position))
                {
                    Box(reading.State switch { BarState.Critical => CriticalBrush, BarState.Warning => WarningBrush, _ => hue }, left, Y(reading.Position), bar, top + height);
                    if (reading.State is BarState.Warning or BarState.Critical)
                    {
                        // The symbol stands in the column's foot, so the colour isn't alone and nothing is covered.
                        var size = Math.Min(bar, 11 * unit);
                        StateMark.Draw(drawingContext, reading.State == BarState.Critical ? AlertLevel.Critical : AlertLevel.Warning, SlitBrush,
                            new Point(left + ((bar - size) / 2), top + height - size - (2 * line)), size);
                    }
                }

                if (double.IsFinite(reading.PeakPosition))
                {
                    var peak = Y(reading.PeakPosition);
                    if (double.IsFinite(reading.Position))
                    {
                        Box(LabelBrush, left + (bar / 2), peak, line, Y(reading.Position));
                    }

                    Box(PeakBrush, left, peak, bar, peak + PixelGrid.Whole(2, unit));
                }
            }

            place++; // the gap
        }

        // Over the columns, so one that reaches a limit is seen to.
        Limit(scale.Mark, words.IsCriticalOnly ? CriticalBrush : WarningBrush);
        Limit(scale.CriticalMark, CriticalBrush);
        drawingContext.Pop();

        foreach (var (group, middle, share, brush) in names)
        {
            var name = Text(group.Name, brush);
            if (name.Width <= share + 6)
            {
                drawingContext.DrawText(name, new Point(Math.Max(0, middle - (name.Width / 2)), ((top + height) / unit) + 1));
            }
        }

        drawingContext.Pop();
        Side(zero, 0);
        if (limitText is not null)
        {
            Side(limitText, scale.Mark);
        }

        if (limitText is null || Math.Abs(Y(0.5) - Y(scale.Mark)) / unit > 14)
        {
            Side(half, 0.5);
        }

        drawingContext.Pop();

        void Limit(double share, Brush brush)
        {
            if (double.IsFinite(share))
            {
                for (var x = line; x < width - line; x += 5 * line)
                {
                    Box(brush, x, Y(share), Math.Min(3 * line, width - line - x), Y(share) + line);
                }
            }
        }

        void Side(FormattedText text, double share) =>
            drawingContext.DrawText(text, new Point(column - 6 - text.Width, (Y(share) / unit) - (text.Height / 2)));
    }

    private static string Bare(string text) => text.IndexOf(' ', StringComparison.Ordinal) is > 0 and var at ? text[..at] + "°" : text;

    private FormattedText Text(string text, Brush brush)
    {
        var pixels = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        if (!_texts.TryGetValue((text, brush, pixels), out var made))
        {
            if (_texts.Count > 20)
            {
                _texts.Clear(); // other units or limits by now
            }

            FormattedText? fresh = null;
            _texts[(text, brush, pixels)] = made = TextOf(ref fresh, text, brush, LabelSize);
        }

        return made;
    }

    private void Follow(IReadOnlyList<HeadroomCores>? from, IReadOnlyList<HeadroomCores>? to)
    {
        static IEnumerable<ReadingBar> Bars(IReadOnlyList<HeadroomCores>? groups) => (groups ?? []).SelectMany(g => g.Cores).Select(c => c.Temperature).OfType<ReadingBar>();
        foreach (var bar in Bars(from))
        {
            PropertyChangedEventManager.RemoveHandler(bar, OnCoreChanged, "");
        }

        foreach (var bar in Bars(to))
        {
            PropertyChangedEventManager.AddHandler(bar, OnCoreChanged, "");
        }
    }

    private void OnCoreChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ReadingBar.Position) or nameof(ReadingBar.PeakPosition) or nameof(ReadingBar.State) or nameof(ReadingBar.Mark)
            or nameof(ReadingBar.CriticalMark) or nameof(ReadingBar.MaximumText))
        {
            InvalidateVisual(); // drawn once for all cores: WPF gathers these until the next frame
        }
    }
}
