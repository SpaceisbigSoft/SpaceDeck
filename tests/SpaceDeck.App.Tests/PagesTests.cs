using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using SpaceDeck.App.Controls;
using SpaceDeck.App.Services;
using SpaceDeck.App.Themes;
using SpaceDeck.App.ViewModels;
using SpaceDeck.App.Views.Pages;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Automation;
using SpaceDeck.Core.Calculated;
using SpaceDeck.Core.Customization;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.History;
using SpaceDeck.Core.Layout;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Navigation;
using SpaceDeck.Core.Protocol;
using SpaceDeck.Core.Status;

namespace SpaceDeck.App.Tests;

/// <summary>The pages of the new look beside the classic ones: loaded for real, in both looks and two widths.</summary>
public class PagesTests
{
    public static TheoryData<string> Pages() => new("sensors", "fans", "voltages", "history", "recordings", "alerts", "automation", "stability");

    [Theory]
    [MemberData(nameof(Pages))]
    public void APage_LoadsInBothLooks_WithoutBindingErrors(string page) => WpfApp.Run(() =>
    {
        using var app = new TestApp();
        app.Fill();
        foreach (var newLook in new[] { false, true })
        {
            SkinManager.Apply("MonochromeDark", newLook);
            app.FillStability();
            app.ShowEveryAlert();
            foreach (var width in new[] { 632, 1040 })
            {
                var errors = app.Show(page, width, content =>
                {
                    var isNew = Descendants(content).OfType<UserControl>().Any(c => c.GetType().Namespace == typeof(SensorsPage).Namespace);
                    Assert.Equal(newLook, isNew);
                });
                BindingErrors.AssertNone(newLook ? errors : errors.Where(e => !BindingErrors.IsWpfsOwn(e)));
            }
        }
    });

    [Fact]
    public void ASegment_IsCheckedForItsValue_AndSetsIt()
    {
        var converter = new IsConverter();
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        Assert.Equal(true, converter.Convert(300, typeof(bool?), "300", culture));
        Assert.Equal(false, converter.Convert("Fans", typeof(bool?), "All", culture));
        Assert.Equal(300, converter.ConvertBack(true, typeof(int), "300", culture));
        Assert.Same(System.Windows.Data.Binding.DoNothing, converter.ConvertBack(false, typeof(int), "300", culture));
    }

    [Fact]
    public void TheStatusLine_RestsInTheClassicLook_AndCatchesUp() => WpfApp.Run(() =>
    {
        using var app = new TestApp();
        app.Store.ConnectionState = ConnectionState.Connected; // or a PC without the service, like the build's, has a row for that
        app.Fill();
        WpfApp.Settle();
        Assert.Empty(app.Status.Alerts);
        SkinManager.Apply("MonochromeDark", newLook: true);
        // The rail has a mark but no alert yet; the processor's alert is still on, but its 70 °C has no mark.
        Assert.Equal(["lhm:/lpc/voltage/0", "lhm:/cpu/0"], app.Status.Alerts.Select(a => a.SensorId));
        Assert.Equal(new StatusBadge(AlertLevel.Critical, "1 critical"), app.Status.Badge);
    });

    /// <summary>Whatever has a mark in a list or on a tile is counted at the top, and nothing of it reaches the alerts.</summary>
    [Fact]
    public void AHotCoreAndFullMemory_AreCountedWithoutAnAlert() => WpfApp.Run(true, () =>
    {
        using var app = new TestApp();
        app.Store.ConnectionState = ConnectionState.Connected; // no row about the service
        ReadingStates.Attach(app.Store); // the cores' limits and the memory's total
        app.Store.ApplyCatalog(new SensorCatalog(1,
            [
                new HardwareInfo("lhm:/cpu", "Intel Core i9-14900K", HardwareKind.Cpu, null, "lhm"),
                new HardwareInfo("lhm:/gpu-nvidia/0", "NVIDIA GeForce RTX 3060 Ti", HardwareKind.Gpu, null, "lhm"),
            ],
            [
                new SensorInfo("t0", "lhm:/cpu", "CPU Package", SensorKind.Temperature, "°C", "lhm", null),
                new SensorInfo("t5", "lhm:/cpu", "P-Core #5", SensorKind.Temperature, "°C", "lhm", null),
                new SensorInfo("used", "lhm:/gpu-nvidia/0", "GPU Memory Used", SensorKind.SmallData, "MB", "lhm", null),
                new SensorInfo("total", "lhm:/gpu-nvidia/0", "GPU Memory Total", SensorKind.SmallData, "MB", "lhm", null),
            ]));
        foreach (var (id, value) in new[] { ("t0", 80f), ("t5", 97f), ("used", 6963f), ("total", 8192f) })
        {
            app.Store.SensorsById[id].Update(value, value, value, 1000);
        }

        SkinManager.Apply("MonochromeDark", newLook: false);
        SkinManager.Apply("MonochromeDark", newLook: true); // asks again
        Assert.Equal(["P-Core 5 is 97 °C, critical from 95 °C.", "VRAM used is 85 % (6.8 of 8 GB), warns at 80 %."], app.Status.Alerts.Select(a => a.Row.Text));
        Assert.All(app.Status.Alerts, a => Assert.EndsWith("Sends no notifications.", a.Row.Detail, StringComparison.Ordinal));
        Assert.Equal(["t5", "used"], app.Store.Sensors.Where(s => SensorCell.Describe(s, SensorPart.Name, MissingColumns.None).Level != AlertLevel.Normal).Select(s => s.Id));
        Assert.Empty(app.Alerts.Alerts.Active);
        Assert.Empty(app.Alerts.Alerts.Log);
    });

    /// <summary>A driver that starts again takes the card out of the list for seconds: the warning waits as long as after a start.</summary>
    [Fact]
    public void AGoneGraphicsCard_BecomesAWarningOnlyAfterTheWait_AndRaisesNoAlert() => WpfApp.Run(true, () =>
    {
        using var app = new TestApp();
        app.Store.ConnectionState = ConnectionState.Connected;
        var now = 1_000_000L;
        app.Status.ClockMs = () => now;
        GoneCardTests.ForgetNotices();
        const string card = "lhm:/gpu-nvidia/0", board = "lhm:/lpc";
        HardwareInfo[] hardware = [new(board, "Board", HardwareKind.SuperIo, null, "lhm"), new(card, "NVIDIA GeForce RTX 3060 Ti", HardwareKind.Gpu, null, "lhm")];
        SensorInfo[] sensors = [new("fan", board, "Fan #1", SensorKind.Fan, "RPM", "lhm", null), new(card + "/temperature/0", card, "GPU Core", SensorKind.Temperature, "°C", "lhm", null)];
        void Catalog(int version, int devices) => app.Store.ApplyCatalog(new SensorCatalog(version, hardware[..devices], sensors[..devices]));
        StatusLine Look()
        {
            app.Status.OpenDashboardId = Guid.NewGuid().ToString(); // looks again
            WpfApp.Settle();
            return app.Status.Line;
        }

        Catalog(1, 2);
        app.Dashboards.AddDashboard(new DashboardDocument { Name = "Cards", Tiles = [new TileSpec { Type = WidgetType.BigNumber, Sensors = [card + "/temperature/0"] }] });
        app.Store.ShowSettling(false);
        app.Store.LastUpdate = DateTime.Now;
        Look();
        Catalog(2, 1);
        Assert.NotEqual(StatusSeverity.Warning, Look().Severity);
        now += DeviceWait.DurationMs - 1;
        Assert.NotEqual(StatusSeverity.Warning, Look().Severity);
        now += 1;
        Assert.Equal(StatusSeverity.Warning, Look().Severity);
        Assert.StartsWith("Graphics card not found: RTX 3060 Ti. ", app.Status.Line.Text, StringComparison.Ordinal);
        Assert.Empty(app.Alerts.Alerts.Active);
        Assert.Null(app.Status.Badge);

        app.Store.CollectorStatus = new CollectorStatusMessage(1000, true, true, true, 3600, true, true, "x", null, GpuEnabled: false);
        Assert.NotEqual(StatusSeverity.Warning, Look().Severity);
        app.Store.CollectorStatus = null;
        Catalog(3, 2);
        Assert.NotEqual(StatusSeverity.Warning, Look().Severity);
    });

    [Fact]
    public void ASortOfTheNewTables_EndsWithTheNewLook() => WpfApp.Run(true, () =>
    {
        using var app = new TestApp();
        app.Fill();
        var views = new[] { app.Sensors.View, app.Voltages.View };
        Assert.All(views, v => v.SortDescriptions.Add(new System.ComponentModel.SortDescription("Name", System.ComponentModel.ListSortDirection.Descending)));
        SkinManager.Apply("MonochromeDark", newLook: false);
        Assert.All(views, v => Assert.Empty(v.SortDescriptions));
    });

