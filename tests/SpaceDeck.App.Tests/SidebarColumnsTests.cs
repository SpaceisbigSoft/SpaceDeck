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
    private static void Show(double width, bool stacked, Action<SectionLookTests.Pc, DashboardCanvas, Action> look, Action<SectionLookTests.Pc, TileSpec>? change = null) => WpfApp.Run(true, () =>
    {
        using var pc = new SectionLookTests.Pc();
        var gpu = Section("gpu", 10, "Temperature", "VRAM used", "Load", "Fan");
        gpu.Labels = new Dictionary<string, string> { ["Fan"] = LongName };
        var cpu = Section("cpu", 0, "Temperature", "Load");
        change?.Invoke(pc, cpu);
        var document = new DashboardDocument { Name = "Sidebar", Tiles = [cpu, gpu, Section("cooling", 20)] };
        var settings = new AppSettings();
        settings.Sidebar.DashboardId = document.Id;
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
        Assert.Equal(2, before.Clocks.Count);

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

        settle();
        Assert.Contains(All<TextBlock>(canvas), t => t.IsVisible && t.Text == "–");
        Assert.Contains(All<TextBlock>(canvas), t => t.IsVisible && t.Text == "No reading");
        Same();

        void Same()
        {
            var now = Places();
            Assert.Equal(before.Clocks, now.Clocks);
            Assert.Equal(before.Bars, now.Bars);
        }

        (List<double> Clocks, List<(double, double)> Bars) Places() => (
            [.. All<TextBlock>(canvas).Where(t => t.IsVisible && t.Text.EndsWith("Hz", StringComparison.Ordinal)).Select(t => Left(t, canvas))],
            [.. All<StepBar>(canvas).Where(b => b.IsVisible).Select(b => (Left(b, canvas), Right(b, canvas)))]);
    });

    /// <summary>A core's name is whole and nothing runs over the edge, also with a third number or in a tile with a frame.</summary>
    [Theory]
    [InlineData(230)]
    [InlineData(262)]
    [InlineData(348)]
    public void CoresWithThreeNumbers_StayInside(double width) => Show(width, true, (pc, canvas, settle) =>
    {
        var view = All<SectionView>(canvas).First();
        Assert.Contains(All<TextBlock>(view), t => t.IsVisible && t.Text == "12 %");
        Assert.All(All<TextBlock>(view).Where(t => t.IsVisible), t => Assert.True(Right(t, view) <= view.ActualWidth + 1, t.Text));
        Assert.All(All<StateMark>(view), m => Assert.True(Left(m, view) >= 20));
    }, (pc, cpu) =>
    {
        cpu.Rows = ["core_clock", "core_temp", "core_load", "temp", "load", "power"];
        (string Name, SensorKind Kind, float Value)[] sensors =
        [
            ("P-Core #1", SensorKind.Clock, 5400), ("P-Core #1", SensorKind.Temperature, 56), ("P-Core #1", SensorKind.Load, 12),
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
    public void AnotherDashboard_KeepsItsColumnsPerGroup() => WpfApp.Run(true, () =>
        Assert.False(new DashboardCanvas().SharesColumns));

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
