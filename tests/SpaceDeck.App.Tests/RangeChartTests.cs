using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using SpaceDeck.App.Controls;
using SpaceDeck.App.Themes;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.History;
using SpaceDeck.Core.Model;

namespace SpaceDeck.App.Tests;

/// <summary>The History page's chart in a window that is never shown: it draws, answers the keyboard and says what it shows.</summary>
public sealed class RangeChartTests
{
    private const long Minute = 60_000;
    private const long From = 1_766_500_000_000;
    private const long To = From + (100 * Minute);

    private static RangeChartLine Line(string id, int index, int count = 101, int gapAt = -1) => new(
        new HistoryLine(id, [.. Enumerable.Range(0, count).Select(i =>
        {
            var value = i == gapAt ? float.NaN : 40 + (i % 50);
            return new HistoryPoint(From + (i * (To - From) / (count - 1)), value, value - 2, value + 2);
        })]),
        id.ToUpperInvariant(), index);

    private static RangeChart Make() => new()
    {
        Lines = [Line("a", 0), Line("b", 1, gapAt: 50)],
        Kind = SensorKind.Temperature,
        FromUnixMs = From,
        ToUnixMs = To,
        PointMs = Minute,
        Limits = [new RangeChartLimit(85), new RangeChartLimit(95, IsCritical: true)],
        Marks =
        [
            new HistoryMark(HistoryMarkKind.Warning, From + (10 * Minute), From + (14 * Minute), "GPU hot spot 96 °C, warns at 95"),
            new HistoryMark(HistoryMarkKind.Crash, From + (60 * Minute), null, "Windows crashed"),
        ],
    };

