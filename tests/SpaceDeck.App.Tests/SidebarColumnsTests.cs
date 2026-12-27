using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SpaceDeck.App.Controls;
using SpaceDeck.App.Services;
using SpaceDeck.App.ViewModels;
using SpaceDeck.App.Views;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Model;

namespace SpaceDeck.App.Tests;

/// <summary>The sidebar in the new look has one set of columns for all its groups. Fonts differ between PCs: only places are compared.</summary>
public sealed class SidebarColumnsTests
{
    private const string Cpu = "lhm:/intelcpu/0";
    private const string Card = "lhm:/gpu-nvidia/0";
    private const string LongName = "A fan with a really long name of its own";

    private static TileSpec Section(string kind, int row, params string[] bars) => new()
    {
        Type = WidgetType.Section, Section = kind, Row = row, ColSpan = 3, RowSpan = 10, BarRows = [.. bars], BarNumberRows = [.. bars],
    };

    /// <summary>Shows a sidebar with a processor, a graphics card and a cooler, whose group has no bars.</summary>
    private static void Show(double width, bool stacked, Action<SectionLookTests.Pc, DashboardCanvas, Action> look, Action<SectionLookTests.Pc, TileSpec>? change = null, bool isSidebar = true) => WpfApp.Run(true, () =>
    {
        using var pc = new SectionLookTests.Pc();
        var gpu = Section("gpu", 10, "Temperature", "VRAM used", "Load", "Fan");
        gpu.Labels = new Dictionary<string, string> { ["Fan"] = LongName };
        var cpu = Section("cpu", 0, "Temperature", "Load");
        change?.Invoke(pc, cpu);
        var document = new DashboardDocument { Name = "Sidebar", Tiles = [cpu, gpu, Section("cooling", 20)] };
        var settings = new AppSettings();
        settings.Sidebar.DashboardId = isSidebar ? document.Id : null;
        var folder = Path.Combine(AppSettings.Directory, "dashboards");
        var repository = new DashboardRepository(folder);
        repository.Save(document);
        var customizations = new SensorCustomizationService();
        var fans = new FanProfileService(settings);
        var dashboards = new DashboardViewModel(pc.Store, fans, repository, new DialogService(pc.Store, settings, fans), settings, new SensorLinker(customizations, settings));
        var dashboard = dashboards.Dashboards.First(d => d.Id == document.Id);
        BindingErrors.AssertNone(WpfApp.Show(() => new DashboardCanvas { Stacked = stacked, IsEditable = false, DataContext = dashboard }, width, 1400, shown =>
        {
            void Settle()
            {
                WpfApp.Settle();
                shown.UpdateLayout();
            }

            Settle();
            look(pc, (DashboardCanvas)shown, Settle);
        }));
    });

    [Theory]
    [InlineData(262, true, 1)]
    [InlineData(262, true, 0.8)]
    [InlineData(348, true, 1)]
    [InlineData(348, true, 1.3)]
    [InlineData(520, true, 1)]
    [InlineData(262, false, 1)] // the same dashboard on the Dashboard page
    public void AllBars_StartAndEndAtTheSamePlace(double width, bool stacked, double size) => Show(width, stacked, (pc, canvas, settle) =>
    {
        canvas.SetContentSize(fitToHeight: false, size);
        settle();
        var bars = All<StepBar>(canvas).Where(b => b.IsVisible).ToList();
        Assert.Equal(6, bars.Count);
        var (left, right) = (Left(bars[0], canvas), Right(bars[0], canvas));
        Assert.True(right - left > 30 * size, $"The bars are only {right - left} long.");
        Assert.All(bars, b => Assert.Equal((left, right), (Left(b, canvas), Right(b, canvas))));

        // The longest name, then 6 px, then the symbols, all of them in one column.
        var names = Names(canvas).ToList();
        var end = names.Max(n => Right(n, canvas));
        Assert.All(All<StateMark>(canvas), m => Assert.InRange(Left(m, canvas) - end, 5.5 * size, 7.1 * size));

        var fan = names.Single(n => n.Text == LongName);
        Assert.Equal(LongName, fan.ToolTip);
        Assert.Equal(TextTrimming.CharacterEllipsis, fan.TextTrimming);
        var view = All<SectionView>(canvas).First();
        var usual = ((TextBlock)view.FindName("LongestName")).ActualWidth;
        Assert.InRange(fan.ActualWidth, 1, usual + Math.Max(0, view.ActualWidth - 246) + 1);
    });

