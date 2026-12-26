using System.Collections;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using SpaceDeck.App.Services;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.History;
using SpaceDeck.Core.Model;

namespace SpaceDeck.App.Controls;

/// <summary>
/// The History page's chart: up to six sensors of one unit over a range from a minute to a year. Drag across it to pick a
/// piece of time; the readout line is shared between charts through <see cref="HoverUnixMs"/>.
/// The scale, times and places of texts come from <see cref="RangeChartGeometry"/>; what moves with the pointer is drawn by
/// an overlay, so the lines are only drawn again when they change.
/// </summary>
public sealed class RangeChart : FrameworkElement, IPixelGridElement
{
    public static readonly DependencyProperty LinesProperty = Register<IReadOnlyList<RangeChartLine>?>(nameof(Lines), null, OnDataChanged);

    public static readonly DependencyProperty KindProperty = Register(nameof(Kind), SensorKind.Other);

    public static readonly DependencyProperty TemperatureUnitProperty = Register(nameof(TemperatureUnit), TemperatureUnit.Celsius);

    public static readonly DependencyProperty FromUnixMsProperty = Register(nameof(FromUnixMs), 0L, affectsMeasure: true);

    public static readonly DependencyProperty ToUnixMsProperty = Register(nameof(ToUnixMs), 0L, affectsMeasure: true);

    public static readonly DependencyProperty PointMsProperty = Register(nameof(PointMs), 0L, OnDataChanged);

    public static readonly DependencyProperty ZoomsScaleProperty = Register(nameof(ZoomsScale), false);

    public static readonly DependencyProperty LimitsProperty = Register<IReadOnlyList<RangeChartLimit>?>(nameof(Limits), null, affectsMeasure: true);

    public static readonly DependencyProperty PageLimitsProperty = Register<IReadOnlyList<RangeLimitText>?>(nameof(PageLimits), null, affectsMeasure: true);

    public static readonly DependencyProperty MarksProperty = Register<IReadOnlyList<HistoryMark>?>(nameof(Marks), null, affectsMeasure: true);

    public static readonly DependencyProperty HoverUnixMsProperty = DependencyProperty.Register(
        nameof(HoverUnixMs), typeof(long?), typeof(RangeChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((RangeChart)d)._overlay.InvalidateVisual()));