    private static List<ButtonBase> MarksOf(RangeChart chart) =>
        [.. Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(chart)).Select(i => VisualTreeHelper.GetChild(chart, i)).OfType<ButtonBase>()];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Draws_InEverySkin(bool newLook) => WpfApp.Run(newLook, () =>
    {
        foreach (var skin in (string[])["Monochrome", "MonochromeDark", "HighContrast"])
        {
            SkinManager.Apply(skin, newLook);
            var errors = WpfApp.Show(Make, 900, 220, view =>
            {
                Assert.True(((IPixelGridElement)view).DrawnUnit > 0);
                Assert.Equal(2, MarksOf((RangeChart)view).Count);
            });
            BindingErrors.AssertNone(errors);
        }
    });

    [Fact]
    public void Draws_WithoutLinesAndWithoutRoom() => WpfApp.Run(() =>
    {
        WpfApp.Show(() => new RangeChart { FromUnixMs = From, ToUnixMs = To }, 900, 220);
        WpfApp.Show(() => new RangeChart(), 900, 220);
        WpfApp.Show(Make, 30, 20, view => Assert.False(((RangeChart)view).Press(Key.Left, ModifierKeys.None)));
        WpfApp.Show(
            () => new RangeChart { FromUnixMs = From, ToUnixMs = To, Lines = [new RangeChartLine(new HistoryLine("a", []), "A", -1)], ZoomsScale = true, TemperatureUnit = TemperatureUnit.Fahrenheit },
            300, 90);
    });

    [Fact]
    public void Draws_SixLongLines() => WpfApp.Run(() => WpfApp.Show(
        () => new RangeChart { FromUnixMs = From, ToUnixMs = To, Kind = SensorKind.Temperature, Lines = [.. Enumerable.Range(0, 6).Select(i => Line($"s{i}", i, 2000, 100 * i))] },
        1600, 260,
        view => ((RangeChart)view).ActiveSensorId = "s4"));

    /// <summary>A long name is cut, in a narrow chart too; a year of points and texts on lines are no trouble.</summary>
    [Theory]
    [InlineData(200)]
    [InlineData(900)]
    public void Draws_LimitsWithNames(double width) => WpfApp.Run(true, () => WpfApp.Show(
        () => new RangeChart
        {
            FromUnixMs = From, ToUnixMs = To, Kind = SensorKind.Temperature, Lines = [.. Enumerable.Range(0, 6).Select(i => Line($"s{i}", i, 9000))],
            Limits = [new RangeChartLimit(85, Names: string.Join(", ", Enumerable.Repeat("A sensor with a long name", 6))), new RangeChartLimit(85, SensorId: "s0"), new RangeChartLimit(95, IsCritical: true, Names: "S0")],
        },
        width, 220));

    /// <summary>The words of the limits stand right of the plot, where no curve comes; the sensor's name is in their tooltip.</summary>
    [Fact]
    public void Limits_StandBesideThePlot() => WpfApp.Run(true, () =>
    {
        RangeChart With(params RangeChartLimit[] limits)
        {
            var chart = Make();
            chart.Limits = limits;
            return chart;
        }

        foreach (var height in (double[])[100, 220])
        {
            WpfApp.Show(() => With(new(85, Names: "CPU Package"), new(88, IsCritical: true)), 900, height, view =>
            {
                var chart = (RangeChart)view;
                var plot = chart.PlotBox!.Value;
                var boxes = chart.ShownLimits.Select(l => l.Box!.Value).ToList();
                Assert.Equal([88d, 85d], chart.ShownLimits.Select(l => l.Limit.Value));
                Assert.All(boxes, b => Assert.True(b.Left > plot.Right && b.Right <= chart.ActualWidth));
                Assert.False(boxes[0].Overlaps(boxes[1]));
                Assert.All(chart.ShownLimits, l => Assert.DoesNotContain("CPU Package", l.Text.Text, StringComparison.Ordinal));
                Assert.StartsWith("Warns at", chart.ShownLimits[1].Text.Text, StringComparison.Ordinal);
                Assert.Equal("Warns at 85 °C (CPU Package)", chart.LimitTip);

                chart.Limits = [];
                chart.UpdateLayout();
                Assert.Equal(chart.ActualWidth - 10, chart.PlotBox!.Value.Right); // nothing wasted
                Assert.Null(chart.LimitTip);
            });
        }

        // More than fit beside a low chart: the tooltip has the others.
        WpfApp.Show(() => With(new(95), new(90), new(85), new(80), new(75), new(70)), 900, 100, view =>
        {
            var chart = (RangeChart)view;
            Assert.Null(chart.ShownLimits[^1].Box);
            Assert.EndsWith("Warns at 70 °C", chart.LimitTip, StringComparison.Ordinal);
        });

        // Narrow: the number alone, the words in the tooltip.
        WpfApp.Show(() => With(new RangeChartLimit(85)), 300, 220, view =>
        {
            var chart = (RangeChart)view;
            Assert.Equal(("85 °C", "Warns at 85 °C"), (Assert.Single(chart.ShownLimits).Text.Text, chart.LimitTip));
            Assert.NotNull(chart.ShownLimits[0].Box);
        });

        // A low one still says so, with room for the sign; beside a high one of the same number.
        WpfApp.Show(() => With(new(80), new(80, IsBelow: true)), 300, 220, view =>
        {
            var chart = (RangeChart)view;
            Assert.Equal(["80 °C", "≤ 80 °C"], chart.ShownLimits.Select(l => l.Text.Text));
            Assert.All(chart.ShownLimits, l => Assert.True(l.Box!.Value.Right <= 300));
            Assert.Equal("Warns at 80 °C\nWarns at or below 80 °C", chart.LimitTip);
        });
    });

    /// <summary>The room follows the page's limits, not the line under the pointer, and is the same in a chart without any and in the lane.</summary>
    [Theory]
    [InlineData(300)]
    [InlineData(900)]
    public void Times_StandInLine_WithLimitsInOneChartOnly(double width) => WpfApp.Run(true, () =>
    {
        var one = Make();
        one.Limits = [new(85, SensorId: "b")];
        var other = Make();
        other.Limits = null;
        IReadOnlyList<RangeLimitText> page = [RangeLimitText.Of(one.Limits[0], SensorKind.Temperature, TemperatureUnit.Celsius)];
        (one.PageLimits, other.PageLimits) = (page, page);
        var span = new Border();
        TimeLane.SetStart(span, From);
        TimeLane.SetEnd(span, To);
        var lane = new TimeLane { FromUnixMs = From, ToUnixMs = To, PageLimits = page, Height = 20, Children = { span } };
        (one.Height, other.Height) = (100, 100);
        WpfApp.Show(() => new StackPanel { Children = { lane, one, other } }, width, 240, _ =>
        {
            var plot = one.PlotBox!.Value;
            Assert.True(plot.Right < width - 40);
            Assert.Equal(plot.Right, other.PlotBox!.Value.Right);
            Assert.Equal((plot.Left, plot.Right), (span.TranslatePoint(default, lane).X, span.TranslatePoint(new Point(span.ActualWidth, 0), lane).X));
            Assert.Empty(one.ShownLimits);
            one.ActiveSensorId = "b";
            one.UpdateLayout();
            Assert.Single(one.ShownLimits);
            Assert.Equal(plot, one.PlotBox);
        });
    });

    /// <summary>A peak at the right edge, right under, on and over a limit: its words stand in the plot, the limits' beside it.</summary>
    [Theory]
    [InlineData(82)]
    [InlineData(85)]
    [InlineData(94)]
    public void APeakAtTheRightEdge_NeverMeetsTheLimitsWords(float peak) => WpfApp.Run(true, () => WpfApp.Show(
        () =>
        {
            var chart = Make();
            chart.Lines = [new RangeChartLine(new HistoryLine("a", [.. Enumerable.Range(0, 101).Select(i => new HistoryPoint(From + (i * Minute), i == 100 ? peak : 40, 40, i == 100 ? peak : 40))]), "A", 0)];
            return chart;
        },
        900, 220, view =>
        {
            var chart = (RangeChart)view;
            var words = Assert.Single(chart.PeakBoxes);
            Assert.True(words.Right <= chart.PlotBox!.Value.Right);
            Assert.Equal(2, chart.ShownLimits.Count);
            Assert.All(chart.ShownLimits, l => Assert.True(l.Box!.Value.Left > chart.PlotBox!.Value.Right));
            Assert.DoesNotContain(chart.ShownLimits, l => l.Box!.Value.Overlaps(words));
        }));

    /// <summary>Another line, unit or text size: words, tooltip and room follow at the next layout, in the lane too.</summary>
    [Fact]
    public void Limits_FollowTheLineTheUnitAndTheTextSize() => WpfApp.Run(true, () =>
    {
        var chart = Make();
        chart.Height = 200;
        chart.Limits = [new(85, SensorId: "a", Names: "A"), new(95, IsCritical: true, SensorId: "b", Names: "B")];
        var span = new Border();
        TimeLane.SetStart(span, From);
        TimeLane.SetEnd(span, To);
        var lane = new TimeLane { FromUnixMs = From, ToUnixMs = To, Height = 20, Children = { span } };
        void Page() => chart.PageLimits = lane.PageLimits = [.. chart.Limits!.Select(l => RangeLimitText.Of(l, chart.Kind, chart.TemperatureUnit))];
        Page();
        WpfApp.Show(() => new StackPanel { Children = { lane, chart } }, 900, 240, view =>
        {
            void Says(string words, string tip)
            {
                view.UpdateLayout();
                Assert.Equal((words, tip), (Assert.Single(chart.ShownLimits).Text.Text, chart.LimitTip));
                Assert.Equal(chart.PlotBox!.Value.Right, span.TranslatePoint(new Point(span.ActualWidth, 0), lane).X);
            }

            Says("Warns at 85 °C", "Warns at 85 °C (A)");
            chart.ActiveSensorId = "b";
            Says("Critical from 95 °C", "Critical from 95 °C (B)");
            chart.ActiveSensorId = null;
            Says("Warns at 85 °C", "Warns at 85 °C (A)");
            chart.TemperatureUnit = TemperatureUnit.Fahrenheit;
            Page();
            Says("Warns at 185 °F", "Warns at 185 °F (A)");
            var before = chart.PlotBox!.Value;
            chart.LabelSize = lane.LabelSize = 16;
            Says("Warns at 185 °F", "Warns at 185 °F (A)");
            Assert.True(chart.PlotBox!.Value.Right < before.Right);
        });
    });

    /// <summary>Large text on a narrow page: the words go, never the chart.</summary>
    [Fact]
    public void ANarrowChartWithLargeText_KeepsItsPlot() => WpfApp.Run(true, () =>
    {
        foreach (var width in (double[])[180, 220, 260, 320])
        {
            var chart = Make();
            (chart.LabelSize, chart.Height) = (20, 200);
            var span = new Border();
            TimeLane.SetStart(span, From);
            TimeLane.SetEnd(span, To);
            var lane = new TimeLane { FromUnixMs = From, ToUnixMs = To, LabelSize = 20, Height = 20, Children = { span } };
            lane.PageLimits = [.. chart.Limits!.Select(l => RangeLimitText.Of(l, chart.Kind, chart.TemperatureUnit))];
            WpfApp.Show(() => new StackPanel { Children = { lane, chart } }, width, 240, _ =>
            {
                Assert.True(chart.PlotBox is { Width: >= 40 }, $"no plot at {width}");
                Assert.NotNull(chart.LimitTip); // also where no words fit: at the plot's right edge
                Assert.True(chart.LimitArea is { Width: >= 10, Height: > 10 } area && area.Left >= chart.PlotBox!.Value.Right, $"no tooltip at {width}");
                Assert.All(chart.ShownLimits, l => Assert.True(l.Box is not { } box || box.Right <= width));
                Assert.Equal(chart.PlotBox!.Value.Right, span.TranslatePoint(new Point(span.ActualWidth, 0), lane).X, 6);
            });
        }
    });

    [Theory]
    [InlineData(300)]
    [InlineData(420)]
    [InlineData(900)]
    public void TheReadout_LeavesTheLimitsWordsFree(double width) => WpfApp.Run(true, () => WpfApp.Show(
        () =>
        {
            var chart = Make();
            chart.Lines = [chart.Lines![0] with { Name = "A sensor with quite a long name on a long board" }, chart.Lines[1]];
            return chart;
        },
        width, 220, view =>
        {
            var chart = (RangeChart)view;
            var words = chart.ShownLimits.Min(l => l.Box!.Value.Left);
            foreach (var part in (double[])[0, 0.3, 0.5, 0.7, 1])
            {
                chart.HoverUnixMs = From + (long)(part * (To - From));
                chart.UpdateLayout();
                Assert.InRange(chart.ReadoutBox.Right, 1, words);
                Assert.True(chart.ReadoutBox.Left >= 0);
            }
        }));

    [Fact]
    public void LimitsWords_AreMeasuredOnce() => WpfApp.Run(true, () => WpfApp.Show(Make, 900, 220, view =>
    {
        var chart = (RangeChart)view;
        var before = RangeMargin.Measured;
        chart.Limits = [.. chart.Limits!];
        chart.ToUnixMs += Minute;
        chart.UpdateLayout();
        view.Width = 700;
        chart.UpdateLayout();
        Assert.Equal(before, RangeMargin.Measured);
    }));

    [Fact]
    public void Keys_ReadSelectAndZoom() => WpfApp.Run(() => WpfApp.Show(Make, 900, 220, view =>
    {
        var chart = (RangeChart)view;
        var picked = new List<RangeSelection>();
        chart.RangeSelected += (_, e) => picked.Add(e.Selection);

        Assert.False(chart.Press(Key.Escape, ModifierKeys.None)); // the page's own: zoom out
        Assert.False(chart.Press(Key.Enter, ModifierKeys.None));

        Assert.True(chart.Press(Key.Home, ModifierKeys.None));
        Assert.Equal(From, chart.HoverUnixMs);
        Assert.True(chart.Press(Key.Right, ModifierKeys.Shift));
        Assert.True(chart.Press(Key.Right, ModifierKeys.Shift | ModifierKeys.Control));
        Assert.Equal(From + (11 * Minute), chart.HoverUnixMs);
        Assert.True(chart.Press(Key.Enter, ModifierKeys.None));
        Assert.Equal(new RangeSelection(From, From + (11 * Minute)), Assert.Single(picked));

        // The first Escape drops a selection, the second the readout.
        Assert.True(chart.Press(Key.Left, ModifierKeys.Shift));
        Assert.True(chart.Press(Key.Escape, ModifierKeys.None));
        Assert.NotNull(chart.HoverUnixMs);
        Assert.True(chart.Press(Key.Escape, ModifierKeys.None));
        Assert.Null(chart.HoverUnixMs);
        Assert.Single(picked);
    }));

    [Fact]
    public void ThePointer_DropsWhatTheKeysPicked() => WpfApp.Run(() => WpfApp.Show(Make, 900, 220, view =>
    {
        var chart = (RangeChart)view;
        chart.Press(Key.Home, ModifierKeys.None);
        chart.Press(Key.Right, ModifierKeys.Shift);
        Assert.Contains(" to ", chart.ReadoutText()[..chart.ReadoutText().IndexOf(". A ", StringComparison.Ordinal)], StringComparison.Ordinal);
        chart.TakeFromKeyboard();
        Assert.DoesNotContain(" to ", chart.ReadoutText()[..chart.ReadoutText().IndexOf(". A ", StringComparison.Ordinal)], StringComparison.Ordinal);
        Assert.False(chart.Press(Key.Enter, ModifierKeys.None)); // nothing to zoom to
    }));

    [Fact]
    public void Readout_IsSharedBetweenCharts() => WpfApp.Run(() =>
    {
        // Bound to one property, as on the page; here a slider's tag stands in for the view model.
        var shared = new Slider();
        RangeChart Bound()
        {
            var chart = Make();
            chart.SetBinding(RangeChart.HoverUnixMsProperty, new Binding(nameof(FrameworkElement.Tag)) { Source = shared });
            return chart;
        }

        var panel = new UniformGrid { Children = { Bound(), Bound() } };
        WpfApp.Show(() => panel, 1200, 220, _ =>
        {
            var (first, second) = ((RangeChart)panel.Children[0], (RangeChart)panel.Children[1]);
            first.Press(Key.Home, ModifierKeys.None);
            Assert.Equal(From, second.HoverUnixMs);
            Assert.Contains("A 40 °C (38 °C to 42 °C)", second.ReadoutText(), StringComparison.Ordinal);
        });
    });

    [Fact]
    public void Marks_AreButtonsWithWords() => WpfApp.Run(() => WpfApp.Show(Make, 900, 220, view =>
    {
        var chart = (RangeChart)view;
        IReadOnlyList<HistoryMark>? clicked = null;
        chart.MarkClicked += (_, e) => clicked = e.Marks;
        var marks = MarksOf(chart);
        Assert.StartsWith("Warning. ", AutomationProperties.GetName(marks[0]), StringComparison.Ordinal);
        Assert.Contains("warns at 95", (string)marks[0].ToolTip, StringComparison.Ordinal);
        Assert.True(marks[0].IsTabStop);
        Assert.False(marks[1].IsTabStop); // from there with the arrow keys

        marks[1].RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert.Equal(HistoryMarkKind.Crash, Assert.Single(clicked!).Kind);

        // A range that moves on keeps the buttons, and the focus with them.
        chart.ToUnixMs += Minute;
        chart.UpdateLayout();
        Assert.Same(marks[0], MarksOf(chart)[0]);
    }));

    [Fact]
    public void ScreenReaders_GetNameLowestAndHighest() => WpfApp.Run(() => WpfApp.Show(Make, 900, 220, view =>
    {
        AutomationProperties.SetName(view, "Temperatures");
        var name = UIElementAutomationPeer.CreatePeerForElement(view).GetName();
        Assert.StartsWith("Temperatures. A: lowest 38.0 °C, highest 91.0 °C at ", name, StringComparison.Ordinal);
        Assert.Contains("B: lowest", name, StringComparison.Ordinal);
    }));

    [Fact]
    public void Dashes_TellTheLinesApart()
    {
        Assert.Empty(RangeChart.DashFor(0));
        Assert.Equal(6, Enumerable.Range(0, 6).Select(i => RangeChart.DashFor(i).ToString()).Distinct().Count());
        Assert.Same(RangeChart.DashFor(1), RangeChart.DashFor(7));
        Assert.Equal("Skin.Series.5", RangeChart.ColourKeyFor(-1));
    }
}
