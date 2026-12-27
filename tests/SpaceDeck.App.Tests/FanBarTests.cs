using System.Windows;
using System.Windows.Media;
using SpaceDeck.App.Controls;

namespace SpaceDeck.App.Tests;

public class FanBarTests
{
    [Theory]
    [InlineData(0, 10, 0)] // stopped: nothing lit
    [InlineData(-0.5, 10, 0)]
    [InlineData(double.NaN, 10, 0)]
    [InlineData(0.001, 10, 1)] // turning, however slowly: never looks stopped
    [InlineData(0.14, 10, 1)]
    [InlineData(0.25, 10, 3)] // halves round up
    [InlineData(0.5, 20, 10)]
    [InlineData(0.94, 10, 9)]
    [InlineData(0.96, 10, 10)]
    [InlineData(1, 50, 50)]
    [InlineData(1.7, 10, 10)] // past the known maximum: full, never more segments than there are
    [InlineData(double.PositiveInfinity, 10, 10)]
    [InlineData(0.5, 0, 0)]
    [InlineData(0.5, -3, 0)]
    public void LitSegments_ShowsTheFraction(double fraction, int segments, int expected) =>
        Assert.Equal(expected, FanBar.LitSegments(fraction, segments));

    /// <summary>A value between two steps keeps the step as it is; one clearly past it changes it.</summary>
    [Fact]
    public void AValueAtAStepsEdge_DoesNotSwitchItOnAndOff() => WpfApp.Run(() =>
    {
        // Not in a window, so nothing eases: every value is drawn at once.
        var bar = new FanBar { Minimum = 0, Maximum = 1, Segments = 10, Fill = Brushes.Red, Width = 200, Height = 10 };
        int Lit(double value)
        {
            bar.Value = value;
            bar.InvalidateVisual();
            bar.Measure(new Size(200, 10));
            bar.Arrange(new Rect(0, 0, 200, 10));
            bar.UpdateLayout();
            return VisualTreeHelper.GetDrawing(bar).Children.OfType<GeometryDrawing>().Count(d => d.Brush.Opacity >= 1);
        }

        Assert.Equal([5, 5, 5, 5], new[] { 0.54, 0.56, 0.54, 0.56 }.Select(Lit).ToArray());
        Assert.Equal([6, 6, 5], new[] { 0.58, 0.54, 0.52 }.Select(Lit).ToArray());
        Assert.Equal([10, 0], new[] { 1.0, 0 }.Select(Lit).ToArray());
    });
}