    [Theory]
    [InlineData(176)]
    [InlineData(262)]
    public void ALongerNumber_MovesNothing(double width) => Show(width, true, (pc, canvas, settle) =>
    {
        pc.Set(Cpu, "CPU Package", SensorKind.Power, 99);
        settle();
        Assert.All(All<SectionView>(canvas), v => Assert.Equal(width < 200, v.IsNarrow));
        var before = Places();
        Assert.Equal((2, 12), (before.Clocks.Count, before.Names.Count));

        pc.Set(Cpu, "CPU Package", SensorKind.Power, 100);
        settle();
        Assert.Contains(All<TextBlock>(canvas), t => t.IsVisible && t.Text == "100 W");
        Same();

        pc.Set(Cpu, "P-Core #1", SensorKind.Temperature, 100);
        pc.Set(Card, "GPU Core", SensorKind.Load, 100);
        settle();
        Same();

        // A reading that stops says so with a dash beside the other number, and in words where it is alone.
        for (var i = 0; i < SpaceDeck.Core.Alerts.SensorAdvisories.StaleAfterMissedReadings; i++)
        {
            var now = DateTimeOffset.Now.ToUnixTimeMilliseconds();
            pc.Store.SensorsById[SectionLookTests.Pc.Id(Cpu, "E-Core #1", SensorKind.Temperature)].Update(null, 52, 52, now);
            pc.Store.SensorsById[SectionLookTests.Pc.Id(Cpu, "CPU Package", SensorKind.Power)].Update(null, 95, 95, now);
        }

        // A fan that is switched off.
        pc.Store.SensorsById[SectionLookTests.Pc.Id(Card, "GPU Fan", SensorKind.Fan)].Duty = Off();
        pc.Set(Card, "GPU Fan", SensorKind.Fan, 0);
        settle();
        Assert.Contains(All<TextBlock>(canvas), t => t.IsVisible && t.Text == (width < 200 ? "0 RPM" : "0 RPM, stopped"));
        Assert.Contains(All<TextBlock>(canvas), t => t.IsVisible && t.Text == "–");
        Assert.Contains(All<TextBlock>(canvas), t => t.IsVisible && t.Text == "No reading");
        Same();

        void Same()
        {
            var now = Places();
            Assert.Equal(before.Clocks, now.Clocks);
            Assert.Equal(before.Bars, now.Bars);
            Assert.Equal(before.Names, now.Names);
            Assert.Equal(before.Marks, now.Marks);
        }

        (List<double> Clocks, List<(double, double)> Bars, List<(double, double)> Names, List<double> Marks) Places() => (
            [.. All<TextBlock>(canvas).Where(t => t.IsVisible && t.Text.EndsWith("Hz", StringComparison.Ordinal)).Select(t => Left(t, canvas))],
            [.. All<StepBar>(canvas).Where(b => b.IsVisible).Select(b => (Left(b, canvas), Right(b, canvas))).Distinct()], // one that stands still has none
            [.. Names(canvas).Select(n => (Left(n, canvas), Right(n, canvas)))],
            [.. All<StateMark>(canvas).Select(m => Left(m, canvas))]);
    });

