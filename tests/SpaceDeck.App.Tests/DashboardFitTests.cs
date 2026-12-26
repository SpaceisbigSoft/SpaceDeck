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

/// <summary>A dashboard takes its window's whole width, and its Cooling group shows every fan.</summary>
public sealed class DashboardFitTests
{
    private const string Cooler = "lianli:/LianLi/0";
    private const string Board = "lhm:/lpc/nct6687d/0";

    /// <summary>The canvas keeps this free at the right of the tiles, for the scroll bar.</summary>
    private const double ScrollBarRoom = 16;

    private sealed class Pc : IDisposable
    {
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "SpaceDeck.App.Tests." + Guid.NewGuid().ToString("N"));
        private readonly string _previous = AppSettings.Directory;
        private readonly CollectorClient _client = new("SpaceDeck.App.Tests.None");
        private int _version;

        public Pc(int fans, params DashboardDocument[] dashboards)
        {
            AppSettings.UseDirectory(_folder);
            var settings = new AppSettings();
            var customizations = new SensorCustomizationService();
            Store = new SensorStore(_client, settings, customizations);
            HasFans(fans);
            Repository = new DashboardRepository(Path.Combine(_folder, "dashboards"));
            foreach (var dashboard in dashboards)
            {
                Repository.Save(dashboard);
            }

            var profiles = new FanProfileService(settings);
            Dashboards = new DashboardViewModel(Store, profiles, Repository, new DialogService(Store, settings, profiles), settings, new SensorLinker(customizations, settings));
        }

        public SensorStore Store { get; }

        public DashboardRepository Repository { get; }

        public DashboardViewModel Dashboards { get; }

        /// <summary>The service sends a list with the coolant, the cooler's pump and this many turning fans.</summary>
        public void HasFans(int count)
        {
            Store.ApplyCatalog(new SensorCatalog(++_version,
                [new HardwareInfo(Cooler, "Lian Li Liquid Cooler", HardwareKind.Cooler, null, "lianli"), new HardwareInfo(Board, "Nuvoton NCT6687D", HardwareKind.SuperIo, null, "lhm")],
                [
                    new SensorInfo(Cooler + "/coolant", Cooler, "Coolant", SensorKind.Temperature, "°C", "lianli", null),
                    new SensorInfo(Cooler + "/pump", Cooler, "Pump", SensorKind.Fan, "RPM", "lianli", null),
                    .. Enumerable.Range(1, count).Select(n => new SensorInfo($"{Board}/fan/{n}", Board, $"System Fan #{n}", SensorKind.Fan, "RPM", "lhm", null)),
                ]));
            Store.ShowSettling(false);
            foreach (var sensor in Store.Sensors)
            {
                sensor.Update(900, 800, 1000, DateTimeOffset.Now.ToUnixTimeMilliseconds());
            }
        }