    /// <summary>"Sensor / Type" over the one column that holds both; only "Sensor" where every row has the same type.</summary>
    [Fact]
    public void TheHeadingOfTheNames_SortsByEitherWord_AndHasNoTypeWhereAllAreAlike() => WpfApp.Run(true, () =>
    {
        using var app = new TestApp();
        app.Fill();
        app.Show("sensors", 1040, content =>
        {
            Assert.Equal(["Sensor", "/", "Type"], NameHeading(content));
            var type = Head(content, "Kind");
            var stroke = Descendants(content).OfType<TextBlock>().Single(t => t.IsVisible && t.Text == "/");
            Assert.False(System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(stroke).IsControlElement()); // not read out
            Assert.Equal("Sort by type", AutomationProperties.GetName(type));
            Assert.True(type.Focusable && type.IsTabStop);

            Click(type);
            Assert.Equal(["Sensor", "/", "Type ↑"], NameHeading(content));
            Assert.Equal("Type, sorted upwards", AutomationProperties.GetName(type));
            Assert.Equal("Kind", Assert.Single(app.Sensors.View.SortDescriptions).PropertyName);

            Click(Head(content, "Name"));
            Assert.Equal(["Sensor ↑", "/", "Type"], NameHeading(content));
            Assert.Equal("Sort by type", AutomationProperties.GetName(type));
            Assert.Equal("Name", Assert.Single(app.Sensors.View.SortDescriptions).PropertyName);
            Click(type);
        });
        foreach (var page in new[] { "fans", "voltages" })
        {
            app.Show(page, 1040, content =>
            {
                Assert.Equal(["Sensor"], NameHeading(content)); // and no sort by type comes along from All sensors
                Click(Head(content, "Name"));
                Assert.Equal(["Sensor ↑"], NameHeading(content));
            });
        }

        app.Show("sensors", 1040, content => Assert.Equal(["Sensor", "/", "Type ↑"], NameHeading(content))); // kept

        static Button Head(FrameworkElement content, string sortsBy) =>
            Descendants(content).OfType<Button>().Single(b => b.IsVisible && b.Tag is string tag && tag == sortsBy);

        static void Click(Button button)
        {
            button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, button));
            WpfApp.Settle();
        }

