using System.IO;
using SpaceDeck.App.Services;
using SpaceDeck.App.ViewModels;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Protocol;

namespace SpaceDeck.App.Tests;

/// <summary>The setup checklist doesn't say "Everything is set up" while two programs may talk to one USB controller.</summary>
public sealed class DiagnosticsChecksTests : IDisposable
{
    private const string Title = "USB fan and cooler controllers";
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "SpaceDeck.App.Tests." + Guid.NewGuid().ToString("N"));
    private readonly string _previous = AppSettings.Directory;
    private readonly CollectorClient _client = new("SpaceDeck.App.Tests.None");

    public DiagnosticsChecksTests() => AppSettings.UseDirectory(_folder); // nothing may touch the real settings

    public void Dispose()
    {
        _client.Dispose();
        AppSettings.UseDirectory(_previous);
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private DiagnosticsViewModel Make(SensorStore store, AppSettings settings, FanProfileService fans) =>
        new(store, fans, settings, new DialogService(store, settings, fans), new ReplayRecorder(_client));

    [Fact]
    public void ReadingsThatStopped_AreAProblem_AndNoSourceIsCalledNormal() => WpfApp.Run(true, () =>
    {
        var settings = new AppSettings();
        var store = new SensorStore(_client, settings, new SensorCustomizationService());
        using var fans = new FanProfileService(settings);
        var page = Make(store, settings, fans);
        store.ConnectionState = ConnectionState.Connected;
        store.CollectorStatus = new CollectorStatusMessage(1000, true, true, false, 3600, true, true, "x", null) { CanRestartSensors = true };
        store.SourceStatuses = [new SourceStatusEntry("lhm", SourceStatus.Ok, null)];
        store.LastUpdate = DateTime.Now;
        page.Refresh();
        Assert.Contains(page.Checks, c => c.Detail == "Reading hardware normally.");

        store.StaleText = "No readings since 11:14 PM";
        store.IsStale = true;
        page.Refresh();
        var sensors = Assert.Single(page.Checks, c => c.Title == "Sensors");
        Assert.Equal((DiagnosticState.Error, "Restart sensors"), (sensors.State, sensors.ActionText));
        Assert.StartsWith("No readings since 11:14 PM. The collector is running but sends none.", sensors.Detail, StringComparison.Ordinal);
        Assert.StartsWith("No readings since 11:14 PM. ", page.Summary, StringComparison.Ordinal);
        Assert.DoesNotContain(page.Checks, c => c.Detail == "Reading hardware normally.");
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WithoutAProcessorTemperature_NotEverythingIsSetUp(bool newLook) => WpfApp.Run(newLook, () =>
    {
        var settings = new AppSettings();
        var store = new SensorStore(_client, settings, new SensorCustomizationService());
        using var fans = new FanProfileService(settings);
        var page = Make(store, settings, fans);
        store.ApplyCatalog(new SensorCatalog(1,
            [new HardwareInfo("cpu", "Core i9", HardwareKind.Cpu, null, "lhm"), new HardwareInfo("chip", "Nuvoton", HardwareKind.SuperIo, null, "lhm")],
            [
                new SensorInfo("cpu/t", "cpu", "CPU Package", SensorKind.Temperature, "°C", "lhm", null),
                new SensorInfo("chip/f", "chip", "Fan #1", SensorKind.Fan, "RPM", "lhm", null),
            ]));
        store.LastUpdate = DateTime.Now;
        page.Refresh();
        Assert.StartsWith("SpaceDeck works, but it can", Summary(page), StringComparison.Ordinal);
        Assert.Equal(DiagnosticState.Warning, page.Checks.Single(c => c.Title == "Processor temperature").State); // listed, but nothing is read

        store.SensorsById["chip/f"].Update(float.NaN, float.NaN, float.NaN, 1);
        page.Refresh();
        Assert.NotEqual(DiagnosticState.Ok, page.Checks.Single(c => c.Title == "Motherboard fans and voltages").State);

        store.SensorsById["cpu/t"].Update(50, 40, 60, 1);
        store.SensorsById["chip/f"].Update(0, 0, 0, 1); // a fan that stands still is read as well
        page.Refresh();
        Assert.Equal(DiagnosticState.Ok, page.Checks.Single(c => c.Title == "Processor temperature").State);
        Assert.Equal(DiagnosticState.Ok, page.Checks.Single(c => c.Title == "Motherboard fans and voltages").State);
        Assert.DoesNotContain("read", Summary(page), StringComparison.Ordinal);

        store.SourceStatuses = [new SourceStatusEntry("lhm", SourceStatus.Ok, "One memory module is missing.")];
        page.Refresh();
        Assert.Contains(page.Checks, c => c is { State: DiagnosticState.Info, Detail: "One memory module is missing." });
        Assert.NotEqual("Everything is set up.", Summary(page));

        store.SourceStatuses = [new SourceStatusEntry("lianli", SourceStatus.Error, "The cooler stopped answering 5 minutes ago.")];
        page.Refresh();
        Assert.StartsWith("SpaceDeck works, but it gets no readings from the cooler.", Summary(page), StringComparison.Ordinal);
    });

    /// <summary>The service lists the plugin's source on every PC. Only one that has, or had, such a cooler hears that it is missing.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WithoutALianLiCooler_NothingIsSaidAboutIt_AndEverythingCanBeSetUp(bool newLook) => WpfApp.Run(newLook, () =>
    {
        var settings = new AppSettings();
        var store = new SensorStore(_client, settings, new SensorCustomizationService());
        using var fans = new FanProfileService(settings);
        var page = Make(store, settings, fans);
        void Fill(int version, bool hasCooler)
        {
            store.ApplyCatalog(new SensorCatalog(version,
                [
                    new HardwareInfo("cpu", "AMD Ryzen 9 7950X", HardwareKind.Cpu, null, "lhm"), new HardwareInfo("chip", "Nuvoton", HardwareKind.SuperIo, null, "lhm"),
                    .. hasCooler ? new[] { new HardwareInfo("lianli:/LianLi/0", "Lian Li GA II LCD", HardwareKind.Cooler, null, "lianli") } : [],
                ],
                [
                    new SensorInfo("cpu/t", "cpu", "Core (Tctl/Tdie)", SensorKind.Temperature, "°C", "lhm", null),
                    new SensorInfo("chip/f", "chip", "Fan #1", SensorKind.Fan, "RPM", "lhm", null),
                    .. hasCooler ? new[] { new SensorInfo("lianli:/LianLi/0/temperature/0", "lianli:/LianLi/0", "Coolant", SensorKind.Temperature, "°C", "lianli", null) } : [],
                ]));
            store.SensorsById["cpu/t"].Update(50, 40, 60, 1);
            store.SensorsById["chip/f"].Update(900, 900, 900, 1);
            page.Refresh();
        }

        bool SaysPlugin() => page.Checks.Any(c => c.State == DiagnosticState.Warning && c.Detail.Contains("Lian Li plugin", StringComparison.Ordinal));
        store.LastUpdate = DateTime.Now;
        store.SourceStatuses = [new SourceStatusEntry("lhm", SourceStatus.Ok, null), new SourceStatusEntry("lianli", SourceStatus.DeviceNotFound, "FanControl's Lian Li plugin isn't connected")];
        Fill(1, hasCooler: false);
        Assert.False(SaysPlugin());
        Assert.Equal("Everything is set up.", Summary(page));

        Fill(2, hasCooler: true);
        Assert.True(SaysPlugin());
        Fill(3, hasCooler: false); // the service was restarted while FanControl is closed
        Assert.True(SaysPlugin());
        Assert.Equal("SpaceDeck works; a few things could be better.", Summary(page));
    });

    // Without the driver or the service on the PC of the tests an earlier line is a problem: look past it.
    private static string Summary(DiagnosticsViewModel page)
    {
        foreach (var check in page.Checks.Where(c => c.State == DiagnosticState.Error).ToList())
        {
            page.Checks.Remove(check);
        }

        return page.Summary;
    }

    [Fact]
    public void NewVersions_AreLookedForOnlyWhenAsked_AndTheVersionsAreInOneLine() => WpfApp.Run(true, () =>
    {
        var settings = new AppSettings { UpdateFeedUrl = "http://not.used" }; // refused before anything is sent
        var store = new SensorStore(_client, settings, new SensorCustomizationService());
        using var fans = new FanProfileService(settings);
        var updates = new UpdateService(settings, null!);
        var page = new DiagnosticsViewModel(store, fans, settings, new DialogService(store, settings, fans), new ReplayRecorder(_client), updates: updates);
        var about = new AboutViewModel(store, settings, updates);
        page.Refresh();
        var line = page.Checks.Single(c => c.Title == "New versions");
        Assert.Equal((DiagnosticState.Info, false), (line.State, settings.UpdateCheckEnabled));

        line.Action!.Execute(null);
        page.Refresh();
        Assert.True(settings.UpdateCheckEnabled && about.UpdateCheckEnabled);
        Assert.False(page.Checks.Single(c => c.Title == "New versions").HasAction);
        updates.ChecksDaily = false;
        var versions = page.Checks.Single(c => c.Title == "Versions");
        Assert.Contains($"SpaceDeck {DiagnosticsViewModel.AppVersion} · ", versions.Detail, StringComparison.Ordinal);
        Assert.Equal(DiagnosticState.Info, versions.State); // the service's version isn't known yet
        store.ServerVersion = "0.3.0";
        page.Refresh();
        Assert.Equal(DiagnosticState.Ok, page.Checks.Single(c => c.Title == "Versions").State);
    });

    [Fact]
    public void ConnectingAtAStart_IsANote_UntilItTakesTooLong() => WpfApp.Run(true, () =>
    {
        var settings = new AppSettings();
        var store = new SensorStore(_client, settings, new SensorCustomizationService()) { ConnectionState = ConnectionState.Connecting };
        using var fans = new FanProfileService(settings);
        var page = Make(store, settings, fans);
        DiagnosticState Connection()
        {
            page.Refresh();
            return page.Checks.Single(c => c.Title == "Connection").State;
        }

        Assert.Equal(DiagnosticState.Info, Connection());
        store.ConnectionProblem = "Another program answered.";
        Assert.Equal(DiagnosticState.Error, Connection());
        store.ConnectionProblem = null;
        page.StartedMs -= 61_000;
        Assert.Equal(DiagnosticState.Error, Connection());
    });

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, true)] // the conflict is the same there; only the way to the switch is missing
    public void UsbControllersBesideFanControl_AreAWarningWithItsSwitch(bool newLook, bool controllers, bool expected) => WpfApp.Run(newLook, () =>
    {
        var fanControl = Path.Combine(_folder, "FanControl");
        Directory.CreateDirectory(Path.Combine(fanControl, "Configurations"));
        File.WriteAllText(Path.Combine(fanControl, "FanControl.exe"), "");
        var settings = new AppSettings { FanControlExePath = Path.Combine(fanControl, "FanControl.exe") };
        var store = new SensorStore(_client, settings, new SensorCustomizationService());
        using var fans = new FanProfileService(settings);
        var checks = new DiagnosticsViewModel(store, fans, settings, new DialogService(store, settings, fans), new ReplayRecorder(_client));
        store.CollectorStatus = new CollectorStatusMessage(1000, true, true, controllers, 3600, true, true, "x", null);

        checks.Refresh();
        Assert.NotNull(fans.Install);
        var check = checks.Checks.SingleOrDefault(c => c.Title == Title);
        Assert.Equal(expected, check is not null);
        Assert.False(expected && checks.Summary == "Everything is set up.");
        if (check is not null)
        {
            Assert.Equal(DiagnosticState.Warning, check.State);
            Assert.EndsWith("Readings that come through SpaceDeck's Lian Li plugin stay.", check.Detail, StringComparison.Ordinal);
            Assert.Equal(newLook, check.HasAction);
            if (!newLook)
            {
                return;
            }

            var asked = 0;
            checks.ControllersSwitchWanted += () => asked++;
            check.Action!.Execute(null);
            Assert.Equal(1, asked);
        }
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhatIsSwitchedOff_IsOneNote(bool newLook) => WpfApp.Run(newLook, () =>
    {
        var settings = new AppSettings();
        var store = new SensorStore(_client, settings, new SensorCustomizationService());
        using var fans = new FanProfileService(settings);
        var page = Make(store, settings, fans);
        page.Refresh();
        Assert.DoesNotContain(page.Checks, c => c.Title == "Switched off"); // not known yet

        store.CollectorStatus = new CollectorStatusMessage(1000, true, false, true, 3600, true, true, "x", null, MemoryTemperaturesEnabled: false, GpuEnabled: true);
        page.Refresh();
        var line = Assert.Single(page.Checks, c => c.Title == "Switched off");
        Assert.Equal((DiagnosticState.Info, newLook), (line.State, line.HasAction));
        Assert.StartsWith("Not read because it is switched off: network adapters, memory temperatures.", line.Detail, StringComparison.Ordinal);
        if (newLook)
        {
            string? asked = null;
            page.GroupSwitchWanted += key => asked = key;
            line.Action!.Execute(null);
            Assert.Equal("group-network", asked);
        }
    });
}
