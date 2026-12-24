using System.Windows;
using System.Windows.Media;
using SpaceDeck.Core.Screens;

namespace SpaceDeck.App.Controls;

/// <summary>
/// A ready-made cooler display (<see cref="PumpDisplays"/>), drawn at any size from 480 × 480 units. Its colours and font are
/// its own: the cooler shows the same whatever skin the app has.
/// </summary>
public sealed class PumpDisplayElement : FrameworkElement
{
    /// <summary>Both sides of the square every design is drawn in.</summary>
    public const double Units = 480;

    public static readonly DependencyProperty DesignProperty = DependencyProperty.Register(nameof(Design), typeof(string), typeof(PumpDisplayElement),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ModelProperty = DependencyProperty.Register(nameof(Model), typeof(PumpDisplayModel), typeof(PumpDisplayElement),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>The design's id; an unknown one draws the first.</summary>
    public string? Design
    {
        get => (string?)GetValue(DesignProperty);
        set => SetValue(DesignProperty, value);
    }

    /// <summary>What it says; null draws <see cref="PumpDisplayModel.Example"/>, for the settings.</summary>
    public PumpDisplayModel? Model
    {
        get => (PumpDisplayModel?)GetValue(ModelProperty);
        set => SetValue(ModelProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize) =>
        new(Math.Min(availableSize.Width, Units), Math.Min(availableSize.Height, Units));

    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);
        var scale = Math.Min(ActualWidth, ActualHeight) / Units;
        if (scale <= 0)
        {
            return;
        }

        var drawing = PumpDisplays.Find(Design).Drawing;

        // A screen that isn't square gets the design in its middle.
        drawingContext.DrawRectangle(drawing.Background, null, new Rect(RenderSize));
        drawingContext.PushTransform(new MatrixTransform(scale, 0, 0, scale, (ActualWidth - (Units * scale)) / 2, (ActualHeight - (Units * scale)) / 2));
        drawing.Draw(new PumpDisplayPen(drawingContext, VisualTreeHelper.GetDpi(this).PixelsPerDip), Model ?? PumpDisplayModel.Example);
        drawingContext.Pop();
    }
}
