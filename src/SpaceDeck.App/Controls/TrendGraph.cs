using System.Buffers;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Media;
using SpaceDeck.App.Services;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.History;
using SpaceDeck.Core.Status;

namespace SpaceDeck.App.Controls;

/// <summary>One line on a <see cref="TrendGraph"/>; values in the sensor's base unit.</summary>
/// <param name="Format">Writes a value with its unit, for screen readers; null = the bare number.</param>
public sealed record TrendLine(TimeSeries Series, Brush Brush, bool IsDashed, string Label, Func<float, string>? Format = null);

/// <summary>
/// The new look's graph, small (one reading: a dashed line for its limit and a dot at the newest point) and large (several
/// readings with times below). It always spans the whole scale, whose ends are printed: a line near the top means a high
/// reading, not just the highest lately.
/// </summary>
public sealed partial class TrendGraph : FrameworkElement, IPixelGridElement
{
    public static readonly DependencyProperty LinesProperty = DependencyProperty.Register(
        nameof(Lines), typeof(IReadOnlyList<TrendLine>), typeof(TrendGraph),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnLinesChanged));

    public static readonly DependencyProperty WindowSecondsProperty = Register(nameof(WindowSeconds), 300);

    public static readonly DependencyProperty MinimumProperty = Register(nameof(Minimum), double.NaN);

    public static readonly DependencyProperty MaximumProperty = Register(nameof(Maximum), double.NaN);

    public static readonly DependencyProperty MinimumTextProperty = Register(nameof(MinimumText), "");

    public static readonly DependencyProperty HalfTextProperty = Register(nameof(HalfText), "");

    public static readonly DependencyProperty MaximumTextProperty = Register(nameof(MaximumText), "");

    public static readonly DependencyProperty LimitProperty = Register(nameof(Limit), double.NaN);

    public static readonly DependencyProperty LimitTextProperty = Register(nameof(LimitText), "");

    public static readonly DependencyProperty ShowsTimesProperty = Register(nameof(ShowsTimes), false);

    public static readonly DependencyProperty GridBrushProperty = Register<Brush>(nameof(GridBrush), Brushes.Gainsboro);

    public static readonly DependencyProperty LimitBrushProperty = Register<Brush>(nameof(LimitBrush), Brushes.Gray);

    public static readonly DependencyProperty LabelBrushProperty = Register<Brush>(nameof(LabelBrush), Brushes.Gray);

    public static readonly DependencyProperty LabelFontProperty = Register(nameof(LabelFont), new FontFamily("Segoe UI"));

    public static readonly DependencyProperty LabelSizeProperty = Register(nameof(LabelSize), 12d);

    public static readonly DependencyProperty LineThicknessProperty = Register(nameof(LineThickness), 1.5);

    /// <summary>Room for the scale's texts, so that graphs side by side end in one line ("3,620" still fits).</summary>
    private const double TextColumn = 38;
    private const double TextGap = 6;

    /// <summary>A small graph this high has room for a line of times below.</summary>
    private const double RoomForTimes = 88;

    /// <summary>How strong a line is whose readings stopped, in every graph of the new look.</summary>
    internal const double StoppedOpacity = 0.35;

    private double _drawnUnit;
    private bool _stale;

    public TrendGraph()
    {
        SetResourceReference(GridBrushProperty, "Skin.Grid");
        SetResourceReference(LimitBrushProperty, "Skin.TextFaint");
        SetResourceReference(LabelBrushProperty, "Skin.TextFaint");
        SetResourceReference(LabelFontProperty, "Skin.Font.Body");
        SetResourceReference(LabelSizeProperty, "Skin.Size.Small");
        SetResourceReference(LineThicknessProperty, "Skin.LineThickness");
        PixelGrid.Follow(this);

        // Low-resource: no drawing while hidden (tray, another page); catch up when shown.
        IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is true && _stale)
            {
                _stale = false;
                InvalidateVisual();
            }
        };
        Loaded += (_, _) => Attach(Lines);
        Unloaded += (_, _) => Detach(Lines);
    }

    public IReadOnlyList<TrendLine>? Lines
    {
        get => (IReadOnlyList<TrendLine>?)GetValue(LinesProperty);
        set => SetValue(LinesProperty, value);
    }

    public int WindowSeconds
    {
        get => (int)GetValue(WindowSecondsProperty);
        set => SetValue(WindowSecondsProperty, value);
    }

    /// <summary>The scale's ends in base units. NaN (no known maximum yet): from 0 to a round number above the readings.</summary>
    public double Minimum
    {
        get => (double)GetValue(MinimumProperty);
        set => SetValue(MinimumProperty, value);
    }

    public double Maximum
    {
        get => (double)GetValue(MaximumProperty);
        set => SetValue(MaximumProperty, value);
    }

    public string MinimumText
    {
        get => (string)GetValue(MinimumTextProperty);
        set => SetValue(MinimumTextProperty, value);
    }

    /// <summary>The text (and line) halfway up; empty = none.</summary>
    public string HalfText
    {
        get => (string)GetValue(HalfTextProperty);
        set => SetValue(HalfTextProperty, value);
    }

    public string MaximumText
    {
        get => (string)GetValue(MaximumTextProperty);
        set => SetValue(MaximumTextProperty, value);
    }

    /// <summary>The limit as a share of the scale; NaN = no line.</summary>
    public double Limit
    {
        get => (double)GetValue(LimitProperty);
        set => SetValue(LimitProperty, value);
    }

    /// <summary>The limit in words, "warns at 85" or "warns at 85, critical from 95": its number always stands beside the dashed line; the scale's own give way.</summary>
    public string LimitText
    {
        get => (string)GetValue(LimitTextProperty);
        set => SetValue(LimitTextProperty, value);
    }

    /// <summary>The large graph: "5 min ago" and "now" below (<see cref="TimesOf"/>), no dot.</summary>
    public bool ShowsTimes
    {
        get => (bool)GetValue(ShowsTimesProperty);
        set => SetValue(ShowsTimesProperty, value);
    }

    public Brush GridBrush
    {
        get => (Brush)GetValue(GridBrushProperty);
        set => SetValue(GridBrushProperty, value);
    }

    public Brush LimitBrush
    {
        get => (Brush)GetValue(LimitBrushProperty);
        set => SetValue(LimitBrushProperty, value);
    }

    public Brush LabelBrush
    {
        get => (Brush)GetValue(LabelBrushProperty);
        set => SetValue(LabelBrushProperty, value);
    }

    public FontFamily LabelFont
    {
        get => (FontFamily)GetValue(LabelFontProperty);
        set => SetValue(LabelFontProperty, value);
    }

    public double LabelSize
    {
        get => (double)GetValue(LabelSizeProperty);
        set => SetValue(LabelSizeProperty, value);
    }

    public double LineThickness
    {
        get => (double)GetValue(LineThicknessProperty);
        set => SetValue(LineThicknessProperty, value);
    }

    double IPixelGridElement.DrawnUnit => _drawnUnit;

    /// <summary>"5 min ago", "2 h ago", "90 s ago".</summary>
    internal static string AgoText(int seconds) => seconds switch
    {
        >= 86_400 when seconds % 86_400 == 0 => string.Create(CultureInfo.CurrentCulture, $"{seconds / 86_400} d ago"),
        >= 3600 when seconds % 3600 == 0 => string.Create(CultureInfo.CurrentCulture, $"{seconds / 3600} h ago"),
        >= 60 when seconds % 60 == 0 => string.Create(CultureInfo.CurrentCulture, $"{seconds / 60} min ago"),
        _ => string.Create(CultureInfo.CurrentCulture, $"{seconds} s ago"),
    };

    /// <summary>"5 min ago" and "now"; clock times when every reading stopped, since the graph then ends in the past.</summary>
    internal static (string From, string To) TimesOf(IReadOnlyList<TrendLine> lines, int seconds, DateTime now)
    {
        var last = lines.Select(l => l.Series.LastTime).DefaultIfEmpty(0).Max();
        if (last == 0 || !lines.All(l => l.Series.HasEnded))
        {
            return (AgoText(seconds), "now");
        }

        return (ClockText(last - (seconds * 1000L), now), ClockText(last, now));
    }

    /// <summary>"9:14 PM", with the date when it wasn't today.</summary>
    internal static string ClockText(long unixMs, DateTime now) =>
        StatusNames.When(DateTimeOffset.FromUnixTimeMilliseconds(unixMs).LocalDateTime, now, t => Appearance.Time(t));

    /// <summary>The time from the graph's left edge to its right one. A small one's width is filled by what there is so far.</summary>
    internal static (long Since, long Last) ShownTime(IReadOnlyList<TrendLine> lines, int seconds, bool isLarge)
    {
        var last = lines.Select(l => l.Series.LastTime).DefaultIfEmpty(0).Max();
        var since = last - (Math.Max(1, seconds) * 1000L);
        return (isLarge ? since : Math.Max(since, lines.Select(l => l.Series.FirstTime).DefaultIfEmpty(0).Min()), last);
    }

    /// <summary>That time in seconds, as round as it is said: whole minutes from a minute and a half on.</summary>
    internal static int RoundSeconds(long ms, int most)
    {
        var seconds = (int)Math.Clamp(ms / 1000, 1, Math.Max(1, most));
        return seconds >= most * 0.95 ? Math.Max(1, most) : seconds < 90 ? seconds : (seconds + 30) / 60 * 60;
    }

    /// <summary>For screen readers: each line's name, newest, lowest and highest reading.</summary>
    internal string Summary()
    {
        var lines = Lines ?? [];
        var (since, _) = ShownTime(lines, WindowSeconds, ShowsTimes);
        return string.Join(" ", lines.Select(line =>
        {
            string Say(float value) => line.Format?.Invoke(value) ?? value.ToString("0.#", CultureInfo.CurrentCulture);
            var name = line.Label.Length > 0 ? line.Label + ": " : "";
            var (low, high) = line.Series.Range(since);
            return !float.IsFinite(low) ? $"{name}no reading."
                : $"{name}{(line.Series is { IsStopped: false, HasEnded: false } && line.Series.LastReading() is { } newest ? $"now {Say(newest.Value)}, " : "stopped, ")}lowest {Say(low)}, highest {Say(high)}.";
        }));
    }

    /// <summary>The number of the line at <see cref="Limit"/>, the first upper limit, else the first lower one: "85" of "warns at 85, critical from 95"; empty without one.</summary>
    internal static string NumberOf(string? limitText)
    {
        var upper = UpperLimit().Match(limitText ?? "");
        return (upper.Success ? upper : LowerLimit().Match(limitText ?? "")).Groups[1].Value;
    }

    [GeneratedRegex("(?: at | from | above )(.+?)(?:, |$)", RegexOptions.CultureInvariant)]
    private static partial Regex UpperLimit();

    [GeneratedRegex(" below (.+?)(?:, |$)", RegexOptions.CultureInvariant)]
    private static partial Regex LowerLimit();

    /// <summary>
    /// Where the texts of the scale's ends start (y): inside the graph, centred on their lines when the limit's number is too
    /// close for that, and null (left out) when it is closer still or there is no room outside the graph.
    /// </summary>
    /// <param name="limit">The limit's line; null without a number there.</param>
    /// <param name="size">The font size: numbers this far apart (from middle to middle) don't touch.</param>
    /// <param name="above">The free height above the graph; a number centred on its line reaches out by less than half its size.</param>
    /// <param name="below">The same below it.</param>
    internal static (double? Maximum, double? Minimum) EndTexts(double top, double bottom, double? limit, double height, double size, double above, double below)
    {
        var (maximum, minimum) = (top - 2, bottom - height + 2);
        if (limit is not { } line)
        {
            return (maximum, minimum);
        }

        var (half, digits) = (height / 2, size * 0.45);
        return (
            line - half >= maximum + height ? maximum : line - top >= size && digits <= above ? top - half : null,
            line + half <= minimum ? minimum : bottom - line >= size && digits <= below ? bottom - half : null);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 160 : 0, double.IsInfinity(availableSize.Height) ? 57 : 0);

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        PixelGrid.RedrawLater(this);
    }

    protected override void OnRender(DrawingContext dc)
    {
        _drawnUnit = PixelGrid.UnitOf(this);
        var lines = Lines ?? [];
        var (low, high) = Scale(lines);
        var isKnown = double.IsFinite(Maximum);
        var minimum = Text(isKnown ? MinimumText : "0");
        var half = Text(isKnown && ShowsTimes ? HalfText : "");
        var maximum = Text(isKnown ? MaximumText : "");
        var limitNumber = isKnown && double.IsFinite(Limit) && NumberOf(LimitText) is { Length: > 0 } number ? Text(number) : null;
        var column = Math.Max(TextColumn, Math.Max(Math.Max(minimum.Width, limitNumber?.Width ?? 0), Math.Max(half.Width, maximum.Width)) + TextGap);
        var hasTimes = ShowsTimes || ActualHeight >= RoomForTimes;
        var below = hasTimes ? minimum.Height + 5 : 0;
        var plot = new Rect(0, 0, Math.Max(0, ActualWidth - column), Math.Max(0, ActualHeight - below));
        if (plot.Width < 10 || plot.Height < 8)
        {
            return;
        }

        // Whole device pixels for the straight lines, half a line in from the edge.
        var hair = Math.Max(1, Math.Round(_drawnUnit)) / _drawnUnit;
        double Snap(double y) => (Math.Round(y * _drawnUnit) / _drawnUnit) + (hair / 2);
        var top = Snap(0);
        var bottom = Snap(plot.Height - hair);
        double Y(double value) => bottom - (Math.Clamp((value - low) / (high - low), 0, 1) * (bottom - top));

        var guidelines = new GuidelineSet([0], [0]);
        guidelines.Freeze();
        dc.PushGuidelineSet(guidelines);

        // Tall enough for three texts above each other.
        var showsHalf = half.Width > 0 && plot.Height > 3.5 * minimum.Height;
        var limit = Snap(double.IsFinite(Limit) ? Math.Clamp(1 - Limit, 0, 1) * (plot.Height - hair) : 0);
        var (maximumTop, minimumTop) = EndTexts(top, bottom, limitNumber is null ? null : limit, minimum.Height, LabelSize, Margin.Top, below + Margin.Bottom);
        var grid = Line(GridBrush, hair);
        dc.DrawLine(grid, new Point(0, top), new Point(plot.Width, top));
        dc.DrawLine(grid, new Point(0, bottom), new Point(plot.Width, bottom));
        var x = plot.Width + TextGap;
        if (maximumTop is { } above)
        {
            dc.DrawText(maximum, new Point(x, above));
        }

        if (minimumTop is { } under)
        {
            dc.DrawText(minimum, new Point(x, under));
        }

        if (showsHalf)
        {
            var middle = Snap((plot.Height - hair) / 2);
            dc.DrawLine(grid, new Point(0, middle), new Point(plot.Width, middle));
            if (limitNumber is null || Math.Abs(limit - middle) >= half.Height)
            {
                dc.DrawText(half, new Point(x, middle - (half.Height / 2)));
            }
        }

        if (double.IsFinite(Limit))
        {
            dc.DrawLine(Line(LimitBrush, hair, 3), new Point(0, limit), new Point(plot.Width, limit));
            if (limitNumber is not null)
            {
                dc.DrawText(limitNumber, new Point(x, limit - (limitNumber.Height / 2)));
            }
        }

        var (since, last) = ShownTime(lines, WindowSeconds, ShowsTimes);
        if (hasTimes && last > 0)
        {
            var (from, to) = TimesOf(lines, RoundSeconds(last - since, Math.Max(1, WindowSeconds)), DateTime.Now);
            var ago = Text(from);
            var now = Text(to);
            dc.DrawText(ago, new Point(0, plot.Height + 5));
            if (ago.Width + now.Width + 8 < plot.Width)
            {
                dc.DrawText(now, new Point(plot.Width - now.Width, plot.Height + 5));
            }
        }

        DrawLines(dc, lines, plot.Width, Y);
        dc.Pop();
    }

    private void DrawLines(DrawingContext dc, IReadOnlyList<TrendLine> lines, double width, Func<double, double> y)
    {
        var (since, last) = ShownTime(lines, WindowSeconds, ShowsTimes);
        if (last - since < 2000)
        {
            return;
        }

        foreach (var line in lines)
        {
            // Rented, as the sparklines do: a graph is drawn with every reading.
            var capacity = line.Series.Count;
            var times = ArrayPool<long>.Shared.Rent(capacity);
            var raw = ArrayPool<float>.Shared.Rent(capacity);
            var smooth = ArrayPool<float>.Shared.Rent(capacity);
            try
            {
                // The reading before the window comes first: without it a smoothed spike would show again just before it leaves.
                var count = 0;
                var first = 0;
                line.Series.ForEach((t, v) =>
                {
                    if (t < since)
                    {
                        (times[0], raw[0]) = (t, v);
                        count = first = 1;
                    }
                    else if (count < capacity)
                    {
                        times[count] = t;
                        raw[count] = v;
                        count++;
                    }
                });
                if (count == first)
                {
                    continue;
                }

                if (!ShowsTimes)
                {
                    SparklineScale.Smooth(raw.AsSpan(0, count), smooth.AsSpan(0, count)); // keeps the newest: the line ends at the printed value
                }

                DrawLine(dc, line, new ArraySegment<long>(times, first, count - first), new ArraySegment<float>(ShowsTimes ? raw : smooth, first, count - first), t => (t - since) / (double)(last - since) * width, y);
            }
            finally
            {
                ArrayPool<long>.Shared.Return(times);
                ArrayPool<float>.Shared.Return(raw);
                ArrayPool<float>.Shared.Return(smooth);
            }
        }
    }

    /// <param name="shown">The values, one per time.</param>
    private void DrawLine(DrawingContext dc, TrendLine line, IReadOnlyList<long> times, IReadOnlyList<float> shown, Func<long, double> x, Func<double, double> y)
    {
        var usualStep = HistoryGaps.UsualStep(times);
        var geometry = new StreamGeometry();
        Point end = default;
        using (var context = geometry.Open())
        {
            var inFigure = false;
            for (var i = 0; i < times.Count; i++)
            {
                if (!float.IsFinite(shown[i]))
                {
                    inFigure = false;
                    continue;
                }

                end = new Point(x(times[i]), y(shown[i]));
                var isJoined = inFigure && !HistoryGaps.IsBefore(times, i, usualStep);
                if (isJoined)
                {
                    context.LineTo(end, isStroked: true, isSmoothJoin: true);
                }
                else if (i + 1 < times.Count && float.IsFinite(shown[i + 1]) && !HistoryGaps.IsBefore(times, i + 1, usualStep))
                {
                    context.BeginFigure(end, isFilled: false, isClosed: false);
                }
                else
                {
                    // A reading between two gaps would draw nothing.
                    context.BeginFigure(new Point(end.X - 1, end.Y), isFilled: false, isClosed: false);
                    context.LineTo(new Point(end.X + 1, end.Y), isStroked: true, isSmoothJoin: false);
                }

                inFigure = true;
            }
        }

        geometry.Freeze();
        dc.PushOpacity(line.Series.IsStopped ? StoppedOpacity : 1);
        dc.DrawGeometry(null, Line(line.Brush, LineThickness, line.IsDashed ? 3 : 0), geometry);
        dc.Pop();

        // Only at a current reading: after a sensor stopped, a dot on its last one would look live.
        if (!ShowsTimes && line.Series is { IsStopped: false, HasEnded: false } && float.IsFinite(shown[times.Count - 1]))
        {
            dc.DrawEllipse(line.Brush, null, end, 2.75, 2.75);
        }
    }

    private (double Low, double High) Scale(IReadOnlyList<TrendLine> lines)
    {
        if (double.IsFinite(Maximum))
        {
            var low = double.IsFinite(Minimum) ? Minimum : 0;
            return Maximum > low ? (low, Maximum) : (low, low + 1);
        }

        // Of the time that is drawn: a sensor that stopped before it must not flatten the others with a peak nobody sees.
        var highest = 0.0;
        var (since, _) = ShownTime(lines, WindowSeconds, ShowsTimes);
        foreach (var line in lines)
        {
            var (_, max) = line.Series.Range(since);
            highest = float.IsFinite(max) ? Math.Max(highest, max) : highest;
        }

        return (0, SensorItem.NiceCeiling(highest));
    }

    private static Pen Line(Brush brush, double thickness, double dash = 0)
    {
        var pen = new Pen(brush, thickness) { LineJoin = PenLineJoin.Round };
        if (dash > 0)
        {
            pen.DashStyle = new DashStyle([dash, dash], 0);
            pen.DashCap = PenLineCap.Flat;
        }

        pen.Freeze();
        return pen;
    }

    private FormattedText Text(string text) => new(
        text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
        new Typeface(LabelFont, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), Math.Max(1, LabelSize), LabelBrush,
        VisualTreeHelper.GetDpi(this).PixelsPerDip);

    private static DependencyProperty Register<T>(string name, T value) => DependencyProperty.Register(
        name, typeof(T), typeof(TrendGraph), new FrameworkPropertyMetadata(value, FrameworkPropertyMetadataOptions.AffectsRender));

    private static void OnLinesChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var graph = (TrendGraph)d;
        graph.Detach(e.OldValue as IReadOnlyList<TrendLine>);
        if (graph.IsLoaded)
        {
            graph.Attach(e.NewValue as IReadOnlyList<TrendLine>);
        }
    }

    private void Attach(IReadOnlyList<TrendLine>? lines)
    {
        foreach (var line in lines ?? [])
        {
            line.Series.Changed -= OnDataChanged;
            line.Series.Changed += OnDataChanged;
        }

        InvalidateVisual();
    }

    private void Detach(IReadOnlyList<TrendLine>? lines)
    {
        foreach (var line in lines ?? [])
        {
            line.Series.Changed -= OnDataChanged;
        }
    }

    private void OnDataChanged()
    {
        if (IsVisible)
        {
            InvalidateVisual();
        }
        else
        {
            _stale = true;
        }
    }

    /// <summary>Read out as "CPU power: now 95 W, lowest 40 W, highest 142 W."</summary>
    private sealed class Peer(TrendGraph owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Custom;

        protected override string GetLocalizedControlTypeCore() => "graph";

        protected override string GetClassNameCore() => nameof(TrendGraph);

        protected override string GetNameCore() => base.GetNameCore() is { Length: > 0 } name ? $"{name}. {owner.Summary()}" : owner.Summary();
    }
}