    /// <summary>Nothing runs over the edge, into its neighbor or into the sign, and nothing moves, however many numbers a core has and however long a name is.</summary>
    [Theory]
    [InlineData(176, false)]
    [InlineData(230, false)]
    [InlineData(262, true)]
    [InlineData(348, true)]
    [InlineData(420, true)]
    [InlineData(520, true)]
    public void CoresWithThreeNumbers_StayInside(double width, bool hasLongName) => Show(width, true, (pc, canvas, settle) =>
    {
        var view = All<SectionView>(canvas).First();
        var before = Check("9 %");
        pc.Set(Cpu, "P-Core #1", SensorKind.Load, 100);
        pc.Set(Cpu, "P-Core #1", SensorKind.Temperature, 100); // past its limit: bold
        settle();
        Assert.Equal(before, Check("100 %"));

        double Check(string load)
        {
            Assert.All(All<TextBlock>(view).Where(t => t.IsVisible), t => Assert.True(Right(t, view) <= view.ActualWidth + 1, t.Text));
            var core = Names(view).First();
            var numbers = All<TextBlock>(core.TemplatedParent).Where(t => t.IsVisible && t != core).OrderBy(t => Left(t, view)).ToList();
            Assert.Equal((3, load), (numbers.Count, numbers[2].Text));
            var mark = All<StateMark>(core.TemplatedParent).Single();
            Assert.True(Left(mark, view) >= Right(core, view) + 2.9, "The sign touches the name.");
            Assert.True(Left(numbers[0], view) >= Left(mark, view) + 13.9, $"The clock is {Left(numbers[0], view) - Left(mark, view) - 12} from the sign.");
            Assert.True(Left(numbers[1], view) >= Right(numbers[0], view), "The temperature covers the clock.");
            Assert.True(Left(numbers[2], view) >= Right(numbers[1], view), "The load covers the temperature.");
            return Left(numbers[0], view);
        }
    }, (pc, cpu) =>
    {
        cpu.Rows = ["core_clock", "core_temp", "core_load", "temp", "load", "power"];
        cpu.Labels = hasLongName ? new Dictionary<string, string> { ["Power"] = LongName } : null;
        (string Name, SensorKind Kind, float Value)[] sensors =
        [
            ("P-Core #1", SensorKind.Clock, hasLongName ? 12000 : 5400), ("P-Core #1", SensorKind.Temperature, 56), ("P-Core #1", SensorKind.Load, 9),
            ("CPU Package", SensorKind.Temperature, 69), ("CPU Total", SensorKind.Load, 34), ("CPU Package", SensorKind.Power, 95),
        ];
        pc.Store.ApplyCatalog(new SensorCatalog(2, [new HardwareInfo(Cpu, "Intel Core i9-14900K", HardwareKind.Cpu, null, "lhm")],
            [.. sensors.Select(s => new SensorInfo(SectionLookTests.Pc.Id(Cpu, s.Name, s.Kind), Cpu, s.Name, s.Kind, "", "lhm", null))]));
        foreach (var (name, kind, value) in sensors)
        {
            pc.Set(Cpu, name, kind, value);
        }
    });

    [Fact]
    public void InTheNarrowSidebar_NoNameTouchesItsSign() => Show(176, true, (pc, canvas, settle) =>
    {
        foreach (var name in Names(canvas))
        {
            Assert.True(Left(All<StateMark>(name.TemplatedParent).Single(), canvas) >= Right(name, canvas) + 2.9, name.Text);
        }
    });

    /// <summary>In °F a warm core has three digits: its column gets the room for them at once, and gives it back.</summary>
    [Fact]
    public void AnotherTemperatureUnit_ChangesTheRoomAtOnce() => WpfApp.Run(true, () =>
    {
        using var pc = new SectionLookTests.Pc();
        using var tile = new TileViewModel(Section("cpu", 0), pc.Store, null!);
        var core = tile.Section!.Look.Rows.First(r => r.Row.Key == "P-Core 1").Last!;
        var heard = new List<string?>();
        core.PropertyChanged += (_, e) => heard.Add(e.PropertyName);
        foreach (var (unit, widest, least, gap) in new[] { (Core.Formatting.TemperatureUnit.Fahrenheit, "888 °F", "888 °F", 2.0), (Core.Formatting.TemperatureUnit.Celsius, "888 °C", "88 °C", 8.0) })
        {
            heard.Clear();
            pc.Store.TemperatureUnit = unit;
            Assert.Equal((widest, least, gap), (core.Widest, core.LeastWidest, core.ShortGap.Left));
            Assert.Superset(new HashSet<string?> { nameof(core.Widest), nameof(core.LeastWidest), nameof(core.ShortGap) }, heard.ToHashSet());
        }
    });

