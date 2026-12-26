using System.Windows;
using System.Windows.Media;
using SpaceDeck.App.Controls;
using SpaceDeck.App.Services;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;

namespace SpaceDeck.App.Tests;

/// <summary>What the small trend line draws.</summary>
public sealed class SparklineTests
{
    /// <summary>The height of the line's first point: it moves when the scale does.</summary>
    private static double Start(Sparkline line)
    {
        var geometry = PathGeometry.CreateFromGeometry(Drawn(line).Single(d => d.Pen is not null).Geometry);
        return geometry.Figures[0].StartPoint.Y;
    }

    private static List<GeometryDrawing> Drawn(Sparkline line)
    {
        line.InvalidateVisual();
        line.Measure(new Size(200, 40));
        line.Arrange(new Rect(0, 0, 200, 40));
        line.UpdateLayout();
        return [.. Flat(VisualTreeHelper.GetDrawing(line))];

        static IEnumerable<GeometryDrawing> Flat(DrawingGroup group) => group.Children.SelectMany(d => d switch
        {
            DrawingGroup inner => Flat(inner),
            GeometryDrawing drawing => [drawing],
            _ => Enumerable.Empty<GeometryDrawing>(),
        });
    }

    private static Sparkline Line(TimeSeries series) => new()
    {
        Series = series, WindowSeconds = 10, Span = SparklineScale.For(SensorKind.Temperature), Stroke = Brushes.Gray, EndDot = Brushes.Red, Width = 200, Height = 40,
    };

    [Fact]
    public void ASpikeOfOneReading_MovesNothing_WhenItComesOrLeaves() => WpfApp.Run(() =>
    {
        var series = new TimeSeries(100);
        var line = Line(series);
        for (var second = 1; second <= 12; second++)
        {
            series.Add(second * 1000, 45);
        }

        var usual = Start(line);
        for (var second = 13; second <= 30; second++)
        {
            series.Add(second * 1000, second == 15 ? 62 : 45); // the first one shown at 25
            Assert.Equal(usual, Start(line), 6);
        }
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AStoppedSensor_HasNoDot(bool newLook) => WpfApp.Run(newLook, () =>
    {
        var series = new TimeSeries(100);
        var line = Line(series);
        for (var second = 1; second <= 12; second++)
        {
            series.Add(second * 1000, 45);
        }

        bool HasDot() => Drawn(line).Any(d => d.Brush == Brushes.Red);
        Assert.True(HasDot());
        series.IsStopped = true;
        Assert.False(HasDot());
        series.IsStopped = false;
        series.HasEnded = true;
        Assert.False(HasDot());
        series.Add(13_000, 45);
        Assert.True(HasDot());
    });
}
