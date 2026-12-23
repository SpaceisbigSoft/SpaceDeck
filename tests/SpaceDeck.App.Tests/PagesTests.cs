using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SpaceDeck.App.Controls;
using SpaceDeck.App.Services;
using SpaceDeck.App.Themes;
using SpaceDeck.App.ViewModels;
using SpaceDeck.App.Views.Pages;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Customization;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;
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
            foreach (var width in new[] { 632, 1040 })
            {
                var errors = app.Show(page, width, content =>
                {
                    var isNew = Descendants(content).OfType<UserControl>().Any(c => c.GetType().Namespace == typeof(SensorsPage).Namespace);
                    Assert.Equal(newLook, isNew);
                });
                if (newLook)
                {
                    Assert.Empty(errors); // the classic pages are as they were
                }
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
            Assert.Contains(Descendants(content).OfType<SensorCell>(), c => c.Part == SensorPart.Detail && c.Text == "Fan · duty 45.0 % · if it stops"));
        app.Show("fans", 1040, content =>
            Assert.Contains(Descendants(content).OfType<SensorCell>(), c => c.Part == SensorPart.Detail && c.Text == "Fan"));
    });

    [Fact]
    public void ACell_SaysWhatThereIsInsteadOfAReading() => WpfApp.Run(() =>
    {
        using var app = new TestApp();
        app.Fill();
        var sensor = app.Store.SensorsById["lhm:/cpu/0"];
        string Say(SensorPart part) => SensorCell.Describe(sensor, part, MissingColumns.None).Text;

        Assert.Equal("no limit set", SensorCell.Describe(app.Store.SensorsById["lhm:/cpu/1"], SensorPart.Limit, MissingColumns.None).Text);
        app.Store.ShowSettling(false);
        for (var i = 0; i < 3; i++)
        {
            sensor.Update(null, 40, 90, 5000 + (i * 1000));
        }

        Assert.Equal("No reading", Say(SensorPart.Now));
        Assert.StartsWith("No reading since ", Say(SensorPart.Detail), StringComparison.Ordinal);
        Assert.Equal("90.0", Say(SensorPart.Highest));

        sensor.Update(97, 40, 97, 9000);
        Assert.Equal(AlertLevel.Critical, SensorCell.Describe(sensor, SensorPart.Name, MissingColumns.None).Level);
        Assert.Equal(("97.0 °C", false), (Say(SensorPart.Now), SensorCell.Describe(sensor, SensorPart.Now, MissingColumns.None).Muted));
    });

    [Fact]
    public void TheEmptyTable_NamesSearchAndFilter_AndClearsBoth() => WpfApp.Run(() =>
    {
        using var app = new TestApp();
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
    public void LimitsOfASensorThatIsGone_AreShownAndCanBeRemoved() => WpfApp.Run(() =>
    {
        using var app = new TestApp();
        app.Settings.AlertRules.Add(new AlertRule { SensorId = "lhm:/gpu-nvidia/0/temperature/0", WarningAbove = 80 });
        app.Fill();
        Assert.Equal("Waiting for the graphics card", app.Alerts.MissingRules.Single().Detail);
        app.Store.ShowSettling(false);
        Assert.Equal("Not found", app.Alerts.MissingRules.Single().Detail);

        app.Alerts.RemoveMissingCommand.Execute(app.Alerts.MissingRules.Single());
        Assert.Empty(app.Alerts.MissingRules);
        Assert.Empty(app.Settings.AlertRules);
    });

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
            var tray = (TrayService)RuntimeHelpers.GetUninitializedObject(typeof(TrayService)); // no icon on this PC; nothing here notifies
            _alertService = new AlertService(Store, Settings, tray, linker, phone);
            var recorder = new RecordingService(Store);
            var automation = new AutomationService(Settings, fans, Store, _alertService, recorder);
            var dashboards = new DashboardViewModel(Store, fans, new DashboardRepository(Path.Combine(_folder, "dashboards")), dialogs, Settings, linker);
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
                ["voltages"] = new VoltagesViewModel(Store, Sensors),
                ["history"] = new HistoryViewModel(Store, Settings, linker, dialogs, Recordings),
                ["recordings"] = Recordings,
                ["alerts"] = Alerts,
                ["automation"] = new AutomationViewModel(automation, fans, Store, dialogs),
                ["stability"] = Stability,
            };
        }

        public AppSettings Settings { get; }

        public SensorStore Store { get; }

        public StatusLineService Status { get; }

        public AlertsViewModel Alerts { get; }

        public SensorsViewModel Sensors { get; }

        public FansViewModel Fans { get; }

        public RecordingsViewModel Recordings { get; }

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
            WpfApp.Settle(); // the status line takes it over now; the rows below stay until its next second
            Status.Alerts.Clear();
            var graph = new StatusAction(StatusActionKind.ShowGraph, "Show graph", "lhm:/cpu/0");
            Status.Alerts.Add(new StatusAlertItem(new StatusAlertRow("a", AlertLevel.Critical, "CPU package is 97 °C, critical from 95.", "Since 9:12 PM.", graph with { Kind = StatusActionKind.Silence }, null)) { Hardware = "CPU" });
            Status.Alerts.Add(new StatusAlertItem(new StatusAlertRow("b", AlertLevel.Critical, "P-Core 5 is 97 °C, critical from 95.", "Since 9:12 PM.", null, "Silenced until it clears")));
            Status.Alerts.Add(new StatusAlertItem(new StatusAlertRow("c", AlertLevel.Warning, "GPU hot spot is 96 °C, warns at 95.", "Warnings send no reminders.", graph, null)));
            Alerts.Alerts.Log.Add(new AlertEvent(DateTime.Now, "CPU Package", "CPU", AlertLevel.Normal, AlertLevel.Critical, "97.0 °C (limit 95.0 °C)"));

            var summary = new RecordingSummary { Name = RecordingService.Unnamed, Start = DateTimeOffset.Now.AddMinutes(-25), End = DateTimeOffset.Now };
            Recordings.Items.Add(new RecordingRow(summary, summary.Name, "", "Peaks", "1 sensor past limits", HasAlerts: true));

            Stability.HasData = true;
            Stability.Days.Add(new WheaDayRow("Tue 22 Dec", "1 corrected", HasFatal: false));
            Stability.WheaEvents.Add(new WheaRow("Tue 22 Dec 21:14", "Fatal", IsFatal: true, "Processor core", "Machine check", "Bank 0"));
            Stability.Crashes.Add(new CrashRow("Blue screen", "Tue 22 Dec", "CPU 97 °C", "A driver.", ["Stop code"], [new CrashSensorRow("CPU Package", "CPU", "97", "98", "40", "70")], null, "The last 5 minutes"));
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
            var errors = new Errors();
            var source = PresentationTraceSources.DataBindingSource;
            PresentationTraceSources.Refresh();
            var level = source.Switch.Level;
            source.Switch.Level = SourceLevels.Error;
            source.Listeners.Add(errors);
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
                source.Listeners.Remove(errors);
                source.Switch.Level = level;
            }

            return errors.Messages;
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

    private sealed class Errors : TraceListener
    {
        public List<string> Messages { get; } = [];

        public override void Write(string? message)
        {
        }

        public override void WriteLine(string? message) => Messages.Add(message ?? "");
    }
}
