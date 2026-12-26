using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Media;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Readings;
using SpaceDeck.Core.Status;

namespace SpaceDeck.App.Controls;

/// <summary>
/// The new look's one symbol for a state, always beside its text or value: a triangle for a warning, an octagon for
/// critical, a check when a status is calm, a ring for information. Drawn, because the icon font has no octagon. It keeps
/// its place when there is nothing to mark, so nothing moves when a state changes.
/// </summary>
public sealed class StateMark : FrameworkElement
{
    /// <summary>The filled shapes are drawn on a 12 × 12 grid with whole pixels for the exclamation mark ("F0": it is a hole).</summary>
    private const double Grid = 12;

    private static readonly Geometry Triangle = Frozen("F0 M6,0 L12,12 L0,12 Z M5,4 L5,8 L7,8 L7,4 Z M5,9 L5,11 L7,11 L7,9 Z");
    private static readonly Geometry Octagon = Frozen("F0 M4,0 L8,0 L12,4 L12,8 L8,12 L4,12 L0,8 L0,4 Z M5,2 L5,7 L7,7 L7,2 Z M5,8 L5,10 L7,10 L7,8 Z");
    private static readonly Geometry Ring = Frozen("F0 M6,1 A5,5 0 1 1 5.99,1 Z M6,2.8 A3.2,3.2 0 1 1 5.99,2.8 Z");
    private static readonly Geometry Check = MakeCheck();

    /// <summary>
    /// A <see cref="BarState"/>, an <see cref="AlertLevel"/> or a <see cref="StatusSeverity"/>, whichever the text beside it has
    /// (in XAML also just "Warning" or "Critical"). Anything else draws nothing.
    /// </summary>
    public static readonly DependencyProperty StateProperty = DependencyProperty.Register(nameof(State), typeof(object), typeof(StateMark),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty HasNoticeProperty = DependencyProperty.Register(nameof(HasNotice), typeof(bool), typeof(StateMark),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SizeProperty = DependencyProperty.Register(nameof(Size), typeof(double), typeof(StateMark),
        new FrameworkPropertyMetadata(16d, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly DependencyProperty WarningProperty = Brush("Warning");
    private static readonly DependencyProperty CriticalProperty = Brush("Critical");
    private static readonly DependencyProperty QuietProperty = Brush("Quiet");

    public StateMark()
    {
        SetResourceReference(WarningProperty, "Skin.Warning");
        SetResourceReference(CriticalProperty, "Skin.Critical");
        SetResourceReference(QuietProperty, "Skin.TextMuted");
    }

    private enum Shape
    {
        None,
        Check,
        Ring,
        Triangle,
        Octagon,
    }

    public object? State
    {
        get => GetValue(StateProperty);
        set => SetValue(StateProperty, value);
    }

    /// <summary>A ring when no limit is passed but something is worth a look (a fan at 0 RPM while driven).</summary>
    public bool HasNotice
    {
        get => (bool)GetValue(HasNoticeProperty);
        set => SetValue(HasNoticeProperty, value);
    }

    /// <summary>Width and height.</summary>
    public double Size
    {
        get => (double)GetValue(SizeProperty);
        set => SetValue(SizeProperty, value);
    }

    private Shape Shown => State switch
    {
        BarState.Warning or AlertLevel.Warning or StatusSeverity.Warning or nameof(StatusSeverity.Warning) => Shape.Triangle,
        BarState.Critical or AlertLevel.Critical or StatusSeverity.Critical or nameof(StatusSeverity.Critical) => Shape.Octagon,
        StatusSeverity.Calm => Shape.Check,
        StatusSeverity.Waiting or StatusSeverity.Info => Shape.Ring,
        _ => HasNotice ? Shape.Ring : Shape.None,
    };

    /// <summary>Draws a warning or critical mark into a square, for elements that draw their own text.</summary>
    internal static void Draw(DrawingContext dc, AlertLevel level, Brush? brush, Point topLeft, double size)
    {
        if (level != AlertLevel.Normal)
        {
            dc.PushTransform(new MatrixTransform(size / Grid, 0, 0, size / Grid, topLeft.X, topLeft.Y));
            dc.DrawGeometry(brush, null, level == AlertLevel.Critical ? Octagon : Triangle);
            dc.Pop();
        }
    }

    protected override Size MeasureOverride(Size availableSize) => new(Size, Size);

    /// <summary>Not larger in a larger place: it is then centred there.</summary>
    protected override Size ArrangeOverride(Size finalSize) => new(Size, Size);

    protected override void OnRender(DrawingContext drawingContext)
    {
        var (geometry, brush) = Shown switch
        {
            Shape.Octagon => (Octagon, CriticalProperty),
            Shape.Triangle => (Triangle, WarningProperty),
            Shape.Check => (Check, QuietProperty),
            Shape.Ring => (Ring, QuietProperty),
            _ => (null, QuietProperty),
        };
        if (geometry is null || Size <= 0)
        {
            return;
        }

        PixelGrid.PushCorner(drawingContext);
        drawingContext.PushTransform(new ScaleTransform(Size / Grid, Size / Grid));
        drawingContext.DrawGeometry((Brush?)GetValue(brush), null, geometry);
        drawingContext.Pop();
        drawingContext.Pop();
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private static DependencyProperty Brush(string name) => DependencyProperty.Register(name, typeof(Brush), typeof(StateMark),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    private static Geometry MakeCheck()
    {
        var line = Geometry.Parse("M1.9,6.4 L4.5,9 L10.1,3").GetWidenedPathGeometry(new Pen(Brushes.Black, 1.2));
        line.Freeze();
        return line;
    }

    private static Geometry Frozen(string data)
    {
        var geometry = Geometry.Parse(data);
        geometry.Freeze();
        return geometry;
    }

    /// <summary>Read out as "Warning" or "Critical"; a check or a status's ring only repeats the text beside it.</summary>
    private sealed class Peer(StateMark owner) : FrameworkElementAutomationPeer(owner)
    {
        private string Words => owner.Shown switch
        {
            Shape.Octagon => "Critical",
            Shape.Triangle => "Warning",
            Shape.Ring when owner.HasNotice => "Worth a look",
            _ => "",
        };

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Image;

        protected override string GetNameCore() => Words;

        protected override bool IsControlElementCore() => Words.Length > 0;

        protected override bool IsContentElementCore() => Words.Length > 0;
    }
}