        public void Dispose()
        {
            _client.Dispose();
            AppSettings.UseDirectory(_previous);
            if (Directory.Exists(_folder))
            {
                Directory.Delete(_folder, recursive: true);
            }
        }
    }

    private static TileSpec Tile(int col, int row, int columns, int rows) => new() { Type = WidgetType.Clock, Col = col, Row = row, ColSpan = columns, RowSpan = rows };

    private static DashboardDocument MainPage() =>
        new() { Name = "Main", Tiles = [Tile(0, 0, 3, 4), Tile(3, 0, 3, 4), Tile(6, 0, 3, 4), Tile(9, 0, 3, 4), Tile(0, 4, 12, 5)] };

    private static DashboardDocument Parts()
    {
        var cooling = Tile(0, 0, 4, 4);
        (cooling.Type, cooling.Section, cooling.Layout) = (WidgetType.Section, "cooling", SectionLayouts.Part);
        return new() { Name = "Parts", Tiles = [cooling, Tile(4, 0, 4, 4), Tile(8, 0, 4, 4), Tile(0, 4, 12, 4)] };
    }

    /// <summary>Main at 768 px, in a window of its own, and on a wide monitor: the last tile of each line ends where the page does.</summary>
    [Theory]
    [InlineData(630, 2)]
    [InlineData(630.4, 2)]
    [InlineData(1020, 4)]
    [InlineData(1216, 4)]
    [InlineData(1903, 4)]
    public void Columns_StretchToTheWidth_AndBothEdgesLineUp(double room, int perLine) => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(0, MainPage());
        var dashboard = pc.Dashboards.Dashboards[0];
        Show(dashboard, room, 700, (canvas, panel) =>
        {
            foreach (var isEditing in new[] { false, true, false })
            {
                dashboard.IsEditing = isEditing;
                Settle(canvas);
                var tiles = Bounds(panel);
                var lines = isEditing ? 4 : perLine;
                Assert.Equal(0, tiles[0].Left);
                Assert.Equal(Math.Floor(room), tiles[lines - 1].Right, 3);
                Assert.Equal((0, Math.Floor(room)), (tiles[4].Left, Math.Round(tiles[4].Right, 3)));
                Assert.All(Enumerable.Range(1, lines - 1), i => Assert.Equal(GridLayout.GapPx, tiles[i].Left - tiles[i - 1].Right, 3));
                Assert.All(tiles.Take(4), t => Assert.Equal((4 * 48) - 12, t.Height));

                // What a drag counts in, and where it shows the drop.
                Assert.Equal((Math.Floor(room) + 12) / (lines * 3), panel.ColumnPitch, 6);
                Assert.Equal(tiles[1].Left, panel.CellBounds(new CellRect(3, 0, 3, 4)).Left);
            }
        });
    });

    /// <summary>In a list the names may be longer where the columns are wider; the sidebar, which has no columns, stays as it was.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ANameInAList_GetsMoreRoom_WithItsColumn(bool isSidebar) => WpfApp.Run(true, () =>
    {
        var list = Tile(0, 0, 6, 5);
        (list.Type, list.Sensors) = (WidgetType.List, [Board + "/fan/1", Board + "/fan/2"]);
        using var pc = new Pc(2, new DashboardDocument { Name = "List", Tiles = [list] });
        BindingErrors.AssertNone(WpfApp.Show(() => new DashboardCanvas { DataContext = pc.Dashboards.Dashboards[0], Stacked = isSidebar }, 1216 + ScrollBarRoom, 700, shown =>
        {
            Settle(shown);
            var usual = pc.Dashboards.Dashboards[0].Tiles[0].RowLabelWidth;
            var name = Descendants<TextBlock>(shown).First(t => t.Text == "System Fan #1");
            Assert.Equal(isSidebar ? usual : Math.Round(usual * 602 / 504), name.MaxWidth);
        }));
    });

    /// <summary>A list saved twelve columns wide, in windows of four to seven: its names take their share of the tile as it is drawn.</summary>
    [Theory]
    [InlineData(400)]
    [InlineData(630)]
    public void ANameInAWideList_LeavesRoomForItsBar_InANarrowWindow(double room) => WpfApp.Run(true, () =>
    {
        var list = Tile(0, 0, 12, 5);
        (list.Type, list.Sensors) = (WidgetType.List, [Board + "/fan/1", Board + "/fan/2"]);
        using var pc = new Pc(2, new DashboardDocument { Name = "List", Tiles = [list] });
        Show(pc.Dashboards.Dashboards[0], room, 700, (_, panel) =>
        {
            Assert.Equal(room, Bounds(panel)[0].Width);
            Assert.InRange(Descendants<TextBlock>(panel).First(t => t.Text == "System Fan #1").MaxWidth, room * 0.35, room * 0.37);
        });
    });

    /// <summary>In a window of its own an ordinary dashboard has 32 px on both sides; a layout made for a screen is where it always was.</summary>
    [Theory]
    [InlineData(false, 16)]
    [InlineData(true, 32)]
    public void AWindowOfItsOwn_HasItsMargins(bool isScreenLayout, double right) => WpfApp.Run(true, () =>
    {
        var document = MainPage();
        document.Screen = isScreenLayout ? new DashboardScreen() : null;
        using var pc = new Pc(0, document);
        var window = new DashboardWindow(new DashboardWindowState(), () => { }, pc.Dashboards.Dashboards[0], () => pc.Dashboards.Dashboards, pc.Store) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000, ShowActivated = false };
        try
        {
            window.Show();
            WpfApp.Settle();
            var canvas = (FrameworkElement)window.FindName("DashCanvas");
            Assert.Equal(new Thickness(32, 26, right, 20), canvas.Margin);
            if (!isScreenLayout)
            {
                Assert.Equal(new Thickness(0, 0, 32 - right, 0), ((FrameworkElement)canvas.FindName("PageBackground")).Margin); // a picture has the tiles' margins
            }
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public void AGroupThatIsRemoved_OrOutOfSight_IsNotWatched() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(8, Parts());
        var dashboard = pc.Dashboards.Dashboards[0];
        DashboardGridPanel? unloaded = null;
        var looks = 0;
        Show(dashboard, 1216, 900, (canvas, panel) =>
        {
            Drop();
            dashboard.DeleteTileCommand.Execute(dashboard.Tiles[0]);
            Settle(canvas);
            Assert.Equal((0, false), panel.Watched);

            pc.Dashboards.UndoCommand.Execute(null);
            pc.HasFans(8);
            Settle(canvas);
            Drop();
            foreach (var tile in dashboard.Tiles.ToList())
            {
                dashboard.DeleteTileCommand.Execute(tile);
            }

            Settle(canvas);
            Assert.Equal((0, false), panel.Watched);

            pc.Dashboards.UndoCommand.Execute(null);
            pc.Dashboards.UndoCommand.Execute(null);
            pc.Dashboards.UndoCommand.Execute(null);
            pc.Dashboards.UndoCommand.Execute(null);
            pc.HasFans(8);
            Settle(canvas);
            Drop();
            unloaded = panel;
            panel.Now = () =>
            {
                looks++;
                return DateTime.UtcNow;
            };

            void Drop()
            {
                pc.HasFans(5);
                Settle(canvas);
                Assert.Equal((1, true), panel.Watched); // it keeps the room of the fans that went
            }
        });
        WpfApp.Settle();
        looks = 0;
        WpfApp.Show(() => new Button(), 100, 100, other => other.InvalidateArrange()); // a layout elsewhere
        Assert.Equal((0, (0, false)), (looks, unloaded!.Watched));
    });

    [Fact]
    public void TheClassicLook_KeepsItsColumns() => WpfApp.Run(false, () =>
    {
        using var pc = new Pc(0, MainPage());
        Show(pc.Dashboards.Dashboards[0], 1216, 700, (_, panel) =>
        {
            Assert.Equal((246, 1020), (Bounds(panel)[0].Width, Bounds(panel)[3].Right));
            Assert.Equal(1, DashboardGridPanel.GetStretch(panel));
        });
    });

    /// <summary>A cooler's square layout is drawn as it is sent, also when the setting is turned on while it shows.</summary>
    [Fact]
    public void AScreenLayout_KeepsItsColumns() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(0, MainPage());
        var dashboard = pc.Dashboards.Dashboards[0];
        Show(dashboard, 1216, 700, (canvas, panel) =>
        {
            Assert.True(Bounds(panel)[0].Width > 246);
            dashboard.IsEditing = true;
            dashboard.IsMarkedScreenLayout = true;
            Settle(canvas);
            Assert.Equal((246, 1020), (Bounds(panel)[0].Width, Bounds(panel)[3].Right));
            Assert.Equal(dashboard.ScreenGrid!.Value.WidthPx + 6, ((FrameworkElement)canvas.FindName("ScreenFrame")).Width);
            dashboard.IsMarkedScreenLayout = false;
            Settle(canvas);
            Assert.True(Bounds(panel)[0].Width > 246);
        });
    });

    [Theory]
    [InlineData(5)]
    [InlineData(8)]
    [InlineData(40)]
    public void Cooling_IsAsHighAsItsRows_AndTheRestMovesDown(int fans) => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(fans, Parts());
        var dashboard = pc.Dashboards.Dashboards[0];
        var saved = DashboardRepository.Serialize(dashboard.Document);
        Show(dashboard, 1216, 900, (canvas, panel) =>
        {
            var tiles = Bounds(panel);
            Assert.True(tiles[0].Height > (4 * 48) - 12);
            Assert.Equal(0, (tiles[0].Height + 12) % 48);
            Assert.Equal(tiles[0].Bottom + 12, tiles[3].Top); // as much as it grew, and no more
            Assert.Equal((4 * 48) - 12, tiles[1].Height); // the ones beside it stay
            AssertNoScrollBars(panel);
            Assert.Equal(fans + 2, dashboard.Tiles[0].Section!.Part.Big.Count + dashboard.Tiles[0].Section!.Part.Rows.Count);
            Assert.True((tiles[0].Height - 48) / 26 < fans + 6); // no empty room either

            // Its picture for editing is the saved one, and saving saves that.
            dashboard.IsEditing = true;
            Settle(canvas);
            Assert.Equal((4 * 48) - 12, Bounds(panel)[0].Height);
            Assert.Equal(4 * 48, Bounds(panel)[3].Top);
            dashboard.IsEditing = false;
            Settle(canvas);
            Assert.Equal(tiles, Bounds(panel));
            dashboard.Save();
            Assert.Equal(saved, DashboardRepository.Serialize(dashboard.Document));
        });
    });

    /// <summary>The columns are chosen with the height Cooling is shown with, and stay so while a fan drops out.</summary>
    [Fact]
    public void AGrownGroup_CountsWhenTheColumnsAreChosen() => WpfApp.Run(true, () =>
    {
        var cooling = Tile(6, 0, 4, 5);
        (cooling.Type, cooling.Section, cooling.Layout) = (WidgetType.Section, "cooling", SectionLayouts.Part);
        using var pc = new Pc(8, new DashboardDocument { Name = "Test", Tiles = [Tile(0, 0, 6, 4), cooling, Tile(0, 4, 3, 6)] });
        Show(pc.Dashboards.Dashboards[0], (10 * 86) - 12, 900, (canvas, panel) =>
        {
            foreach (var fans in new[] { 8, 3, 8 })
            {
                pc.HasFans(fans);
                Settle(canvas);
                Assert.Equal(((7 * 48) - 12, 86.0), (Bounds(panel)[1].Height, panel.ColumnPitch));
                Assert.Equal((10 * 48) - 12, Bounds(panel).Max(t => t.Bottom)); // seven columns would make it eleven rows
            }
        });
    });

    private const double TenColumns = (10 * 86) - 12;

    /// <summary>Best in seven columns, but in ten once its second tile is seven rows high.</summary>
    private static DashboardDocument SevenOrTen(bool hasCooling)
    {
        var second = Tile(6, 0, 4, 5);
        if (hasCooling)
        {
            (second.Type, second.Section, second.Layout) = (WidgetType.Section, "cooling", SectionLayouts.Part);
        }

        return new() { Name = hasCooling ? "Cooling" : "Plain", Tiles = [Tile(0, 0, 6, 4), second, Tile(0, 4, 3, 6)] };
    }

    private static int Columns(DashboardGridPanel panel) => (int)Math.Round((TenColumns + 12) / panel.ColumnPitch);

    [Fact]
    public void AnotherDashboard_WithTheSameCells_ChoosesItsOwnColumns() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(8, SevenOrTen(true), SevenOrTen(false));
        var (cooling, plain) = (pc.Dashboards.Dashboards.Single(d => d.Name == "Cooling"), pc.Dashboards.Dashboards.Single(d => d.Name == "Plain"));
        Show(cooling, TenColumns, 900, (canvas, panel) =>
        {
            foreach (var (dashboard, columns) in new[] { (cooling, 10), (plain, 7), (cooling, 10) })
            {
                canvas.DataContext = dashboard;
                Settle(canvas);
                Assert.Equal(columns, Columns(panel));
            }
        });
    });

    [Fact]
    public void FansHiddenOnPurpose_ChooseTheColumnsAgain_AFanThatDropsOutDoesNot() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(8, SevenOrTen(true));
        var dashboard = pc.Dashboards.Dashboards[0];
        Show(dashboard, TenColumns, 900, (canvas, panel) =>
        {
            pc.HasFans(3);
            Settle(canvas);
            Assert.Equal(10, Columns(panel));

            pc.HasFans(8);
            foreach (var (hidden, columns) in new (List<string>?, int)[] { ([.. Enumerable.Range(4, 5).Select(n => $"System Fan #{n}")], 7), (null, 10) })
            {
                dashboard.Document.Tiles[1].HiddenRows = hidden; // the tile's saved height stays
                dashboard.Rebuild();
                Settle(canvas);
                Assert.Equal(columns, Columns(panel));
            }
        });
    });

    [Fact]
    public void RowsThatCameInAWideWindow_CountInTheNarrowOne() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(3, SevenOrTen(true));
        Show(pc.Dashboards.Dashboards[0], 1216, 900, (canvas, panel) =>
        {
            canvas.Width = TenColumns + ScrollBarRoom;
            Settle(canvas);
            Assert.Equal(7, Columns(panel));

            canvas.Width = 1216 + ScrollBarRoom;
            pc.HasFans(8);
            pc.Dashboards.Dashboards[0].Rebuild(); // now that they turn
            Settle(canvas);
            Assert.Equal((Math.Round(1228 / 12.0, 6), (7 * 48) - 12.0), (Math.Round(panel.ColumnPitch, 6), Bounds(panel)[1].Height));

            canvas.Width = TenColumns + ScrollBarRoom;
            Settle(canvas);
            Assert.Equal(10, Columns(panel));
        });
    });

    /// <summary>WPF tells every panel of every layout in the app; only its own counts.</summary>
    [Fact]
    public void ALayoutElsewhere_IsNoWork() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(8, Parts());
        Show(pc.Dashboards.Dashboards[0], 1216, 900, (_, panel) =>
        {
            var looks = 0;
            panel.Now = () =>
            {
                looks++;
                return DateTime.UtcNow;
            };
            WpfApp.Show(() => new Button(), 100, 100);
            Assert.Equal(0, looks);
        });
    });

    /// <summary>A page shown again (another page was open): a fan that drops out then moves nothing either.</summary>
    [Fact]
    public void ShownAgain_ItKeepsItsHeightToo() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(8, Parts());
        var canvas = new DashboardCanvas { DataContext = pc.Dashboards.Dashboards[0] };
        for (var i = 0; i < 2; i++)
        {
            WpfApp.Show(() => canvas, 1232, 900, shown =>
            {
                Settle(shown);
                var panel = Descendants<DashboardGridPanel>(shown).Single();
                pc.HasFans(8);
                Settle(shown);
                var before = Bounds(panel);
                pc.HasFans(3);
                Settle(shown);
                Assert.Equal(before, Bounds(panel));
                pc.HasFans(8);
                Settle(shown);
            });
            WpfApp.Settle();
        }
    });

    [Fact]
    public void TheWidthOfAName_IsNeverNotANumber()
    {
        object Of(double width, double stretch) => new StretchedConverter().Convert([width, stretch], typeof(double), null, System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal((double.PositiveInfinity, 50.0), (Of(double.PositiveInfinity, 0), Of(100, 0.5)));
    }

    [Fact]
    public void AFanThatDropsOut_MovesNothing_ForAMinute() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(8, Parts());
        Show(pc.Dashboards.Dashboards[0], 1216, 900, (canvas, panel) =>
        {
            var now = new DateTime(2026, 1, 1);
            panel.Now = () => now;
            var before = Bounds(panel);
            foreach (var count in new[] { 6, 8, 5 })
            {
                pc.HasFans(count);
                pc.Dashboards.Dashboards[0].Rebuild();
                Settle(canvas);
                Assert.Equal(before, Bounds(panel));
                now += TimeSpan.FromSeconds(20);
            }

            // It stays away. The half minute the sensors may take after a change doesn't count.
            now += TimeSpan.FromMinutes(5);
            pc.Store.ShowSettling(true);
            panel.HoldRows();
            Settle(canvas);
            Assert.Equal(before, Bounds(panel));
            now += TimeSpan.FromSeconds(61);
            pc.Store.ShowSettling(false); // the store's own timer sets it too: right before it counts
            panel.HoldRows();
            Settle(canvas);
            var after = Bounds(panel);
            Assert.True(after[0].Height < before[0].Height);
            Assert.Equal(after[0].Bottom + 12, after[3].Top);

            pc.HasFans(9); // a new one shows at once
            pc.Dashboards.Dashboards[0].Rebuild();
            Settle(canvas);
            Assert.True(Bounds(panel)[0].Height > after[0].Height);
            AssertNoScrollBars(panel);
        });
    });

    /// <summary>The page's scroll bar lies over the content: it comes and goes without a change of the columns, so nothing can flicker.</summary>
    [Fact]
    public void ThePagesScrollBar_ChangesNoWidth() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(8, Parts());
        Rect[]? low = null;
        foreach (var height in new[] { 300, 1200 })
        {
            Show(pc.Dashboards.Dashboards[0], 630, height, (canvas, panel) =>
            {
                Assert.Equal(height == 300, ((ScrollViewer)canvas.FindName("Scroller")).ScrollableHeight > 0);
                Assert.Equal(low ??= Bounds(panel), Bounds(panel));
                var layouts = 0;
                panel.LayoutUpdated += (_, _) => layouts++;
                WpfApp.Settle();
                Assert.InRange(layouts, 0, 2); // it has settled
            });
        }
    });

    private static void Show(DashboardDocumentViewModel dashboard, double room, double height, Action<DashboardCanvas, DashboardGridPanel> look) =>
        BindingErrors.AssertNone(WpfApp.Show(() => new DashboardCanvas { DataContext = dashboard }, room + ScrollBarRoom, height, shown =>
        {
            Settle(shown);
            look((DashboardCanvas)shown, Descendants<DashboardGridPanel>(shown).Single());
        }));


    private static void AssertNoScrollBars(DashboardGridPanel panel) =>
        Assert.DoesNotContain(Descendants<ScrollViewer>(panel), s => s.ScrollableHeight > 0 || s.ComputedVerticalScrollBarVisibility == Visibility.Visible);

    private static void Settle(FrameworkElement canvas)
    {
        canvas.UpdateLayout();
        WpfApp.Settle();
        canvas.UpdateLayout();
    }

    private static Rect[] Bounds(DashboardGridPanel panel) =>
        [.. panel.Children.Cast<FrameworkElement>().Select(c => new Rect(c.TranslatePoint(default, panel), c.RenderSize))];

    private static IEnumerable<T> Descendants<T>(DependencyObject root)
        where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match)
            {
                yield return match;
            }

            foreach (var inner in Descendants<T>(child))
            {
                yield return inner;
            }
        }
    }
}
