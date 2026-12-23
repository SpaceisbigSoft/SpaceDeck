using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Media;
using SpaceDeck.Core.Readings;

namespace SpaceDeck.App.Controls;

/// <summary>
/// The symbol that always stands with a state's colour: a triangle for a warning, an octagon for critical, each with an
/// exclamation mark cut out. It keeps its place when there is nothing to mark, so nothing moves when a state changes.
/// </summary>
public sealed class StateMark : FrameworkElement
{
    /// <summary>The shapes are drawn on a 12 × 12 grid with whole pixels for the exclamation mark ("F0": it is a hole).</summary>
    private const double Grid = 12;

    private static readonly Geometry Triangle = Geometry.Parse("F0 M6,0 L12,12 L0,12 Z M5,4 L5,8 L7,8 L7,4 Z M5,9 L5,11 L7,11 L7,9 Z");
    private static readonly Geometry Octagon = Geometry.Parse("F0 M4,0 L8,0 L12,4 L12,8 L8,12 L4,12 L0,8 L0,4 Z M5,2 L5,7 L7,7 L7,2 Z M5,8 L5,10 L7,10 L7,8 Z");

    public static readonly DependencyProperty StateProperty = DependencyProperty.Register(nameof(State), typeof(BarState), typeof(StateMark),
        new FrameworkPropertyMetadata(BarState.Normal, FrameworkPropertyMetadataOptions.AffectsRender, (d, e) => ((StateMark)d).Say((BarState)e.NewValue)));

    public static readonly DependencyProperty SizeProperty = DependencyProperty.Register(nameof(Size), typeof(double), typeof(StateMark),
        new FrameworkPropertyMetadata(Grid, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly DependencyProperty WarningProperty = DependencyProperty.Register("Warning", typeof(Brush), typeof(StateMark),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly DependencyProperty CriticalProperty = DependencyProperty.Register("Critical", typeof(Brush), typeof(StateMark),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    static StateMark()
    {
        Triangle.Freeze();
        Octagon.Freeze();
    }

    public StateMark()
    {
        SetResourceReference(WarningProperty, "Skin.Warning");
        SetResourceReference(CriticalProperty, "Skin.Critical");
        SnapsToDevicePixels = true;
    }

    public BarState State
    {
        get => (BarState)GetValue(StateProperty);
        set => SetValue(StateProperty, value);
    }

    /// <summary>Width and height.</summary>
    public double Size
    {
        get => (double)GetValue(SizeProperty);
        set => SetValue(SizeProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize) => new(Size, Size);

    protected override void OnRender(DrawingContext dc)
    {
        if (State is not (BarState.Warning or BarState.Critical))
        {
            return;
        }

        var scale = Size / Grid;
        DevicePixels.PushCorner(dc);
        dc.PushTransform(new ScaleTransform(scale, scale));
        dc.DrawGeometry((Brush?)GetValue(State == BarState.Critical ? CriticalProperty : WarningProperty), null, State == BarState.Critical ? Octagon : Triangle);
        dc.Pop();
        dc.Pop();
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);

    private void Say(BarState state) =>
        AutomationProperties.SetName(this, state is BarState.Warning or BarState.Critical ? ReadingRules.TextOf(state, default) : "");
}
