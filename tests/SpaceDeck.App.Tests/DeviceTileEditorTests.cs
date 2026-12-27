using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using SpaceDeck.App.Services;
using SpaceDeck.App.ViewModels;
using SpaceDeck.App.Views;
using SpaceDeck.Core.Customization;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Protocol;

namespace SpaceDeck.App.Tests;

/// <summary>"Add tile…" and "Change…" for the tile of one device, and what a tile looks like while it is dragged.</summary>
public sealed class DeviceTileEditorTests
{
    private const string Cpu = "lhm:/intelcpu/0";
    private const string Gpu = "lhm:/gpu-nvidia/0";

    [Fact]
    public void ANewTile_StartsWithTheFirstDeviceThatHasNone() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        Assert.Equal(Cpu, Added(pc, []).Hardware);
        Assert.Equal(Gpu, Added(pc, [Cpu]).Hardware);
        Assert.Equal(Cpu, Added(pc, [Cpu, Gpu]).Hardware); // a second tile of one is allowed
        var tile = Added(pc, [Cpu]);
        Assert.Equal((WidgetType.Devices, "RTX 3060 Ti", null), (tile.Type, tile.HardwareName, tile.Title));
        Assert.Null(tile.Rows);
        Assert.Null(tile.HiddenRows);
    });

    [Fact]
    public void ANewTile_IsAsHighAsItsCard_InTheOtherDevicesColors_InAFreePlace() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        var first = new TileSpec { Type = WidgetType.Devices, Hardware = Cpu, ColSpan = 4, RowSpan = 6, OneColour = "#445566" };
        var dashboard = pc.Dashboards.AddDashboard(new DashboardDocument { Name = "Test", Tiles = [first] });
        var added = Added(pc, [Cpu]);
        dashboard.PlaceNew(added);
        Assert.Equal((4, 0, 4, "#445566"), (added.Col, added.Row, added.ColSpan, added.OneColour));
        var card = DeviceCards.Build(DeviceReadings.Of(pc.Store), new TileSpec { Type = WidgetType.Devices }).First(c => c.Key == Gpu);
        Assert.Equal(DeviceTiles.TileFor(card, dashboard.Document).RowSpan, added.RowSpan);

        // On its own dashboard as well as among other tiles, and without any device there.
        var alone = Added(pc, []);
        pc.Dashboards.AddDashboard(new DashboardDocument { Name = "Other" }).PlaceNew(alone);
        Assert.Equal((0, 0, null), (alone.Col, alone.Row, alone.OneColour));
    });

    [Fact]
    public void WithoutSensors_ThereIsNothingToAdd() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(hasSensors: false);
        var editor = new TileEditorViewModel(pc.Store, null);
        editor.Widget = editor.Widgets.First(w => w.Type == WidgetType.Devices);
        Assert.Empty(editor.Devices);
        Assert.False(editor.SaveCommand.CanExecute(null));
    });

    [Fact]
    public void TheSameDevice_KeepsEverythingChosenOnTheTile_AnotherOnlyTheColors() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        var spec = new TileSpec
        {
            Type = WidgetType.Devices, Hardware = Cpu, HardwareName = "Core i9-14900K", HiddenRows = [Cpu + "/load/0"], RowOrder = ["a"],
            Labels = new() { [Cpu] = "Mine" }, KindColours = new() { ["Load"] = "#112233" }, OneColour = "#445566",
        };
        var editor = new TileEditorViewModel(pc.Store, spec, null, [Cpu]);
        Assert.Equal(Cpu, editor.Device!.Value);
        editor.SaveCommand.Execute(null);
        var same = editor.Result!;
        Assert.Equal((Cpu, "Core i9-14900K", "Mine", "#445566"), (same.Hardware, same.HardwareName, same.Labels![Cpu], same.OneColour));
        Assert.Equal(spec.HiddenRows, same.HiddenRows!);
        Assert.Equal(spec.RowOrder, same.RowOrder!);

        editor.Device = editor.Devices.First(d => d.Value == Gpu);
        editor.SaveCommand.Execute(null);
        var other = editor.Result!;
        Assert.Equal((Gpu, "RTX 3060 Ti", "#112233", "#445566"), (other.Hardware, other.HardwareName, other.KindColours!["Load"], other.OneColour));
        Assert.True(other is { HiddenRows: null, RowOrder: null, Labels: null });
    });

    [Fact]
    public void ADeviceThatIsGone_StaysTheTilesOwn() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        var editor = new TileEditorViewModel(pc.Store, new TileSpec { Type = WidgetType.Devices, Hardware = "lhm:/nvme/7", HardwareName = "Samsung SSD 980 1TB" });
        Assert.Contains("(not found)", editor.Device!.Label, StringComparison.Ordinal);
        editor.SaveCommand.Execute(null);
        Assert.Equal(("lhm:/nvme/7", "Samsung SSD 980 1TB"), (editor.Result!.Hardware, editor.Result.HardwareName));
    });

    [Fact]
    public void TheWindow_OffersTheDevice_AndNoTitleOrColorThatWouldDoNothing() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        var editor = new TileEditorViewModel(pc.Store, new TileSpec { Type = WidgetType.Devices, Hardware = Gpu });
        var errors = WpfApp.Show(() => new TileEditorView { DataContext = editor }, 980, 680, view =>
        {
            var visible = All<Control>(view).Where(c => c.IsVisible).Select(System.Windows.Automation.AutomationProperties.GetName).ToList();
            Assert.Contains("Device", visible);
            Assert.DoesNotContain("Title", visible);
            Assert.DoesNotContain("Color", visible);
            Assert.DoesNotContain(All<TextBlock>(view), t => t.IsVisible && t.Text == "Sensors");
        });
        Assert.Empty(errors);
    });

    /// <summary>The owner's picture of 2026-12-26: "Drops here" ran through a fan's speed. Tiles are transparent.</summary>
    [Fact]
    public void WhileATileIsDragged_NothingRunsThroughIt() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        var document = new DashboardDocument { Name = "Test", Tiles = [new TileSpec { Type = WidgetType.BigNumber, ColSpan = 4, RowSpan = 4, Sensors = [Gpu + "/load/0"] }] };
        var dashboard = pc.Dashboards.AddDashboard(document);
        pc.Dashboards.Selected = dashboard;
        pc.Dashboards.IsEditing = true;
        WpfApp.Show(() => new DashboardCanvas { DataContext = dashboard }, 1100, 700, view =>
        {
            var surface = All<Button>(view).First(b => b.Name == "Surface");
            surface.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent });
            var place = (Border)((FrameworkElement)view).FindName("DropPlace");
            Assert.Equal(Visibility.Visible, place.Visibility);
            Assert.Empty(All<TextBlock>((Canvas)place.Parent));

            // The tiles below don't show through either, only while it is dragged.
            var tile = (Panel)VisualTreeHelper.GetChild(All<ItemsControl>(view).First(i => i.Name == "TilesHost").ItemContainerGenerator.ContainerFromIndex(0), 0);
            Assert.Equal(255, Assert.IsType<SolidColorBrush>(Assert.IsType<Border>(tile.Children[0]).Background).Color.A);
            surface.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.PreviewMouseLeftButtonUpEvent });
            Assert.IsNotType<Border>(tile.Children[0]);
        });
    });

    private static TileSpec Added(Pc pc, string[] shown)
    {
        var editor = new TileEditorViewModel(pc.Store, null, null, shown);
        editor.Widget = editor.Widgets.First(w => w.Type == WidgetType.Devices);
        editor.SaveCommand.Execute(null);
        return editor.Result!;
    }

    private static List<T> All<T>(DependencyObject root) where T : DependencyObject
    {
        List<T> found = [];
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T wanted)
            {
                found.Add(wanted);
            }

            found.AddRange(All<T>(child));
        }

        return found;
    }

    /// <summary>A processor and a graphics card, without a collector or the real settings.</summary>
    private sealed class Pc : IDisposable
    {
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "SpaceDeck.App.Tests." + Guid.NewGuid().ToString("N"));
        private readonly string _previous = AppSettings.Directory;
        private readonly CollectorClient _client = new("SpaceDeck.App.Tests.None");
        private readonly FanProfileService _fans;

        public Pc(bool hasSensors = true)
        {
            AppSettings.UseDirectory(_folder);
            var settings = new AppSettings();
            var names = new SensorCustomizationService();
            Store = new SensorStore(_client, settings, names);
            _fans = new FanProfileService(settings);
            Dashboards = new DashboardViewModel(Store, _fans, new DashboardRepository(Path.Combine(_folder, "dashboards")), new DialogService(Store, settings, _fans), settings, new SensorLinker(names, settings));
            if (hasSensors)
            {
                Store.ApplyCatalog(new SensorCatalog(1,
                    [new HardwareInfo(Cpu, "Intel Core i9-14900K", HardwareKind.Cpu, null, "lhm"), new HardwareInfo(Gpu, "NVIDIA GeForce RTX 3060 Ti", HardwareKind.Gpu, null, "lhm")],
                    [
                        new SensorInfo(Cpu + "/temperature/0", Cpu, "CPU Package", SensorKind.Temperature, "°C", "lhm", null),
                        new SensorInfo(Cpu + "/load/0", Cpu, "CPU Total", SensorKind.Load, "%", "lhm", null),
                        new SensorInfo(Gpu + "/temperature/0", Gpu, "GPU Core", SensorKind.Temperature, "°C", "lhm", null),
                        new SensorInfo(Gpu + "/load/0", Gpu, "GPU Core", SensorKind.Load, "%", "lhm", null),
                    ]));
                float?[] values = [44, 6, 35, 9];
                Store.OnValues(new ValuesMessage(1, 0, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), values, values, values, null));
            }

            Store.ShowSettling(false);
            WpfApp.Settle();
        }

        public SensorStore Store { get; }

        public DashboardViewModel Dashboards { get; }

        public void Dispose()
        {
            _fans.Dispose();
            _client.Dispose();
            AppSettings.UseDirectory(_previous);
            if (Directory.Exists(_folder))
            {
                Directory.Delete(_folder, recursive: true);
            }
        }
    }
}
