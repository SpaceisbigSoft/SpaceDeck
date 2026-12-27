using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using SpaceDeck.App.Services;
using SpaceDeck.App.Themes;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Readings;

namespace SpaceDeck.App.Controls;

/// <summary>How a <see cref="ReadingBox"/> is laid out.</summary>
public enum ReadingBoxLook
{
    /// <summary>Name, large value, graph, and the low and the peak under its two ends.</summary>
    Normal,

    /// <summary>The same with a wide graph beside the text: a reading alone in its row.</summary>
    Wide,

    /// <summary>Compact, for a processor's cores: name, value and a small graph.</summary>
    Core,

    /// <summary>As <see cref="Normal"/> with a high graph.</summary>
    Large,
}

/// <summary>
/// One reading on the Devices dashboard: name, value, a filled graph of the last minutes, low and peak. It draws everything
/// itself into three drawings of its own, so a new reading measures nothing again and repaints only what changed. Its height
/// never depends on what it shows. Listens only while loaded; draws only while visible.
/// </summary>
public sealed class ReadingBox : FrameworkElement, IPixelGridElement
{
    /// <summary>The time a graph shows.</summary>
    public const int HistoryMinutes = 5;

    /// <summary>Every size of the box, at the normal text size.</summary>
    private static class Sizes
    {
        public const double BodyText = 14; // the skins' normal text size: scale 1

        public const double NormalHeight = 128;
        public const double WideHeight = 92;
        public const double CoreHeight = 66;
        public const double LargeHeight = 200;

        public const double Name = 13;
        public const double Value = 25;
        public const double Unit = 13;
        public const double Words = 15; // "No reading"
        public const double Small = 12; // low, peak, limit

        public const double NameTop = 7;
        public const double ValueTop = 25;
        public const double ValueLine = 36;
        public const double GraphTop = 65;
        public const double Graph = 32;
        public const double SmallTop = 101;
        public const double WideSmallTop = 62;
        public const double WideGraph = 58;
        public const double WideText = 0.32; // the text's share of the width
        public const double WideLeastText = 112;
        public const double WideGap = 16;

        public const double CoreName = 12;
        public const double CoreValue = 16;
        public const double CoreUnit = 11;
        public const double CoreWords = 12;
        public const double CoreNameTop = 5;
        public const double CoreValueTop = 21;
        public const double CoreValueLine = 20;
        public const double CoreGraphTop = 42;
        public const double CoreGraph = 15;

        public const double Mark = 11;
        public const double MarkGap = 5;
        public const double UnitGap = 5;
        public const double RangeGap = 8;
        public const double Line = 1.5;
        public const double Dot = 2.2;
        public const double Fill = 0.12;
        public const double LimitLine = 0.65;

        /// <summary>The graph has about this many steps, most with one point; a short peak in one has its own.</summary>
        public const int Steps = 50;

        /// <summary>Readings closer together than this share of the graph's height are drawn as their mean: it keeps the line calm.</summary>
        public const double Calm = 0.08;
    }

    /// <summary>A long number is written smaller, down to this share, before it is cut off.</summary>
    private static readonly double[] ValueSizes = [1, 0.84, 0.7, 0.6];