        static List<string> NameHeading(FrameworkElement content) =>
            [.. Descendants((Panel)VisualTreeHelper.GetParent(Head(content, "Name"))).OfType<TextBlock>().Where(t => t.IsVisible).Select(t => t.Text)];
    });

    [Fact]
    public void AHeldArrowKey_SavesOnce_AndNothingIsLost() => WpfApp.Run(true, () =>
    {
        using var app = new TestApp();
        app.Fill();
        var tile = new TileSpec { Type = WidgetType.BigNumber, ColSpan = 3, RowSpan = 4, Sensors = ["lhm:/cpu/0"] };
        var dashboard = app.Dashboards.AddDashboard(new DashboardDocument { Name = "Keys", Tiles = [tile] });
        var saves = new List<string?>();
        dashboard.Saved += (step, _) => saves.Add(step);
        app.Dashboards.Selected = dashboard;
        app.Dashboards.IsEditing = true;
        void Press(int times)
        {
            for (var i = 0; i < times; i++)
            {
                dashboard.Nudge(dashboard.Tiles[0], dashboard.Tiles[0].Cells with { Row = dashboard.Tiles[0].Row + 1 });
            }
        }

        Press(20);
        Assert.Equal(20, dashboard.Tiles[0].Row);
        Assert.Empty(saves);
        app.Dashboards.IsEditing = false; // Done
        Assert.Single(saves);
        Assert.True(app.Dashboards.ShowLayoutSaved);

        app.Dashboards.IsEditing = true;
        Press(3);
        app.Dashboards.UndoCommand.Execute(null);
        Assert.Equal(20, dashboard.Tiles[0].Row);

        saves.Clear();
        Press(2);
        app.Dashboards.SaveNudges(); // as the app does when it closes
        Assert.Single(saves);
        Assert.Contains(app.Repository.LoadAll(), d => d.Tiles.Any(t => t.Row == 22));
    });

    [Fact]
    public void SwitchingTheLook_SwitchesAnOpenPage() => WpfApp.Run(() =>
    {
        using var app = new TestApp();
        app.Fill();
        SkinManager.Apply("Nord", newLook: false);
        app.Show("sensors", 1040, content =>
        {
            Assert.Empty(Descendants(content).OfType<SensorTable>());
            SkinManager.Apply("Nord", newLook: true);
            WpfApp.Settle();
            Assert.Single(Descendants(content).OfType<SensorTable>());
        });
    });

    /// <summary>270 sensors every second: only the rows near the screen exist, and a reading only repaints.</summary>
    [Fact]
    public void TheTable_IsVirtual_AndAReadingLaysNothingOut() => WpfApp.Run(() =>
    {
        using var app = new TestApp();
        app.Fill();
        SkinManager.Apply("MonochromeDark", newLook: true);
        app.Show("sensors", 1040, content =>
        {
            var cells = Descendants(content).OfType<SensorCell>().ToList();
            Assert.InRange(cells.Count, 7, 70 * 7);

            app.Read(2000, 71);
            Assert.All(cells, c => Assert.True(c.IsMeasureValid));
            Assert.Contains(cells, c => c is { Part: SensorPart.Now, Text: "71.0 °C" });
        });
    });

    [Fact]
    public void ANarrowTable_SaysInWordsWhatHasNoColumn() => WpfApp.Run(() =>
    {
        using var app = new TestApp();
        app.Fill();
        SkinManager.Apply("MonochromeDark", newLook: true);
        app.Show("fans", 632, content =>
            Assert.Contains(Descendants(content).OfType<SensorCell>(), c => c.Part == SensorPart.Detail && c.Text == "Fan · warns if it stops · duty 45.0 %"));
        app.Show("fans", 1040, content =>
            Assert.Contains(Descendants(content).OfType<SensorCell>(), c => c.Part == SensorPart.Detail && c.Text == "Fan"));
    });

    /// <summary>The tables of windows 768, 960 and 1320 px wide, with the skins' own fonts (bold readings in High contrast and Amber CRT).</summary>
    [Theory]
    [InlineData("MonochromeDark")]
    [InlineData("HighContrast")]
    [InlineData("AmberCrt")]
    public void AtEveryWidth_NamesReadingsAndLimitsCanBeRead(string skin) => WpfApp.Run(() =>
    {
        using var app = new TestApp();
        app.Fill();

        // A fan counts as stopped on purpose only when its duty says so.
        var fan = app.Store.SensorsById["lhm:/lpc/fan/1"];
        var duty = new SensorItem(new SensorInfo("lhm:/lpc/control/1", "lhm:/lpc", "System Fan #1", SensorKind.Control, "%", "lhm", null), "Nuvoton NCT6687D", HardwareKind.SuperIo, app.Store.Display);
        duty.Update(0, 0, 0, 1000);
        fan.Duty = duty;
        fan.RefreshState();
        app.Store.SensorsById["lhm:/lpc/voltage/0"].Update(12.1f, 12.1f, 12.1f, 2000); // within its limits, as usual
        SkinManager.Apply(skin, newLook: true);
        foreach (var width in new[] { 648, 840, 1039 })
        {
            app.Show("fans", width, content =>
            {
                var cells = Descendants(content).OfType<SensorCell>().Where(c => c.IsVisible).ToList();
                Assert.Contains(cells, c => c is { Part: SensorPart.Now, Text: "0 RPM, stopped" });
                Assert.All(cells.Where(c => c.Part == SensorPart.Now), c => Assert.False(c.IsCut, $"{width}: {c.Text}"));
                Assert.All(cells.Where(c => c.Part == SensorPart.Name), c => Assert.True(c.ActualWidth >= SensorColumns.LeastName - 1, $"{width}: {c.ActualWidth}"));
                CheckExtra(content, cells, SensorPart.Duty, "Fan · warns if it stops · duty 45.0 %");
            });
            app.Show("sensors", width, content => CheckExtra(content, [], SensorPart.Now, null));
            app.Show("voltages", width, content =>
            {
                var table = Assert.Single(Descendants(content).OfType<SensorTable>());
                CheckExtra(content, [.. Descendants(content).OfType<SensorCell>().Where(c => c.IsVisible)], SensorPart.Deviation, "% off");
                if (width != 840) // there it depends on the font
                {
                    Assert.Equal(width == 648, table.ButtonsInMenu);
                }

                Assert.Equal(!table.ButtonsInMenu, Descendants(table).OfType<Button>().Any(b => b.IsVisible && b.Content is "Rename…"));
                Assert.Equal(table.ShowsExtra, Descendants(content).OfType<TextBlock>().Any(t => t.IsVisible && t.Text.StartsWith("The scale", StringComparison.Ordinal)));
            });

            // The graph or bar is there in the window as it opens, if narrower; without it the line under the name has its number.
            void CheckExtra(FrameworkElement content, List<SensorCell> cells, SensorPart part, string? words)
            {
                var table = Assert.Single(Descendants(content).OfType<SensorTable>());
                Assert.Equal(width == 1039, table.ShowsExtra);
                if (table.ShowsExtra)
                {
                    Assert.InRange(Controls.TableRow.GetWidths(table)[1], SensorColumns.LeastExtra, 120);
                    Assert.All(cells.Where(c => c.Part == part), c => Assert.False(c.IsCut, $"{width}: {c.Text}"));
                }
                else if (words is not null)
                {
                    var line = Assert.Single(cells, c => c.Part == SensorPart.Detail && c.Text.EndsWith(words, StringComparison.Ordinal));
                    Assert.True(skin == "AmberCrt" || !line.IsCut, $"{width}: {line.Text}"); // its letters are wider: the last word may go
                }
            }
        }
    });

    /// <summary>The Limit column and the line that stands in for it say both limits, whatever the state.</summary>
    [Fact]
    public void TheLimitsWords_DontChangeWithTheState() => WpfApp.Run(() =>
    {
        using var app = new TestApp();
        app.Fill();
        var sensor = app.Store.SensorsById["lhm:/cpu/0"];
        sensor.Rule = new AlertRule { SensorId = sensor.Id, WarningAbove = 85, CriticalAbove = 95 };
        foreach (var value in new[] { 69f, 90f, 97f })
        {
            sensor.Update(value, 40, 97, 9000);
            Assert.Equal("warns at 85, critical from 95 °C", SensorCell.Describe(sensor, SensorPart.Limit, MissingColumns.None).Text);
            Assert.StartsWith("Temperature · warns 85, critical 95", SensorCell.Describe(sensor, SensorPart.Detail, MissingColumns.Limit).Text, StringComparison.Ordinal);
        }

        // Four numbers have no room there: the tooltip has the critical ones.
        sensor.Rule = new AlertRule { SensorId = sensor.Id, WarningAbove = 85, CriticalAbove = 95, WarningBelow = 10, CriticalBelow = 5 };
        Assert.Equal("warns below 10 or above 85 °C", SensorCell.Describe(sensor, SensorPart.Limit, MissingColumns.None).Text);
        Assert.Equal("warns below 10 or above 85, critical below 5 or above 95 °C", SensorCell.FullLimit(sensor));
    });

    [Fact]
    public void ACell_SaysWhatThereIsInsteadOfAReading() => WpfApp.Run(() =>
    {
        using var app = new TestApp();
        app.Fill();
        var sensor = app.Store.SensorsById["lhm:/cpu/0"];
        string Say(SensorPart part) => SensorCell.Describe(sensor, part, MissingColumns.None).Text;

        Assert.Equal("no limit set", SensorCell.Describe(app.Store.SensorsById["lhm:/cpu/1"], SensorPart.Limit, MissingColumns.None).Text);
        ReadingStates.Attach(app.Store);
        app.Store.ShowSettling(false);
        for (var i = 0; i < 3; i++)
        {
            sensor.Update(null, 40, 90, 5000 + (i * 1000));
        }

        Assert.Equal("No reading", Say(SensorPart.Now));
        Assert.Equal(AlertLevel.Warning, SensorCell.Describe(sensor, SensorPart.Name, MissingColumns.None).Level); // a processor is always there
        Assert.StartsWith("Temperature · since ", Say(SensorPart.Detail), StringComparison.Ordinal);
        Assert.StartsWith("No reading since ", SensorCell.FullDetail(sensor, MissingColumns.None), StringComparison.Ordinal); // the tooltip
        Assert.Equal("90.0 °C", Say(SensorPart.Highest));
        Assert.EndsWith(" °C", Say(SensorPart.Limit), StringComparison.Ordinal);

        // The duty beside a fan stays empty: "Now" says it.
        var fan = app.Store.SensorsById["lhm:/lpc/fan/0"];
        Assert.Equal("45.0 %", SensorCell.Describe(fan, SensorPart.Duty, MissingColumns.None).Text);
        for (var i = 0; i < 3; i++)
        {
            fan.Duty!.Update(null, 45, 45, 5000 + (i * 1000));
        }

        Assert.Equal("", SensorCell.Describe(fan, SensorPart.Duty, MissingColumns.None).Text);
        Assert.Equal("warns if it stops", SensorCell.Describe(fan, SensorPart.Limit, MissingColumns.None).Text);
        Assert.Equal("Fan · warns if it stops", SensorCell.Describe(fan, SensorPart.Detail, MissingColumns.Limit | MissingColumns.Duty).Text);

        sensor.Update(97, 40, 97, 9000);
        Assert.Equal(AlertLevel.Critical, SensorCell.Describe(sensor, SensorPart.Name, MissingColumns.None).Level);
        Assert.Equal(("97.0 °C", false), (Say(SensorPart.Now), SensorCell.Describe(sensor, SensorPart.Now, MissingColumns.None).Muted));
    });

    [Fact]
    public void TheEmptyTable_NamesSearchAndFilter_AndClearsBoth() => WpfApp.Run(() =>
    {
        using var app = new TestApp();
        Assert.Equal("No fan yet.", app.Fans.Empty?.Text); // before the first sensors
        app.Fill();
        app.Fans.Filter = FansViewModel.Spinning;
        app.Fans.SearchText = "pmp";
        Assert.Equal(new EmptyList("No spinning fan matches “pmp”.", "Clear search and filter"), app.Fans.Empty);
        app.Fans.ClearSearchCommand.Execute(null);
        Assert.Null(app.Fans.Empty);

        app.Sensors.Category = "Temperatures";
        app.Sensors.SearchText = "pmp";
        Assert.Equal("No temperature matches “pmp”.", app.Sensors.Empty?.Text);
        app.Sensors.ClearSearchCommand.Execute(null);
        Assert.Equal((null, "All", ""), (app.Sensors.Empty, app.Sensors.Category, app.Sensors.SearchText));
    });

    [Fact]
    public void LimitsFromATableRow_AreSaved_AndAnEmptiedRuleLeavesNothing() => WpfApp.Run(() =>
    {
        using var app = new TestApp();
        app.Fill();
        var sensor = app.Store.SensorsById["lhm:/cpu/1"];
        var row = app.Alerts.OpenRow(sensor);
        row.WarningAbove = "x";
        Assert.NotNull(row.Error);
        row.WarningAbove = (80.0).ToString(System.Globalization.CultureInfo.CurrentCulture);
        Assert.Null(row.Error);
        app.Alerts.CloseRow(row);
        Assert.Equal(80, app.Settings.AlertRules.Single(r => r.SensorId == sensor.Id).WarningAbove);
        Assert.Contains(app.Alerts.Rows, r => r.Sensor == sensor);

        row = app.Alerts.OpenRow(sensor);
        row.WarningAbove = "";
        app.Alerts.CloseRow(row);
        Assert.DoesNotContain(app.Settings.AlertRules, r => r.SensorId == sensor.Id);
    });

    [Fact]
    public void AnAlert_CanAlwaysBeSwitchedOff_AlsoBesideAMistake() => WpfApp.Run(() =>
    {
        using var app = new TestApp();
        app.Fill();
        var sensor = app.Store.SensorsById["lhm:/cpu/0"];
        AlertRule? Rule() => app.Settings.AlertRules.SingleOrDefault(r => r.SensorId == sensor.Id);
        var row = app.Alerts.OpenRow(sensor);
        var usual = AlertService.DefaultRuleFor(sensor)!.WarningAbove;

        row.WarningAbove = "x";
        Assert.Null(Rule());
        row.Enabled = false;
        Assert.Equal((false, usual), (Rule()?.Enabled, Rule()?.WarningAbove)); // off, with the last valid limits
        Assert.NotNull(row.Error);

        row.Enabled = true; // can't be saved: the switch must not say that it is on
        Assert.False(row.Enabled);
        Assert.False(Rule()?.Enabled);
        Assert.NotNull(row.Error);

        row.WarningAbove = "70";
        row.Enabled = true;
        Assert.Equal((true, 70d), (Rule()?.Enabled, Rule()?.WarningAbove));
        Assert.Null(row.Error);
    });

    [Fact]
    public void TheEmptyLog_ClaimsNothingAfterItWasCleared() => WpfApp.Run(true, () =>
    {
        using var app = new TestApp();
        Assert.Equal("No alerts since SpaceDeck started.", app.Alerts.EmptyLogText);
        app.Alerts.ClearLogCommand.Execute(null);
        Assert.Equal("No alerts since the log was cleared.", app.Alerts.EmptyLogText);
    });

    [Fact]
    public void TheSoundSwitches_AreTheOnesOfTheFanProfilesPage() => WpfApp.Run(true, () =>
    {
        using var app = new TestApp();
        Assert.Equal((false, true), (app.Alerts.WarningSound, app.Alerts.CriticalSound));
        app.Alerts.WarningSound = true;
        app.Alerts.CriticalSound = false;
        Assert.Equal((true, false), (app.Settings.Automation.Alerts.WarningSound, app.Settings.Automation.Alerts.CriticalSound));
    });

    [Fact]
    public void LimitsOfASensorThatIsGone_AreShownAndCanBeRemoved() => WpfApp.Run(() =>
    {
        using var app = new TestApp();
        app.Settings.AlertRules.Add(new AlertRule { SensorId = "lhm:/gpu-nvidia/0/temperature/0", WarningAbove = 80 });
        app.Fill();
        Assert.Equal("Waiting for the graphics card", app.Alerts.MissingRules.Single().Detail);
        app.Store.ShowSettling(false);
        Assert.Equal("Not found", app.Alerts.MissingRules.Single().Detail);
        app.Store.CollectorStatus = new CollectorStatusMessage(1000, true, true, true, 3600, true, true, "x", null, MemoryTemperaturesEnabled: true, GpuEnabled: false);
        Assert.Equal("Switched off. These limits work again when graphics cards are switched on.", app.Alerts.MissingRules.Single().Detail);

        app.Alerts.RemoveMissingCommand.Execute(app.Alerts.MissingRules.Single());
        Assert.Empty(app.Alerts.MissingRules);
        Assert.Empty(app.Settings.AlertRules);
    });

    /// <summary>What is only switched off needs no other sensor, and its limits are wanted when it is on again.</summary>
    [Fact]
    public void LimitsOfACardThatIsSwitchedOff_HaveNoButtons() => WpfApp.Run(true, () =>
    {
        using var app = new TestApp();
        app.Settings.AlertRules.Add(new AlertRule { SensorId = "lhm:/gpu-nvidia/0/temperature/0", WarningAbove = 80 });
        app.Fill();
        app.Store.ShowSettling(false);
        Look("Not found", hasButtons: true);
        app.Store.CollectorStatus = new CollectorStatusMessage(1000, true, true, true, 3600, true, true, "x", null, MemoryTemperaturesEnabled: true, GpuEnabled: false);
        Look("Switched off. These limits work again when graphics cards are switched on.", hasButtons: false);

        void Look(string detail, bool hasButtons) => BindingErrors.AssertNone(app.Show("alerts", 1040, content =>
        {
            Assert.Contains(Descendants(content).OfType<TextBlock>(), t => t.IsVisible && t.Text == detail);
            string[] buttons = ["Remove", "Replace sensor…"];
            Assert.Equal(hasButtons ? buttons : [], Descendants(content).OfType<Button>().Where(b => b.IsVisible && b.Content is string text && buttons.Contains(text)).Select(b => (string)b.Content));
        }));
    });

    [Fact]
    public void TheAlertsSearch_FiltersTheLimitsToo_AndKeepsANewOneInSight() => WpfApp.Run(true, () =>
    {
        using var app = new TestApp();
        app.Settings.AlertRules.Add(new AlertRule { SensorId = "lhm:/gpu-nvidia/0/temperature/0", WarningAbove = 80 });
        app.Fill();
        string[] Shown() => [.. app.Alerts.ShownRows.Cast<AlertRuleRow>().Select(r => r.Sensor.Id)];
        Assert.Equal(app.Alerts.Rows.Count, Shown().Length);
        Assert.Contains("lhm:/lpc/voltage/0", Shown());

        app.Alerts.SearchText = "cpu package";
        Assert.Equal(["lhm:/cpu/0"], Shown());
        Assert.Empty(app.Alerts.MissingRules);
        Assert.Empty(app.Alerts.Candidates);
        Assert.Null(app.Alerts.NoMatches); // the row is the answer

        app.Alerts.SearchText = "system fan";
        var fan = app.Store.SensorsById["lhm:/lpc/fan/1"];
        Assert.Empty(Shown());
        Assert.Contains(fan, app.Alerts.Candidates);
        app.Alerts.AddCommand.Execute(fan);
        Assert.Equal("system fan", app.Alerts.SearchText);
        Assert.Equal([fan.Id], Shown());

        app.Alerts.SearchText = "xyzzy";
        Assert.Equal("No sensor matches “xyzzy”.", app.Alerts.NoMatches?.Text);
        app.Alerts.ClearSearchCommand.Execute(null);
        Assert.Null(app.Alerts.NoMatches);
        Assert.Single(app.Alerts.MissingRules);
        Assert.Equal(app.Alerts.Rows.Count, Shown().Length);
    });

    [Theory]
    [InlineData(true, "Limits are in the sensor’s unit. Blank = no limit.")]
    [InlineData(false, "Limits are in the sensor's unit. Blank = no limit.")]
    public void TheLimitsHint_HasTheApostropheOfItsLook(bool newLook, string hint) => WpfApp.Run(newLook, () =>
    {
        using var app = new TestApp();
        Assert.Equal(hint, app.Alerts.LimitsHint);
    });

    [Fact]
    public void QuietHoursAndTimeRules_FollowTheClock_AndAreSavedAsBefore() => WpfApp.Run(true, () =>
    {
        using var app = new TestApp();
        try
        {
            Appearance.Set(1, "12");
            Assert.Equal("11:00 PM", app.Alerts.QuietFrom);
            app.Alerts.QuietFrom = "10:30 PM";
            Assert.Equal(("22:30", "10:30 PM", null), (app.Settings.QuietFrom, app.Alerts.QuietFrom, app.Alerts.QuietError));
            app.Alerts.QuietTo = "6:15";
            Assert.Equal(("06:15", "6:15 AM"), (app.Settings.QuietTo, app.Alerts.QuietTo));
            app.Alerts.QuietTo = "late";
            Assert.Equal("06:15", app.Settings.QuietTo);
            Assert.NotNull(app.Alerts.QuietError);

            var rule = new AutomationRule { Name = "Night", Trigger = TriggerKind.TimeOfDay, From = "23:00", To = "07:00", Profile = "Quiet" };
            Assert.Equal("Every day 11:00\u00A0PM–7:00\u00A0AM", AutomationRuleRow.Describe(rule, app.Store));
            using (var editor = new RuleEditorViewModel(app.Store, ["Quiet"], [], rule))
            {
                Assert.Equal(("11:00 PM", "7:00 AM"), (editor.FromText, editor.ToText));
                editor.SaveCommand.Execute(null); // nothing was changed
                Assert.Equal(("23:00", "07:00"), (editor.Result?.From, editor.Result?.To));
            }

            Appearance.Set(1, "24");
            Assert.Equal("22:30", app.Alerts.QuietFrom);
            Appearance.Set(1, "12");
            SkinManager.Apply("MonochromeDark", newLook: false);
            Assert.Equal("22:30", app.Alerts.QuietFrom); // the classic page stays as it was
            Assert.Equal("Every day 23:00–07:00", AutomationRuleRow.Describe(rule, app.Store));
        }
        finally
        {
            Appearance.Set(1, "system");
        }
    });

    [Fact]
    public void TheSensorCount_SaysHowManyAreCalculated() => WpfApp.Run(true, () =>
    {
        using var app = new TestApp();
        app.Fill();
        Assert.Equal($"Sensors shown: {app.Sensors.VisibleCount}", app.Sensors.CountText);
        app.Store.SaveCalculated(new CalculatedSensor { Id = "sum", Name = "Both", Inputs = ["lhm:/cpu/0", "lhm:/cpu/1"] });
        Assert.Equal($"Sensors shown: {app.Sensors.VisibleCount - 1}, and 1 calculated", app.Sensors.CountText);
    });

    [Theory]
    [InlineData(632)]
    [InlineData(1040)]
    public void History_HasAChartPerUnit_ATable_MarksAndRecordings(double width) => WpfApp.Run(true, () =>
    {
        using var app = new TestApp();
        app.Fill();
        app.History.ToggleCommand.Execute(app.Store.SensorsById["lhm:/lpc/voltage/0"]);
        app.History.ToggleCommand.Execute(app.Store.SensorsById["lhm:/lpc/fan/0"]);
        var range = app.History.Range;
        var errors = app.Show("history", width, content =>
        {
            range.IsShown = false; // nothing is loaded over what the test puts there
            var to = DateTimeOffset.Now.ToUnixTimeMilliseconds();
            var from = to - 3_600_000;
            range.Take(new HistoryLoad(new HistoryRangeData(from, to, 6000, [.. range.Rows.Select(r => Line(r.Sensor.Id, from, 40, 50, 60))]), "Only 7 days.", null));
            range.TakeMarks(
            [
                new(HistoryMarkKind.Recording, from + 60_000, from + 600_000, "Benchmark"),
                new(HistoryMarkKind.Recording, from + 1_800_000, from + 1_830_000, "Short one"),
                new(HistoryMarkKind.Crash, from + 900_000, null, "Windows crashed"),
                new(HistoryMarkKind.Warning, from + 1_200_000, from + 1_300_000, "CPU Package 86 °C, warns at 85", "lhm:/cpu/0"),
            ]);
            WpfApp.Settle();

            var charts = Descendants(content).OfType<RangeChart>().ToList();
            Assert.Equal([(SensorKind.Temperature, 220d), (SensorKind.Fan, 100d), (SensorKind.Voltage, 100d)], charts.Select(c => (c.Kind, c.ActualHeight)));
            Assert.All(charts, c => Assert.Equal((from, to), (c.FromUnixMs, c.ToUnixMs)));
            Assert.Equal([2, 1, 1], charts.Select(c => c.Marks?.Count)); // the alert is the processor's
            Assert.Equal([0, 2, 1], charts.Select(c => c.Lines!.Single().ColourIndex)); // as in the table
            charts[0].HoverUnixMs = from + 5000;
            Assert.All(charts, c => Assert.Equal(from + 5000, c.HoverUnixMs));

            // Two that move in time and, apart, the one that leaves the zoom: gray, there is nothing to leave.
            var (earlier, later, zoomOut) = (TimeButton("Earlier"), TimeButton("Later"), TimeButton("Zoom out"));
            Assert.Equal((true, false), (zoomOut.IsVisible, zoomOut.IsEnabled));
            Assert.Equal(earlier.ActualHeight, zoomOut.ActualHeight);
            Assert.True(Left(zoomOut) - Right(later) > Left(later) - Right(earlier) + 8);

            var texts = Descendants(content).OfType<TextBlock>().Where(t => t.IsVisible).Select(t => t.Text).ToList();
            Assert.Contains("Benchmark", texts);

            Button TimeButton(string text) => Assert.Single(Descendants(content).OfType<Button>(), b => Equals(b.Content, text));
            double Left(Button button) => button.TranslatePoint(default, content).X;
            double Right(Button button) => Left(button) + button.ActualWidth;
            Assert.DoesNotContain("Short one", texts); // no room for words: the dot of a record button, and the name in its tooltip
            Assert.Contains("Windows crashed", texts);
            Assert.Equal(
                [HistoryMarkKind.Recording, HistoryMarkKind.Warning, HistoryMarkKind.Crash], // in the list the symbols of the chart
                Descendants(content).OfType<HistoryMarkSign>().Where(m => m.IsVisible).Select(m => m.Kind));
            Assert.Contains("Only 7 days.", texts);
            Assert.Equal(width < 800, texts.Contains(range.Rows[0].WhenLine));
            Assert.Equal(("40.0", "50.0", "60.0"), (range.Rows[0].Lowest, range.Rows[0].Average, range.Rows[0].Highest));
            Assert.Null(range.EmptyText);

            range.ShowsMarks = false;
            WpfApp.Settle();
            Assert.All(charts, c => Assert.Null(c.Marks));
            Assert.Empty(range.MarkEntries);
            Assert.True(app.Settings.HistoryHidesMarks);
        });
        BindingErrors.AssertNone(errors);
    });

    [Fact]
    public void History_ZoomsAndGoesBack_AndOnlyARangeButtonIsRemembered() => WpfApp.Run(true, () =>
    {
        using var app = new TestApp();
        app.Fill();
        var range = app.History.Range;
        Assert.Equal(300, range.ChosenSeconds); // as chosen in the classic look
        range.ChosenSeconds = 30 * 24 * 3600;
        range.ChosenSeconds = 3600;
        Assert.Equal((3600, 300), (app.Settings.HistoryRangeSeconds, app.Settings.HistoryWindowSeconds));

        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        Assert.False(range.BackCommand.CanExecute(null));
        range.ZoomCommand.Execute(new RangeSelection(now - 900_000, now - 600_000));
        range.ZoomCommand.Execute(new RangeSelection(now - 800_000, now - 700_000));
        Assert.Equal(0, range.ChosenSeconds);
        range.BackCommand.Execute(null);
        range.BackCommand.Execute(null);
        Assert.Equal(3600, range.ChosenSeconds);
        Assert.False(range.BackCommand.CanExecute(null));

        range.EarlierCommand.Execute(null);
        Assert.Equal(0, range.ChosenSeconds);
        range.LaterCommand.Execute(null);
        Assert.Equal(3600, range.ChosenSeconds); // at the present again, so it goes on with the readings

        range.IsPicking = true;
        range.PickFromDate = "nonsense";
        range.ShowPickedCommand.Execute(null);
        Assert.Equal("“nonsense” isn’t a date.", range.PickProblem);
        Assert.True(range.IsPicking);
        range.PickFromDate = DateTime.Now.AddDays(-3).ToString("d", System.Globalization.CultureInfo.CurrentCulture);
        range.ShowPickedCommand.Execute(null);
        Assert.False(range.IsPicking);
        Assert.Equal((0, 3600), (range.ChosenSeconds, app.Settings.HistoryRangeSeconds));
    });

    /// <summary>A graphics card was taken out: its sensors stay chosen, and the page says which ones aren't there.</summary>
    [Fact]
    public void ChosenSensorsThatAreGone_AreNamed() => WpfApp.Run(true, () =>
    {
        using var app = new TestApp();
        app.Store.Customizations.Set("lhm:/gpu/0", new SensorOverride { Name = "My card" });
        app.Settings.HistorySensors = ["lhm:/gpu/0", "lhm:/cpu/0", "lhm:/gpu/1", "calc:deleted"];
        app.Fill();
        app.Store.ShowSettling(true);
        Assert.Null(app.History.NotFoundText);
        app.Store.ShowSettling(false);
        Assert.Equal("Not found: My card, a sensor", app.History.NotFoundText);
        Assert.True(app.History.CanReplaceMissing);
        app.Settings.HistorySensors = ["lhm:/gpu-nvidia/0/temperature/0", "lhm:/cpu/0", "lhm:/gpu/1"];
        app.Store.CollectorStatus = new CollectorStatusMessage(1000, true, true, true, 3600, true, true, "x", null, MemoryTemperaturesEnabled: true, GpuEnabled: false);
        Assert.Equal(("Not found: a sensor · Switched off: a sensor", true), (app.History.NotFoundText, app.History.CanReplaceMissing));
        Assert.Equal(["lhm:/cpu/0"], app.History.Legend.Select(e => e.Sensor.Id));
        app.History.ToggleCommand.Execute(app.Store.SensorsById["lhm:/lpc/fan/0"]);
        Assert.Contains("lhm:/gpu/1", app.Settings.HistorySensors);
        app.History.ClearCommand.Execute(null);
        Assert.Null(app.History.NotFoundText);
    });

    [Fact]
    public void ShowGraph_BringsOutTheSensor_WithoutChangingTheChoice() => WpfApp.Run(true, () =>
    {
        using var app = new TestApp();
        app.Fill();
        var fan = app.Store.SensorsById["lhm:/lpc/fan/0"];
        app.History.Show(fan); // before the page was ever opened
        var range = app.History.Range;
        Assert.Equal((fan.Id, 2), (range.ActiveSensorId, range.Rows.Count));
        range.ActiveSensorId = null; // the mouse left a chart
        Assert.Equal(fan.Id, range.ActiveSensorId);
        Assert.Empty(app.Settings.HistorySensors);

        // While the user looks at another time: the reading is one of now. Also for a sensor that is there already.
        range.ZoomCommand.Execute(new RangeSelection(1_000_000, 2_000_000));
        app.History.Show(app.Store.SensorsById["lhm:/cpu/0"]);
        Assert.Equal(("lhm:/cpu/0", 300), (range.ActiveSensorId, range.ChosenSeconds));
        Assert.All(range.Charts[0].Limits, l => Assert.Null(l.SensorId)); // its limit shows whatever the mouse does

        app.History.Show(fan);
        app.History.IsPageVisible = false;
        Assert.Equal(["lhm:/cpu/0"], range.Rows.Select(r => r.Sensor.Id));
        Assert.Null(range.ActiveSensorId);
    });

    [Fact]
    public void History_SaysWhenNothingWasStored_AndWithoutSensors() => WpfApp.Run(true, () =>
    {
        using var app = new TestApp();
        app.Fill();
        var range = app.History.Range;
        HistoryRangeData Data(params HistoryPoint[] points) => new(0, 1000, 10, [new HistoryLine("lhm:/cpu/0", points)]);

        range.Take(new HistoryLoad(Data(new HistoryPoint(5, float.NaN, float.NaN, float.NaN)), null, null));
        Assert.Equal("Nothing was stored for this time.", range.EmptyText);
        range.Take(new HistoryLoad(Data(new HistoryPoint(5, 1, 1, 1)), null, null));
        Assert.Null(range.EmptyText);
        Assert.DoesNotContain("about", range.Rows[0].When, StringComparison.Ordinal);

        // From the hourly rows: which hour is known, not which minute.
        var hour = new HistoryPoint(1_800_000, 1, 1, 1);
        range.Take(new HistoryLoad(new HistoryRangeData(0, 3_600_000, 3_600_000, [new HistoryLine("lhm:/cpu/0", [hour]) { Highest = hour }]), null, null));
        Assert.Contains("about", range.Rows[0].When, StringComparison.Ordinal);

        // "Show all" stays while alerts come in, until another time is shown.
        HistoryMark[] Marks(int count) => [.. Enumerable.Range(0, count).Select(i => new HistoryMark(HistoryMarkKind.Warning, i, null, $"Alert {i}"))];
        range.TakeMarks(Marks(8));
        Assert.Equal((8, null), (range.MarkEntries.Count, range.MoreMarksText)); // no button for one or two more
        range.TakeMarks(Marks(9));
        Assert.Equal((6, "Show all 9"), (range.MarkEntries.Count, range.MoreMarksText));
        range.ShowAllMarksCommand.Execute(null);
        range.TakeMarks(Marks(10));
        Assert.Equal((10, null), (range.MarkEntries.Count, range.MoreMarksText));
        range.ZoomCommand.Execute(new RangeSelection(0, 900_000));
        range.TakeMarks(Marks(9));
        Assert.Equal(6, range.MarkEntries.Count);

        range.Take(new HistoryLoad(Data(new HistoryPoint(5, 1, 1, 1)), null, null));
        range.Take(new HistoryLoad(Data(), null, "Not connected to the collector."), quiet: true);
        Assert.Equal("Not connected to the background service.", range.Notice);
        Assert.Single(range.Charts[0].Lines[0].Line.Points); // what was drawn stays
        Assert.Equal(7, HistoryRangeViewModel.FirstReading(Data(new HistoryPoint(5, float.NaN, 0, 0), new HistoryPoint(7, 1, 1, 1))));

        app.History.ClearCommand.Execute(null);
        Assert.Equal((0, 0, "Add a sensor to see its history."), (range.Charts.Count, range.Rows.Count, range.EmptyText));

        // It stays empty, also when the sensor list comes again, until something is added.
        app.Fill();
        Assert.Empty(app.History.Legend);
        app.History.AddFansCommand.Execute(null);
        Assert.NotEmpty(app.History.Legend);
        Assert.All(app.History.Legend, e => Assert.Equal(SensorKind.Fan, e.Sensor.Kind));
        Assert.False(app.Settings.HistoryIsEmpty);
        Assert.Equal(app.History.Legend.Select(e => e.Sensor.Id), app.Settings.HistorySensors);
    });

    /// <summary>In the middle of the plot, not of the page, and the chart under it still gets the mouse.</summary>
    [Fact]
    public void History_SaysNothingWasStored_InTheMiddleOfThePlot() => WpfApp.Run(true, () =>
    {
        using var app = new TestApp();
        app.Fill();
        app.Store.SensorsById["lhm:/cpu/0"].Rule = new AlertRule { SensorId = "lhm:/cpu/0", WarningAbove = 85, CriticalAbove = 95 };
        var range = app.History.Range;
        app.Show("history", 1040, content =>
        {
            range.IsShown = false;
            range.Take(new HistoryLoad(new HistoryRangeData(0, 1000, 10, [new HistoryLine("lhm:/cpu/0", [])]), null, null));
            WpfApp.Settle();
            var chart = Descendants(content).OfType<RangeChart>().First();
            var words = Descendants(content).OfType<TextBlock>().Single(t => t.IsVisible && t.Text == range.EmptyText);
            var plot = chart.PlotBox!.Value;
            Assert.True(plot.Right < chart.ActualWidth - 40); // room for the limits
            Assert.Equal((plot.Left + plot.Right) / 2, words.TranslatePoint(new Point(words.ActualWidth / 2, 0), chart).X, 1.0);
            for (DependencyObject? at = words; at is not null; at = VisualTreeHelper.GetParent(at))
            {
                if (at is UIElement { IsHitTestVisible: false })
                {
                    return;
                }
            }

            Assert.Fail("It catches the mouse.");
        });
    });

    [Fact]
    public void History_SaysWhoseLimitItIs_UnlessEveryLineHasIt() => WpfApp.Run(true, () =>
    {
        using var app = new TestApp();
        app.Fill();
        var range = app.History.Range;
        app.Store.SensorsById["lhm:/cpu/0"].Rule = new AlertRule { SensorId = "lhm:/cpu/0", WarningAbove = 85, CriticalAbove = 95 };
        app.Store.SensorsById["lhm:/cpu/2"].Rule = new AlertRule { SensorId = "lhm:/cpu/2", WarningAbove = 85, CriticalAbove = 100 };
        app.History.Show(app.Store.SensorsById["lhm:/cpu/2"]);
        var limits = range.Charts[0].Limits;
        Assert.Equal(2, range.Charts[0].Lines.Count);
        Assert.All(limits.Where(l => l.Value == 85), l => Assert.Null(l.Names));
        Assert.Equal("CPU package", Assert.Single(limits, l => l.Value == 95).Names);
        Assert.Equal(app.Store.SensorsById["lhm:/cpu/2"].Name, Assert.Single(limits, l => l.Value == 100).Names);

        // The room beside the charts: for each of them, whichever line is active, and the same while readings come in.
        var page = range.PageLimits;
        limits = range.Charts[0].Limits;
        Assert.Equal(3, page.Count);
        range.Take(new HistoryLoad(new HistoryRangeData(0, 1000, 10, [new HistoryLine("lhm:/cpu/0", [new HistoryPoint(5, 90, 90, 90)])]), null, null));
        Assert.Same(page, range.PageLimits);
        Assert.Same(limits, range.Charts[0].Limits);
    });

    [Fact]
    public void Times_KeepAmAndPm_OnOneLine() => WpfApp.Run(true, () =>
    {
        try
        {
            Appearance.Set(1, "12");
            var start = new DateTimeOffset(new DateTime(2025, 12, 22, 21, 40, 0));
            var summary = new RecordingSummary { Name = "Heaven", Start = start, End = start.AddMinutes(25) };
            Assert.EndsWith(", 9:40 to 10:05\u00A0PM", RecordingRow.PeriodOf(summary), StringComparison.Ordinal);
            Assert.Equal("9:40 PM", Appearance.Time(start.DateTime)); // what is typed in or saved keeps its own space
        }
        finally
        {
            Appearance.Set(1, "system");
        }
    });

    [Theory]
    [InlineData("en-US", "Dec 22, 2025, ", "Mon, Dec 22, 2025, ")]
    [InlineData("en-GB", "22 Dec 2025, ", null)] // where the weekday's comma goes differs between Windows versions
    public void Dates_ReadTheSame_InBothLooks(string culture, string date, string? withWeekday) => WpfApp.Run(() =>
    {
        var before = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo(culture);
            var start = new DateTimeOffset(new DateTime(2025, 12, 22, 21, 40, 0));
            foreach (var newLook in new[] { false, true })
            {
                SkinManager.Apply("MonochromeDark", newLook);
                Assert.StartsWith(date, Appearance.When(start.DateTime), StringComparison.Ordinal);
                Assert.StartsWith(date, Appearance.When(start.DateTime, isKept: true), StringComparison.Ordinal);
                Assert.Contains($" since {date}", SensorStore.StaleWords(start.DateTime), StringComparison.Ordinal);
                var summary = new RecordingSummary { Name = "Heaven", Start = start, End = start.AddMinutes(25) };
                Assert.StartsWith(date, new RecordingSummaryViewModel(summary, TemperatureUnit.Celsius).Subtitle, StringComparison.Ordinal);
                if (withWeekday is not null)
                {
                    Assert.StartsWith(withWeekday, StabilityViewModel.When(start.ToUnixTimeMilliseconds()), StringComparison.Ordinal);
                }

                var now = DateTime.Now;
                Assert.DoesNotContain(DateWords.Short(now, System.Globalization.CultureInfo.CurrentCulture), Appearance.When(now), StringComparison.Ordinal);
                Assert.StartsWith(DateWords.Short(now, System.Globalization.CultureInfo.CurrentCulture) + ", ", Appearance.When(now, isKept: true), StringComparison.Ordinal);
            }
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = before;
        }
    });

    [Fact]
    public void AtAStart_ThePagesWait_AndClaimNothing() => WpfApp.Run(true, () =>
    {
        using var app = new TestApp();
        app.Store.ConnectionState = ConnectionState.Connected; // or a PC without the service, like the build's, says that instead
        WpfApp.Settle();
        Assert.Equal("Waiting for readings.", app.Alerts.NothingActiveText);
        Assert.Equal(("Waiting for the first readings.", "No voltage yet."), (app.Voltages.Summary, app.Voltages.Empty?.Text));
        Assert.Equal("No sensor yet.", app.History.Range.EmptyText);
        app.Alerts.SearchText = "fan";
        Assert.Null(app.Alerts.NoMatches); // no list to search yet
        app.Alerts.SearchText = "";
        Assert.Equal((true, false), LimitsWaitAndHead());

        app.Fill();
        app.Store.LastUpdate = DateTime.Now;
        Assert.Null(app.Voltages.Empty);
        Assert.StartsWith("1 of 1 rails out of tolerance: +12V", app.Voltages.Summary, StringComparison.Ordinal); // the battery is no rail
        Assert.Equal((false, true), LimitsWaitAndHead());

        (bool Waits, bool HasHead) LimitsWaitAndHead()
        {
            var seen = (false, false);
            app.Show("alerts", 1040, content =>
            {
                var texts = Descendants(content).OfType<TextBlock>().Where(t => t.IsVisible).Select(t => t.Text).ToList();
                Assert.Equal(texts.Contains("Warns at"), texts.Contains("To set limits for another sensor, search for it above."));
                seen = (texts.Contains("Waiting for the sensors. Their limits will show here."), texts.Contains("Warns at"));
            });
            return seen;
        }
    });

    [Fact]
    public void TheClassicAlertsPage_CallsNothingFine_WithoutReadings() => WpfApp.Run(false, () =>
    {
        using var app = new TestApp();
        var told = 0;
        app.Alerts.PropertyChanged += (_, e) => told += e.PropertyName == nameof(AlertsViewModel.NothingRightNowText) ? 1 : 0;
        Assert.Equal("Waiting for readings.", app.Alerts.NothingRightNowText);

        app.Store.LastUpdate = DateTime.Now;
        Assert.Equal("Nothing needs attention.", app.Alerts.NothingRightNowText);

        app.Store.SourceStatuses = [new("lianli", SourceStatus.Error, "The cooler stopped answering.")];
        Assert.Equal("The cooler stopped answering.", app.Alerts.NothingRightNowText);

        app.Store.StaleText = "No data since 9:14 PM";
        app.Store.IsStale = true;
        Assert.Equal("No data since 9:14 PM.", app.Alerts.NothingRightNowText);
        Assert.Equal(4, told);
    });

    [Fact]
    public void TheClassicAlertsPage_NamesLimitsWithoutTheirSensor() => WpfApp.Run(false, () =>
    {
        using var app = new TestApp();
        const string card = "lhm:/gpu-nvidia/0/temperature/0";
        app.Settings.AlertRules.Add(new AlertRule { SensorId = card, WarningAbove = 80 });
        app.Store.Customizations.Set(card, new SensorOverride { Name = "My card" });
        app.Fill();
        app.Store.LastUpdate = DateTime.Now;
        Assert.Equal("Waiting for readings.", app.Alerts.NothingRightNowText);
        app.Store.ShowSettling(false);
        app.Alerts.SearchText = "cpu"; // the search doesn't hide it here
        Assert.Equal("Not found: My card. Its limits don’t work.", app.Alerts.NothingRightNowText);
        app.Status.Line = new StatusLine(StatusSeverity.Calm, ""); // rests in this look, so it still waits
        Assert.Equal(app.Alerts.NothingRightNowText, app.Alerts.NothingActiveText); // the new look says the same

        app.Store.CollectorStatus = new CollectorStatusMessage(1000, true, true, true, 3600, true, true, "x", null, MemoryTemperaturesEnabled: true, GpuEnabled: false);
        Assert.Equal("Switched off: My card. Its limits don’t work.", app.Alerts.NothingRightNowText);

        app.Alerts.Alerts.SetCustomRule(new AlertRule { SensorId = card, WarningAbove = 80, Enabled = false });
        Assert.Equal("Nothing needs attention.", app.Alerts.NothingRightNowText);

        app.Settings.AlertRules.Add(new AlertRule { SensorId = "calc:gone", WarningAbove = 80 }); // left by an older version
        Assert.Equal("Nothing needs attention.", app.Alerts.NothingRightNowText);

        StatusAction? asked = null;
        app.Alerts.ActionRequested += a => asked = a;
        app.Alerts.SwapNotice = "RTX 4070 numbers its sensors differently.";
        Assert.Equal("No alerts right now.", app.Alerts.NothingRightNowText);
        app.Alerts.RunActionCommand.Execute(AlertsViewModel.CheckSwapAction);
        Assert.Equal(StatusActionKind.CheckSwap, asked?.Kind);
    });

    [Fact]
    public void TheClassicAlertsPage_NamesAMemoryLimit_WhoseSensorIsListedButSwitchedOff() => WpfApp.Run(false, () =>
    {
        using var app = new TestApp();
        const string stick = "lhm:/memory/dimm/1";
        app.Settings.AlertRules.Add(new AlertRule { SensorId = stick + "/temperature/0", WarningAbove = 50 });
        app.Store.ApplyCatalog(new SensorCatalog(1, [new HardwareInfo(stick, "Stick", HardwareKind.Memory, null, "lhm")],
            [new SensorInfo(stick + "/temperature/0", stick, "DIMM #1", SensorKind.Temperature, "°C", "lhm", null)]));
        app.Store.ShowSettling(false);
        app.Store.LastUpdate = DateTime.Now;
        Assert.Equal("Nothing needs attention.", app.Alerts.NothingRightNowText);

        app.Store.CollectorStatus = new CollectorStatusMessage(1000, true, true, true, 3600, true, true, "x", null, MemoryTemperaturesEnabled: false, GpuEnabled: true);
        Assert.StartsWith("Switched off: ", app.Alerts.NothingRightNowText, StringComparison.Ordinal);
    });

    [Fact]
    public void DeletingACalculatedSensor_DeletesItsLimits() => WpfApp.Run(false, () =>
    {
        using var app = new TestApp();
        app.Fill();
        var total = new Core.Calculated.CalculatedSensor { Id = "x", Name = "Total", Inputs = ["lhm:/cpu/0"], Kind = SensorKind.Temperature };
        app.Store.SaveCalculated(total);
        app.Settings.AlertRules.Add(new AlertRule { SensorId = total.SensorId, WarningAbove = 80 });
        app.Settings.AlertRules.Add(new AlertRule { SensorId = "lhm:/cpu/0", WarningAbove = 80 });
        app.Store.DeleteCalculated("x");
        Assert.Equal("lhm:/cpu/0", Assert.Single(app.Settings.AlertRules).SensorId);
        Assert.Empty(app.Alerts.MissingRules);
    });

    [Fact]
    public void TheSensorsCheck_PointsToACountOnlyWhereThereIsOne() => WpfApp.Run(true, () =>
    {
        using var app = new TestApp();
        app.Fill();
        app.Store.LastUpdate = DateTime.Now;
        using var fans = new FanProfileService(app.Settings);
        var checks = new DiagnosticsViewModel(app.Store, fans, app.Settings, new DialogService(app.Store, app.Settings, fans),
            new ReplayRecorder(new CollectorClient("SpaceDeck.App.Tests.None")), app.Status);
        foreach (var severity in new[] { StatusSeverity.Calm, StatusSeverity.Critical })
        {
            app.Status.SensorCount = 5;
            app.Status.Line = new StatusLine(severity, "");
            checks.Refresh();
            var detail = checks.Checks.Single(c => c.Title == "Sensors").Detail;
            Assert.Contains(" 5 of them are in the lists or on dashboards", detail, StringComparison.Ordinal);
            Assert.Equal(severity == StatusSeverity.Calm, detail.Contains("counted at the top", StringComparison.Ordinal));
        }
    });

    /// <summary>Two alerts come and go above: the page is scrolled along, and nothing moves under the eye or the mouse.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhatStandsBelowTheAlerts_StaysWhereItIs(bool newLook) => WpfApp.Run(newLook, () =>
    {
        using var app = new TestApp();
        app.Fill();
        app.Show("alerts", 1040, content =>
        {
            // From here on only layout runs, no timer: the status line would put its own rows back.
            app.Status.Alerts.Clear();
            app.Alerts.Alerts.Active.Clear();
            content.UpdateLayout();
            var area = Descendants(content).OfType<SteadyArea>().Single();
            DependencyObject above = area;
            while (above is not ScrollViewer)
            {
                above = VisualTreeHelper.GetParent(above);
            }

            var page = (ScrollViewer)above;
            page.ScrollToVerticalOffset(area.TransformToAncestor(page).Transform(new Point(0, area.ActualHeight)).Y + 100);
            content.UpdateLayout();
            var box = Descendants(content).OfType<TextBox>().First(t => t.IsVisible && AutomationProperties.GetName(t).StartsWith("CPU ", StringComparison.OrdinalIgnoreCase));
            var (place, offset) = (Place(), page.VerticalOffset);

            for (var i = 0; i < 2; i++)
            {
                app.Status.Alerts.Add(new StatusAlertItem(new StatusAlertRow($"x{i}", AlertLevel.Warning, "GPU hot spot is 96 °C, warns at 95 °C.", "Since 9:12 PM.", null, null)));
                app.Alerts.Alerts.Active.Add(new ActiveAlert(app.Store.SensorsById[$"lhm:/cpu/{i}"], AlertLevel.Warning, DateTime.Now));
            }

            content.UpdateLayout();
            Assert.True(page.VerticalOffset > offset + 20, $"{offset} to {page.VerticalOffset}");
            Assert.Equal(place, Place(), 0.6);

            app.Status.Alerts.Clear();
            app.Alerts.Alerts.Active.Clear();
            content.UpdateLayout();
            Assert.Equal(place, Place(), 0.6);
            Assert.Equal(offset, page.VerticalOffset, 0.6);

            double Place() => box.TransformToAncestor(content).Transform(default).Y;
        });
    });

    [Fact]
    public void ACriticalAlert_HasTheGraphInTheSamePlaceAsAWarning() => WpfApp.Run(true, () =>
    {
        using var app = new TestApp();
        app.Fill();
        app.Show("alerts", 1040, content =>
        {
            app.ShowEveryAlert(); // after the status line's own first look
            content.UpdateLayout();
            var buttons = Descendants(content).OfType<Button>().Where(b => b.IsVisible && b.DataContext is StatusAlertItem).ToList();
            var graphs = buttons.Where(b => b.Content is "Show graph").Select(b => b.TransformToAncestor(content).Transform(new Point(b.ActualWidth, 0)).X).ToList();
            Assert.Equal(2, graphs.Count);
            Assert.Equal(graphs[0], graphs[1], 0.6);
            Assert.Single(buttons, b => b.Content is "Silence until it clears");
        });
    });

    [Fact]
    public void ARuleAtTheEnd_CannotMoveOn() => WpfApp.Run(true, () =>
    {
        using var app = new TestApp();
        app.Settings.Automation.Rules = [new() { Name = "A", Profile = "Quiet" }, new() { Name = "B", Profile = "Quiet" }, new() { Name = "C", Profile = "Quiet" }];
        var automation = app.NewAutomation();
        Assert.Equal([(false, true), (true, true), (true, false)], automation.Rules.Select(r => (r.CanMoveUp, r.CanMoveDown)));
        automation.MoveDownCommand.Execute(automation.Rules[0]);
        automation.MoveDownCommand.Execute(automation.Rules[1]);
        Assert.Equal([("B", false, true), ("C", true, true), ("A", true, false)], automation.Rules.Select(r => (r.Title, r.CanMoveUp, r.CanMoveDown)));
    });

    [Fact]
    public void ANarrowAlertsPage_HasTheDeviceBelowTheLimits() => WpfApp.Run(true, () =>
    {
        using var app = new TestApp();
        app.Fill();
        foreach (var (width, narrow) in new[] { (632, true), (1040, false) })
        {
            app.Show("alerts", width, content =>
            {
                Assert.Equal(narrow, Descendants(content).OfType<AlertsPage>().Single().IsNarrow);
                var boxes = Descendants(content).OfType<TextBox>().Count(t => t.IsVisible && AutomationProperties.GetName(t).EndsWith(": warns at", StringComparison.Ordinal));
                Assert.Equal(boxes, Descendants(content).OfType<TextBlock>().Count(t => t.IsVisible && t.Inlines.OfType<Run>().FirstOrDefault()?.Text == "Default"));
            });
        }
    });

    [Fact]
    public void TheMenuFootAndTheLinesButton_FollowTheStatusLine()
    {
        Assert.Equal("Waiting", MainViewModel.NotLiveText(hadReadings: false, StatusSeverity.Waiting));
        Assert.Equal("No readings", MainViewModel.NotLiveText(hadReadings: false, StatusSeverity.Critical));
        Assert.Equal("No readings", MainViewModel.NotLiveText(hadReadings: true, StatusSeverity.Waiting));

        var all = new StatusAction(StatusActionKind.ShowAll, "Show all");
        Assert.True(MainViewModel.LeadsHere(all, new("alerts"), _ => false));
        Assert.False(MainViewModel.LeadsHere(all, new("sensors"), _ => false));
        Assert.False(MainViewModel.LeadsHere(new StatusAction(StatusActionKind.ShowGraph, "Show graph", "x"), new("alerts"), _ => false));

        var checks = new StatusAction(StatusActionKind.ShowChecks, "Show checks");
        Assert.Equal(new PagePlace("settings", "diagnostics"), PageMap.Find("diagnostics")); // where it leads
        Assert.True(MainViewModel.LeadsHere(checks, new("settings", "diagnostics"), _ => false));
        Assert.False(MainViewModel.LeadsHere(checks, new("settings", "backup"), _ => false));
        Assert.False(MainViewModel.LeadsHere(checks, new("alerts"), _ => false));
    }

    /// <summary>In the narrowest window, with the largest letters: the time shown keeps its room while it loads, and wraps before it is cut off.</summary>
    [Theory]
    [InlineData("AmberCrt")]
    [InlineData("HighContrast")]
    public void History_TheTimeShown_IsNeverCutOff(string skin) => WpfApp.Run(true, () =>
    {
        SkinManager.Apply(skin, newLook: true);
        using var app = new TestApp();
        app.Fill();
        app.Show("history", 632, content =>
        {
            var range = app.History.Range;
            range.IsShown = false;
            var shown = Descendants(content).OfType<TextBlock>().Single(t => t.Name == "ShownTime");
            var loading = Descendants(content).OfType<TextBlock>().First(t => t.Text == "Loading…");
            range.RangeText = "Yesterday, 6:14 to 6:17 PM";
            range.IsLoading = false;
            WpfApp.Settle();
            var (room, oneLine) = (shown.ActualWidth, shown.ActualHeight);
            var hint = Descendants(content).OfType<TextBlock>().Single(t => t.Text == "Drag across a chart to zoom");
            var hintRoom = hint.ActualWidth;
            Assert.False(loading.IsVisible);

            range.IsLoading = true;
            WpfApp.Settle();
            Assert.True(loading.IsVisible);
            Assert.Equal((room, oneLine), (shown.ActualWidth, shown.ActualHeight));
            Assert.Equal(hintRoom, hint.ActualWidth); // else it wraps, and the charts move

            range.RangeText = "Dec 22, 2025, 11:55:10 PM to Dec 23, 2025, 12:04:20 AM, and longer than any";
            WpfApp.Settle();
            Assert.True(shown.ActualHeight > oneLine * 1.5);
        });
    });

    private static HistoryLine Line(string id, long from, float low, float average, float high) =>
        new(id, [new HistoryPoint(from + 1000, average, low, high), new HistoryPoint(from + 3000, average, low, high)])
        {
            Lowest = new HistoryPoint(from + 1000, average, low, high), Highest = new HistoryPoint(from + 3000, average, low, high), Average = average,
        };

    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            yield return child;
            foreach (var below in Descendants(child))
            {
                yield return below;
            }
        }
    }

    /// <summary>The app's view models with sensors, without a collector, a tray icon or the real settings.</summary>
    private sealed class TestApp : IDisposable
    {
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "SpaceDeck.App.Tests." + Guid.NewGuid().ToString("N"));
        private readonly string _previous = AppSettings.Directory;
        private readonly CollectorClient _client = new("SpaceDeck.App.Tests.None");
        private readonly AlertService _alertService;
        private readonly Dictionary<string, object> _pages;

        public TestApp()
        {
            AppSettings.UseDirectory(_folder);
            Settings = new AppSettings();
            var customizations = new SensorCustomizationService();
            Store = new SensorStore(_client, Settings, customizations);
            var fans = new FanProfileService(Settings);
            var dialogs = new DialogService(Store, Settings, fans);
            var linker = new SensorLinker(customizations, Settings);
            var phone = new NtfyService(Settings);
            var tray = WpfApp.SilentTray();
            _alertService = new AlertService(Store, Settings, tray, linker, phone);
            var recorder = new RecordingService(Store);
            var automation = new AutomationService(Settings, fans, Store, _alertService, recorder);
            Repository = new DashboardRepository(Path.Combine(_folder, "dashboards"));
            var dashboards = Dashboards = new DashboardViewModel(Store, fans, Repository, dialogs, Settings, linker);
            Status = new StatusLineService(Store, _alertService, automation, recorder, dashboards);
            Alerts = new AlertsViewModel(_alertService, Store, Settings, phone, Status);
            Sensors = new SensorsViewModel(Store, dialogs, Alerts);
            Fans = new FansViewModel(Store, Sensors);
            Recordings = new RecordingsViewModel(recorder, Store, dialogs);
            Stability = new StabilityViewModel(Store);
            _pages = new Dictionary<string, object>
            {
                ["sensors"] = Sensors,
                ["fans"] = Fans,
                ["voltages"] = Voltages = new VoltagesViewModel(Store, Sensors),
                ["history"] = History = new HistoryViewModel(Store, Settings, linker, dialogs, Recordings, marks: new HistoryMarks(_alertService, Store, Recordings)),
                ["recordings"] = Recordings,
                ["alerts"] = Alerts,
                ["automation"] = (NewAutomation = () => new AutomationViewModel(automation, fans, Store, dialogs, linker))(),
                ["stability"] = Stability,
            };
        }

        public AppSettings Settings { get; }

        public SensorStore Store { get; }

        public StatusLineService Status { get; }

        public AlertsViewModel Alerts { get; }

        public SensorsViewModel Sensors { get; }

        public FansViewModel Fans { get; }

        public VoltagesViewModel Voltages { get; }

        public DashboardViewModel Dashboards { get; }

        public DashboardRepository Repository { get; }

        /// <summary>The Automation page's model as it is after a start: with the rules that are saved then.</summary>
        public Func<AutomationViewModel> NewAutomation { get; }

        public RecordingsViewModel Recordings { get; }

        public HistoryViewModel History { get; }

        public StabilityViewModel Stability { get; }

        /// <summary>Sensors of every kind the pages treat differently, and something in every list.</summary>
        public void Fill()
        {
            Store.ApplyCatalog(new SensorCatalog(1,
                [
                    new HardwareInfo("lhm:/cpu", "Intel Core i9-14900K", HardwareKind.Cpu, null, "lhm"),
                    new HardwareInfo("lhm:/lpc", "Nuvoton NCT6687D", HardwareKind.SuperIo, null, "lhm"),
                ],
                [
                    new SensorInfo("lhm:/cpu/0", "lhm:/cpu", "CPU Package", SensorKind.Temperature, "°C", "lhm", null),
                    .. Enumerable.Range(1, 260).Select(i => new SensorInfo($"lhm:/cpu/{i}", "lhm:/cpu", $"P-Core #{i} with a long name of its own", SensorKind.Temperature, "°C", "lhm", null)),
                    new SensorInfo("lhm:/lpc/fan/0", "lhm:/lpc", "Pump Fan", SensorKind.Fan, "RPM", "lhm", null),
                    new SensorInfo("lhm:/lpc/fan/1", "lhm:/lpc", "System Fan #1", SensorKind.Fan, "RPM", "lhm", null),
                    new SensorInfo("lhm:/lpc/control/0", "lhm:/lpc", "Pump Fan", SensorKind.Control, "%", "lhm", null),
                    new SensorInfo("lhm:/lpc/voltage/0", "lhm:/lpc", "+12V", SensorKind.Voltage, "V", "lhm", 12),
                    new SensorInfo("lhm:/lpc/voltage/1", "lhm:/lpc", "CMOS Battery", SensorKind.Voltage, "V", "lhm", 3),
                ]));
            Read(1000, 70);
            Store.Customizations.Set("lhm:/cpu/2", new SensorOverride { Name = "My core", Scale = 1, Offset = 2 });

            Alerts.Alerts.Active.Add(new ActiveAlert(Store.SensorsById["lhm:/cpu/0"], AlertLevel.Critical, DateTime.Now));
            Alerts.Alerts.Log.Add(new AlertEvent(DateTime.Now, "CPU Package", "CPU", AlertLevel.Normal, AlertLevel.Critical, "97.0 °C (limit 95.0 °C)"));

            var summary = new RecordingSummary { Name = RecordingService.Unnamed, Start = DateTimeOffset.Now.AddMinutes(-25), End = DateTimeOffset.Now };
            Recordings.Items.Add(new RecordingRow(summary, summary.Name, "", "Peaks", "1 sensor past limits", HasAlerts: true));

            FillStability();
        }

        /// <summary>As if the store had a logbook.</summary>
        public void FillStability()
        {
            Stability.Days.Clear();
            Stability.WheaEvents.Clear();
            Stability.Crashes.Clear();
            Stability.HasData = true;
            Stability.Days.Add(new WheaDayRow("Tue, Dec 22", "1 corrected", HasFatal: false));
            Stability.WheaEvents.Add(new WheaRow("Tue, Dec 22, 9:14 PM", "Fatal", IsFatal: true, "Processor core", "Machine check", "Bank 0"));
            Stability.Crashes.Add(new CrashRow("Blue screen", "Tue, Dec 22", "CPU 97 °C", "A driver.", ["Stop code"], [new CrashSensorRow("CPU Package", "CPU", "97", "98", "40", "70")], null, "The last 5 minutes"));
        }

        /// <summary>One "Active now" row of each kind, until the status line's next second. After the look was chosen: that fills the list too.</summary>
        public void ShowEveryAlert()
        {
            WpfApp.Settle();
            Status.Alerts.Clear();
            var graph = new StatusAction(StatusActionKind.ShowGraph, "Show graph", "lhm:/cpu/0");
            Status.Alerts.Add(new StatusAlertItem(new StatusAlertRow("a", AlertLevel.Critical, "CPU package is 97 °C, critical from 95 °C.", "Since 9:12 PM.", new StatusAction(StatusActionKind.Silence, "Silence until it clears", "lhm:/cpu/0"), null) { Graph = graph }) { Hardware = "CPU" });
            Status.Alerts.Add(new StatusAlertItem(new StatusAlertRow("b", AlertLevel.Critical, "P-Core 5 is 97 °C, critical from 95 °C.", "Since 9:12 PM.", null, "Silenced until it clears")));
            Status.Alerts.Add(new StatusAlertItem(new StatusAlertRow("c", AlertLevel.Warning, "GPU hot spot is 96 °C, warns at 95.", "Warnings send no reminders.", graph, null)));
        }

        public void Read(long time, float temperature)
        {
            foreach (var sensor in Store.Sensors.ToList())
            {
                var value = sensor.Id switch
                {
                    "lhm:/lpc/fan/0" => 2910,
                    "lhm:/lpc/fan/1" => 0,
                    "lhm:/lpc/control/0" => 45,
                    "lhm:/lpc/voltage/0" => 11,
                    "lhm:/lpc/voltage/1" => 3.1f,
                    _ => temperature,
                };
                sensor.Update(value, value, value, time);
            }
        }

        /// <summary>Shows a page as the main window does, far off the screen; returns the binding errors.</summary>
        public IReadOnlyList<string> Show(string page, double width, Action<FrameworkElement> check)
        {
            using var errors = new BindingErrors();
            var content = new ContentControl { Content = _pages[page], Width = width, Height = 700 };
            content.Resources.MergedDictionaries.Add(
                (ResourceDictionary)Application.LoadComponent(new Uri("/SpaceDeck;component/Views/Pages/PageTemplates.xaml", UriKind.Relative)));
            var window = new Window
            {
                Content = content, SizeToContent = SizeToContent.WidthAndHeight, WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = -20000,
            };
            try
            {
                window.Show();
                WpfApp.Settle();
                check(content);
            }
            finally
            {
                window.Close();
            }

            return errors.Found;
        }

        public void Dispose()
        {
            _alertService.Dispose();
            _client.Dispose();
            AppSettings.UseDirectory(_previous);
            if (Directory.Exists(_folder))
            {
                Directory.Delete(_folder, recursive: true);
            }
        }
    }
}
