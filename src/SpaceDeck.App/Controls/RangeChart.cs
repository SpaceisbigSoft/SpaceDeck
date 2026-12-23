using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.History;
using SpaceDeck.Core.Model;

namespace SpaceDeck.App.Controls;

// STUB of task hist-chart: drop this file when merging, theirs is the real one.
public sealed record RangeChartLine(HistoryLine Line, string Name, int ColourIndex);

public sealed record RangeChartLimit(double Value, bool IsCritical = false, string? Text = null, string? SensorId = null);

public sealed record RangeSelection(long FromUnixMs, long ToUnixMs);

public sealed class RangeChart : FrameworkElement
{
    public static readonly DependencyProperty LinesProperty = Property<IReadOnlyList<RangeChartLine>?>(nameof(Lines), null);
    public static readonly DependencyProperty KindProperty = Property(nameof(Kind), SensorKind.Other);
    public static readonly DependencyProperty TemperatureUnitProperty = Property(nameof(TemperatureUnit), TemperatureUnit.Celsius);
    public static readonly DependencyProperty FromUnixMsProperty = Property(nameof(FromUnixMs), 0L);
    public static readonly DependencyProperty ToUnixMsProperty = Property(nameof(ToUnixMs), 0L);
    public static readonly DependencyProperty PointMsProperty = Property(nameof(PointMs), 0L);
    public static readonly DependencyProperty ZoomsScaleProperty = Property(nameof(ZoomsScale), false);
    public static readonly DependencyProperty LimitsProperty = Property<IReadOnlyList<RangeChartLimit>?>(nameof(Limits), null);
    public static readonly DependencyProperty MarksProperty = Property<IReadOnlyList<HistoryMark>?>(nameof(Marks), null);
    public static readonly DependencyProperty HoverUnixMsProperty = Property<long?>(nameof(HoverUnixMs), null, twoWay: true);
    public static readonly DependencyProperty ActiveSensorIdProperty = Property<string?>(nameof(ActiveSensorId), null, twoWay: true);
    public static readonly DependencyProperty ZoomCommandProperty = Property<ICommand?>(nameof(ZoomCommand), null);
    public static readonly DependencyProperty MarkCommandProperty = Property<ICommand?>(nameof(MarkCommand), null);

    public IReadOnlyList<RangeChartLine>? Lines { get => (IReadOnlyList<RangeChartLine>?)GetValue(LinesProperty); set => SetValue(LinesProperty, value); }

    public SensorKind Kind { get => (SensorKind)GetValue(KindProperty); set => SetValue(KindProperty, value); }

    public TemperatureUnit TemperatureUnit { get => (TemperatureUnit)GetValue(TemperatureUnitProperty); set => SetValue(TemperatureUnitProperty, value); }

    public long FromUnixMs { get => (long)GetValue(FromUnixMsProperty); set => SetValue(FromUnixMsProperty, value); }

    public long ToUnixMs { get => (long)GetValue(ToUnixMsProperty); set => SetValue(ToUnixMsProperty, value); }

    public long PointMs { get => (long)GetValue(PointMsProperty); set => SetValue(PointMsProperty, value); }

    public bool ZoomsScale { get => (bool)GetValue(ZoomsScaleProperty); set => SetValue(ZoomsScaleProperty, value); }

    public IReadOnlyList<RangeChartLimit>? Limits { get => (IReadOnlyList<RangeChartLimit>?)GetValue(LimitsProperty); set => SetValue(LimitsProperty, value); }

    public IReadOnlyList<HistoryMark>? Marks { get => (IReadOnlyList<HistoryMark>?)GetValue(MarksProperty); set => SetValue(MarksProperty, value); }

    public long? HoverUnixMs { get => (long?)GetValue(HoverUnixMsProperty); set => SetValue(HoverUnixMsProperty, value); }

    public string? ActiveSensorId { get => (string?)GetValue(ActiveSensorIdProperty); set => SetValue(ActiveSensorIdProperty, value); }

    public ICommand? ZoomCommand { get => (ICommand?)GetValue(ZoomCommandProperty); set => SetValue(ZoomCommandProperty, value); }

    public ICommand? MarkCommand { get => (ICommand?)GetValue(MarkCommandProperty); set => SetValue(MarkCommandProperty, value); }

    public static DoubleCollection DashFor(int colourIndex) => colourIndex == 0 ? [] : [4, colourIndex];

    public static string ColourKeyFor(int colourIndex) => $"Skin.Series.{colourIndex % 6}";

    private static DependencyProperty Property<T>(string name, T value, bool twoWay = false) => DependencyProperty.Register(name, typeof(T), typeof(RangeChart),
        new FrameworkPropertyMetadata(value, twoWay ? FrameworkPropertyMetadataOptions.BindsTwoWayByDefault : FrameworkPropertyMetadataOptions.AffectsRender));
}