    public static readonly DependencyProperty SensorProperty = DependencyProperty.Register(
        nameof(Sensor), typeof(SensorItem), typeof(ReadingBox), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnSensorChanged));

    public static readonly DependencyProperty LabelProperty = DependencyProperty.Register(
        nameof(Label), typeof(string), typeof(ReadingBox), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty DeviceNameProperty = DependencyProperty.Register(
        nameof(DeviceName), typeof(string), typeof(ReadingBox), new FrameworkPropertyMetadata(null));

    public static readonly DependencyProperty HidesNameProperty = DependencyProperty.Register(
        nameof(HidesName), typeof(bool), typeof(ReadingBox), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty InkProperty = Brush(nameof(Ink), null);

    public static readonly DependencyProperty LookProperty = DependencyProperty.Register(
        nameof(Look), typeof(ReadingBoxLook), typeof(ReadingBox),
        new FrameworkPropertyMetadata(ReadingBoxLook.Normal, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender, OnLookChanged));

    /// <summary>A click, Enter or Space: show the reading large. Bubbles, so the card can listen once for all its boxes.</summary>
    public static readonly RoutedEvent OpenedEvent = EventManager.RegisterRoutedEvent(
        nameof(Opened), RoutingStrategy.Bubble, typeof(RoutedEventHandler), typeof(ReadingBox));

    // From the skin.
    private static readonly DependencyProperty TextProperty = Brush("Text", Brushes.Gray);
    private static readonly DependencyProperty MutedProperty = Brush("Muted", Brushes.Gray);
    private static readonly DependencyProperty RuleProperty = Brush("Rule", Brushes.Gray);
    private static readonly DependencyProperty WarningProperty = Brush("Warning", Brushes.Gray);
    private static readonly DependencyProperty CriticalProperty = Brush("Critical", Brushes.Gray);

    private static readonly DependencyProperty FontFamilyProperty = TextElement.FontFamilyProperty.AddOwner(
        typeof(ReadingBox), new FrameworkPropertyMetadata(SystemFonts.MessageFontFamily, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly DependencyProperty BodySizeProperty = DependencyProperty.Register(
        "BodySize", typeof(double), typeof(ReadingBox),
        new FrameworkPropertyMetadata(Sizes.BodyText, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>The boxes with something new to draw: one task for all of them, after all readings of an update are in.</summary>
    [ThreadStatic]
    private static List<ReadingBox>? _waiting;

    /// <summary>One scale for all cores of a processor, by device and kind: side by side, a higher line must be a higher reading.</summary>
    [ThreadStatic]
    private static Dictionary<(string HardwareId, SensorKind Kind), CoreScale>? _coreScales;

    /// <summary>The scales whose cores need another range than before: worked out once each, when all readings of an update are in.</summary>
    [ThreadStatic]
    private static HashSet<CoreScale>? _changedScales;

    [ThreadStatic]
    private static bool _isScheduled;

    private sealed class CoreScale((string HardwareId, SensorKind Kind) key)
    {
        public (string HardwareId, SensorKind Kind) Key => key;

        /// <summary>Its cores, and what each needs; null while one has no points.</summary>
        public Dictionary<ReadingBox, (double Min, double Max)?> Needs { get; } = [];

        public (double Low, double High)? Range { get; set; }
    }

    private readonly DrawingVisual _words = new();
    private readonly DrawingVisual _number = new();
    private readonly DrawingVisual _graph = new();
    private readonly long[] _times = new long[Sizes.Steps * 4];
    private readonly float[] _values = new float[Sizes.Steps * 4];

    private SensorItem? _heard;
    private CoreScale? _scale;
    private ToolTip? _tip;
    private TimeSeries? _heardHistory;
    private Window? _window;
    private bool _isWaiting;
    private bool _isBehind;
    private bool _isPressed;
    private int _valueSize;
    private double _drawnUnit;
    private Shown _shown = Shown.Nothing;
    private (double Low, double High)? _range;
    private (double Low, double High)? _drawnRange;
    private (Brush Brush, Brush Fill, Pen Line, Pen Limit)? _inks;

    public ReadingBox()
    {
        SetResourceReference(FontFamilyProperty, "Skin.Font.Body");
        SetResourceReference(BodySizeProperty, "Skin.Size.Body");
        SetResourceReference(TextProperty, "Skin.Text");
        SetResourceReference(MutedProperty, "Skin.TextMuted");
        SetResourceReference(RuleProperty, "Skin.Grid");
        SetResourceReference(WarningProperty, "Skin.Warning");
        SetResourceReference(CriticalProperty, "Skin.Critical");
        SetResourceReference(FocusVisualStyleProperty, "Ui.FocusRing");
        Cursor = Cursors.Hand;
        AddVisualChild(_words);
        AddVisualChild(_number);
        AddVisualChild(_graph);
        PixelGrid.Follow(this);
        Loaded += (_, _) => Listen(true);
        Unloaded += (_, _) => Listen(false);

        // Not while hidden (in the tray, another page): catch up when shown.
        IsVisibleChanged += (_, _) => OnWindowState(null, EventArgs.Empty);
    }

    public event RoutedEventHandler Opened
    {
        add => AddHandler(OpenedEvent, value);
        remove => RemoveHandler(OpenedEvent, value);
    }

    public SensorItem? Sensor
    {
        get => (SensorItem?)GetValue(SensorProperty);
        set => SetValue(SensorProperty, value);
    }

    /// <summary>The name to show; null or empty = the sensor's own.</summary>
    public string? Label
    {
        get => (string?)GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    /// <summary>The card's heading ("RTX 3060 Ti"): only said by a screen reader, before the name.</summary>
    public string? DeviceName
    {
        get => (string?)GetValue(DeviceNameProperty);
        set => SetValue(DeviceNameProperty, value);
    }

    /// <summary>The name stands right above the box already: not drawn, only said by a screen reader and in the tooltip.</summary>
    public bool HidesName
    {
        get => (bool)GetValue(HidesNameProperty);
        set => SetValue(HidesNameProperty, value);
    }

    /// <summary>The colour of the graph, by kind of reading; null = the text's colour.</summary>
    public Brush? Ink
    {
        get => (Brush?)GetValue(InkProperty);
        set => SetValue(InkProperty, value);
    }

    public ReadingBoxLook Look
    {
        get => (ReadingBoxLook)GetValue(LookProperty);
        set => SetValue(LookProperty, value);
    }

    /// <summary>What <see cref="HeightOf"/> needs in the skin of now: 1, more in one with larger text (High contrast).</summary>
    public static double SkinScale => ScaleOf(SkinManager.Double("Skin.Size.Body", Sizes.BodyText));

    double IPixelGridElement.DrawnUnit => _drawnUnit;

    /// <summary>What stands under the graph: low and peak, or the limit that is passed; empty in a core's box.</summary>
    internal string FootText => Look == ReadingBoxLook.Core ? "" : _shown.Level != AlertLevel.Normal ? _limitWords : _rangeWords;

    /// <summary>What stands in place of the number, or the number with its unit.</summary>
    internal string ValueText => _shown.Value;

    private double Scale => ScaleOf((double)GetValue(BodySizeProperty));

    protected override int VisualChildrenCount => 3;

    private string _rangeWords = "";
    private string _limitWords = "";

    /// <summary>The height of a box, whatever it shows.</summary>
    /// <param name="scale">1 = the sizes at the normal text size (<see cref="SkinScale"/>).</param>
    public static double HeightOf(ReadingBoxLook look, double scale = 1) => Math.Ceiling(scale * look switch
    {
        ReadingBoxLook.Core => Sizes.CoreHeight,
        ReadingBoxLook.Wide => Sizes.WideHeight,
        ReadingBoxLook.Large => Sizes.LargeHeight,
        _ => Sizes.NormalHeight,
    });

    /// <summary>What a large box has more than a normal one: all of it goes to the graph.</summary>
    private double MoreGraph => Look == ReadingBoxLook.Large ? Sizes.LargeHeight - Sizes.NormalHeight : 0;

    /// <summary>The whole reading as a sentence, for screen readers.</summary>
    internal static string Describe(SensorItem sensor, string? label, string? device = null)
    {
        ArgumentNullException.ThrowIfNull(sensor);
        var shown = Shown.Of(sensor, label);
        var limit = shown.Level == AlertLevel.Normal ? "" : LowerFirst(shown.LimitWords[0]);
        var level = shown.Level == AlertLevel.Normal ? "" : LowerFirst(shown.Level.ToString());
        return string.Join(", ", new[]
        {
            device,
            shown.Name,
            sensor.State.HasValue ? shown.Value : LowerFirst(sensor.State.Text),
            sensor.State.Kind == ReadingStateKind.StoppedFan ? "stopped" : null,
            limit.StartsWith(level, StringComparison.Ordinal) ? null : level, // "critical from 95 °C" says it already
            limit,
            shown.Low.Length == 0 ? null : $"lowest {shown.LowInFull}, highest {shown.PeakInFull}",
        }.Where(part => !string.IsNullOrWhiteSpace(part)));
    }

    protected override Visual GetVisualChild(int index) => index switch
    {
        0 => _graph,
        1 => _words,
        2 => _number,
        _ => throw new ArgumentOutOfRangeException(nameof(index)),
    };

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 160 : 0, HeightOf(Look, Scale));

    /// <summary>Everything anew: another size, skin, sensor or colour. A new reading comes by <see cref="Follow"/> instead.</summary>
    protected override void OnRender(DrawingContext drawingContext)
    {
        _drawnUnit = PixelGrid.UnitOf(this);
        _isBehind = false;
        _inks = null;
        _valueSize = 0;
        _shown = Sensor is { } sensor ? Shown.Of(sensor, Label) : Shown.Nothing;
        DrawWords();
        DrawNumber();
        TakeRange();
        UpdateTip();
        DrawGraph();
        if (Look == ReadingBoxLook.Core && _heard is not null)
        {
            Wait(); // the cores beside it may still change the scale
        }
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        PixelGrid.RedrawLater(this);
    }

    protected override HitTestResult HitTestCore(PointHitTestParameters hitTestParameters)
    {
        ArgumentNullException.ThrowIfNull(hitTestParameters);
        return new PointHitTestResult(this, hitTestParameters.HitPoint); // all of it, also between the letters
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    protected override void OnMouseEnter(MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        ToolTip = _tip = new ToolTip();
        UpdateTip();
        DrawWords(); // the name is underlined: it can be clicked
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _isPressed = false;
        _tip = null;
        DrawWords();
    }

    /// <summary>While the pointer is on the box: the tooltip says what the box shows, also when it is open already.</summary>
    private void UpdateTip()
    {
        if (_tip is not null)
        {
            _tip.Content = Sensor is { } sensor ? TipOf(sensor, Label) : null;
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        _isPressed = true;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_isPressed)
        {
            _isPressed = false;
            e.Handled = true;
            Open();
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!e.Handled && e.Key is Key.Enter or Key.Space && !e.IsRepeat && Keyboard.Modifiers == ModifierKeys.None)
        {
            e.Handled = true;
            Open();
        }
    }

    /// <summary>The tooltip: the whole name, what it means, what is wrong, low and peak, the limits.</summary>
    internal static string TipOf(SensorItem sensor, string? label)
    {
        var shown = Shown.Of(sensor, label);
        var limits = SensorCell.FullLimit(sensor);
        return string.Join(Environment.NewLine, new[]
        {
            shown.Name == sensor.ListName ? shown.Name : $"{shown.Name} ({sensor.ListName})",
            SensorHints.For(sensor.OriginalName, sensor.Kind, sensor.HardwareKind),
            sensor.State.Text,
            shown.Level == AlertLevel.Normal ? null : shown.LimitWords[0],
            shown.Low.Length == 0 ? null : $"Low {shown.LowInFull}, peak {shown.PeakInFull}",
            limits.StartsWith("no ", StringComparison.Ordinal) ? null : UpperFirst(limits),
        }.Where(line => !string.IsNullOrEmpty(line)));
    }

    private static double ScaleOf(double bodySize) => Math.Max(1, bodySize / Sizes.BodyText);

    private static string LowerFirst(string text) => text.Length == 0 ? text : char.ToLowerInvariant(text[0]) + text[1..];

    private static string UpperFirst(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

    private static DependencyProperty Brush(string name, Brush? value) => DependencyProperty.Register(
        name, typeof(Brush), typeof(ReadingBox), new FrameworkPropertyMetadata(value, FrameworkPropertyMetadataOptions.AffectsRender));

    private static void OnSensorChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var box = (ReadingBox)d;
        box._range = null;
        if (box.IsLoaded)
        {
            box.Listen(true);
        }
    }

    private static void OnLookChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var box = (ReadingBox)d;
        box._range = null;
        if (box._heard is not null)
        {
            box.ShareScale(true);
        }
    }

    private void Open() => RaiseEvent(new RoutedEventArgs(OpenedEvent, this));

    private void Listen(bool on)
    {
        if (_heard is not null)
        {
            _heard.PropertyChanged -= OnReading;
        }

        if (_heardHistory is not null)
        {
            _heardHistory.Changed -= Wait;
        }

        if (_window is not null)
        {
            _window.StateChanged -= OnWindowState;
            _window = null;
        }

        ReadingStates.LostChanged -= Wait;
        ReadingStates.FullLoadChanged -= OnStateChanged;
        ShareScale(false);
        _heard = on ? Sensor : null;
        _heardHistory = _heard?.History;
        if (_heard is null || _heardHistory is null)
        {
            return;
        }

        ShareScale(true);
        _heard.PropertyChanged += OnReading;
        _heardHistory.Changed += Wait;
        _window = Window.GetWindow(this);
        if (_window is not null)
        {
            _window.StateChanged += OnWindowState;
        }

        ReadingStates.LostChanged += Wait;
        ReadingStates.FullLoadChanged += OnStateChanged; // a mark can run out while the reading stays the same
        Wait();
    }

    /// <summary>Joins or leaves the scale of its processor's cores.</summary>
    private void ShareScale(bool on)
    {
        if (_scale is { } old)
        {
            _scale = null;
            old.Needs.Remove(this);
            ScaleChanged(old);
            if (old.Needs.Count == 0)
            {
                _coreScales?.Remove(old.Key);
            }
        }

        if (on && _heard is not null && Look == ReadingBoxLook.Core)
        {
            _coreScales ??= [];
            var key = (_heard.HardwareId, _heard.Kind);
            if (!_coreScales.TryGetValue(key, out _scale))
            {
                _coreScales[key] = _scale = new CoreScale(key);
            }

            _scale.Needs[this] = null;
        }
    }

    /// <summary>What a core's graph needs of the scale; null = nothing, it has no points.</summary>
    private void Need((double Min, double Max)? need)
    {
        if (_scale is not null && _scale.Needs[this] != need)
        {
            _scale.Needs[this] = need;
            (_changedScales ??= []).Add(_scale);
        }
    }

    private void ScaleChanged(CoreScale scale)
    {
        (_changedScales ??= []).Add(scale);
        Schedule();
    }

    /// <summary>There to be seen; WPF still calls what is in a minimized window visible.</summary>
    private bool IsOnScreen => IsVisible && _window is not { WindowState: WindowState.Minimized };

    private void OnWindowState(object? sender, EventArgs e)
    {
        if (_isBehind && IsOnScreen)
        {
            InvalidateVisual();
        }

        if (_scale is not null)
        {
            ScaleChanged(_scale); // only the cores that are seen count
        }
    }

    private void OnReading(object? sender, PropertyChangedEventArgs e) => Wait();

    private void OnStateChanged(string id)
    {
        if (id == _heard?.Id)
        {
            Wait();
        }
    }

    /// <summary>A reading raises many events: looks once, after all of them.</summary>
    private void Wait()
    {
        if (_isWaiting || _isBehind)
        {
            return;
        }

        if (!IsOnScreen)
        {
            _isBehind = true;
            return;
        }

        _isWaiting = true;
        (_waiting ??= []).Add(this);
        Schedule();
    }

    private void Schedule()
    {
        if (!_isScheduled)
        {
            _isScheduled = true;
            Dispatcher.BeginInvoke(DispatcherPriority.Render, DrawWaiting);
        }
    }

    private static void DrawWaiting()
    {
        _isScheduled = false;
        var boxes = _waiting ?? [];
        _waiting = null;
        foreach (var box in boxes)
        {
            box._isWaiting = false;
            if (box._drawnUnit > 0) // else its first drawing is still to come
            {
                box.Follow();
            }
        }

        // The graphs last: the scale of the cores goes by all of them, and another one is for all of them.
        var graphs = boxes.ToHashSet();
        var scales = _changedScales ?? [];
        _changedScales = null;
        foreach (var scale in scales.Where(SetRange))
        {
            graphs.UnionWith(scale.Needs.Keys);
        }

        foreach (var box in graphs)
        {
            box._isBehind |= !box.IsOnScreen;
            if (box._drawnUnit > 0 && !box._isBehind)
            {
                box.DrawGraph();
            }
        }
    }

    /// <summary>The range that all cores of a scale fit in; false when it stays.</summary>
    private static bool SetRange(CoreScale scale)
    {
        var (min, max, span) = (double.MaxValue, double.MinValue, default(SparklineSpan));
        foreach (var (box, need) in scale.Needs)
        {
            if (need is { } its && box.IsOnScreen && box.Sensor is { } sensor)
            {
                (min, max, span) = (Math.Min(min, its.Min), Math.Max(max, its.Max), sensor.SparklineSpan);
            }
        }

        var before = scale.Range;
        if (min <= max)
        {
            scale.Range = SparklineScale.Steady(before, min, max, span);
        }

        return scale.Range != before;
    }

    /// <summary>Draws again what changed since the last time.</summary>
    private void Follow()
    {
        if (!IsOnScreen)
        {
            _isBehind = true;
            return;
        }

        var before = _shown;
        _shown = Sensor is { } sensor ? Shown.Of(sensor, Label) : Shown.Nothing;
        if (_shown.Level != before.Level)
        {
            _inks = null;
        }

        if (!_shown.HasSameWords(before))
        {
            DrawWords();
        }

        if (_shown.Value != before.Value || _shown.IsNumber != before.IsNumber || _shown.Level != before.Level)
        {
            DrawNumber();
        }

        UpdateTip();
        TakeRange();
    }

    private Brush InkFor(AlertLevel level) => (Brush)GetValue(level switch
    {
        AlertLevel.Critical => CriticalProperty,
        AlertLevel.Warning => WarningProperty,
        _ => TextProperty,
    });

    /// <summary>The width of the texts: beside the wide graph there is less.</summary>
    private double TextWidth => Look != ReadingBoxLook.Wide ? ActualWidth
        : Math.Min(Math.Max(Sizes.WideLeastText * Scale, (ActualWidth - Sizes.WideGap) * Sizes.WideText), ActualWidth / 2);

    /// <summary>The line above, the name with its mark, and the line under the graph.</summary>
    private void DrawWords()
    {
        using var dc = _words.RenderOpen();
        _rangeWords = _limitWords = "";
        var (scale, width) = (Scale, TextWidth);
        if (width < 1 || _drawnUnit <= 0)
        {
            return;
        }

        PixelGrid.PushCorner(dc);
        var isPast = _shown.Level != AlertLevel.Normal;
        var rule = PixelGrid.Whole(isPast ? 2 : 1, _drawnUnit) / _drawnUnit;
        dc.DrawRectangle(isPast ? InkFor(_shown.Level) : (Brush)GetValue(RuleProperty), null, new Rect(0, 0, ActualWidth, rule));

        var isCore = Look == ReadingBoxLook.Core;
        var mark = _shown.IsLost || (isCore && isPast) ? Sizes.Mark * scale : 0;
        var room = width - (mark > 0 ? mark + (Sizes.MarkGap * scale) : 0);
        var top = (isCore ? Sizes.CoreNameTop : Sizes.NameTop) * scale;
        if (_shown.Name.Length > 0 && room >= 1)
        {
            var name = Text(_shown.Name, (isCore ? Sizes.CoreName : Sizes.Name) * scale, (Brush)GetValue(MutedProperty));
            Cut(name, room);
            if (IsMouseOver)
            {
                name.SetTextDecorations(TextDecorations.Underline);
            }

            if (!HidesName)
            {
                dc.DrawText(name, new Point(0, top));
            }

            if (mark > 0)
            {
                var level = isPast ? _shown.Level : AlertLevel.Warning;
                StateMark.Draw(dc, level, InkFor(level), new Point(HidesName ? 0 : Math.Min(name.Width, room) + (Sizes.MarkGap * scale), top + ((name.Height - mark) / 2)), mark);
            }
        }

        if (!isCore)
        {
            var foot = (Look == ReadingBoxLook.Wide ? Sizes.WideSmallTop : Sizes.SmallTop + MoreGraph) * scale;
            if (isPast)
            {
                DrawLimit(dc, foot, width, scale);
            }
            else
            {
                DrawRange(dc, foot, width, scale);
            }
        }

        dc.Pop();
    }

    /// <summary>"▲ Warns at 85 °C", as much of it as fits.</summary>
    private void DrawLimit(DrawingContext dc, double top, double width, double scale)
    {
        var mark = Sizes.Mark * scale;
        var left = mark + (Sizes.MarkGap * scale);
        var brush = InkFor(_shown.Level);
        FormattedText? text = null;
        foreach (var words in _shown.LimitWords)
        {
            _limitWords = words;
            text = Text(words, Sizes.Small * scale, brush);
            text.SetFontWeight(FontWeights.SemiBold);
            if (left + text.Width <= width)
            {
                break;
            }
        }

        if (text is null || width - left < 1)
        {
            return;
        }

        Cut(text, width - left);
        StateMark.Draw(dc, _shown.Level, brush, new Point(0, top + ((text.Height - mark) / 2)), mark);
        dc.DrawText(text, new Point(left, top));
    }

    /// <summary>
    /// "Low 32" at the left and "Peak 51" at the right; arrows where the words don't fit, only the peak where that doesn't
    /// either. It goes by the widest number that is usual for the kind, so the words stay when a digit more comes.
    /// </summary>
    private void DrawRange(DrawingContext dc, double top, double width, double scale)
    {
        if (_shown.Low.Length == 0)
        {
            return;
        }

        foreach (var (low, peak) in new[] { ("Low ", "Peak "), ("↓ ", "↑ ") })
        {
            var left = Part(low, _shown.Low);
            var right = Part(peak, _shown.Peak);
            var widest = Part(low, _shown.Widest).Width + Part(peak, _shown.Widest).Width;
            if (Math.Max(widest, left.Width + right.Width) + (Sizes.RangeGap * scale) <= width)
            {
                dc.DrawText(left, new Point(0, top));
                dc.DrawText(right, new Point(width - right.Width, top));
                _rangeWords = $"{low}{_shown.Low} {peak}{_shown.Peak}";
                return;
            }
        }

        var only = Part("↑ ", _shown.Peak);
        Cut(only, width);
        dc.DrawText(only, new Point(0, top));
        _rangeWords = "↑ " + _shown.Peak;

        FormattedText Part(string word, string number)
        {
            var text = Text(word + number, Sizes.Small * scale, (Brush)GetValue(MutedProperty));
            text.SetForegroundBrush((Brush)GetValue(TextProperty), word.Length, number.Length);
            return text;
        }
    }

    private void DrawNumber()
    {
        using var dc = _number.RenderOpen();
        var (scale, width, isCore) = (Scale, TextWidth, Look == ReadingBoxLook.Core);
        if (width < 1 || _shown.Value.Length == 0)
        {
            return;
        }

        var (top, line) = isCore ? (Sizes.CoreValueTop * scale, Sizes.CoreValueLine * scale) : (Sizes.ValueTop * scale, Sizes.ValueLine * scale);
        if (!_shown.IsNumber)
        {
            var words = Text(_shown.Value, (isCore ? Sizes.CoreWords : Sizes.Words) * scale, (Brush)GetValue(MutedProperty));
            Cut(words, width);
            dc.DrawText(words, new Point(0, top + ((line - words.Height) / 2)));
            return;
        }

        var space = _shown.Value.IndexOf(' ', StringComparison.Ordinal);
        var (digits, unit) = space < 0 ? (_shown.Value, "") : (_shown.Value[..space], _shown.Value[(space + 1)..]);
        var isPast = _shown.Level != AlertLevel.Normal;
        var ink = InkFor(_shown.Level);
        var small = unit.Length == 0 ? null : Text(unit, (isCore ? Sizes.CoreUnit : Sizes.Unit) * scale, isPast ? ink : (Brush)GetValue(MutedProperty));
        var gap = small is null ? 0 : (isCore ? Sizes.UnitGap - 2 : Sizes.UnitGap) * scale;
        var full = (isCore ? Sizes.CoreValue : Sizes.Value) * scale;

        // The size only gets smaller until the box is laid out anew: at a border it would change with every reading.
        var number = Text(digits, full * ValueSizes[_valueSize], ink);
        while (number.Width + gap + (small?.Width ?? 0) > width && _valueSize < ValueSizes.Length - 1)
        {
            number = Text(digits, full * ValueSizes[++_valueSize], ink);
        }

        // All numbers stand on one line, whatever their size.
        var baseline = top + (line * 0.76);
        var hasRoom = number.Width + gap + (small?.Width ?? 0) <= width;
        if (!hasRoom)
        {
            small = null; // the number itself first
            Cut(number, width);
        }

        dc.DrawText(number, new Point(0, baseline - number.Baseline));
        if (small is not null)
        {
            dc.DrawText(small, new Point(number.Width + gap, baseline - small.Baseline));
        }
    }

    private void DrawGraph()
    {
        using var dc = _graph.RenderOpen();
        var scale = Scale;
        var (left, top, height) = Look switch
        {
            ReadingBoxLook.Core => (0, Sizes.CoreGraphTop * scale, Sizes.CoreGraph * scale),
            ReadingBoxLook.Wide => (TextWidth + (Sizes.WideGap * scale), (HeightOf(Look, scale) - (Sizes.WideGraph * scale)) / 2, Sizes.WideGraph * scale),
            _ => (0, Sizes.GraphTop * scale, (Sizes.Graph + MoreGraph) * scale),
        };
        var width = ActualWidth - left;
        if (width < 12 || _drawnUnit <= 0)
        {
            return;
        }

        // The base line in whole device pixels.
        PixelGrid.PushCorner(dc);
        var hair = PixelGrid.Whole(1, _drawnUnit) / _drawnUnit;
        var bottom = Math.Round((top + height) * _drawnUnit) / _drawnUnit;
        dc.DrawRectangle((Brush)GetValue(RuleProperty), null, new Rect(left, bottom - hair, width, hair));
        if (Sensor is { } sensor)
        {
            DrawLine(dc, sensor, new Rect(left, top, width, bottom - hair - top));
        }

        dc.Pop();
    }

    /// <summary>The scale the graph needs: every reading in it, also the shortest peak and the newest.</summary>
    private void TakeRange()
    {
        var (min, max) = Sensor?.History is { } history ? history.Range(history.LastTime - WindowMs) : (float.NaN, float.NaN);
        if (Sensor is not { } sensor || float.IsNaN(min))
        {
            Need(null);
            return;
        }

        var need = (Min: (double)min, Max: (double)max);
        if (_shown.Limit is { } limit)
        {
            need = (Math.Min(need.Min, limit), Math.Max(need.Max, limit)); // the reading is past it, so this is hardly ever new
        }

        Need(need);
        if (_scale is null)
        {
            _range = SparklineScale.Steady(_range, need.Min, need.Max, sensor.SparklineSpan);
        }
        else if (_scale.Range is null)
        {
            SetRange(_scale); // the first of them; the others follow with the next batch
        }
    }

    private const long WindowMs = HistoryMinutes * 60_000L;

    /// <summary>The points of the graph. Only when its scale is known: that says what is too small to be seen.</summary>
    private int TakePoints(TimeSeries history, double height)
    {
        var last = history.LastTime;
        var step = Math.Max(1, (Math.Min(WindowMs, last - history.FirstTime) + (Sizes.Steps * 1000L) - 1) / Sizes.Steps / 1000) * 1000; // whole seconds, rounded up: more points have no room
        return history.Thin(last - WindowMs, step, (float)(height * Sizes.Calm), _times, _values);
    }

    /// <summary>The ends of the graph as drawn, in the sensor's base unit; null without one.</summary>
    internal (double Low, double High)? DrawnRange => _drawnRange;

    private void DrawLine(DrawingContext dc, SensorItem sensor, Rect area)
    {
        // What there is so far fills the width, as in the other small graphs.
        var history = sensor.History;
        var last = history.LastTime;
        var since = Math.Max(last - WindowMs, history.FirstTime);
        _drawnRange = _scale is null ? _range : _scale.Range;
        if (last - since < 2000 || _drawnRange is not var (low, high))
        {
            return;
        }

        var count = TakePoints(history, high - low);
        if (count < 2)
        {
            return;
        }

        var dot = Sizes.Dot * Scale;
        double X(long time) => area.Left + (Math.Clamp((time - since) / (double)(last - since), 0, 1) * (area.Width - dot - 1));
        double Y(double value) => area.Bottom - (Math.Clamp((value - low) / (high - low), 0, 1) * area.Height);

        var (brush, fill, line, limit) = _inks ??= MakeInks();
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            var end = default(Point);
            var isOpen = false;
            for (var i = 0; i < count; i++)
            {
                if (float.IsNaN(_values[i]))
                {
                    if (isOpen)
                    {
                        context.LineTo(new Point(end.X, area.Bottom), isStroked: false, isSmoothJoin: false);
                        isOpen = false;
                    }

                    continue;
                }

                // A flat stretch needs only its two ends.
                if (isOpen && i + 1 < count && _values[i] == _values[i - 1] && _values[i] == _values[i + 1])
                {
                    continue;
                }

                var at = new Point(X(_times[i]), Y(_values[i]));
                if (!isOpen)
                {
                    // One figure for the line and what is under it: only the line itself is stroked.
                    context.BeginFigure(new Point(at.X, area.Bottom), isFilled: true, isClosed: false);
                    context.LineTo(at, isStroked: false, isSmoothJoin: false);
                    context.LineTo(new Point(at.X + 0.5, at.Y), isStroked: true, isSmoothJoin: true); // a reading between two gaps shows too
                    isOpen = true;
                }
                else
                {
                    context.LineTo(at, isStroked: true, isSmoothJoin: true);
                }

                end = at;
            }

            if (isOpen)
            {
                context.LineTo(new Point(end.X, area.Bottom), isStroked: false, isSmoothJoin: false);
            }
        }

        geometry.Freeze();
        var isFaint = history.IsStopped || history.HasEnded;
        if (isFaint)
        {
            dc.PushOpacity(TrendGraph.StoppedOpacity);
        }

        if (_shown.Limit is { } value)
        {
            var y = Math.Round(Y(value) * _drawnUnit) / _drawnUnit;
            dc.DrawLine(limit, new Point(area.Left, y), new Point(area.Right, y));
        }

        dc.DrawGeometry(fill, line, geometry);
        if (isFaint)
        {
            dc.Pop();
        }
        else if (_times[count - 1] == last && !float.IsNaN(_values[count - 1]))
        {
            // Only at a current reading: a dot on an old one would look live.
            dc.DrawEllipse(brush, null, new Point(X(last), Y(_values[count - 1])), dot, dot);
        }
    }

    private (Brush Brush, Brush Fill, Pen Line, Pen Limit) MakeInks()
    {
        var brush = _shown.Level != AlertLevel.Normal ? InkFor(_shown.Level) : Ink ?? (Brush)GetValue(TextProperty);
        var line = new Pen(brush, Sizes.Line * Scale) { LineJoin = PenLineJoin.Round };
        line.Freeze();
        var limit = new Pen(Faint(brush, Sizes.LimitLine), PixelGrid.Whole(1, _drawnUnit) / _drawnUnit) { DashStyle = new DashStyle([3, 3], 0), DashCap = PenLineCap.Flat };
        limit.Freeze();
        return (brush, Faint(brush, Sizes.Fill), line, limit);
    }

    private static Brush Faint(Brush brush, double opacity)
    {
        var faint = brush.CloneCurrentValue();
        faint.Opacity *= opacity;
        faint.Freeze();
        return faint;
    }

    private static void Cut(FormattedText text, double width)
    {
        text.MaxTextWidth = Math.Max(1, width);
        text.MaxLineCount = 1;
        text.Trimming = TextTrimming.CharacterEllipsis;
    }

    private FormattedText Text(string text, double size, Brush brush) => new(
        text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface((FontFamily)GetValue(FontFamilyProperty), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
        size, brush, null, TextOptions.GetTextFormattingMode(this), VisualTreeHelper.GetDpi(this).PixelsPerDip);

    /// <summary>What a box says of its sensor.</summary>
    /// <param name="Value">"44 °C"; "No reading" and the like when <paramref name="IsNumber"/> is false.</param>
    /// <param name="Low">Without its unit; empty when there was no reading yet.</param>
    /// <param name="IsLost">The reading stopped, and that is a problem.</param>
    /// <param name="Limit">The limit that is passed, in the sensor's base unit.</param>
    /// <param name="LimitWords">Longest first; empty while no limit is passed.</param>
    /// <param name="Widest">A number as wide as low and peak usually get.</param>
    private sealed record Shown(string Name, string Value, bool IsNumber, string LowInFull, string PeakInFull, string Low, string Peak, AlertLevel Level, bool IsLost, double? Limit, string[] LimitWords, string Widest)
    {
        public static readonly Shown Nothing = new("", "", false, "", "", "", "", AlertLevel.Normal, false, null, [], "");

        public bool HasSameWords(Shown other) => Name == other.Name && Low == other.Low && Peak == other.Peak && Widest == other.Widest && Level == other.Level && IsLost == other.IsLost
            && LimitWords.AsSpan().SequenceEqual(other.LimitWords);

        public static Shown Of(SensorItem sensor, string? label)
        {
            var facts = ReadingStates.FactsOf(sensor);
            var level = ReadingRules.Decide(facts, sensor.Value, isFullLoad: false).State switch
            {
                BarState.Critical => AlertLevel.Critical,
                BarState.Warning => AlertLevel.Warning,
                _ => AlertLevel.Normal,
            };
            var (limit, words) = level == AlertLevel.Normal ? (null, []) : LimitOf(sensor, ReadingRules.LimitsOf(facts)?.Rule, level);
            var isNumber = sensor.State.HasValue;
            var (low, peak) = (Write(sensor, sensor.Min), Write(sensor, sensor.Max));
            var hasRange = sensor.Min is not null && sensor.Max is not null;
            return new(
                string.IsNullOrWhiteSpace(label) ? sensor.ListName : label,
                !isNumber ? sensor.State.ShortText : sensor.Kind == SensorKind.Throughput ? sensor.DisplayValue : Write(sensor, sensor.Value),
                isNumber,
                low,
                peak,
                hasRange ? SensorWords.WithoutUnit(sensor.Kind, low) : "",
                hasRange ? SensorWords.WithoutUnit(sensor.Kind, peak) : "",
                level,
                ReadingStates.IsLostProblem(sensor),
                limit,
                words,
                SensorWords.WithoutUnit(sensor.Kind, ReadingText.WidestTile(sensor.Kind, null, null, sensor.Min, sensor.Max, DecimalsOf(sensor), sensor.HasNominal, sensor.Display.TemperatureUnit)));
        }

        /// <summary>Which limit is passed, in words: "Warns below 11.40 V", then shorter: "Below 11.4". The bare state only where not even that fits.</summary>
        private static (double? Limit, string[] Words) LimitOf(SensorItem sensor, AlertRule? rule, AlertLevel level)
        {
            var state = level.ToString();
            var (above, below) = level == AlertLevel.Critical ? (rule?.CriticalAbove, rule?.CriticalBelow) : (rule?.WarningAbove, rule?.WarningBelow);

            // Of two the nearer one: a mark stays until the reading is clearly back, so it may stand between them.
            var isLow = below is not null && (above is null || (sensor.Value is { } value && Math.Abs(value - below.Value) < Math.Abs(value - above.Value)));
            if ((isLow ? below : above) is not { } limit)
            {
                return (null, [state]);
            }

            var text = Write(sensor, (float)limit);
            var words = level == AlertLevel.Critical ? (isLow ? "Critical below" : "Critical from") : isLow ? "Warns below" : "Warns at"; // as beside the bars
            var number = SensorWords.WithoutUnit(sensor.Kind, text);
            var brief = $"{(isLow ? "Below" : "From")} {(number.Contains('.', StringComparison.Ordinal) ? number.TrimEnd('0').TrimEnd('.') : number)}";
            return (limit, [$"{words} {text}", $"{words} {number}", brief + text[number.Length..], brief, state]);
        }

        /// <summary>As on the other tiles; a liquid's temperature with its tenths, which is all it ever changes by.</summary>
        private static string Write(SensorItem sensor, float? value) =>
            ReadingText.Tile(sensor.Kind, value, DecimalsOf(sensor), sensor.HasNominal, sensor.Display.TemperatureUnit);

        private static int? DecimalsOf(SensorItem sensor) => sensor is { Kind: SensorKind.Temperature, HardwareKind: HardwareKind.Cooler } ? 1 : null;
    }

    /// <summary>Read out as "RTX 3060 Ti, Hot spot, 88 °C, warning, warns at 85 °C, lowest 46 °C, highest 88 °C"</summary>
    private sealed class Peer(ReadingBox owner) : FrameworkElementAutomationPeer(owner), IInvokeProvider
    {
        private ReadingBox Box => (ReadingBox)Owner;

        public override object? GetPattern(PatternInterface patternInterface) => patternInterface == PatternInterface.Invoke ? this : base.GetPattern(patternInterface);

        void IInvokeProvider.Invoke()
        {
            if (!IsEnabled())
            {
                throw new ElementNotEnabledException();
            }

            Box.Dispatcher.BeginInvoke(DispatcherPriority.Input, Box.Open);
        }

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Button;

        protected override string GetClassNameCore() => nameof(ReadingBox);

        protected override string GetNameCore() => Box.Sensor is { } sensor ? Describe(sensor, Box.Label, Box.DeviceName) : "";

        protected override string GetHelpTextCore() => Box.Sensor is { } sensor
            ? SensorHints.For(sensor.OriginalName, sensor.Kind, sensor.HardwareKind) ?? "" : "";
    }
}
