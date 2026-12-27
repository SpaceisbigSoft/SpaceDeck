using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SpaceDeck.App.Controls;
using SpaceDeck.App.Services;
using SpaceDeck.App.Themes;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;

namespace SpaceDeck.App.Tests;

/// <summary>One reading on the Devices dashboard.</summary>
public sealed class ReadingBoxTests
{
    private static readonly Color Purple = Color.FromRgb(0xFF, 0, 0xFF); // like nothing in the skin

    private static SensorItem Sensor(string id, string name, SensorKind kind, HardwareKind hardware, float value, float low, float peak, int seconds = 300, float swing = 0, double? nominal = null, DisplayOptions? display = null)
    {
        var sensor = new SensorItem(new SensorInfo("box/" + id, "hw", name, kind, "", "lhm", nominal), "Hardware", hardware, display ?? new DisplayOptions());
        for (var s = 1; s <= seconds; s++)
        {
            sensor.Update(s == seconds ? value : value + (swing * (float)Math.Sin(s / 20.0)), low, peak, s * 1000);
        }

        return sensor;
    }

    private static SensorItem Hot(float value, string id = "hot")
    {
        var sensor = Sensor(id, "GPU Core", SensorKind.Temperature, HardwareKind.Gpu, 60, 30, 97);
        sensor.Rule = new AlertRule { SensorId = sensor.Id, WarningAbove = 85, CriticalAbove = 95 };
        sensor.Update(value, 30, 97, 301_000);
        return sensor;
    }

    private static ReadingBox Box(SensorItem sensor, ReadingBoxLook look = ReadingBoxLook.Normal, double width = 104, string? label = null) => new()
    {
        Sensor = sensor, Look = look, Label = label, Ink = new SolidColorBrush(Purple), Width = width, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
    };

    private static void Show(FrameworkElement view, Action look) => BindingErrors.AssertNone(WpfApp.Show(() => new Grid { Children = { view } }, 400, 300, _ => look()));

    private static string Say(ReadingBox box) => UIElementAutomationPeer.CreatePeerForElement(box).GetName();

