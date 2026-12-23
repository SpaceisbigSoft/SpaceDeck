using System.Windows;
using System.Windows.Media;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Status;

namespace SpaceDeck.App.Controls;

/// <summary>
/// The mark beside a message in the new look: a check, a ring, a filled triangle (warning) or a filled octagon (critical).
/// Drawn, because the icon font has no octagon. It only repeats what the text says, so screen readers skip it.
/// </summary>
public sealed class StatusMark : FrameworkElement
{
    /// <summary>A <see cref="StatusSeverity"/> or an <see cref="AlertLevel"/>; anything else draws nothing.</summary>
    public static readonly DependencyProperty StatusProperty = DependencyProperty.Register(
        nameof(Status), typeof(object), typeof(StatusMark),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((StatusMark)d).PickFill()));

    private static readonly DependencyProperty FillProperty = DependencyProperty.Register(
        "Fill", typeof(Brush), typeof(StatusMark), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>The "!" is the page showing through.</summary>
    private static readonly DependencyProperty PaperProperty = DependencyProperty.Register(
        "Paper", typeof(Brush), typeof(StatusMark), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    // In a 16 x 16 box.
    private static readonly Geometry Triangle = Frozen("M8,1.8 L15,14 L1,14 Z");
    private static readonly Geometry Octagon = Frozen("M4.9,0.5 L11.1,0.5 L15.5,4.9 L15.5,11.1 L11.1,15.5 L4.9,15.5 L0.5,11.1 L0.5,4.9 Z");
    private static readonly Geometry Check = Frozen("M2.5,8.5 L6,12 L13.5,4");

    public StatusMark()
    {
        Width = 16;
        Height = 16;
        IsHitTestVisible = false;
        SetResourceReference(PaperProperty, "Skin.Background");
        PickFill();
    }

    public object? Status
    {
        get => GetValue(StatusProperty);
        set => SetValue(StatusProperty, value);
    }

    private StatusSeverity? Severity => Status switch
    {
        StatusSeverity severity => severity,
        AlertLevel.Warning => StatusSeverity.Warning,
        AlertLevel.Critical => StatusSeverity.Critical,
        AlertLevel.Normal => StatusSeverity.Calm,
        _ => null,
    };

    /// <summary>By reference, so it follows the skin.</summary>
    private void PickFill() => SetResourceReference(FillProperty, Severity switch
    {
        StatusSeverity.Warning => "Skin.Warning",
        StatusSeverity.Critical => "Skin.Critical",
        _ => "Skin.TextMuted",
    });

    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);
        base.OnRender(drawingContext);
        if (Severity is not { } severity || GetValue(FillProperty) is not Brush fill || ActualWidth <= 0 || ActualHeight <= 0)
        {
            return;
        }

        drawingContext.PushTransform(new ScaleTransform(ActualWidth / 16, ActualHeight / 16));
        var paper = GetValue(PaperProperty) as Brush;
        switch (severity)
        {
            case StatusSeverity.Warning:
                // The pen rounds the corners.
                drawingContext.DrawGeometry(fill, new Pen(fill, 1) { LineJoin = PenLineJoin.Round }, Triangle);
                drawingContext.DrawRectangle(paper, null, new Rect(7.1, 5.6, 1.8, 4.4));
                drawingContext.DrawRectangle(paper, null, new Rect(7.1, 11, 1.8, 1.8));
                break;
            case StatusSeverity.Critical:
                drawingContext.DrawGeometry(fill, null, Octagon);
                drawingContext.DrawRectangle(paper, null, new Rect(7, 3.8, 2, 5));
                drawingContext.DrawRectangle(paper, null, new Rect(7, 10.2, 2, 2));
                break;
            case StatusSeverity.Calm:
                drawingContext.DrawGeometry(null, new Pen(fill, 1.5), Check);
                break;
            default:
                drawingContext.DrawEllipse(null, new Pen(fill, 2), new Point(8, 8), 6, 6);
                break;
        }

        drawingContext.Pop();
    }

    private static Geometry Frozen(string data)
    {
        var geometry = Geometry.Parse(data);
        geometry.Freeze();
        return geometry;
    }
}
