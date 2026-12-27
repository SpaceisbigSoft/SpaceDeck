using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using SpaceDeck.App.Services;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Readings;

namespace SpaceDeck.App.Controls;

/// <summary>What a <see cref="SensorCell"/> shows of its sensor.</summary>
public enum SensorPart
{
    /// <summary>The name, with the mark of a warning or critical reading, or of one that is lost.</summary>
    Name,

    /// <summary>The small line under the name: what is wrong, the type, what has no column, renamed or hidden.</summary>
    Detail,

    /// <summary>The reading, or what there is instead of it.</summary>
    Now,
    Lowest,
    Highest,

    /// <summary>The limit in words.</summary>
    Limit,

    /// <summary>What FanControl drives the fan at.</summary>
    Duty,

    /// <summary>How far a voltage is off its nominal value.</summary>
    Deviation,
}

/// <summary>Information without a column of its own in this width: <see cref="SensorPart.Detail"/> says it.</summary>
[Flags]
public enum MissingColumns
{
    None = 0,
    Limit = 1,
    Duty = 2,
    Deviation = 4,
}

/// <summary>
/// One cell of a sensor table. It takes the width it is given and draws its text itself, so a new reading only repaints
/// the cell: nothing is measured again, however many rows there are. Listens to its sensor only while loaded, and
/// repaints only when the text changed.
/// </summary>
public sealed class SensorCell : FrameworkElement
{
    private const FrameworkPropertyMetadataOptions Font = FrameworkPropertyMetadataOptions.Inherits
        | FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender;

    private const double SymbolSize = 14;
    private const double SymbolGap = 8;

    public static readonly DependencyProperty SensorProperty = DependencyProperty.Register(
        nameof(Sensor), typeof(SensorItem), typeof(SensorCell), new FrameworkPropertyMetadata(null, OnSensorChanged));

    public static readonly DependencyProperty PartProperty = DependencyProperty.Register(
        nameof(Part), typeof(SensorPart), typeof(SensorCell), new FrameworkPropertyMetadata(SensorPart.Now, OnShownChanged));

    /// <summary>Set on the table, inherited by its cells.</summary>
    public static readonly DependencyProperty MissingProperty = DependencyProperty.RegisterAttached(
        "Missing", typeof(MissingColumns), typeof(SensorCell),
        new FrameworkPropertyMetadata(MissingColumns.None, FrameworkPropertyMetadataOptions.Inherits, OnShownChanged));

    public static readonly DependencyProperty FontFamilyProperty = TextElement.FontFamilyProperty.AddOwner(
        typeof(SensorCell), new FrameworkPropertyMetadata(SystemFonts.MessageFontFamily, Font));

    public static readonly DependencyProperty FontSizeProperty = TextElement.FontSizeProperty.AddOwner(
        typeof(SensorCell), new FrameworkPropertyMetadata(SystemFonts.MessageFontSize, Font));

    public static readonly DependencyProperty FontWeightProperty = TextElement.FontWeightProperty.AddOwner(
        typeof(SensorCell), new FrameworkPropertyMetadata(FontWeights.Normal, Font));

    public static readonly DependencyProperty InkProperty = Brush(nameof(Ink));
    public static readonly DependencyProperty MutedProperty = Brush(nameof(Muted));
    public static readonly DependencyProperty WarningProperty = Brush(nameof(Warning));
    public static readonly DependencyProperty CriticalProperty = Brush(nameof(Critical));

    private SensorItem? _heard;
    private SensorItem? _heardDuty;
    private bool _behind;
    private (string Text, bool Muted, AlertLevel Level) _shown = ("", false, AlertLevel.Normal);

