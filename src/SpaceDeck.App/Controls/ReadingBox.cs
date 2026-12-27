using System.Windows;
using System.Windows.Media;
using SpaceDeck.App.Services;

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
}

/// <summary>One reading on the Devices dashboard. It draws everything itself.</summary>
public sealed class ReadingBox : FrameworkElement
{
    /// <summary>The time a graph shows.</summary>
    public const int HistoryMinutes = 5;

    public static readonly DependencyProperty SensorProperty = DependencyProperty.Register(
        nameof(Sensor), typeof(SensorItem), typeof(ReadingBox), new FrameworkPropertyMetadata(null));

    public static readonly DependencyProperty LabelProperty = DependencyProperty.Register(
        nameof(Label), typeof(string), typeof(ReadingBox), new FrameworkPropertyMetadata(null));

    public static readonly DependencyProperty InkProperty = DependencyProperty.Register(
        nameof(Ink), typeof(Brush), typeof(ReadingBox), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty LookProperty = DependencyProperty.Register(
        nameof(Look), typeof(ReadingBoxLook), typeof(ReadingBox),
        new FrameworkPropertyMetadata(ReadingBoxLook.Normal, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>A click, Enter or Space: show the reading large. Bubbles, so the card can listen once for all its boxes.</summary>
    public static readonly RoutedEvent OpenedEvent = EventManager.RegisterRoutedEvent(
        nameof(Opened), RoutingStrategy.Bubble, typeof(RoutedEventHandler), typeof(ReadingBox));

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

    /// <summary>The height of a box, whatever it shows.</summary>
    /// <param name="scale">1 = the sizes at the normal text size.</param>
    public static double HeightOf(ReadingBoxLook look, double scale = 1) => Math.Ceiling((look == ReadingBoxLook.Core ? 60 : look == ReadingBoxLook.Wide ? 96 : 130) * scale);

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 160 : 0, HeightOf(Look));
}