    /// <summary>How many points of the picture have about this colour; a thin line between two rows of them is a little darker.</summary>
    private static int Count(ReadingBox box, Color colour)
    {
        var near = colour == Purple ? 70 : 25;
        var picture = new RenderTargetBitmap((int)box.ActualWidth, (int)box.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        var behind = new DrawingVisual();
        using (var dc = behind.RenderOpen())
        {
            dc.DrawRectangle(Brushes.Black, null, new Rect(0, 0, box.ActualWidth, box.ActualHeight));
        }

        picture.Render(behind);
        picture.Render(box);
        var pixels = new byte[picture.PixelWidth * picture.PixelHeight * 4];
        picture.CopyPixels(pixels, picture.PixelWidth * 4, 0);
        return Enumerable.Range(0, pixels.Length / 4).Count(i =>
            Math.Abs(pixels[i * 4] - colour.B) < near && Math.Abs(pixels[(i * 4) + 1] - colour.G) < near && Math.Abs(pixels[(i * 4) + 2] - colour.R) < near);
    }

    private static Color Skin(string key) => ((SolidColorBrush)SkinManager.Brush(key)).Color;

    [Fact]
    public void TheHeight_DependsOnTheLookOnly() => WpfApp.Run(true, () =>
    {
        Assert.Equal((128, 92, 66), (ReadingBox.HeightOf(ReadingBoxLook.Normal), ReadingBox.HeightOf(ReadingBoxLook.Wide), ReadingBox.HeightOf(ReadingBoxLook.Core)));
        Assert.Equal(1, ReadingBox.SkinScale);
        foreach (var look in Enum.GetValues<ReadingBoxLook>())
        {
            var panel = new StackPanel();
            foreach (var sensor in new[] { Hot(60, "calm"), Hot(97), Sensor("none", "Nothing", SensorKind.Temperature, HardwareKind.Cpu, 0, 0, 0, seconds: 0) })
            {
                panel.Children.Add(Box(sensor, look));
            }

            Show(panel, () => Assert.All(panel.Children.Cast<ReadingBox>(), b => Assert.Equal(ReadingBox.HeightOf(look), b.ActualHeight)));
        }
    });

    [Fact]
    public void InASkinWithLargerText_TheBoxGrowsWithIt() => WpfApp.Run(true, () =>
    {
        SkinManager.Apply("HighContrast", newLook: true);
        var box = Box(Hot(60));
        Assert.True(ReadingBox.SkinScale > 1);
        Show(box, () => Assert.Equal(ReadingBox.HeightOf(ReadingBoxLook.Normal, ReadingBox.SkinScale), box.ActualHeight));
    });

    [Fact]
    public void LowAndPeak_AreArrows_WhereTheWordsDontFit() => WpfApp.Run(true, () =>
    {
        var fan = Sensor("fan", "System Fan #1", SensorKind.Fan, HardwareKind.SuperIo, 2068, 2040, 2090);
        foreach (var (width, words) in new[] { (260.0, "Low 2,040 Peak 2,090"), (90, "↓ 2,040 ↑ 2,090"), (40, "↑ 2,090") })
        {
            var box = Box(fan, width: width);
            Show(box, () => Assert.Equal(words, box.FootText));
        }

        var core = Box(fan, ReadingBoxLook.Core);
        Show(core, () => Assert.Equal("", core.FootText));
        Assert.Contains("Low 2,040 RPM, peak 2,090 RPM", ReadingBox.TipOf(fan, null), StringComparison.Ordinal);
    });

    [Fact]
    public void ADigitMore_DoesntTurnTheWordsIntoArrows() => WpfApp.Run(true, () =>
    {
        foreach (var width in Enumerable.Range(8, 12).Select(w => w * 10.0))
        {
            var fan = Sensor("digits" + width, "System Fan #1", SensorKind.Fan, HardwareKind.SuperIo, 960, 950, 980);
            var box = Box(fan, width: width);
            Show(box, () =>
            {
                var hadWords = box.FootText.StartsWith("Low", StringComparison.Ordinal);
                fan.Update(1050, 950, 1050, 301_000);
                WpfApp.Settle();
                Assert.EndsWith("1,050", box.FootText, StringComparison.Ordinal);
                Assert.Equal(hadWords, box.FootText.StartsWith("Low", StringComparison.Ordinal));
            });
        }
    });

    [Fact]
    public void TheCoresOfAProcessor_ShareOneScale() => WpfApp.Run(true, () =>
    {
        var cores = new[] { 40f, 55f, 78f }.Select((v, i) => Sensor("core" + i, $"P-Core #{i + 1}", SensorKind.Temperature, HardwareKind.Cpu, v, 30, 80, swing: 2)).ToList();
        var panel = new StackPanel();
        cores.ForEach(c => panel.Children.Add(Box(c, ReadingBoxLook.Core)));
        Show(panel, () =>
        {
            var ranges = panel.Children.Cast<ReadingBox>().Select(b => b.DrawnRange).ToList();
            Assert.Single(ranges.Distinct());
            Assert.True(ranges[0] is var (low, high) && low <= 38 && high >= 80);

            // One goes; the others keep a scale of their own readings.
            panel.Children.RemoveAt(2);
            WpfApp.Settle();
            cores[0].Update(40, 30, 80, 301_000);
            cores[1].Update(55, 30, 80, 301_000);
            WpfApp.Settle();
            Assert.Single(panel.Children.Cast<ReadingBox>().Select(b => b.DrawnRange).Distinct());
        });
    });

    [Fact]
    public void AtLargerScaling_TheTextsStillFit() => WpfApp.Run(true, () =>
    {
        foreach (var scale in new[] { 1, 1.5, 2 })
        {
            var box = Box(Sensor("scale" + scale, "Fan", SensorKind.Fan, HardwareKind.SuperIo, 2068, 2040, 2090), width: 104);
            box.LayoutTransform = new ScaleTransform(scale, scale);
            Show(box, () =>
            {
                Assert.Equal(128, box.ActualHeight);
                Assert.Equal("↓ 2,040 ↑ 2,090", box.FootText);
                Assert.Equal(scale, ((IPixelGridElement)box).DrawnUnit, 3);
            });
        }
    });

    [Theory]
    [InlineData(ReadingBoxLook.Normal)]
    [InlineData(ReadingBoxLook.Wide)]
    [InlineData(ReadingBoxLook.Core)]
    public void TheGraphHasTheKindsColour_UntilALimitIsPassed(ReadingBoxLook look) => WpfApp.Run(true, () =>
    {
        var sensor = Hot(60);
        var box = Box(sensor, look, 200, "Hot spot");
        box.DeviceName = "RTX 3060 Ti";
        Show(box, () =>
        {
            Assert.InRange(Count(box, Purple), 60, 2000);
            Assert.Equal((0, 0), (Count(box, Skin("Skin.Warning")), Count(box, Skin("Skin.Critical"))));
            Assert.Equal("RTX 3060 Ti, Hot spot, 60 °C, lowest 30 °C, highest 97 °C", Say(box));

            sensor.Update(88, 30, 97, 302_000);
            WpfApp.Settle();
            Assert.Equal(0, Count(box, Purple));
            Assert.InRange(Count(box, Skin("Skin.Warning")), 300, 4000); // the line above alone is 400
            Assert.Equal("RTX 3060 Ti, Hot spot, 88 °C, warning, warns at 85 °C, lowest 30 °C, highest 97 °C", Say(box));
            Assert.Contains(box.FootText, look == ReadingBoxLook.Core ? [""] : new[] { "Warns at 85 °C", "Warns at 85" });

            sensor.Update(96, 30, 97, 303_000);
            WpfApp.Settle();
            Assert.Equal(0, Count(box, Skin("Skin.Warning")));
            Assert.InRange(Count(box, Skin("Skin.Critical")), 300, 4000);
            Assert.Contains("96 °C, critical from 95 °C, lowest", Say(box), StringComparison.Ordinal);

            sensor.Update(60, 30, 97, 304_000);
            WpfApp.Settle();
            Assert.InRange(Count(box, Purple), 60, 2000);
            Assert.Equal(0, Count(box, Skin("Skin.Critical")));
        });
    });

    [Fact]
    public void ARailBelowItsLimit_SaysBelow() => WpfApp.Run(true, () =>
    {
        var rail = Sensor("rail", "+12V", SensorKind.Voltage, HardwareKind.SuperIo, 12.1f, 11, 12.2f, nominal: 12);
        rail.Rule = new AlertRule { SensorId = rail.Id, WarningBelow = 11.4, WarningAbove = 12.6 };
        rail.Update(11.2f, 11, 12.2f, 301_000);
        Assert.Equal("+12V, 11.20 V, warning, warns below 11.40 V, lowest 11.00 V, highest 12.20 V", ReadingBox.Describe(rail, null));
    });

    [Fact]
    public void WithoutAReading_ItSaysSo_AndHasNoDot() => WpfApp.Run(true, () =>
    {
        var sensor = Sensor("gone", "DIMM #4", SensorKind.Temperature, HardwareKind.Memory, 38, 37, 40);
        var box = Box(sensor, width: 200);
        Show(box, () =>
        {
            Assert.Equal("38 °C", box.ValueText);
            var bright = Count(box, Purple);
            for (var s = 301; s < 310; s++)
            {
                sensor.Update(null, 37, 40, s * 1000);
            }

            WpfApp.Settle();
            Assert.Equal("No reading", box.ValueText);
            Assert.True(bright > 60 && Count(box, Purple) == 0, $"{bright}"); // faint, and nothing at its end
            Assert.Contains("no reading since", Say(box), StringComparison.Ordinal);
            Assert.Contains("lowest 37 °C, highest 40 °C", Say(box), StringComparison.Ordinal);

            sensor.Update(39, 37, 40, 310_000);
            WpfApp.Settle();
            Assert.Equal("39 °C", box.ValueText);
            Assert.True(Count(box, Purple) > 60);
        });
    });

    [Fact]
    public void AfterAChangeOfTheUnit_AllNumbersFollow() => WpfApp.Run(true, () =>
    {
        var display = new DisplayOptions();
        var sensor = Sensor("unit", "Core", SensorKind.Temperature, HardwareKind.Gpu, 50, 30, 90, display: display);
        var box = Box(sensor, width: 260);
        Show(box, () =>
        {
            display.TemperatureUnit = TemperatureUnit.Fahrenheit;
            sensor.RefreshDisplay();
            WpfApp.Settle();
            Assert.Equal(("122 °F", "Low 86 Peak 194"), (box.ValueText, box.FootText));
        });
    });

    [Fact]
    public void WhileHidden_NothingIsDrawn_AndItCatchesUp() => WpfApp.Run(true, () =>
    {
        var sensor = Hot(60);
        var box = Box(sensor);
        Show(box, () =>
        {
            box.Visibility = Visibility.Hidden;
            sensor.Update(70, 30, 97, 302_000);
            WpfApp.Settle();
            Assert.Equal("60 °C", box.ValueText);
            box.Visibility = Visibility.Visible;
            WpfApp.Settle();
            Assert.Equal("70 °C", box.ValueText);
        });
    });

    [Fact]
    public void AScreenReader_CanOpenIt() => WpfApp.Run(true, () =>
    {
        var box = Box(Hot(60));
        var opened = 0;
        box.Opened += (_, _) => opened++;
        Show(box, () =>
        {
            Assert.False(box.Focusable); // Tab goes from card to card
            var peer = UIElementAutomationPeer.CreatePeerForElement(box);
            Assert.Equal(AutomationControlType.Button, peer.GetAutomationControlType());
            ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
            WpfApp.Settle();
            Assert.Equal(1, opened);
        });
    });

    /// <summary>The newest reading stands at the right end, with a dot, however much history there is.</summary>
    [Theory]
    [InlineData(20)]
    [InlineData(100)]
    [InlineData(299)]
    [InlineData(300)]
    [InlineData(301)]
    [InlineData(900)]
    public void TheGraph_EndsAtNow(int seconds) => WpfApp.Run(true, () =>
    {
        var box = Box(Sensor("end" + seconds, "Core", SensorKind.Temperature, HardwareKind.Gpu, 50, 30, 90, seconds), width: 200);
        Show(box, () =>
        {
            var graph = (DrawingVisual)VisualTreeHelper.GetChild(box, 0);
            var dot = Assert.Single(Flat(graph.Drawing).OfType<GeometryDrawing>(), d => d.Geometry is EllipseGeometry);
            Assert.InRange(dot.Bounds.Right, 196, 200);
        });
    });

    /// <summary>The points of a graph stay where they are while time goes on: the line moves, it doesn't wobble.</summary>
    [Fact]
    public void ThinnedOut_TheOlderPointsStayAsTheyAre()
    {
        var series = new TimeSeries(3600);
        for (var s = 1; s <= 1000; s++)
        {
            series.Add(s * 1000, s is >= 900 and < 912 ? null : s % 7);
        }

        var (times, values) = (new long[60], new float[60]);
        var count = series.Thin(700_000, 6000, 10, times, values);
        Assert.InRange(count, 50, 53);
        Assert.Equal((1_000_000, 1000 % 7), (times[count - 1], values[count - 1]));
        Assert.True(times.Take(count).Zip(times.Take(count).Skip(1)).All(p => p.First < p.Second));
        Assert.Contains(float.NaN, values.Take(count));
        var before = times.Take(count - 2).Zip(values).Skip(2).ToList();

        series.Add(1_001_000, 5);
        count = series.Thin(701_000, 6000, 10, times, values);
        Assert.Subset(times.Take(count).Zip(values).ToHashSet(), before.ToHashSet());

        series.AddGap(); // the readings stopped: no point stands for "now"
        count = series.Thin(701_000, 6000, 10, times, values);
        Assert.NotEqual(series.LastTime, times[count - 1]);
        Assert.Equal(0, new TimeSeries(10).Thin(0, 1000, 0, times, values));
    }

    /// <summary>One second at 95 °C in five minutes at 45: in the graph and its scale at once, and for as long as it is in the window.</summary>
    [Fact]
    public void AShortPeak_IsInTheGraph_AndInItsScale() => WpfApp.Run(true, () =>
    {
        var sensor = Sensor("spike", "GPU Core", SensorKind.Temperature, HardwareKind.Gpu, 45, 45, 45);
        var box = Box(sensor, width: 200);
        Show(box, () =>
        {
            Assert.True(box.DrawnRange!.Value.High < 60);
            sensor.Update(95, 45, 95, 301_000);
            for (var s = 302; s <= 590; s++)
            {
                WpfApp.Settle();
                var (low, high) = box.DrawnRange!.Value;
                Assert.True(high >= 95, $"{s}: {high}");
                Assert.Equal(65 + 31 - ((95 - low) / (high - low) * 31), LineOf(box).Bounds.Top, 1.0);
                sensor.Update(45, 45, 95, s * 1000);
            }

            sensor.Update(45, 45, 95, 605_000);
            WpfApp.Settle();
            Assert.True(box.DrawnRange!.Value.High < 60); // it has left the window
        });
    });

    private static Geometry LineOf(ReadingBox box) =>
        Flat(((DrawingVisual)VisualTreeHelper.GetChild(box, 0)).Drawing).OfType<GeometryDrawing>().Select(d => d.Geometry).OfType<StreamGeometry>().Single();

    private static IEnumerable<Drawing> Flat(DrawingGroup group) => group.Children.SelectMany(d => d is DrawingGroup inner ? Flat(inner) : [d]);

    [Fact]
    public void ThinnedOut_APeakStays_AndTinyNoiseIsItsMean()
    {
        var series = new TimeSeries(3600);
        for (var s = 0; s < 60; s++)
        {
            series.Add(s * 1000, s switch { 20 => 95, 33 => 20, _ => 45 + (s % 2) });
        }

        var (times, values) = (new long[60], new float[60]);
        var count = series.Thin(0, 6000, 2, times, values);
        Assert.Equal([45.5f, 45.5f, 45.5f, 95, 45.6f, 45.5f, 45.4f, 20, 45.5f, 45.5f, 45.5f, 45.4f, 46], values.Take(count));
        Assert.Equal((20_000, 33_000), (times[Array.IndexOf(values, 95f)], times[Array.IndexOf(values, 20f)]));
        Assert.True(times.Take(count).Zip(times.Take(count).Skip(1)).All(p => p.First < p.Second));

        // Always up and down: the line stays near the middle, with the highest and the lowest of it.
        var busy = new TimeSeries(3600);
        for (var s = 0; s < 300; s++)
        {
            busy.Add(s * 1000, s * 7919 % 101);
        }

        var (busyTimes, busyValues) = (new long[200], new float[200]);
        var all = busy.Thin(0, 6000, 5, busyTimes, busyValues);
        Assert.InRange(all, 52, 85);
        Assert.Equal((0f, 100f), (busyValues.Take(all).Min(), busyValues.Take(all).Max()));

        count = series.Thin(0, 6000, 2, times, new float[5]); // too little room: the newest is there all the same
        Assert.Equal((5, 59_000), (count, times[count - 1]));
    }

    /// <summary>The rule of the large charts: a late reading is no gap, a longer pause is one, also inside a step.</summary>
    [Fact]
    public void ThinnedOut_AGapStaysAGap()
    {
        Assert.Equal(1, Gaps(s => s is >= 61 and <= 64 ? null : s));
        Assert.Equal(0, Gaps(s => s == 62 ? null : s));
        Assert.Equal(0, Gaps(s => s >= 280 ? null : s)); // nothing after it: the line only ends
        Assert.Equal(0, Gaps(s => s % 5 == 0 ? s : null)); // read slowly all the time

        var asleep = new TimeSeries(1000);
        for (var s = 0; s < 200; s++)
        {
            asleep.Add((s < 100 ? s : s + 60) * 1000, 1); // no samples at all for a minute
        }

        Assert.Equal(1, GapsIn(asleep));

        // The readings of all sensors stopped, if only for a second: said by AddGap, so it is a gap.
        var paused = new TimeSeries(1000);
        for (var s = 0; s < 100; s++)
        {
            paused.Add(s * 1000, 1);
            if (s == 50)
            {
                paused.AddGap();
            }
        }

        Assert.Equal(1, GapsIn(paused));

        // By the usual step: the long pause itself doesn't make long steps usual.
        var few = new TimeSeries(1000);
        foreach (var s in new[] { 0, 1, 21, 22, 23 })
        {
            few.Add(s * 1000, 1);
            few.Add((s * 1000) + 500, s == 1 ? null : 1);
        }

        Assert.Equal(1, GapsIn(few));

        static int Gaps(Func<int, float?> read)
        {
            var series = new TimeSeries(1000);
            for (var s = 0; s <= 300; s++)
            {
                series.Add(s * 1000, read(s));
            }

            return GapsIn(series);
        }

        static int GapsIn(TimeSeries series)
        {
            var (times, values) = (new long[200], new float[200]);
            return values.Take(series.Thin(0, 6000, 1000, times, values)).Count(float.IsNaN);
        }
    }

    [Fact]
    public void ACoreThatChangesTheScale_RedrawsTheOthers_AndOneWithoutPointsDoesntCount() => WpfApp.Run(true, () =>
    {
        var cores = Enumerable.Range(1, 3).Select(i => Sensor("scale" + i, $"P-Core #{i}", SensorKind.Temperature, HardwareKind.Cpu, 45, 40, 50)).ToList();
        var panel = new StackPanel();
        cores.ForEach(c => panel.Children.Add(Box(c, ReadingBoxLook.Core)));
        var boxes = panel.Children.Cast<ReadingBox>().ToList();
        Show(panel, () =>
        {
            var calm = boxes[0].DrawnRange;
            void AllHave(Func<double, bool> high)
            {
                WpfApp.Settle();
                Assert.Single(boxes.Select(b => b.DrawnRange).Distinct());
                Assert.True(high(boxes[0].DrawnRange!.Value.High), $"{boxes[0].DrawnRange}");
            }

            cores[2].Update(95, 40, 95, 301_000); // only this one has something new
            AllHave(h => h >= 95);
            long[] times = [.. Enumerable.Range(1, 301).Select(s => s * 1000L)];
            cores[2].History.Backfill(times, new float?[301]); // its history is empty now
            WpfApp.Settle();
            Assert.Equal((calm, calm), (boxes[0].DrawnRange, boxes[1].DrawnRange));

            cores[2].Update(95, 40, 95, 302_000);
            AllHave(h => h >= 95);
            boxes[2].Look = ReadingBoxLook.Normal; // no core any more
            WpfApp.Settle();
            Assert.Equal((calm, calm), (boxes[0].DrawnRange, boxes[1].DrawnRange));
            Assert.True(boxes[2].DrawnRange!.Value.High >= 95);
            boxes[2].Look = ReadingBoxLook.Core;
            AllHave(h => h >= 95);
            panel.Children.RemoveAt(2);
            boxes.RemoveAt(2);
            AllHave(h => h < 95);
        });
    });

    /// <summary>The hot stretch leaves the graphs, and in the same moment another core has a peak: it is measured by the scale of now.</summary>
    [Fact]
    public void ACoresShortPeak_IsMeasuredByTheNewScale() => WpfApp.Run(true, () =>
    {
        var cores = Enumerable.Range(1, 2).Select(i => Sensor("thin" + i, $"P-Core #{i}", SensorKind.Temperature, HardwareKind.Cpu, 45, 40, 50, seconds: 1)).ToList();
        var panel = new StackPanel();
        cores.ForEach(c => panel.Children.Add(Box(c, ReadingBoxLook.Core)));
        var box = (ReadingBox)panel.Children[1];
        Show(panel, () =>
        {
            for (var s = 2; s <= 303; s++)
            {
                cores[0].Update(s == 2 ? 145 : 45, 40, 145, s * 1000);
                cores[1].Update(s == 200 ? 50 : 45, 40, 50, s * 1000);
                if (s >= 302)
                {
                    WpfApp.Settle();
                }
            }

            var (low, high) = box.DrawnRange!.Value;
            Assert.True(high < 70, $"{high}");
            Assert.Equal(42 + 14 - ((50 - low) / (high - low) * 14), LineOf(box).Bounds.Top, 0.6);
        });
    });

    [Fact]
    public void ACoreInAMinimizedWindow_DoesntCountForTheScale() => WpfApp.Run(true, () =>
    {
        var cores = Enumerable.Range(1, 2).Select(i => Sensor("window" + i, $"P-Core #{i}", SensorKind.Temperature, HardwareKind.Cpu, i == 1 ? 45 : 95, 40, 95)).ToList();
        var (box, hot) = (Box(cores[0], ReadingBoxLook.Core), Box(cores[1], ReadingBoxLook.Core));
        var other = new Window { Content = hot, Left = -10000, Top = -10000, Width = 300, Height = 200, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual };
        Show(box, () =>
        {
            other.Show();
            WpfApp.Settle();
            Assert.True(box.DrawnRange!.Value.High >= 95);
            other.WindowState = WindowState.Minimized;
            WpfApp.Settle();
            Assert.True(box.DrawnRange!.Value.High < 70);
            Assert.True(hot.DrawnRange!.Value.High >= 95); // nobody sees it: not drawn
            other.WindowState = WindowState.Normal;
            WpfApp.Settle();
            Assert.True(box.DrawnRange!.Value.High >= 95);
            Assert.Equal(box.DrawnRange, hot.DrawnRange);
            other.Close();
        });
    });

    [Fact]
    public void TheTooltip_FollowsTheReading_WhileThePointerIsThere() => WpfApp.Run(true, () =>
    {
        var sensor = Hot(60);
        var box = Box(sensor);
        Show(box, () =>
        {
            box.RaiseEvent(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0) { RoutedEvent = System.Windows.Input.Mouse.MouseEnterEvent });
            var tip = Assert.IsType<ToolTip>(box.ToolTip);
            Assert.DoesNotContain("Warns at", ((string)tip.Content).Split(Environment.NewLine)[1], StringComparison.Ordinal);
            sensor.Update(88, 30, 99, 302_000);
            WpfApp.Settle();
            Assert.Same(tip, box.ToolTip);
            Assert.Equal(ReadingBox.TipOf(sensor, null), tip.Content);
            Assert.Contains("peak 99 °C", (string)tip.Content, StringComparison.Ordinal);
        });
    });