    /// <summary>With larger content the rows get less room, and a large card's memory is a long number: the names give way, not the bars.</summary>
    [Theory]
    [InlineData(262, 1)]
    [InlineData(262, 1.2)]
    [InlineData(348, 1.5)]
    public void Bars_KeepALeastLength(double width, double size) => Show(width, true, (pc, canvas, settle) =>
    {
        pc.Set(Card, "GPU Memory Total", SensorKind.SmallData, 128 * 1024);
        pc.Set(Card, "GPU Memory Used", SensorKind.SmallData, 100.5f * 1024);
        canvas.SetContentSize(fitToHeight: false, size);
        settle();
        Assert.All(All<SectionView>(canvas), v => Assert.False(v.IsNarrow));
        Assert.All(All<StepBar>(canvas).Where(b => b.IsVisible), b => Assert.True(b.ActualWidth >= 23.9, $"{b.ActualWidth} long"));
        Assert.All(Names(canvas), n => Assert.True(n.ActualWidth >= 40));
    });

    /// <summary>The same groups on another dashboard: each has the columns its own names need.</summary>
    [Fact]
    public void AnotherDashboard_KeepsItsColumnsPerGroup() => Show(262, false, (pc, canvas, settle) =>
    {
        Assert.False(canvas.SharesColumns);
        var starts = All<SectionView>(canvas).Select(v => All<StepBar>(v).Where(b => b.IsVisible).Select(b => Left(b, v)).Distinct().ToList()).ToList();
        Assert.Equal([1, 1, 0], starts.Select(s => s.Count));
        Assert.NotEqual(starts[0][0], starts[1][0]);
    }, isSidebar: false);

    /// <summary>"0 RPM, stopped" is no number: it stands over the bar's place and widens nothing.</summary>
    [Fact]
    public void AStoppedFansWords_DontWidenTheNumbers() => WpfApp.Run(true, () =>
    {
        using var pc = new SectionLookTests.Pc();
        using var tile = new TileViewModel(Section("gpu", 0, "Fan"), pc.Store, null!);
        var cell = tile.Section!.Look.Rows.First(r => r.Row.Key == "Fan").Bar!;
        var fan = pc.Store.SensorsById[SectionLookTests.Pc.Id(Card, "GPU Fan", SensorKind.Fan)];
        fan.Duty = Off();
        var widest = cell.Widest;
        pc.Set(Card, "GPU Fan", SensorKind.Fan, 0);
        Assert.Equal(("0 RPM, stopped", "0 RPM", widest), (cell.Text, cell.ShortText, cell.Widest));
        Assert.Contains("stopped", cell.ToolTip, StringComparison.Ordinal);
    });

    /// <summary>Made before the first reading: the column grows with the number once, and never shrinks.</summary>
    [Fact]
    public void AColumnsRoom_NeverGetsLess() => WpfApp.Run(true, () =>
    {
        using var pc = new SectionLookTests.Pc();
        using var tile = new TileViewModel(Section("cpu", 0, "Power"), pc.Store, null!);
        var cell = tile.Section!.Look.Rows.First(r => r.Row.Key == "Power").Bar!;
        Assert.Equal("888 W", cell.Widest);
        pc.Set(Cpu, "CPU Package", SensorKind.Power, 1200);
        Assert.Equal(cell.Text.Length, cell.Widest.Length);
        var widest = cell.Widest;
        pc.Set(Cpu, "CPU Package", SensorKind.Power, 90);
        Assert.Equal(widest, cell.Widest);
    });

    /// <summary>A fan's duty of 0 %.</summary>
    private static SensorItem Off()
    {
        var duty = new SensorItem(new SensorInfo("duty", Card, "GPU Fan", SensorKind.Control, "", "lhm", null), "", HardwareKind.Gpu, new DisplayOptions());
        duty.Update(0, 0, 0, DateTimeOffset.Now.ToUnixTimeMilliseconds());
        return duty;
    }

    private static IEnumerable<TextBlock> Names(DependencyObject root) => All<TextBlock>(root).Where(t => t.IsVisible && t.DataContext is SectionLookRow { Kind: not SectionRowKind.Heading } row && t.Text == row.Label);

    private static double Left(UIElement element, UIElement from) => Math.Round(element.TranslatePoint(default, from).X, 2);

    private static double Right(UIElement element, UIElement from) => Math.Round(element.TranslatePoint(new Point(element.RenderSize.Width, 0), from).X, 2);

    private static IEnumerable<T> All<T>(DependencyObject root)
        where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match)
            {
                yield return match;
            }

            foreach (var below in All<T>(child))
            {
                yield return below;
            }
        }
    }
}