    public static readonly DependencyProperty ActiveSensorIdProperty = DependencyProperty.Register(
        nameof(ActiveSensorId), typeof(string), typeof(RangeChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault | FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ZoomCommandProperty = DependencyProperty.Register(nameof(ZoomCommand), typeof(ICommand), typeof(RangeChart));

    public static readonly DependencyProperty MarkCommandProperty = DependencyProperty.Register(nameof(MarkCommand), typeof(ICommand), typeof(RangeChart));

    public static readonly DependencyProperty GridBrushProperty = Register<Brush>(nameof(GridBrush), Brushes.Gainsboro);

    public static readonly DependencyProperty LabelBrushProperty = Register<Brush>(nameof(LabelBrush), Brushes.Gray);

    public static readonly DependencyProperty TextBrushProperty = Register<Brush>(nameof(TextBrush), Brushes.Black);

    public static readonly DependencyProperty LabelFontProperty = Register(nameof(LabelFont), new FontFamily("Segoe UI"), affectsMeasure: true);

    public static readonly DependencyProperty LabelSizeProperty = Register(nameof(LabelSize), 12d, affectsMeasure: true);

    public static readonly DependencyProperty LineThicknessProperty = Register(nameof(LineThickness), 1.5);

    // The skin's own colours; not for the page to set.
    private static readonly DependencyProperty[] SeriesBrushes = [.. Enumerable.Range(0, SeriesCount).Select(i => Register<Brush>($"Series{i}", Brushes.Gray))];
    private static readonly DependencyProperty WarningProperty = Register<Brush>("Warning", Brushes.Orange);
    private static readonly DependencyProperty CriticalProperty = Register<Brush>("Critical", Brushes.Red);
    private static readonly DependencyProperty GroundProperty = Register<Brush>("Ground", Brushes.White);
    private static readonly DependencyProperty QuietProperty = Register<Brush>("Quiet", Brushes.WhiteSmoke);
    private static readonly DependencyProperty EdgeProperty = Register<Brush>("Edge", Brushes.Gray);

    private const int SeriesCount = 6;

    /// <summary>How strong the lowest-to-highest band is.</summary>
    private const double BandOpacity = 0.25;

    private const double DotRadius = 3;

    /// <summary>Free beside words.</summary>
    private const double Side = 3;

    /// <summary>So near a line the pointer means it.</summary>
    private const double NearLine = 14;

    /// <summary>A shorter drag is a click with an unsteady hand.</summary>
    private const double ShortestDrag = 5;

    /// <summary>Dashes in line widths: the second sign beside the colour, as two greys of a skin look alike.</summary>
    private static readonly DoubleCollection[] Dashes = [.. new double[][] { [], [6, 2], [2, 1.5], [8, 2, 2, 2], [4, 4], [10, 2, 2, 2, 2, 2] }.Select(d =>
    {
        var dashes = new DoubleCollection(d);
        dashes.Freeze();
        return dashes;
    })];

    private readonly UIElementCollection _children;
    private readonly RangeChartOverlay _overlay;

    /// <summary>Where the limits' words are, for their tooltip.</summary>
    private readonly RangeChartOverlay _limitArea;
    private List<LimitWords> _limitWords = [];
    private readonly List<RangeMarkButton> _marks = [];

    private RangeLineData[]? _data;
    private Layout? _layout;
    private DrawnLines? _drawn;
    private double _drawnUnit;

    /// <summary>Which place the words of each highest point have, by sensor and whether they name it, for the plot and piece of time they were chosen in.</summary>
    private readonly Dictionary<(string SensorId, bool HasName), int> _places = [];
    private (RangeBox Plot, long From, long Length) _placesFor;

    /// <summary>The scale on screen and what it is for, so that it doesn't jump while readings come in.</summary>
    private RangeScale? _scale;
    private (SensorKind Kind, TemperatureUnit Unit, bool Zooms, int MaxTicks, string Sensors) _scaleFor;
    private (long From, long Length) _scaleTime;

    private Point _pointer = new(double.NaN, double.NaN);
    private RangeSelection? _selection;
    private long? _anchor;
    private bool _isDragging;
    private bool _setsActive;
    private bool _isReadByKeyboard;

    static RangeChart() => FocusableProperty.OverrideMetadata(typeof(RangeChart), new FrameworkPropertyMetadata(true));

    public RangeChart()
    {
        _children = new UIElementCollection(this, this);
        _overlay = new RangeChartOverlay(DrawOverlay);
        _limitArea = new RangeChartOverlay(dc => dc.DrawRectangle(Brushes.Transparent, null, new Rect(_limitArea!.RenderSize))) { IsHitTestVisible = true };
        _children.Add(_limitArea);
        _children.Add(_overlay);
        for (var i = 0; i < SeriesCount; i++)
        {
            SetResourceReference(SeriesBrushes[i], ColourKeyFor(i));
        }

        SetResourceReference(WarningProperty, "Skin.Warning");
        SetResourceReference(CriticalProperty, "Skin.Critical");
        SetResourceReference(GroundProperty, "Skin.Background");
        SetResourceReference(QuietProperty, "Skin.Hover");
        SetResourceReference(EdgeProperty, "Skin.Control.Edge");
        SetResourceReference(FocusVisualStyleProperty, "Ui.FocusRing");
        PixelGrid.Follow(this);
        Loaded += (_, _) =>
        {
            Appearance.Changed -= OnAppearanceChanged;
            Appearance.Changed += OnAppearanceChanged;
            InvalidateVisual();
        };
        Unloaded += (_, _) => Appearance.Changed -= OnAppearanceChanged;

        // A press takes the focus, which would scroll a chart that is partly out of view away under the pointer.
        RequestBringIntoView += (_, e) => e.Handled |= Mouse.LeftButton == MouseButtonState.Pressed;
    }

    /// <summary>After dragging across the plot, or Enter on a selection made with the keyboard.</summary>
    public event EventHandler<RangeSelectedEventArgs>? RangeSelected;

    public event EventHandler<RangeMarkEventArgs>? MarkClicked;

    /// <summary>At most six; a new list replaces it.</summary>
    public IReadOnlyList<RangeChartLine>? Lines
    {
        get => (IReadOnlyList<RangeChartLine>?)GetValue(LinesProperty);
        set => SetValue(LinesProperty, value);
    }

    /// <summary>What the lines measure: the unit and the scale.</summary>
    public SensorKind Kind
    {
        get => (SensorKind)GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    public TemperatureUnit TemperatureUnit
    {
        get => (TemperatureUnit)GetValue(TemperatureUnitProperty);
        set => SetValue(TemperatureUnitProperty, value);
    }

    public long FromUnixMs
    {
        get => (long)GetValue(FromUnixMsProperty);
        set => SetValue(FromUnixMsProperty, value);
    }

    public long ToUnixMs
    {
        get => (long)GetValue(ToUnixMsProperty);
        set => SetValue(ToUnixMsProperty, value);
    }

    /// <summary>The time one point stands for (<see cref="HistoryRangeData.PointMs"/>).</summary>
    public long PointMs
    {
        get => (long)GetValue(PointMsProperty);
        set => SetValue(PointMsProperty, value);
    }

    /// <summary>Fits the scale to the readings, for those that move within a narrow range (coolant, voltages).</summary>
    public bool ZoomsScale
    {
        get => (bool)GetValue(ZoomsScaleProperty);
        set => SetValue(ZoomsScaleProperty, value);
    }

    public IReadOnlyList<RangeChartLimit>? Limits
    {
        get => (IReadOnlyList<RangeChartLimit>?)GetValue(LimitsProperty);
        set => SetValue(LimitsProperty, value);
    }

    /// <summary>The limits of every chart on the page: all keep the same room right of the plot. Null = this chart stands alone.</summary>
    public IReadOnlyList<RangeLimitText>? PageLimits
    {
        get => (IReadOnlyList<RangeLimitText>?)GetValue(PageLimitsProperty);
        set => SetValue(PageLimitsProperty, value);
    }

    /// <summary>Null = no room for them above the plot; an empty list keeps the room.</summary>
    public IReadOnlyList<HistoryMark>? Marks
    {
        get => (IReadOnlyList<HistoryMark>?)GetValue(MarksProperty);
        set => SetValue(MarksProperty, value);
    }

    /// <summary>The time read out, by the pointer or the arrow keys; null = none.</summary>
    public long? HoverUnixMs
    {
        get => (long?)GetValue(HoverUnixMsProperty);
        set => SetValue(HoverUnixMsProperty, value);
    }

    /// <summary>The sensor whose line has the band from lowest to highest; null = the first one.</summary>
    public string? ActiveSensorId
    {
        get => (string?)GetValue(ActiveSensorIdProperty);
        set => SetValue(ActiveSensorIdProperty, value);
    }

    /// <summary>Runs with a <see cref="RangeSelection"/>.</summary>
    public ICommand? ZoomCommand
    {
        get => (ICommand?)GetValue(ZoomCommandProperty);
        set => SetValue(ZoomCommandProperty, value);
    }

    /// <summary>Runs with an <see cref="IReadOnlyList{HistoryMark}"/>.</summary>
    public ICommand? MarkCommand
    {
        get => (ICommand?)GetValue(MarkCommandProperty);
        set => SetValue(MarkCommandProperty, value);
    }

    public Brush GridBrush
    {
        get => (Brush)GetValue(GridBrushProperty);
        set => SetValue(GridBrushProperty, value);
    }

    public Brush LabelBrush
    {
        get => (Brush)GetValue(LabelBrushProperty);
        set => SetValue(LabelBrushProperty, value);
    }

    public Brush TextBrush
    {
        get => (Brush)GetValue(TextBrushProperty);
        set => SetValue(TextBrushProperty, value);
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

    /// <summary>For tests: the plot, and the limits with the place of their words.</summary>
    internal RangeBox? PlotBox => _layout?.Plot;

    internal IReadOnlyList<LimitWords> ShownLimits => _limitWords;

    /// <summary>Where the words of the highest points and the readout were drawn last.</summary>
    internal List<RangeBox> PeakBoxes { get; } = [];

    internal Rect ReadoutBox { get; private set; }

    internal Rect LimitArea => LayoutInformation.GetLayoutSlot(_limitArea);

    internal string? LimitTip => _limitArea.ToolTip as string;

    protected override int VisualChildrenCount => _children?.Count ?? 0;

    protected override IEnumerator LogicalChildren => _children?.GetEnumerator() ?? Enumerable.Empty<object>().GetEnumerator();

    /// <summary>A line's dashes in line widths, for a legend; empty = solid.</summary>
    public static DoubleCollection DashFor(int colourIndex) => Dashes[Folded(colourIndex)];

    /// <summary>The skin's brush of a line, for a legend.</summary>
    public static string ColourKeyFor(int colourIndex) => string.Create(CultureInfo.InvariantCulture, $"Skin.Series.{Folded(colourIndex)}");

    protected override Visual GetVisualChild(int index) => _children[index];

    protected override void OnInitialized(EventArgs e)
    {
        base.OnInitialized(e);
        SkinDefault.Follow(this, GridBrushProperty, "Skin.Grid");
        SkinDefault.Follow(this, LabelBrushProperty, "Skin.TextMuted");
        SkinDefault.Follow(this, TextBrushProperty, "Skin.Text");
        SkinDefault.Follow(this, LabelFontProperty, "Skin.Font.Body");
        SkinDefault.Follow(this, LabelSizeProperty, "Skin.Size.Small");
        SkinDefault.Follow(this, LineThicknessProperty, "Skin.LineThickness");
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        InvalidateVisual();
        PixelGrid.RedrawLater(this);
    }

    // ── Layout ──

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? 400 : availableSize.Width;
        SetMarks(width - AxisWidth - MarginFor(width));
        foreach (UIElement child in _children)
        {
            child.Measure(availableSize);
        }

        return new Size(double.IsInfinity(availableSize.Width) ? width : 0, double.IsInfinity(availableSize.Height) ? 200 : 0);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        _drawnUnit = PixelGrid.UnitOf(this);
        _layout = Layout.Of(this, finalSize);
        ArrangeLimits();
        _overlay.InvalidateVisual();
        _overlay.Arrange(new Rect(finalSize));
        foreach (var mark in _marks)
        {
            // Aside, not hidden, while there is no room: hiding would take the keyboard focus away.
            var x = _layout is { } layout ? Snap(layout.X(Math.Max(FromUnixMs, mark.Group.AtUnixMs))) - (RangeMarkButton.HitSize / 2) : -10_000;
            mark.Arrange(new Rect(x, 0, RangeMarkButton.HitSize, RangeMarkButton.HitSize));
        }

        return finalSize;
    }

    private double AxisWidth => RangeMargin.AxisFor(LabelSize);

    /// <summary>The room right of the plot, for the words of the limits.</summary>
    private double MarginFor(double width) => RangeMargin.WidthFor(
        PageLimits ?? (Limits ?? []).Where(l => double.IsFinite(l.Value)).Select(l => RangeLimitText.Of(l, Kind, TemperatureUnit)),
        width, LabelFont, LabelSize, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    private double StripHeight => Marks is null ? 0 : RangeMarkButton.HitSize + 2;

    private double Hair => Math.Max(1, Math.Round(_drawnUnit)) / _drawnUnit;

    /// <summary>The middle of a hairline on whole device pixels.</summary>
    private double Snap(double at) => (Math.Round(at * _drawnUnit) / _drawnUnit) + (Hair / 2);

    private static RangeClock Clock => new(TimeZoneInfo.Local, CultureInfo.CurrentCulture, Appearance.ClockFormat switch
    {
        "12" => true,
        "24" => false,
        _ => null,
    });

    private RangeLineData[] Data => _data ??= [.. (Lines ?? []).Take(SeriesCount).Select(l => RangeLineData.Of(l.Line, PointMs))];

    private int ActiveIndex
    {
        get
        {
            var active = ActiveSensorId is { } id ? Array.FindIndex(Data, d => d.Line.SensorId == id) : 0;
            return Math.Max(0, active);
        }
    }

    /// <summary>One button per group; the old ones stay while they mean the same, so the focus stays with them.</summary>
    private void SetMarks(double plotWidth)
    {
        var span = ToUnixMs - FromUnixMs;
        var groups = span <= 0 || plotWidth < 20 ? []
            : RangeChartGeometry.GroupMarks(Marks ?? [], FromUnixMs, ToUnixMs, (long)Math.Ceiling(span / plotWidth * RangeMarkButton.HitSize));
        if (groups.Count != _marks.Count || !groups.Zip(_marks).All(p => p.First.Marks.SequenceEqual(p.Second.Group.Marks)))
        {
            foreach (var old in _marks)
            {
                _children.Remove(old);
            }

            _marks.Clear();
            foreach (var group in groups)
            {
                var mark = new RangeMarkButton(group) { IsTabStop = _marks.Count == 0 };
                mark.Click += (_, _) => OnMarkClicked(mark.Group.Marks);
                mark.KeyDown += OnMarkKeyDown;
                mark.GotKeyboardFocus += (_, _) => _marks.ForEach(m => m.IsTabStop = m == mark); // Tab comes back to it
                _marks.Add(mark);
                _children.Add(mark);
            }
        }

        var clock = Clock;
        foreach (var mark in _marks)
        {
            // Again each time: a longer range adds the day, and the 12/24-hour clock may have changed.
            var text = RangeChartGeometry.MarkText(mark.Group, FromUnixMs, ToUnixMs, clock);
            if (mark.ToolTip as string != text)
            {
                mark.ToolTip = text;
                AutomationProperties.SetName(mark, $"{KindName(mark.Group.Kind)}. {text.Replace('\n', ' ')}");
            }
        }
    }

    private static string KindName(HistoryMarkKind kind) => kind switch
    {
        HistoryMarkKind.Critical => "Critical",
        HistoryMarkKind.Warning => "Warning",
        HistoryMarkKind.Crash => "Crash",
        HistoryMarkKind.FanProfile => "Fan profile",
        _ => "Recording",
    };

    // ── Drawing ──

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize)); // the pointer counts everywhere
        if (_layout is not { } layout)
        {
            return;
        }

        PixelGrid.PushCorner(dc);
        DrawGrid(dc, layout);
        var limits = _limitWords;
        List<RangeBox> taken = [];
        DrawGaps(dc, layout, taken);
        DrawMarkLines(dc, layout);
        foreach (var words in limits)
        {
            dc.DrawLine(PenOf(BrushOfLimit(words.Limit), Hair, [3, 3]), new Point(layout.Plot.Left, words.Y), new Point(layout.Plot.Right, words.Y));
        }

        var drawn = _drawn is { } old && old.IsFor(layout, Data) ? old : _drawn = new DrawnLines(layout, Data);
        var active = ActiveIndex;
        dc.PushClip(new RectangleGeometry(new Rect(layout.Plot.Left, layout.Plot.Top - 2, layout.Plot.Width, layout.Plot.Height + 4)));
        if (active < Data.Length)
        {
            dc.PushOpacity(BandOpacity * OpacityOf(active));
            dc.DrawGeometry(BrushOf(active), null, drawn.Band(active));
            dc.Pop();
        }

        for (var i = Data.Length - 1; i >= 0; i--)
        {
            dc.PushOpacity(OpacityOf(i));
            dc.DrawGeometry(null, PenOfLine(i), drawn.Line(i)); // the first on top
            dc.Pop();
        }

        dc.Pop();
        DrawTexts(dc, layout, drawn, limits, taken);
        dc.Pop();
    }

    private void DrawGrid(DrawingContext dc, Layout layout)
    {
        var pen = PenOf(GridBrush, Hair);
        var plot = layout.Plot;
        foreach (var tick in layout.Scale.Ticks)
        {
            var y = Snap(layout.Y(tick.Value));
            dc.DrawLine(pen, new Point(plot.Left, y), new Point(plot.Right, y));
            var text = Text(tick.Text, LabelBrush);
            if (text.Width > AxisWidth - 8 && tick.Text.IndexOf(' ', StringComparison.Ordinal) is > 0 and var space)
            {
                text = Text(tick.Text[..space], LabelBrush); // a long number goes before its unit, which the page's heading has
            }

            dc.DrawText(text, new Point(plot.Left - 8 - text.Width, y - (text.Height / 2)));
        }

        // The days first: with little room, the hours between them give way.
        var taken = new List<RangeBox>();
        foreach (var tick in layout.Times.OrderByDescending(t => t.StartsPeriod))
        {
            var x = Snap(layout.X(tick.AtUnixMs));
            dc.DrawLine(pen, new Point(x, tick.StartsPeriod ? plot.Top : plot.Bottom), new Point(x, plot.Bottom + (tick.StartsPeriod ? layout.TextHeight : 4)));
            var text = Text(tick.Text, LabelBrush);
            var left = tick.StartsPeriod ? x + 4 : Math.Max(plot.Left, Math.Min(x - (text.Width / 2), plot.Right + RangeMargin.Least - text.Width));
            var box = new RangeBox(left - 4, 0, text.Width + 8, 1);
            if (left + text.Width <= plot.Right + RangeMargin.Least && !taken.Exists(box.Overlaps))
            {
                taken.Add(box);
                dc.DrawText(text, new Point(left, plot.Bottom + 5));
            }
        }
    }

    /// <param name="taken">Where words stand; the gaps' words are added.</param>
    private void DrawGaps(DrawingContext dc, Layout layout, List<RangeBox> taken)
    {
        if (Data.Length == 0)
        {
            return; // nothing picked is not a gap
        }

        foreach (var gap in layout.Gaps)
        {
            var left = layout.X(gap.FromUnixMs);
            var right = layout.X(gap.ToUnixMs);
            if (right - left < 3)
            {
                continue;
            }

            dc.DrawRectangle((Brush)GetValue(QuietProperty), null, new Rect(left, layout.Plot.Top, right - left, layout.Plot.Height));
            var (full, shorter) = RangeChartGeometry.GapText(gap, FromUnixMs, ToUnixMs, PointMs, layout.Clock);
            foreach (var words in (string[])[full, shorter])
            {
                var text = Text(words, LabelBrush);
                if (RangeTextPlacer.PlaceGap(layout.Plot, left, right, text.Width, text.Height, taken) is { } box)
                {
                    dc.DrawText(text, new Point(box.Left, box.Top));
                    taken.Add(box);
                    break;
                }
            }
        }
    }

    /// <summary>Where the upright lines of the marks are, for the gaps behind the words.</summary>
    private readonly List<double> _markLines = [];

    private void DrawMarkLines(DrawingContext dc, Layout layout)
    {
        _markLines.Clear();

        // A year can hold thousands of alerts, many on the same pixel: each line once.
        var drawn = new HashSet<(HistoryMarkKind Kind, double From, double To)>();
        foreach (var group in _marks.Select(m => m.Group))
        {
            foreach (var mark in group.Marks)
            {
                double At(long ms) => Snap(layout.X(Math.Clamp(ms, FromUnixMs, ToUnixMs)));
                var from = At(mark.FromUnixMs);
                if (!drawn.Add((mark.Kind, from, mark.ToUnixMs is { } last ? At(last) : from)))
                {
                    continue;
                }

                _markLines.Add(from);
                var pen = PenOf(BrushOf(mark.Kind), Hair);
                dc.DrawLine(pen, new Point(from, StripHeight - 2), new Point(from, layout.Plot.Bottom));
                if (mark.ToUnixMs is { } end && At(end) is var to && to - from >= 3)
                {
                    // How long it lasted, between the symbols and the plot; a recording also ends with a line.
                    var y = Snap(StripHeight - 2);
                    dc.DrawLine(PenOf(BrushOf(mark.Kind), 2 * Hair), new Point(from, y), new Point(to, y));
                    if (mark.Kind == HistoryMarkKind.Recording)
                    {
                        _markLines.Add(to);
                        dc.DrawLine(pen, new Point(to, y), new Point(to, layout.Plot.Bottom));
                    }
                }
            }
        }
    }

    /// <summary>The words of the highest points, on free ground: they must not hide readings. Those of the limits stand beside the plot.</summary>
    private void DrawTexts(DrawingContext dc, Layout layout, DrawnLines drawn, List<LimitWords> limits, List<RangeBox> taken)
    {
        var plot = layout.Plot;
        var length = ToUnixMs - FromUnixMs;
        if (_placesFor.Plot != plot || IsOtherTime((_placesFor.From, _placesFor.Length)))
        {
            _places.Clear(); // another size or time: chosen anew
        }

        _placesFor = (plot, FromUnixMs, length);

        // The active line's words get the best place.
        var peaks = Enumerable.Range(0, Data.Length).Where(i => layout.Extremes[i] is not null).OrderByDescending(i => i == ActiveIndex)
            .Select(i => (Index: i, Point: layout.Extremes[i]!.Value.Highest))
            .Select(p => (p.Index, p.Point, X: layout.X(p.Point.AtUnixMs), Y: layout.Y(RangeLineData.SpreadOf(p.Point).High))).ToList();
        taken.AddRange(peaks.Select(p => new RangeBox(p.X - DotRadius, p.Y - DotRadius, 2 * DotRadius, 2 * DotRadius)));
        var placer = new RangeTextPlacer(plot, [.. Enumerable.Range(0, Data.Length).Select(drawn.Ink)], taken);
        PeakBoxes.Clear();
        foreach (var (index, point, x, y) in peaks)
        {
            var value = PeakValueText(RangeLineData.SpreadOf(point).High);
            var time = PeakTime(Data[index], point, layout.Clock);

            // With several lines it says whose it is, where there is room for that.
            foreach (var name in Data.Length > 1 ? (string[])[ShortName(Lines![index].Name) + " ", ""] : [""])
            {
                var text = Text($"{name}{value}{Averages(index)} {time}", LabelBrush);
                text.SetForegroundBrush(TextBrush, name.Length, value.Length);
                text.SetFontWeight(FontWeights.SemiBold, name.Length, value.Length);
                var key = (Data[index].Line.SensorId, name.Length > 0);
                if (placer.PlacePeak(x, y, text.Width + (2 * Side), text.Height, _places.GetValueOrDefault(key, -1)) is { } place)
                {
                    _places[key] = place.Index;
                    PeakBoxes.Add(place.Box);
                    DrawLeader(dc, place, BrushOf(index));
                    DrawOnPage(dc, layout, limits, text, new Point(place.Box.Left + Side, place.Box.Top));
                    break;
                }
            }
        }

        foreach (var (index, _, x, y) in peaks)
        {
            dc.DrawEllipse(BrushOf(index), null, new Point(x, y), DotRadius, DotRadius); // over the thin lines to the texts
        }

        foreach (var words in limits)
        {
            if (words.Box is { } box)
            {
                StateMark.Draw(dc, words.Limit.IsCritical ? AlertLevel.Critical : AlertLevel.Warning, BrushOfLimit(words.Limit), new Point(box.Left, box.Top + ((box.Height - RangeMargin.Mark) / 2)), RangeMargin.Mark);
                dc.DrawText(words.Text, new Point(box.Left + RangeMargin.BeforeWords, box.Top));
            }
        }
    }

    /// <summary>The limits on the scale, the highest first, each with its line's height, its words and their place.</summary>
    private List<LimitWords> LimitsIn(Layout layout)
    {
        var plot = layout.Plot;
        var top = plot.Top - (layout.TextHeight / 2);
        var margin = new RangeBox(plot.Right + RangeMargin.Gap, top, layout.Margin - RangeMargin.Gap, plot.Bottom + 4 - top); // down to the times
        var limits = LimitsOfActive().Where(l => l.Value >= layout.Scale.Low && l.Value <= layout.Scale.High).OrderByDescending(l => l.Value).ThenByDescending(l => l.IsCritical)
            .Select(limit =>
            {
                var words = RangeLimitText.Of(limit, Kind, TemperatureUnit);
                var text = Text(words.Full, LabelBrush);
                var isShort = RangeMargin.BeforeWords + text.Width > margin.Width;
                var tip = limit.Names is { } names ? $"{words.Full} ({names})" : isShort ? words.Full : null;
                return new LimitWords(limit, Snap(layout.Y(limit.Value)), isShort ? Text(words.Short, LabelBrush) : text, tip, null);
            }).ToList();
        var boxes = RangeTextPlacer.PlaceLimits(margin, [.. limits.Select(l => (l.Y, RangeMargin.BeforeWords + l.Text.Width))], layout.TextHeight);
        return [.. limits.Zip(boxes, (words, box) => words with { Box = box })];
    }

    /// <summary>The words of the limits and, over them, the place whose tooltip says what they leave out.</summary>
    private void ArrangeLimits()
    {
        _limitWords = _layout is { } layout ? LimitsIn(layout) : [];
        var boxes = _limitWords.Select(l => l.Box).OfType<RangeBox>().ToList();
        var tip = string.Join('\n', _limitWords.Select(l => l.Tip ?? (l.Box is null ? l.Text.Text : null)).OfType<string>()); // also one without room
        if (_limitArea.ToolTip as string != (tip.Length == 0 ? null : tip))
        {
            _limitArea.ToolTip = tip.Length == 0 ? null : tip;
        }

        // Without room for any words: the edge right of the plot has the tooltip.
        _limitArea.Arrange(tip.Length == 0 || _layout is not { } drawn ? default
            : boxes.Count == 0 ? new Rect(drawn.Plot.Right, drawn.Plot.Top, drawn.Margin, drawn.Plot.Height)
            : new Rect(new Point(boxes[0].Left, boxes[0].Top), new Point(boxes.Max(b => b.Right), boxes[^1].Bottom)));
    }

    /// <summary>Another piece of time was chosen; not the same one that moved on with the readings.</summary>
    private bool IsOtherTime((long From, long Length) before)
    {
        var length = ToUnixMs - FromUnixMs;
        return Math.Abs(length - before.Length) > length / 100 || Math.Abs(FromUnixMs - before.From) > length / 10;
    }

    private RangeScale ScaleFor(double lowest, double highest, double limit, int maxTicks)
    {
        var what = (Kind, TemperatureUnit, ZoomsScale, maxTicks, string.Join('\n', Data.Select(d => d.Line.SensorId)));
        var before = what == _scaleFor && !IsOtherTime(_scaleTime) ? _scale : null;
        _scaleFor = what;
        _scaleTime = (FromUnixMs, ToUnixMs - FromUnixMs);
        return _scale = RangeChartGeometry.SteadyScale(before, Kind, lowest, highest, ZoomsScale, maxTicks, TemperatureUnit, limit: limit);
    }

    /// <param name="Tip">What the words leave out; null = nothing.</param>
    internal sealed record LimitWords(RangeChartLimit Limit, double Y, FormattedText Text, string? Tip, RangeBox? Box);

    /// <summary>From a point to its words, when they stand further away.</summary>
    private void DrawLeader(DrawingContext dc, RangePlace place, Brush brush)
    {
        if (place.Leader is { } leader)
        {
            var isUpright = Math.Abs(leader.ToX - leader.FromX) < 0.5;
            double X(double x) => isUpright ? Snap(x) : x;
            dc.DrawLine(PenOf(brush, Hair), new Point(X(leader.FromX), leader.FromY), new Point(X(leader.ToX), leader.ToY));
        }
    }

    /// <summary>
    /// A text with a thin edge in the page's color around its letters, and a gap in a line of the grid, a limit or a mark behind it:
    /// in High contrast that line is white and struck the words out.
    /// </summary>
    private void DrawOnPage(DrawingContext dc, Layout layout, List<LimitWords> limits, FormattedText text, Point at)
    {
        var width = text.WidthIncludingTrailingWhitespace;
        foreach (var y in layout.Scale.Ticks.Select(t => Snap(layout.Y(t.Value))).Concat(limits.Select(l => l.Y)).Where(y => y > at.Y && y < at.Y + text.Height))
        {
            dc.DrawRectangle((Brush)GetValue(GroundProperty), null, new Rect(at.X - 2, y - 1.5, width + 4, 3));
        }

        foreach (var x in _markLines.Where(x => x > at.X - 2 && x < at.X + width + 2))
        {
            dc.DrawRectangle((Brush)GetValue(GroundProperty), null, new Rect(x - 1.5, at.Y, 3, text.Height));
        }

        dc.DrawGeometry(null, PenOf((Brush)GetValue(GroundProperty), 3), text.BuildGeometry(at));
        dc.DrawText(text, at);
    }

    private string PeakTime(RangeLineData data, HistoryPoint point, RangeClock clock) =>
        RangeChartGeometry.PeakTimeText(point, point == data.Line.Highest, FromUnixMs, ToUnixMs, PointMs, clock);

    /// <summary>The picked piece of time, the shared line and its readout.</summary>
    private void DrawOverlay(DrawingContext dc)
    {
        if (_layout is not { } layout)
        {
            return;
        }

        var plot = layout.Plot;
        PixelGrid.PushCorner(dc);
        if (_selection is { } selection)
        {
            var from = Snap(layout.X(Math.Clamp(selection.FromUnixMs, FromUnixMs, ToUnixMs)));
            var to = Snap(layout.X(Math.Clamp(selection.ToUnixMs, FromUnixMs, ToUnixMs)));
            dc.PushOpacity(0.15);
            dc.DrawRectangle(TextBrush, null, new Rect(from, plot.Top, to - from, plot.Height));
            dc.Pop();
            var edge = PenOf(TextBrush, Hair);
            dc.DrawLine(edge, new Point(from, plot.Top), new Point(from, plot.Bottom));
            dc.DrawLine(edge, new Point(to, plot.Top), new Point(to, plot.Bottom));
        }

        if (HoverUnixMs is { } at && at >= FromUnixMs && at <= ToUnixMs)
        {
            var x = Snap(layout.X(at));
            dc.DrawLine(PenOf(TextBrush, Hair), new Point(x, plot.Top), new Point(x, plot.Bottom));
            var rows = ReadoutAt(layout, at);
            var ground = PenOf((Brush)GetValue(GroundProperty), 1.5);
            for (var i = rows.Count - 1; i >= 0; i--)
            {
                if (rows[i].Point is { } point)
                {
                    // On the shared line, even when its point is a little beside it.
                    dc.DrawEllipse(BrushOf(i), ground, new Point(x, layout.Y(point.Average)), DotRadius + 1, DotRadius + 1);
                }
            }

            DrawReadout(dc, layout, x, HeadingAt(layout, at), rows);
        }

        dc.Pop();
    }

    private void DrawReadout(DrawingContext dc, Layout layout, double x, string heading, List<(HistoryPoint? Point, string Name, string Value)> rows)
    {
        const double Sample = 18;
        const double Pad = 8;

        // It never reaches the limits' words: on a narrow chart its own are cut.
        var room = layout.Plot.Right + RangeMargin.Gap - 2;
        FormattedText Cut(FormattedText text, double most)
        {
            text.MaxTextWidth = Math.Max(1, most);
            text.MaxLineCount = 1;
            text.Trimming = TextTrimming.CharacterEllipsis;
            return text;
        }

        var time = Text(heading, TextBrush);
        time.SetFontWeight(FontWeights.SemiBold);
        Cut(time, room - (2 * Pad));
        var size = Math.Max(1, LabelSize);
        var beside = room - (2 * Pad) - Sample - 6 - 14;
        var valueTexts = rows.Select(r => Cut(Text(r.Value, TextBrush), beside - (3 * size))).ToList();
        var values = valueTexts.Select(t => t.Width).DefaultIfEmpty(0).Max();
        var texts = rows.Select((r, i) => (Name: Cut(Text(r.Name, LabelBrush), Math.Min(15 * size, beside - values)), Value: valueTexts[i])).ToList();
        var names = texts.Select(t => t.Name.Width).DefaultIfEmpty(0).Max();
        var rowHeight = time.Height + 3;
        var width = Math.Min(room, Math.Max(time.Width, texts.Count == 0 ? 0 : Sample + 6 + names + 14 + values) + (2 * Pad));
        var height = ((texts.Count + 1) * rowHeight) + (2 * Pad) - 3;

        // Beside the line, on the side with room.
        var left = x + 12 + width <= room ? x + 12 : Math.Max(0, x - 12 - width);
        var top = Math.Max(0, Math.Min(layout.Plot.Top + 4, ActualHeight - height));
        var unit = _drawnUnit;
        var box = new Rect(Snap(left), Snap(top), Math.Round(width * unit) / unit, Math.Round(height * unit) / unit);
        ReadoutBox = box;
        dc.DrawRoundedRectangle((Brush)GetValue(GroundProperty), PenOf((Brush)GetValue(EdgeProperty), Hair), box, 4, 4);
        dc.DrawText(time, new Point(box.Left + Pad, box.Top + Pad));
        for (var i = 0; i < texts.Count; i++)
        {
            var y = box.Top + Pad + ((i + 1) * rowHeight);
            var middle = Snap(y + (time.Height / 2));
            dc.DrawLine(PenOfLine(i), new Point(box.Left + Pad, middle), new Point(box.Left + Pad + Sample, middle));
            dc.DrawText(texts[i].Name, new Point(box.Left + Pad + Sample + 6, y));
            dc.DrawText(texts[i].Value, new Point(box.Right - Pad - texts[i].Value.Width, y));
        }
    }

    // ── What it says ──

    private string HeadingAt(Layout layout, long at)
    {
        string Words(long ms) => RangeChartGeometry.TimeText(ms, FromUnixMs, ToUnixMs, Math.Max(PointMs, 0), layout.Clock, withSeconds: true);
        return _selection is { } s ? $"{Words(s.FromUnixMs)} to {Words(s.ToUnixMs)}" : Words(at);
    }

    private List<(HistoryPoint? Point, string Name, string Value)> ReadoutAt(Layout layout, long at)
    {
        var tolerance = (long)(2 * layout.MsPerUnit);
        return [.. Data.Select((data, i) =>
        {
            var point = data.PointAt(at, tolerance);
            var value = point is not { } p ? "No reading" : ValueText(p.Average) + Spread(p);
            return (point, Lines![i].Name, value);
        })];

        string Spread(HistoryPoint p)
        {
            var (low, high) = RangeLineData.SpreadOf(p);
            var (from, to) = (ValueText(low), ValueText(high));
            return from == to ? "" : $" ({from} to {to})";
        }
    }

    private string ValueText(double value) => RangeChartGeometry.ValueText(Kind, value, TemperatureUnit, isFine: ZoomsScale, rateUnit: _scale?.RateUnit);

    /// <summary>With a tenth, as in the table below the charts: 98 here and 98.5 there look like two readings.</summary>
    private string PeakValueText(double value) => RangeChartGeometry.ValueText(Kind, value, TemperatureUnit, isFine: true, rateUnit: _scale?.RateUnit);

    /// <summary>Long enough to tell sensors apart, short enough to stand beside a point.</summary>
    private static string ShortName(string name) => name.Length <= 24 ? name : name[..22].TrimEnd() + "…";

    private string Averages(int index) => Lines![index].IsOfAverages ? " average" : "";

    /// <summary>For screen readers: each line's name, lowest and highest.</summary>
    internal string Summary()
    {
        var clock = Clock;
        return string.Join(" ", Data.Select((data, i) => data.Extremes(FromUnixMs, ToUnixMs) is not { } e
            ? $"{Lines![i].Name}: no reading."
            : $"{Lines![i].Name}: lowest{Averages(i)} {PeakValueText(RangeLineData.SpreadOf(e.Lowest).Low)}, highest{Averages(i)} {PeakValueText(RangeLineData.SpreadOf(e.Highest).High)} at {PeakTime(data, e.Highest, clock)}."));
    }

    /// <summary>For screen readers: what the readout says.</summary>
    internal string ReadoutText() => _layout is { } layout && HoverUnixMs is { } at && at >= FromUnixMs && at <= ToUnixMs
        ? string.Join(". ", ReadoutAt(layout, at).Select(r => $"{r.Name} {r.Value}").Prepend(HeadingAt(layout, at)))
        : "";

    // ── Pointer ──

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);