    public SensorCell()
    {
        SetResourceReference(FontFamilyProperty, "Skin.Font.Body");
        SetResourceReference(InkProperty, "Skin.Text");
        SetResourceReference(MutedProperty, "Skin.TextMuted");
        SetResourceReference(WarningProperty, "Skin.Warning");
        SetResourceReference(CriticalProperty, "Skin.Critical");
        Loaded += (_, _) => Listen(true);
        Unloaded += (_, _) => Listen(false);

        // Not while hidden (in the tray, another page): catch up when shown.
        IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is true && _behind)
            {
                Refresh();
            }
        };
    }

    protected override void OnInitialized(EventArgs e)
    {
        base.OnInitialized(e);
        SkinDefault.Follow(this, FontSizeProperty, "Skin.Size.Body"); // some cells are small, by their template
    }

    public SensorItem? Sensor
    {
        get => (SensorItem?)GetValue(SensorProperty);
        set => SetValue(SensorProperty, value);
    }

    public SensorPart Part
    {
        get => (SensorPart)GetValue(PartProperty);
        set => SetValue(PartProperty, value);
    }

    public FontFamily FontFamily
    {
        get => (FontFamily)GetValue(FontFamilyProperty);
        set => SetValue(FontFamilyProperty, value);
    }

    public double FontSize
    {
        get => (double)GetValue(FontSizeProperty);
        set => SetValue(FontSizeProperty, value);
    }

    public FontWeight FontWeight
    {
        get => (FontWeight)GetValue(FontWeightProperty);
        set => SetValue(FontWeightProperty, value);
    }

    public Brush Ink
    {
        get => (Brush)GetValue(InkProperty);
        set => SetValue(InkProperty, value);
    }

    public Brush Muted
    {
        get => (Brush)GetValue(MutedProperty);
        set => SetValue(MutedProperty, value);
    }

    public Brush Warning
    {
        get => (Brush)GetValue(WarningProperty);
        set => SetValue(WarningProperty, value);
    }

    public Brush Critical
    {
        get => (Brush)GetValue(CriticalProperty);
        set => SetValue(CriticalProperty, value);
    }

    /// <summary>What the cell says now (also what a screen reader reads).</summary>
    public string Text => _shown.Text;

    public static MissingColumns GetMissing(DependencyObject element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return (MissingColumns)element.GetValue(MissingProperty);
    }

    public static void SetMissing(DependencyObject element, MissingColumns value)
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetValue(MissingProperty, value);
    }

    /// <summary>The words, whether they are secondary, and the mark. Numbers are always ink; only words are muted.</summary>
    internal static (string Text, bool Muted, AlertLevel Level) Describe(SensorItem sensor, SensorPart part, MissingColumns missing)
    {
        ArgumentNullException.ThrowIfNull(sensor);
        switch (part)
        {
            case SensorPart.Name:
                return (sensor.ListName, sensor.IsHidden, LevelOf(sensor));
            case SensorPart.Now:
                return sensor.State.Kind == ReadingStateKind.Live ? (sensor.DisplayValue, false, AlertLevel.Normal) : (sensor.State.ShortText, true, AlertLevel.Normal);
            case SensorPart.Lowest:
                return (sensor.DisplayMin, false, AlertLevel.Normal);
            case SensorPart.Highest:
                return (sensor.DisplayMax, false, AlertLevel.Normal);
            case SensorPart.Limit:
                return (SensorWords.LimitInFull(LimitOf(sensor), UnitOf(sensor)), true, AlertLevel.Normal);
            case SensorPart.Duty:
                return (DutyOf(sensor) ?? "", false, AlertLevel.Normal);
            case SensorPart.Deviation:
                return (sensor.DeviationText, false, AlertLevel.Normal);
            default:
                var stalled = StalledOf(sensor);
                return (DetailOf(sensor, stalled, missing, inFull: false), stalled is null, AlertLevel.Normal);
        }
    }

    protected override Size MeasureOverride(Size availableSize) =>
        new(0, Math.Ceiling(FontFamily.LineSpacing * FontSize));

    protected override void OnRender(DrawingContext drawingContext)
    {
        var hasSymbol = _shown.Level != AlertLevel.Normal;
        var width = ActualWidth - (hasSymbol ? SymbolSize + SymbolGap : 0);
        if (width < 1 || _shown.Text.Length == 0)
        {
            return;
        }

        var text = Format();
        text.MaxTextWidth = width;
        text.MaxLineCount = Part == SensorPart.Limit ? 2 : 1; // "warns below 11.4 or above 12.6"; a row has room for two lines
        text.Trimming = TextTrimming.CharacterEllipsis;
        drawingContext.DrawText(text, new Point(0, (ActualHeight - text.Height) / 2));
        if (hasSymbol)
        {
            StateMark.Draw(drawingContext, _shown.Level, _shown.Level == AlertLevel.Critical ? Critical : Warning,
                new Point(Math.Min(text.Width, width) + SymbolGap, (ActualHeight - SymbolSize) / 2), SymbolSize);
        }
    }

    protected override HitTestResult HitTestCore(PointHitTestParameters hitTestParameters)
    {
        ArgumentNullException.ThrowIfNull(hitTestParameters);
        return new PointHitTestResult(this, hitTestParameters.HitPoint); // also between the letters, for the tooltip
    }

    /// <summary>The text doesn't fit on one line.</summary>
    internal bool IsCut => _shown.Text.Length > 0
        && Format().WidthIncludingTrailingWhitespace > ActualWidth - (_shown.Level != AlertLevel.Normal ? SymbolSize + SymbolGap : 0);

    /// <summary>The whole text, when it is cut off or shortened.</summary>
    protected override void OnMouseEnter(MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        var full = Sensor is not { } sensor ? _shown.Text
            : Part == SensorPart.Detail ? FullDetail(sensor, GetMissing(this))
            : Part == SensorPart.Limit ? FullLimit(sensor) : _shown.Text;
        ToolTip = string.Join(Environment.NewLine, new[] { full != _shown.Text || IsCut ? full : null, Hint }.OfType<string>()) is { Length: > 0 } words ? words : null;
    }

    /// <summary>What a name like "PCH" means.</summary>
    private string? Hint => Part == SensorPart.Name && Sensor is { } sensor ? SensorHints.For(sensor.OriginalName, sensor.Kind, sensor.HardwareKind) : null;

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private static DependencyProperty Brush(string name) => DependencyProperty.Register(
        name, typeof(Brush), typeof(SensorCell), new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

    private static AlertLevel LevelOf(SensorItem sensor) => ReadingRules.Decide(ReadingStates.FactsOf(sensor), sensor.Value, isFullLoad: false).State switch
    {
        BarState.Critical => AlertLevel.Critical,
        BarState.Warning => AlertLevel.Warning,
        _ => ReadingStates.IsLostProblem(sensor) ? AlertLevel.Warning : AlertLevel.Normal,
    };

    /// <summary>The line under the name with nothing shortened.</summary>
    internal static string FullDetail(SensorItem sensor, MissingColumns missing) => DetailOf(sensor, StalledOf(sensor), missing, inFull: true);

    /// <summary>Every limit, also those the column has no room for ("critical below 11.04 or above 12.96").</summary>
    internal static string FullLimit(SensorItem sensor) => SensorWords.LimitInFull(LimitOf(sensor, inFull: true), UnitOf(sensor));

    private static string? StalledOf(SensorItem sensor) =>
        sensor.State.Kind == ReadingStateKind.Live ? SensorWords.Stalled(sensor.Value, sensor.Duty?.Value, sensor.Duty?.DisplayValue ?? "") : null;

    private static string DetailOf(SensorItem sensor, string? stalled, MissingColumns missing, bool inFull)
    {
        var limit = missing.HasFlag(MissingColumns.Limit) ? LimitOf(sensor, inFull) : null;
        if (inFull && limit is not null)
        {
            limit = SensorWords.LimitInFull(limit, UnitOf(sensor)); // the line itself has no room for the unit
        }

        // Voltages: both numbers must be readable in a narrow row, and the page holds nothing but voltages.
        var saysType = inFull || !missing.HasFlag(MissingColumns.Limit | MissingColumns.Deviation);
        return SensorWords.Detail(
            sensor.State.HasValue ? stalled : sensor.State.Text,
            saysType ? sensor.Kind : null,
            limit == NoLimit ? null : limit,
            [
                missing.HasFlag(MissingColumns.Duty) && DutyOf(sensor) is { } driven ? $"duty {driven}" : null,
                missing.HasFlag(MissingColumns.Deviation) && sensor.DeviationText.Length > 0 ? sensor.DeviationText + (inFull ? " off nominal" : " off") : null,
                limit == NoLimit ? limit : null,
                sensor.CustomizationNote,
            ],
            inFull);
    }

    private static string UnitOf(SensorItem sensor) => UnitFormatter.UnitOf(sensor.Kind, sensor.Display.TemperatureUnit);

    private const string NoLimit = "no limit set";

    /// <summary>It doesn't depend on the reading, so a row's words stay when its state changes.</summary>
    private static string LimitOf(SensorItem sensor, bool inFull = false)
    {
        var scale = ReadingStates.ScaleOf(ReadingStates.FactsOf(sensor), sensor.Display);
        var text = inFull ? scale.FullLimitText : scale.BothLimitsText;
        return text.Length > 0 ? text : NoLimit; // under the heading "Limit" nothing at all would look like a fault
    }

    /// <summary>Null without a reading: "Now" beside it says so already, and the narrow column has no room for words.</summary>
    private static string? DutyOf(SensorItem sensor) => sensor.Duty is { State.HasValue: true } duty ? duty.DisplayValue : null;

    private static void OnSensorChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var cell = (SensorCell)d;
        if (cell.IsLoaded)
        {
            cell.Listen(true);
        }
        else
        {
            cell.Refresh();
        }
    }

    private static void OnShownChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => (d as SensorCell)?.Refresh();

    private void Listen(bool on)
    {
        if (_heard is not null)
        {
            _heard.PropertyChanged -= OnReading;
        }

        if (_heardDuty is not null)
        {
            _heardDuty.PropertyChanged -= OnReading;
        }

        ReadingStates.LostChanged -= OnLostChanged;
        if (on && Part == SensorPart.Name)
        {
            ReadingStates.LostChanged += OnLostChanged;
        }

        ReadingStates.FullLoadChanged -= OnStateChanged;
        if (on && Part is (SensorPart.Name or SensorPart.Detail))
        {
            ReadingStates.FullLoadChanged += OnStateChanged; // a mark can run out while the reading stays the same
        }

        _heard = on ? Sensor : null;
        _heardDuty = Part is SensorPart.Duty or SensorPart.Detail ? _heard?.Duty : null;
        if (_heard is not null)
        {
            _heard.PropertyChanged += OnReading;
        }

        if (_heardDuty is not null)
        {
            _heardDuty.PropertyChanged += OnReading;
        }

        if (on)
        {
            Refresh();
        }
    }

    /// <summary>
    /// A reading raises many properties at once; each part looks only at those that can change its words. Rule, Level and
    /// Kind also come after a change of the limits, the unit or the skin. The limit's words follow every reading too: used memory gets
    /// its limit once its total is read, and a core has the rule of another sensor, which this one doesn't announce.
    /// </summary>
    private void OnReading(object? sender, PropertyChangedEventArgs e)
    {
        var matters = e.PropertyName switch
        {
            nameof(SensorItem.DisplayValue) => Part is not (SensorPart.Lowest or SensorPart.Highest or SensorPart.Deviation),
            nameof(SensorItem.DisplayMin) => Part == SensorPart.Lowest,
            nameof(SensorItem.DisplayMax) => Part == SensorPart.Highest,
            nameof(SensorItem.DeviationText) => Part is SensorPart.Deviation or SensorPart.Detail,
            nameof(SensorItem.Rule) or nameof(SensorItem.Level) or nameof(SensorItem.Kind) => Part is SensorPart.Limit or SensorPart.Name or SensorPart.Detail,
            nameof(SensorItem.State) => Part is SensorPart.Now or SensorPart.Name or SensorPart.Detail or SensorPart.Duty,
            nameof(SensorItem.Name) or nameof(SensorItem.IsHidden) or nameof(SensorItem.CustomizationNote) => Part is SensorPart.Name or SensorPart.Detail,
            _ => false,
        };
        if (!matters)
        {
            return;
        }

        ShowNew();
    }

    private void OnLostChanged() => ShowNew();

    private void OnStateChanged(string id)
    {
        if (id == _heard?.Id)
        {
            ShowNew();
        }
    }

    private void ShowNew()
    {
        if (IsVisible)
        {
            Refresh();
        }
        else
        {
            _behind = true;
        }
    }

    private void Refresh()
    {
        _behind = false;
        var now = Sensor is { } sensor ? Describe(sensor, Part, GetMissing(this)) : ("", false, AlertLevel.Normal);
        if (now != _shown)
        {
            _shown = now;
            InvalidateVisual();
        }
    }

    /// <summary>Two limits stand on two lines, each whole.</summary>
    private FormattedText Format() => new(
        Part == SensorPart.Limit ? _shown.Text.Replace(", critical ", ",\ncritical ", StringComparison.Ordinal) : _shown.Text, CultureInfo.CurrentCulture, FlowDirection, new Typeface(FontFamily, FontStyles.Normal, FontWeight, FontStretches.Normal), FontSize,
        _shown.Muted ? Muted : Ink, null, TextOptions.GetTextFormattingMode(this), VisualTreeHelper.GetDpi(this).PixelsPerDip);

    private sealed class Peer(SensorCell owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Text;

        protected override string GetHelpTextCore() => ((SensorCell)Owner).Hint ?? base.GetHelpTextCore();

        protected override string GetNameCore()
        {
            var shown = ((SensorCell)Owner)._shown;
            return shown.Level == AlertLevel.Normal ? shown.Text : $"{shown.Text}, {shown.Level.ToString().ToLowerInvariant()}";
        }
    }
}