    /// <summary>However narrow: the number of the limit goes last.</summary>
    [Fact]
    public void APassedLimit_KeepsItsNumber_WhereTheWordsDontFit() => WpfApp.Run(true, () =>
    {
        var rail = Sensor("narrow", "+12V", SensorKind.Voltage, HardwareKind.SuperIo, 12.1f, 11, 12.2f, nominal: 12);
        rail.Rule = new AlertRule { SensorId = rail.Id, WarningBelow = 11.4 };
        rail.Update(11.2f, 11, 12.2f, 301_000);
        Assert.Equal(["Warns below 11.40 V", "Warns below 11.40", "Below 11.4 V", "Below 11.4", "Warning"], Words(rail));
        var hot = Hot(97, "narrow");
        hot.Rule = new AlertRule { SensorId = hot.Id, CriticalAbove = 90 };
        hot.Update(96, 30, 97, 302_000);
        Assert.Equal(["Critical from 90 °C", "Critical from 90", "From 90 °C", "From 90", "Critical"], Words(hot));

        static List<string> Words(SensorItem sensor)
        {
            List<string> words = [];
            for (var width = 240; width >= 40; width -= 2)
            {
                var box = Box(sensor, width: width);
                Show(box, () => words.Add(box.FootText));
            }

            return [.. words.Distinct()];
        }
    });
}
