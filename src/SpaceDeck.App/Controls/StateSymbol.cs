using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Media;
using SpaceDeck.Core.Alerts;

namespace SpaceDeck.App.Controls;

/// <summary>
/// The new look's mark of a state, always beside its text: a triangle for a warning, an octagon for critical, nothing
/// when normal. Drawn, not a font glyph, so it is the same shape in every skin and on every Windows.
/// </summary>
public sealed class StateSymbol : FrameworkElement
{
    public static readonly DependencyProperty LevelProperty = DependencyProperty.Register(
        nameof(Level), typeof(AlertLevel), typeof(StateSymbol), new FrameworkPropertyMetadata(AlertLevel.Normal, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty WarningProperty = DependencyProperty.Register(
        nameof(Warning), typeof(Brush), typeof(StateSymbol), new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty CriticalProperty = DependencyProperty.Register(
        nameof(Critical), typeof(Brush), typeof(StateSymbol), new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>In a 16 x 16 box; the exclamation mark is cut out, so it shows whatever lies behind.</summary>
    private static readonly Geometry Triangle = Frozen("F0 M8,1 L15.5,14.5 L0.5,14.5 Z M7.1,5.5 L8.9,5.5 L8.6,10 L7.4,10 Z M7.1,11 L8.9,11 L8.9,12.8 L7.1,12.8 Z");

    private static readonly Geometry Octagon = Frozen("F0 M5,0.5 L11,0.5 L15.5,5 L15.5,11 L11,15.5 L5,15.5 L0.5,11 L0.5,5 Z M7,3.5 L9,3.5 L8.7,9 L7.3,9 Z M7,10.5 L9,10.5 L9,12.5 L7,12.5 Z");

    public StateSymbol()
    {
        SetResourceReference(WarningProperty, "Skin.Warning");
        SetResourceReference(CriticalProperty, "Skin.Critical");
    }

    public AlertLevel Level
    {
        get => (AlertLevel)GetValue(LevelProperty);
        set => SetValue(LevelProperty, value);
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

    /// <summary>Draws the mark into a square, for elements that draw their own text.</summary>
    public static void Draw(DrawingContext dc, AlertLevel level, Brush brush, Point topLeft, double size)
    {
        ArgumentNullException.ThrowIfNull(dc);
        if (level == AlertLevel.Normal)
        {
            return;
        }

        dc.PushTransform(new MatrixTransform(size / 16, 0, 0, size / 16, topLeft.X, topLeft.Y));
        dc.DrawGeometry(brush, null, level == AlertLevel.Critical ? Octagon : Triangle);
        dc.Pop();
    }

    protected override Size MeasureOverride(Size availableSize) => new(16, 16);

    protected override void OnRender(DrawingContext drawingContext)
    {
        var size = Math.Min(ActualWidth, ActualHeight);
        Draw(drawingContext, Level, Level == AlertLevel.Critical ? Critical : Warning, new Point((ActualWidth - size) / 2, (ActualHeight - size) / 2), size);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private static Geometry Frozen(string data)
    {
        var geometry = Geometry.Parse(data);
        geometry.Freeze();
        return geometry;
    }

    /// <summary>Read out as "Warning" or "Critical".</summary>
    private sealed class Peer(StateSymbol owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Image;

        protected override string GetNameCore() => ((StateSymbol)Owner).Level is var level && level == AlertLevel.Normal ? "" : level.ToString();
    }
}
