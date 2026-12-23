using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Media;
using SpaceDeck.Core.Readings;

namespace SpaceDeck.App.Controls;

/// <summary>
/// The symbol that always stands with a state's colour: a triangle for a warning, an octagon for critical. Drawn, not a
/// letter of the icon font, with the exclamation mark cut out of it. It keeps its place when there is nothing to say.
/// </summary>
public sealed class TileMark : FrameworkElement
{
    public static readonly DependencyProperty StateProperty = DependencyProperty.Register(
        nameof(State), typeof(BarState), typeof(TileMark),
        new FrameworkPropertyMetadata(BarState.Normal, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty HasNoticeProperty = DependencyProperty.Register(
        nameof(HasNotice), typeof(bool), typeof(TileMark),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty WarningFillProperty = DependencyProperty.Register(
        nameof(WarningFill), typeof(Brush), typeof(TileMark),
        new FrameworkPropertyMetadata(Brushes.Orange, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty CriticalFillProperty = DependencyProperty.Register(
        nameof(CriticalFill), typeof(Brush), typeof(TileMark),
        new FrameworkPropertyMetadata(Brushes.Red, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty NoticeFillProperty = DependencyProperty.Register(
        nameof(NoticeFill), typeof(Brush), typeof(TileMark),
        new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

    // Drawn on a field of 13, 12 of them used, so the exclamation mark lies on whole pixels; even-odd, so it is a hole.
    private const double Field = 13;
    private static readonly Geometry Triangle = Frozen("F0 M6,0.5 L12,12 0,12 Z M5,4 H7 V8 H5 Z M5,9 H7 V11 H5 Z");
    private static readonly Geometry Octagon = Frozen("F0 M3.5,0 H8.5 L12,3.5 V8.5 L8.5,12 H3.5 L0,8.5 V3.5 Z M5,2 H7 V7 H5 Z M5,8 H7 V10 H5 Z");
    private static readonly Geometry Ring = Frozen("F0 M6,1 A5,5 0 1 1 5.99,1 Z M6,2.8 A3.2,3.2 0 1 1 5.99,2.8 Z");
    private static readonly GuidelineSet Corner = new([0], [0]);

    public TileMark()
    {
        SetResourceReference(WarningFillProperty, "Skin.Warning");
        SetResourceReference(CriticalFillProperty, "Skin.Critical");
        SetResourceReference(NoticeFillProperty, "Skin.TextMuted");
        Width = Field;
        Height = Field;
    }

    public BarState State
    {
        get => (BarState)GetValue(StateProperty);
        set => SetValue(StateProperty, value);
    }

    /// <summary>A ring when no limit is passed but something is worth a look (a fan at 0 RPM while driven).</summary>
    public bool HasNotice
    {
        get => (bool)GetValue(HasNoticeProperty);
        set => SetValue(HasNoticeProperty, value);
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

    public Brush NoticeFill
    {
        get => (Brush)GetValue(NoticeFillProperty);
        set => SetValue(NoticeFillProperty, value);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var (shape, brush) = State switch
        {
            BarState.Critical => (Octagon, CriticalFill),
            BarState.Warning => (Triangle, WarningFill),
            _ => (HasNotice ? Ring : null, NoticeFill),
        };
        var size = Math.Min(ActualWidth, ActualHeight);
        if (shape is null || size <= 0)
        {
            return;
        }

        dc.PushGuidelineSet(Corner);
        dc.PushTransform(new ScaleTransform(size / Field, size / Field));
        dc.DrawGeometry(brush, null, shape);
        dc.Pop();
        dc.Pop();
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private static Geometry Frozen(string path)
    {
        var geometry = Geometry.Parse(path);
        geometry.Freeze();
        return geometry;
    }

    private sealed class Peer(TileMark owner) : FrameworkElementAutomationPeer(owner)
    {
        private string Words => owner.State switch
        {
            BarState.Critical => "Critical",
            BarState.Warning => "Warning",
            _ => owner.HasNotice ? "Worth a look" : "",
        };

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Image;

        protected override string GetNameCore() => Words;

        protected override bool IsControlElementCore() => Words.Length > 0;

        protected override bool IsContentElementCore() => Words.Length > 0;
    }
}