        // WPF repeats the last move after each layout: that must not take the readout away from the arrow keys.
        var at = e.GetPosition(this);
        if (at == _pointer || _layout is not { } layout)
        {
            return;
        }

        _pointer = at;
        TakeFromKeyboard();
        if (!_isDragging && (at.X < layout.Plot.Left - 4 || at.X > layout.Plot.Right + 4))
        {
            if (at.X > layout.Plot.Right && _setsActive)
            {
                SetCurrentValue(HoverUnixMsProperty, null); // its limits stay while the pointer is on its way to their words
                return;
            }

            LeavePointer();
            return;
        }

        var time = layout.TimeAt(at.X);
        if (_isDragging && _anchor is { } anchor)
        {
            _selection = time == anchor ? null : new RangeSelection(Math.Min(anchor, time), Math.Max(anchor, time));
            _overlay.InvalidateVisual();
        }
        else
        {
            var nearest = NearestLine(layout, time, at.Y);
            if (nearest >= 0)
            {
                _setsActive = true;
                SetCurrentValue(ActiveSensorIdProperty, Data[nearest].Line.SensorId);
            }
        }

        SetCurrentValue(HoverUnixMsProperty, (long?)time);
    }

    /// <summary>The pointer reads now. A piece picked with the keys goes: the readout would name it over another time's values.</summary>
    internal void TakeFromKeyboard()
    {
        if (_isReadByKeyboard)
        {
            _isReadByKeyboard = false;
            if (!_isDragging)
            {
                ClearSelection();
            }
        }
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _pointer = new Point(double.NaN, double.NaN);
        if (!_isDragging && !_isReadByKeyboard)
        {
            LeavePointer();
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Focus();
        if (_layout is { } layout && e.GetPosition(this) is var at && at.X >= layout.Plot.Left - 4 && at.X <= layout.Plot.Right + 4)
        {
            ClearSelection();
            _anchor = layout.TimeAt(at.X);
            _isDragging = CaptureMouse();
        }

        e.Handled = true;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (!_isDragging)
        {
            return;
        }

        e.Handled = true;
        var picked = _selection;
        EndDrag();
        if (picked is not null && _layout is { } layout && layout.X(picked.ToUnixMs) - layout.X(picked.FromUnixMs) >= ShortestDrag)
        {
            OnRangeSelected(picked);
        }
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (_isDragging)
        {
            EndDrag(); // another window came in front
        }
    }

    private void EndDrag()
    {
        _isDragging = false; // first: giving the capture back asks again
        ClearSelection();
        ReleaseMouseCapture();
        if (!IsMouseOver)
        {
            LeavePointer();
        }
    }

    private void LeavePointer()
    {
        SetCurrentValue(HoverUnixMsProperty, null);
        if (_setsActive)
        {
            _setsActive = false;
            SetCurrentValue(ActiveSensorIdProperty, null);
        }
    }

    private int NearestLine(Layout layout, long time, double y)
    {
        var tolerance = (long)(2 * layout.MsPerUnit);
        var nearest = -1;
        var distance = NearLine;
        for (var i = 0; i < Data.Length; i++)
        {
            if (Data[i].PointAt(time, tolerance) is { } point && Math.Abs(layout.Y(point.Average) - y) is var away && away < distance)
            {
                distance = away;
                nearest = i;
            }
        }

        return nearest;
    }

    private void ClearSelection()
    {
        _anchor = null;
        _selection = null;
        _overlay.InvalidateVisual();
    }

    private void OnRangeSelected(RangeSelection picked)
    {
        var from = Math.Max(FromUnixMs, picked.FromUnixMs);
        var to = Math.Min(ToUnixMs, picked.ToUnixMs);
        if (to <= from)
        {
            return; // the range moved on meanwhile
        }

        var inside = new RangeSelection(from, to);
        RangeSelected?.Invoke(this, new RangeSelectedEventArgs(inside));
        Run(ZoomCommand, inside);
    }

    private void OnMarkClicked(IReadOnlyList<HistoryMark> marks)
    {
        MarkClicked?.Invoke(this, new RangeMarkEventArgs(marks));
        Run(MarkCommand, marks);
    }

    private static void Run(ICommand? command, object parameter)
    {
        if (command?.CanExecute(parameter) == true)
        {
            command.Execute(parameter);
        }
    }

    // ── Keyboard ──

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!e.Handled && IsKeyboardFocused)
        {
            e.Handled = Press(e.Key, Keyboard.Modifiers);
        }
    }

    /// <summary>Does what a key does; false = nothing, so the page may use it (Escape to zoom out).</summary>
    internal bool Press(Key key, ModifierKeys modifiers)
    {
        if (_layout is not { } layout || (modifiers & (ModifierKeys.Alt | ModifierKeys.Windows)) != 0)
        {
            return false;
        }

        switch (key)
        {
            case Key.Escape when _isDragging:
                EndDrag();
                return true;
            case Key.Escape when _selection is not null:
                ClearSelection();
                Announce();
                return true;
            case Key.Escape when _isReadByKeyboard && HoverUnixMs is not null:
                _isReadByKeyboard = false;
                ClearSelection(); // also a place where one was started
                SetCurrentValue(HoverUnixMsProperty, null);
                return true;
            case Key.Enter when _selection is { } picked && !_isDragging:
                ClearSelection();
                OnRangeSelected(picked);
                return true;
            case Key.Left or Key.Right or Key.Home or Key.End when !_isDragging:
                break;
            default:
                return false;
        }

        // A point at a time; where several share a pixel, a visible step.
        var step = Math.Max(Math.Max(PointMs, 1), (long)Math.Ceiling(2 * layout.MsPerUnit)) * ((modifiers & ModifierKeys.Control) != 0 ? 10 : 1);
        var now = HoverUnixMs is { } hover && hover >= FromUnixMs && hover <= ToUnixMs ? hover : (long?)null;
        var next = key switch
        {
            Key.Home => FromUnixMs,
            Key.End => ToUnixMs,
            Key.Left => now is { } at ? at - step : ToUnixMs, // it first appears at the newest reading
            _ => now is { } at ? at + step : ToUnixMs,
        };
        next = Math.Clamp(next, FromUnixMs, ToUnixMs);
        if ((modifiers & ModifierKeys.Shift) != 0)
        {
            var anchor = _anchor ??= now ?? next;
            _selection = anchor == next ? null : new RangeSelection(Math.Min(anchor, next), Math.Max(anchor, next));
            _overlay.InvalidateVisual();
        }
        else
        {
            ClearSelection();
        }

        _isReadByKeyboard = true;
        SetCurrentValue(HoverUnixMsProperty, (long?)next);
        Announce();
        return true;
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        if (_isReadByKeyboard)
        {
            _isReadByKeyboard = false;
            ClearSelection();
            SetCurrentValue(HoverUnixMsProperty, null);
        }
    }

    private void OnMarkKeyDown(object sender, KeyEventArgs e)
    {
        var step = e.Key switch
        {
            Key.Left => -1,
            Key.Right => 1,
            _ => 0,
        };
        if (step != 0)
        {
            var next = _marks.IndexOf((RangeMarkButton)sender) + step;
            if (next >= 0 && next < _marks.Count)
            {
                _marks[next].Focus();
            }

            e.Handled = true;
        }
    }

    private void Announce()
    {
        if (AutomationPeer.ListenerExists(AutomationEvents.Notification) && UIElementAutomationPeer.FromElement(this) is { } peer && ReadoutText() is { Length: > 0 } words)
        {
            peer.RaiseNotificationEvent(AutomationNotificationKind.ActionCompleted, AutomationNotificationProcessing.MostRecent, words, "SpaceDeck.Chart.Readout");
        }
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    // ── Small things ──

    private static int Folded(int colourIndex) => ((colourIndex % SeriesCount) + SeriesCount) % SeriesCount;

    private Brush BrushOf(int index) => (Brush)GetValue(SeriesBrushes[Folded(Lines![index].ColourIndex)]);

    private Brush BrushOf(HistoryMarkKind kind) => kind switch
    {
        HistoryMarkKind.Critical => (Brush)GetValue(CriticalProperty),
        HistoryMarkKind.Warning => (Brush)GetValue(WarningProperty),
        HistoryMarkKind.FanProfile => LabelBrush,
        _ => TextBrush,
    };

    private Brush BrushOfLimit(RangeChartLimit limit) => (Brush)GetValue(limit.IsCritical ? CriticalProperty : WarningProperty);

    private IEnumerable<RangeChartLimit> LimitsOfActive()
    {
        var active = ActiveIndex < Data.Length ? Data[ActiveIndex].Line.SensorId : null;

        // A limit that several sensors share is one line.
        return (Limits ?? []).Where(l => double.IsFinite(l.Value) && (l.SensorId is null || l.SensorId == active)).DistinctBy(l => (l.Value, l.IsCritical, l.IsBelow));
    }

    private double OpacityOf(int index) => Lines![index].IsStopped ? TrendGraph.StoppedOpacity : 1;

    private Pen PenOfLine(int index) => PenOf(BrushOf(index), LineThickness, DashFor(Lines![index].ColourIndex));

    private static Pen PenOf(Brush brush, double thickness, DoubleCollection? dashes = null)
    {
        var pen = new Pen(brush, thickness) { LineJoin = PenLineJoin.Round };
        if (dashes is { Count: > 0 })
        {
            pen.DashStyle = new DashStyle(dashes, 0);
            pen.DashCap = PenLineCap.Flat;
        }

        pen.Freeze();
        return pen;
    }

    private FormattedText Text(string text, Brush brush) => RangeMargin.Text(text, LabelFont, LabelSize, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    private void OnAppearanceChanged()
    {
        InvalidateMeasure(); // the times in the marks' tooltips
        InvalidateVisual();
    }

    private static void OnDataChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((RangeChart)d)._data = null;

    private static DependencyProperty Register<T>(string name, T value, PropertyChangedCallback? changed = null, bool affectsMeasure = false) => DependencyProperty.Register(
        name, typeof(T), typeof(RangeChart),
        new FrameworkPropertyMetadata(value, FrameworkPropertyMetadataOptions.AffectsRender | (affectsMeasure ? FrameworkPropertyMetadataOptions.AffectsMeasure : 0), changed));

    /// <summary>Everything a drawing needs to know, worked out once per size and data.</summary>
    private sealed record Layout(
        RangeBox Plot, long From, long To, RangeScale Scale, IReadOnlyList<RangeTimeTick> Times, IReadOnlyList<RangeGap> Gaps,
        (HistoryPoint Lowest, HistoryPoint Highest)?[] Extremes, RangeClock Clock, double TextHeight, double Margin)
    {
        public double MsPerUnit => (To - From) / Plot.Width;

        public static Layout? Of(RangeChart chart, Size size)
        {
            var (from, to) = (chart.FromUnixMs, chart.ToUnixMs);
            var height = chart.Text("0", chart.LabelBrush).Height;
            var top = Math.Ceiling(chart.StripHeight + (height / 2));
            var margin = chart.MarginFor(size.Width);
            var plot = new RangeBox(chart.AxisWidth, top, size.Width - chart.AxisWidth - margin, size.Height - top - Math.Ceiling(height) - 8);
            if (to <= from || plot.Width < RangeMargin.LeastPlot || plot.Height < 30)
            {
                return null;
            }

            var data = chart.Data;
            var extremes = Array.ConvertAll(data, d => d.Extremes(from, to));
            var known = extremes.OfType<(HistoryPoint Lowest, HistoryPoint Highest)>().ToList();
            double lowest = known.Count == 0 ? double.NaN : known.Min(e => RangeLineData.SpreadOf(e.Lowest).Low);
            double highest = known.Count == 0 ? double.NaN : known.Max(e => RangeLineData.SpreadOf(e.Highest).High);

            // All limits, also those of the other lines: the scale must not change under the pointer.
            var limit = (chart.Limits ?? []).Select(l => l.Value).Where(double.IsFinite).DefaultIfEmpty(double.NaN).Max();
            var clock = RangeChart.Clock;
            var scale = chart.ScaleFor(lowest, highest, limit, Math.Clamp((int)(plot.Height / (2.2 * height)) + 1, 2, 6));
            var widest = chart.Text("12:30 PM", chart.LabelBrush).Width;
            var times = RangeChartGeometry.TimeTicks(from, to, Math.Clamp((int)(plot.Width / (widest + 24)), 2, 14), clock);
            return new Layout(plot, from, to, scale, times, RangeChartGeometry.CommonGaps(data.Select(d => d.Gaps(from, to))), extremes, clock, height, margin);
        }

        public double X(long ms) => Plot.Left + ((ms - From) / (double)(To - From) * Plot.Width);

        public double Y(double value) => Plot.Bottom - (Scale.PositionOf(value) * Plot.Height);

        public long TimeAt(double x) => Math.Clamp(From + (long)Math.Round((x - Plot.Left) * MsPerUnit), From, To);
    }

    /// <summary>The frozen shapes of the lines; kept while size, range and data stay, whatever the colours do.</summary>
    private sealed class DrawnLines(Layout layout, RangeLineData[] data)
    {
        private readonly StreamGeometry?[] _lines = new StreamGeometry?[data.Length];
        private readonly StreamGeometry?[] _bands = new StreamGeometry?[data.Length];
        private readonly RangeInk?[] _inks = new RangeInk?[data.Length];

        public bool IsFor(Layout other, RangeLineData[] otherData) => data == otherData && layout.Plot == other.Plot
            && (layout.From, layout.To, layout.Scale.Low, layout.Scale.High) == (other.From, other.To, other.Scale.Low, other.Scale.High);

        /// <summary>Where a line is, for the places of the texts.</summary>
        public RangeInk Ink(int index) => _inks[index] ??= RangeInk.Of(data[index], layout.Plot, layout.From, layout.To, layout.Scale);

        public StreamGeometry Line(int index) => _lines[index] ??= Draw(data[index], static (context, points, at) =>
        {
            context.BeginFigure(at(points[0], points[0].Average), isFilled: false, isClosed: false);
            if (points.Count == 1)
            {
                // A single point between two gaps would draw nothing.
                var dot = at(points[0], points[0].Average);
                context.BeginFigure(new Point(dot.X - 1, dot.Y), isFilled: false, isClosed: false);
                context.LineTo(new Point(dot.X + 1, dot.Y), isStroked: true, isSmoothJoin: false);
            }

            for (var i = 1; i < points.Count; i++)
            {
                context.LineTo(at(points[i], points[i].Average), isStroked: true, isSmoothJoin: true);
            }
        });

        public StreamGeometry Band(int index) => _bands[index] ??= Draw(data[index], static (context, points, at) =>
        {
            // Along the highest values, back along the lowest.
            context.BeginFigure(at(points[0], RangeLineData.SpreadOf(points[0]).High), isFilled: true, isClosed: true);
            for (var i = 1; i < points.Count; i++)
            {
                context.LineTo(at(points[i], RangeLineData.SpreadOf(points[i]).High), isStroked: false, isSmoothJoin: false);
            }

            for (var i = points.Count - 1; i >= 0; i--)
            {
                context.LineTo(at(points[i], RangeLineData.SpreadOf(points[i]).Low), isStroked: false, isSmoothJoin: false);
            }
        });

        private StreamGeometry Draw(RangeLineData line, Action<StreamGeometryContext, List<HistoryPoint>, Func<HistoryPoint, float, Point>> draw)
        {
            var geometry = new StreamGeometry();
            using (var context = geometry.Open())
            {
                var (first, last) = line.Around(layout.From, layout.To);
                var points = new List<HistoryPoint>(line.Line.Points.Count);
                foreach (var (start, end) in line.Runs)
                {
                    points.Clear();
                    for (var i = Math.Max(start, first); i < end && i <= last; i++)
                    {
                        points.Add(line.Line.Points[i]);
                    }

                    if (points.Count > 0)
                    {
                        draw(context, points, (point, value) => new Point(layout.X(point.AtUnixMs), layout.Y(value)));
                    }
                }
            }

            geometry.Freeze();
            return geometry;
        }
    }

    /// <summary>Read out as "Temperatures. CPU Package: lowest 41 °C, highest 88 °C at 11:32 PM."; its value is the readout.</summary>
    private sealed class Peer(RangeChart owner) : FrameworkElementAutomationPeer(owner), IValueProvider
    {
        public bool IsReadOnly => true;

        public string Value => owner.ReadoutText();

        public void SetValue(string value) => throw new InvalidOperationException("The readout only shows readings.");

        public override object? GetPattern(PatternInterface patternInterface) => patternInterface == PatternInterface.Value ? this : base.GetPattern(patternInterface);

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Custom;

        protected override string GetLocalizedControlTypeCore() => "chart";

        protected override string GetClassNameCore() => nameof(RangeChart);

        protected override string GetNameCore()
        {
            var name = base.GetNameCore();
            return string.IsNullOrEmpty(name) ? owner.Summary() : $"{name}. {owner.Summary()}";
        }

        protected override string GetHelpTextCore() => base.GetHelpTextCore() is { Length: > 0 } own ? own
            : "Left and Right move the readout. With Shift they select, Enter zooms in on it, Escape drops it.";
    }
}
