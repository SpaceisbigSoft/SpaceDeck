using System.Globalization;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Protocol;
using SpaceDeck.Core.Status;

namespace SpaceDeck.Core.Tests;

public class StatusPickerTests
{
    private static readonly DateTime Now = new(2026, 12, 22, 22, 42, 0);

    private static readonly StatusSensor Pump =
        new("lhm:/lpc/fan/1", "lhm:/lpc", "PRO Z790-A · NCT6687D", HardwareKind.SuperIo, SensorKind.Fan, "Pump Fan", "Pump Fan", 2910, false, null, true);

    private static StatusInput Input() => new()
    {
        Now = Now,
        Time = t => t.ToString("h:mm tt", CultureInfo.InvariantCulture),
        Culture = CultureInfo.InvariantCulture,
        HasReadings = true,
        IsConnected = true,
        Sensors = Many(270),
        CoolerRestart = new CoolerRestartMessage(CoolerRestartBlock.None),
    };

    [Fact]
    public void SettingsThatGoByAnotherReading_AreSaid_WithTheListBehindTheButton()
    {
        var report = StatusPicker.Pick(Input() with { Swapped = "RTX 4070 numbers its sensors differently." });
        Assert.Equal((StatusSeverity.Warning, "RTX 4070 numbers its sensors differently.", StatusActionKind.CheckSwap), (report.Line.Severity, report.Line.Text, report.Line.Action!.Kind));
        Assert.Equal(StatusActionKind.CheckSwap, Assert.Single(report.Alerts).Action!.Kind);
        Assert.Equal(new(StatusSeverity.Warning, "Check your settings"), report.Header); // not "All within limits": by which reading?
        Assert.Equal("1 warning", StatusPicker.Pick(Input() with { Swapped = "x", Alerts = [HotSpot()] }).Header.Text);
        Assert.Equal("Coolant: no reading", StatusPicker.Pick(Input() with { Swapped = "x", Sensors = [.. Many(3), .. LostCooler(null)] }).Header.Text);
    }

    /// <summary>What the user switched off isn't "not found": nothing has to be chosen in its place.</summary>
    [Fact]
    public void WhatIsSwitchedOff_IsNamedAsThat()
    {
        StatusMissing card = new("RTX 3060 Ti", "main", HardwareKind.Gpu) { SwitchedOff = "graphics cards" };
        var off = Input() with { Missing = [card, card with { DashboardId = "side" }], OpenDashboardId = "main" };
        Check(off, StatusSeverity.Info, "Not read, because graphics cards are switched off: RTX 3060 Ti.", "Show checks", "Switched off: RTX 3060 Ti");
        Assert.Equal("Not read, because graphics cards are switched off: RTX 3060 Ti.", Assert.Single(StatusPicker.Pick(off).Alerts).Text);
        Check(off with { IsSettling = true }, StatusSeverity.Info, "Not read, because graphics cards are switched off: RTX 3060 Ti.", "Show checks", "Switched off: RTX 3060 Ti"); // not waited for
        Check(off with { Alerts = [HotSpot()] }, StatusSeverity.Warning, "GPU hot spot is 96 °C, warns at 95 °C. Since 9:10 PM.", "Show graph", "1 warning"); // nothing is missing

        var drive = new StatusMissing("990 PRO temperature", "main") { SwitchedOff = "drives" };
        Check(off with { Missing = [card, drive] }, StatusSeverity.Info,
            "Not read, because graphics cards and drives are switched off: RTX 3060 Ti and 990 PRO temperature.", "Show checks", "2 switched off");

        // What is really gone goes first, with its own button; both are listed.
        var both = off with { Missing = [card, new("System Fan #5", "side")] };
        Check(both, StatusSeverity.Info, "Not found: System Fan #5.", "Show dashboard", "Not found: System Fan #5");
        Assert.Equal("side", StatusPicker.Pick(both).Line.Action!.DashboardId);
        Assert.Equal(2, StatusPicker.Pick(both).Alerts.Count);
    }

    private static DateTime At(int hour, int minute, int day = 22) => new(2026, 12, day, hour, minute, 0);

    private static List<StatusSensor> Many(int count, bool limits = true) =>
        [.. Enumerable.Range(0, count).Select(i => new StatusSensor($"s{i}", "lhm:/cpu", "Core i9", HardwareKind.Cpu, SensorKind.Load, $"Core {i}", $"Core {i}", 5, false, null, limits && i == 0))];

    private static StatusSensor Cooler(string name, SensorKind kind, DateTime? last) =>
        new("lianli:/LianLi/1/" + name, "lianli:/LianLi/1", "Lian Li Galahad II LCD", HardwareKind.Cooler, kind, name, name, null, true, last, false);

    private static List<StatusSensor> LostCooler(DateTime? last) =>
        [Cooler("Pump", SensorKind.Fan, last), Cooler("Coolant", SensorKind.Temperature, last), Cooler("Fan", SensorKind.Fan, last)];

    private static StatusAlert HotSpot(double value = 96) => new("hot", "GPU hot spot", SensorKind.Temperature, AlertLevel.Warning, value,
        new AlertRule { WarningAbove = 95, CriticalAbove = 105 }, At(21, 10));

    /// <summary>The sensor of <see cref="Package"/>.</summary>
    private static StatusSensor Processor => Many(1)[0] with { Id = "pkg", Kind = SensorKind.Temperature };

    private static StatusAlert Package() => new("pkg", "CPU package", SensorKind.Temperature, AlertLevel.Critical, 97,
        new AlertRule { WarningAbove = 85, CriticalAbove = 95 }, At(21, 12));

    private static void Check(StatusInput input, StatusSeverity severity, string text, string? button, string header)
    {
        var report = StatusPicker.Pick(input);
        Assert.Equal((severity, text, button), (report.Line.Severity, report.Line.Text, report.Line.Action?.Text));
        Assert.Equal(header, report.Header.Text);
    }

    [Fact]
    public void Calm_WhenEverySensorDelivers()
    {
        Check(Input(), StatusSeverity.Calm, "All 270 sensors reading, the one with a limit is within it.", null, "All within limits");
        Check(Input() with { Sensors = Many(270, limits: false) }, StatusSeverity.Calm, "All 270 sensors reading.", null, "All sensors reading");
    }

    /// <summary>A limit on a total without a value does nothing: never "all is well".</summary>
    [Fact]
    public void ACalculatedSensorWithoutItsInput_IsNamed()
    {
        var gone = new StatusBlocked("calc:x", "CPU + GPU power", ["GPU Power"], []);
        Check(Input() with { Blocked = [gone] }, StatusSeverity.Info,
            "CPU + GPU power has no value, so its limits and rules don’t work. Not found: GPU Power.", "Replace…", "CPU + GPU power: no value");
        var row = Assert.Single(StatusPicker.Pick(Input() with { Blocked = [gone] }).Alerts);
        Assert.Equal((AlertLevel.Normal, StatusActionKind.ReplaceInput, "calc:x"), (row.Level, row.Action!.Kind, row.Action.SensorId));

        Check(Input() with { Blocked = [gone with { NotFound = [], Silent = ["GPU Power"] }] }, StatusSeverity.Info,
            "CPU + GPU power has no value, so its limits and rules don’t work. No reading: GPU Power.", null, "CPU + GPU power: no value");
        Check(Input() with { Blocked = [gone with { NotFound = [], SwitchedOff = ["GPU Power"] }] }, StatusSeverity.Info,
            "CPU + GPU power has no value, so its limits and rules don’t work. Switched off: GPU Power.", "Show checks", "CPU + GPU power: no value"); // nothing to replace
        Check(Input() with { Blocked = [gone, gone with { SensorId = "calc:y" }] }, StatusSeverity.Info,
            "CPU + GPU power has no value, so its limits and rules don’t work. Not found: GPU Power.", "Replace…", "2 without a value");
        Assert.Empty(StatusPicker.Pick(Input() with { Blocked = [gone], IsSettling = true }).Alerts); // still waited for
        Assert.StartsWith("GPU hot spot is 96", StatusPicker.Pick(Input() with { Blocked = [gone], Alerts = [HotSpot()] }).Line.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void NewLimits_AreSaidWhileNothingIsWrong()
    {
        const string text = "New limits, warning and critical: coolant 45 and 50 °C.";
        Check(Input() with { NewLimits = text }, StatusSeverity.Info, text, "Show limits", "All within limits");
        Assert.StartsWith("GPU hot spot", StatusPicker.Pick(Input() with { NewLimits = text, Alerts = [HotSpot()] }).Line.Text, StringComparison.Ordinal);
        Assert.Empty(StatusPicker.Pick(Input() with { NewLimits = text }).Alerts);

        // A limit that doesn't work goes first; what isn't found, perhaps for good, is named along with the news.
        var gone = new StatusBlocked("calc:x", "Total", ["GPU Power"], ["CPU Power"]);
        Assert.EndsWith("Not found: GPU Power. No reading: CPU Power.", StatusPicker.Pick(Input() with { NewLimits = text, Blocked = [gone] }).Line.Text, StringComparison.Ordinal);
        Assert.Equal(text + " Not found: RTX 3060 Ti.", StatusPicker.Pick(Input() with { NewLimits = text, Missing = [new StatusMissing("RTX 3060 Ti", "main")] }).Line.Text);
    }

    [Fact]
    public void Calm_NotWithoutAnySensor() =>
        Check(Input() with { Sensors = [] }, StatusSeverity.Waiting, "No sensor has delivered a reading yet.", "Show checks", "Waiting for readings");

    [Fact]
    public void OneAlert()
    {
        Check(Input() with { Alerts = [HotSpot()] }, StatusSeverity.Warning,
            "GPU hot spot is 96 °C, warns at 95 °C. Since 9:10 PM.", "Show graph", "1 warning");
        Assert.Equal("hot", StatusPicker.Pick(Input() with { Alerts = [HotSpot()] }).Line.Action?.SensorId);
    }

    [Fact]
    public void SeveralAlerts_WorstFirstOthersCounted()
    {
        var core = Package() with { SensorId = "core", Name = "P-Core 5", Since = At(21, 13) };
        var input = Input() with { Alerts = [HotSpot(), core, Package()] };

        Check(input, StatusSeverity.Critical, "CPU package is 97 °C, critical from 95 °C. Since 9:12 PM. 2 more alerts.", "Show all", "2 critical, 1 warning");
        Assert.Equal(new StatusBadge(AlertLevel.Critical, "2 critical"), StatusPicker.Pick(input).Badge);
        Assert.Equal(new StatusBadge(AlertLevel.Warning, "1 warning"), StatusPicker.Pick(Input() with { Alerts = [HotSpot()] }).Badge);
        Assert.Null(StatusPicker.Pick(Input()).Badge);
    }

    [Fact]
    public void Since_HasTheDateWhenOlder()
    {
        Check(Input() with { Alerts = [HotSpot() with { Since = At(21, 14, day: 21) }] }, StatusSeverity.Warning,
            "GPU hot spot is 96 °C, warns at 95 °C. Since Dec 21, 9:14 PM.", "Show graph", "1 warning");
        Assert.Equal("Dec 31, 2025, 21:14", StatusNames.When(new(2025, 12, 31, 21, 14, 0), Now, t => t.ToString("HH:mm", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture));
    }

    [Theory]
    [InlineData(SensorKind.Voltage, 11.28, 12.6, 11.4, "Rail is 11.28 V, warns at or below 11.4 V.")]
    [InlineData(SensorKind.Voltage, 12.63, 12.6, 11.4, "Rail is 12.63 V, warns at 12.6 V.")]
    [InlineData(SensorKind.Fan, 0d, null, 1200d, "Rail is 0 RPM, warns at or below 1,200 RPM.")]
    [InlineData(SensorKind.Fan, 1200d, null, 1200d, "Rail is 1,200 RPM, warns at or below 1,200 RPM.")]
    [InlineData(SensorKind.Load, 91.4, 80d, null, "Rail is 91 %, warns at 80 %.")]
    public void Alert_NamesTheLimitItIsPast(SensorKind kind, double value, double? above, double? below, string text)
    {
        var alert = new StatusAlert("x", "Rail", kind, AlertLevel.Warning, value, new AlertRule { WarningAbove = above, WarningBelow = below }, At(21, 10));

        Assert.Equal(text, StatusPicker.Pick(Input() with { Alerts = [alert] }).Alerts[0].Text);
    }

    [Fact]
    public void Alert_InFahrenheit() =>
        Assert.Equal("GPU hot spot is 205 °F, warns at 203 °F.",
            StatusPicker.Pick(Input() with { Alerts = [HotSpot()], TemperatureUnit = TemperatureUnit.Fahrenheit }).Alerts[0].Text);

    [Fact]
    public void LostCooler_IsOneProblemWithThePumpFromTheMotherboard()
    {
        var input = Input() with { Sensors = [.. Many(3), Processor, .. LostCooler(At(22, 16)), Pump] };

        Check(input, StatusSeverity.Warning, "No coolant reading since 10:16 PM. The motherboard’s Pump Fan header reads 2,910 RPM.", "Fix…", "Coolant: no reading");
        Assert.True(StatusPicker.Pick(input).Line.Action?.IsRepair);
        Check(input with { Alerts = [HotSpot()] }, StatusSeverity.Warning,
            "No coolant reading since 10:16 PM. The motherboard’s Pump Fan header reads 2,910 RPM. Also 1 alert.", "Fix…", "1 warning, 1 missing");
        Check(input with { Alerts = [HotSpot(), Package()] }, StatusSeverity.Critical,
            "CPU package is 97 °C, critical from 95 °C. Since 9:12 PM. No coolant reading since 10:16 PM. 1 more problem.", "Show all", "1 critical, 1 warning, 1 missing");
    }

    /// <summary>"Fix…" only where the panel has something to offer.</summary>
    [Fact]
    public void LostCooler_WithoutARepair_HasNoFixButton()
    {
        string? Button(StatusInput input) => StatusPicker.Pick(input).Line.Action?.Text;
        var lost = Input() with { Sensors = LostCooler(At(22, 16)) };
        Assert.Equal("Fix…", Button(lost));
        Assert.Equal("Fix…", Button(lost with { CoolerRestart = new(CoolerRestartBlock.SilentTooShort) }));
        Assert.Equal("Fix…", Button(lost with { CoolerRestart = new(CoolerRestartBlock.TooSoon, CoolerRestartStage.StillNoAnswer) }));
        foreach (var block in new[] { CoolerRestartBlock.NoCooler, CoolerRestartBlock.Answering, CoolerRestartBlock.Unsupported })
        {
            Assert.Equal("Show checks", Button(lost with { CoolerRestart = new(block) }));
        }

        // Another maker's cooler, read by the service itself.
        var other = Input() with { Sensors = [.. LostCooler(At(22, 16)).Select(s => s with { HardwareId = "lhm:/aio/0" })] };
        Assert.Equal(("No coolant reading since 10:16 PM.", "Show checks"), (StatusPicker.Pick(other).Line.Text, Button(other)));

        // An older service sends no word of its own: its panel says "Update SpaceDeck's background service first."
        SourceStatusEntry silent = new("lianli", SourceStatus.Error, "The cooler stopped answering 5 minutes ago. Its temperature is off.");
        Assert.Equal("Fix…", Button(lost with { CoolerRestart = null, Sources = [silent] }));
        Assert.Equal("Show checks", Button(lost with { CoolerRestart = null }));
        Assert.Equal("Show checks", Button(Input() with { CoolerRestart = new(CoolerRestartBlock.NoCooler), Sources = [silent] }));
    }

    private static StatusAlert FullDrive(double value = 91) => new("drive", "Samsung 990 PRO used space", SensorKind.Load, value >= 90 ? AlertLevel.Critical : AlertLevel.Warning, value,
        new AlertRule { WarningAbove = 80, CriticalAbove = 90 }, At(21, 0)) { IsOnlyShown = true, IsSectionLimit = true, Raised = AlertLevel.Normal };

    /// <summary>A drive can be full for months: it is named only when there is nothing else to say.</summary>
    [Fact]
    public void AFullDrive_WaitsBehindEverythingElse()
    {
        var full = Input() with { Alerts = [FullDrive()] };
        Check(full, StatusSeverity.Critical, "Samsung 990 PRO used space is 91 %, critical from 90 %.", "Show graph", "1 critical");
        Check(full with { Sensors = [.. Many(3), .. LostCooler(At(22, 16)), Pump] }, StatusSeverity.Warning,
            "No coolant reading since 10:16 PM. The motherboard’s Pump Fan header reads 2,910 RPM. Also 1 alert.", "Fix…", "1 critical, 1 missing");
        Check(full with { Sources = [new("history", SourceStatus.Error, "disk full")] }, StatusSeverity.Critical,
            "History isn’t being saved to disk. Also 1 alert.", "Show checks", "1 critical");
        Check(full with { Alerts = [FullDrive(), HotSpot()] }, StatusSeverity.Warning,
            "GPU hot spot is 96 °C, warns at 95 °C. Since 9:10 PM. 1 more alert.", "Show all", "1 critical, 1 warning");
        Check(full with { Alerts = [FullDrive(), HotSpot(94) with { IsHeld = true, Raised = AlertLevel.Warning }] }, StatusSeverity.Info,
            "GPU hot spot is back at 94 °C, warns at 95 °C. Its alert ends once it is clearly back. Also 1 alert.", "Show graph", "1 critical");

        var warm = Input() with { Alerts = [FullDrive(81)] };
        Check(warm with { Recording = ("Heaven", At(21, 40)) }, StatusSeverity.Info, "Recording “Heaven” since 9:40 PM. Also 1 alert.", "Stop recording", "1 warning");
        Check(warm with { RulesPaused = true }, StatusSeverity.Info, "Automatic fan switching is paused. Also 1 alert.", "Resume", "1 warning");
        Check(warm with { Missing = [new("RTX 3060 Ti", "main")] }, StatusSeverity.Info, "Not found: RTX 3060 Ti. Also 1 alert.", "Show dashboard", "1 warning, 1 missing");
        Check(warm with { IsSettling = true, Missing = [new("RTX 3060 Ti", "main")] }, StatusSeverity.Waiting, "Waiting for RTX 3060 Ti. Also 1 alert.", null, "1 warning");
        Check(warm with { ServiceAge = -1 }, StatusSeverity.Warning, "Samsung 990 PRO used space is 81 %, warns at 80 %.", "Show graph", "1 warning");
        Assert.Equal("Sends no notifications.", Assert.Single(StatusPicker.Pick(warm).Alerts).Detail);
        Check(Input() with { Alerts = [FullDrive(79) with { IsHeld = true }], RulesPaused = true }, StatusSeverity.Info,
            "Automatic fan switching is paused.", "Resume", "Back within limits");
    }

    [Fact]
    public void LostCooler_NamesTheHeader_AsTheRestartPanelDoes_NotAPumpThatRuns()
    {
        var text = StatusPicker.Pick(Input() with { Sensors = [.. LostCooler(At(22, 16)), Pump with { Name = "Rear fan", Value = 1800 }] }).Line.Text;
        Assert.Equal("No coolant reading since 10:16 PM. The motherboard’s Pump Fan header reads 1,800 RPM.", text);
    }

    [Fact]
    public void LostCooler_SaysNothingAboutAPumpItCannotSee()
    {
        // The cooler's own pump speed, a header that stopped too, one that reads 0 RPM, and none at all.
        var ownPump = Cooler("Pump", SensorKind.Fan, null) with { HardwareId = "lianli:/LianLi/2", Value = 3000, IsLost = false };
        foreach (var pump in new StatusSensor[] { ownPump, Pump with { Value = null }, Pump with { Value = 0 }, Many(1)[0] })
        {
            Assert.Equal("No coolant reading since 10:16 PM.",
                StatusPicker.Pick(Input() with { Sensors = [.. LostCooler(At(22, 16)), pump] }).Line.Text);
        }

        Assert.Equal("No coolant reading.", StatusPicker.Pick(Input() with { Sensors = LostCooler(null) }).Line.Text);
    }

    [Fact]
    public void LostReadings_OfOtherHardware()
    {
        var sensors = Many(3);
        sensors[1] = sensors[1] with { IsLost = true, Value = null, LastReading = At(21, 0), Name = "CPU package" };
        Check(Input() with { Sensors = sensors }, StatusSeverity.Warning, "No CPU package reading since 9:00 PM.", "Show checks", "CPU package: no reading");

        sensors[2] = sensors[1] with { Id = "s2" };
        Check(Input() with { Sensors = sensors }, StatusSeverity.Warning, "No reading from 2 sensors of Core i9 since 9:00 PM.", "Show checks", "CPU: no readings");

        sensors[0] = sensors[1] with { Id = "s0" };
        Check(Input() with { Sensors = sensors }, StatusSeverity.Warning, "No readings from Core i9 since 9:00 PM.", "Show checks", "CPU: no readings");
    }

    [Fact]
    public void LostReadingWithAnAlert_IsCountedOnce()
    {
        var sensors = Many(2);
        sensors[1] = sensors[1] with { Id = "pkg", IsLost = true, Value = null, LastReading = At(21, 20) };

        Check(Input() with { Sensors = sensors, Alerts = [Package() with { IsLost = true, LastReading = At(21, 20) }] }, StatusSeverity.Critical,
            "No CPU package reading since 9:20 PM. It was 97 °C, critical from 95 °C.", "Show graph", "1 critical");
    }

    [Theory]
    [InlineData(false, StatusService.Stopped, "SpaceDeck’s background service has stopped.", "Start service")]
    [InlineData(false, StatusService.NotInstalled, "SpaceDeck’s background service isn’t installed.", "Show checks")]
    [InlineData(false, StatusService.Running, "SpaceDeck’s background service isn’t answering.", "Show checks")]
    [InlineData(true, StatusService.Unknown, "SpaceDeck’s background service is running but sends none.", "Show checks")]
    public void NoReadings_GoBeforeEverything(bool connected, StatusService service, string why, string button) =>
        Check(Input() with { IsStale = true, StaleSince = At(21, 14), IsConnected = connected, Service = service, Alerts = [Package()], Storage = "x" },
            StatusSeverity.Critical, $"No readings since 9:14 PM. {why}", button, "No readings since 9:14 PM");

    [Fact]
    public void ALostConnectionAloneChangesNothing() =>
        Check(Input() with { IsConnected = false, Service = StatusService.Stopped }, StatusSeverity.Calm,
            "All 270 sensors reading, the one with a limit is within it.", null, "All within limits");

    [Fact]
    public void Starting()
    {
        var starting = Input() with { HasReadings = false, IsConnected = false, Sensors = [], Service = StatusService.Running };
        Check(starting, StatusSeverity.Waiting, "Starting: waiting for the first readings.", null, "Waiting for readings");
        Check(starting with { WaitingFor = StatusPicker.StartTakes }, StatusSeverity.Critical,
            "No readings. SpaceDeck’s background service isn’t answering.", "Show checks", "No readings");
        Check(starting with { Service = StatusService.Stopped }, StatusSeverity.Critical,
            "No readings. SpaceDeck’s background service isn’t running.", "Start service", "No readings");
        Check(starting with { Service = StatusService.Stopped, StartProblem = "The administrator prompt was canceled." }, StatusSeverity.Critical,
            "No readings. SpaceDeck’s background service didn’t start: The administrator prompt was canceled.", "Start service", "No readings");
    }

    [Fact]
    public void Replay_IsAboutAnotherPc()
    {
        Check(Input() with { Replay = "crash.csv", Alerts = [Package()] }, StatusSeverity.Info,
            "Replay of crash.csv: recorded readings, not this PC.", null, "Replay, not this PC");
        Check(Input() with { Replay = "crash.csv", HasReadings = false }, StatusSeverity.Waiting, "Starting the replay.", null, "Waiting for readings");
    }

    [Fact]
    public void Information_OnlyWithoutProblems()
    {
        var paused = Input() with { RulesPaused = true };
        Check(paused, StatusSeverity.Info, "Automatic fan switching is paused.", "Resume", "All within limits");
        Check(paused with { PausedUntil = At(23, 30) }, StatusSeverity.Info, "Automatic fan switching is paused until 11:30 PM.", "Resume", "All within limits");
        Check(paused with { Recording = ("Heaven", At(21, 40)) }, StatusSeverity.Info, "Recording “Heaven” since 9:40 PM.", "Stop recording", "All within limits");
        Check(paused with { Alerts = [HotSpot()] }, StatusSeverity.Warning, "GPU hot spot is 96 °C, warns at 95 °C. Since 9:10 PM.", "Show graph", "1 warning");
        Check(Input() with { ServiceAge = -1 }, StatusSeverity.Info,
            "SpaceDeck’s background service is older than the app, so some features are off.", "Show checks", "All within limits");
    }

    [Fact]
    public void Sources()
    {
        var pawnIo = Input() with { Sources = [new("lhm", SourceStatus.DriverMissing, "PawnIO driver not found. Install it from https://pawnio.eu.")] };
        Check(pawnIo, StatusSeverity.Critical, "The PawnIO driver isn’t installed, so motherboard and CPU readings are missing.", "Get PawnIO", "Some readings missing");
        Check(Input() with { Sources = [new("lhm", SourceStatus.DriverMissing, "PawnIO driver is installed but Stopped.")] }, StatusSeverity.Critical,
            "The PawnIO driver isn’t running, so motherboard and CPU readings are missing.", "Show checks", "Some readings missing");
        Check(Input() with { Sources = [new("history", SourceStatus.Error, "History isn't being saved to disk: full")] }, StatusSeverity.Critical,
            "History isn’t being saved to disk.", "Show checks", "All within limits");

        // The plugin says the same as the lost coolant; without that it speaks for itself.
        SourceStatusEntry plugin = new("lianli", SourceStatus.Error, "The cooler stopped answering 5 minutes ago.");
        Check(Input() with { Sources = [plugin], Sensors = LostCooler(At(22, 16)) }, StatusSeverity.Warning,
            "No coolant reading since 10:16 PM.", "Fix…", "Coolant: no reading");
        Check(Input() with { Sources = [plugin] }, StatusSeverity.Critical, plugin.Message!, "Fix…", "Some readings missing");
    }

    /// <summary>As the classic notice bar: errors and a missing driver critical, before warnings; the rest information.</summary>
    [Fact]
    public void Sources_KeepTheirSeverityFromTheNoticeBar()
    {
        SourceStatusEntry driver = new("lhm", SourceStatus.DriverMissing, "PawnIO driver not found.");
        Check(Input() with { Sources = [driver], Alerts = [HotSpot()] }, StatusSeverity.Critical,
            "The PawnIO driver isn’t installed, so motherboard and CPU readings are missing. Also 1 alert.", "Get PawnIO", "Some readings missing");
        Check(Input() with { Sources = [driver], Alerts = [Package()] }, StatusSeverity.Critical,
            "CPU package is 97 °C, critical from 95 °C. Since 9:12 PM. 1 more problem.", "Show all", "1 critical");
        Check(Input() with { Sources = [new("lhm", SourceStatus.NotElevated, "Not running as administrator.")] }, StatusSeverity.Info,
            "The background service doesn’t run as administrator, so motherboard, CPU and memory readings are missing.", "Show checks", "Some readings missing");
        Check(Input() with { Sources = [new("lianli", SourceStatus.DeviceNotFound, "FanControl isn't running.")] }, StatusSeverity.Info,
            "FanControl isn’t running.", "Show checks", "Some readings missing");
    }

    /// <summary>What a source says for the log never reaches the status line.</summary>
    [Theory]
    [InlineData("gpu", "The GPU reader crashed (exit code 0xC0000005); it restarts in 5 s. GPU sensors read blank until then.", "The graphics card can’t be read right now. SpaceDeck keeps trying.")]
    [InlineData("gpu", "The GPU's values stopped changing (its driver may have stopped answering), so they read blank. Try \"Restart sensors\" in Diagnostics; if that doesn't help, restart the PC.",
        "The graphics card’s readings stopped changing, so none are shown. Restarting the sensors can help.")]
    [InlineData("lhm", "LibreHardwareMonitor failed to open: Access is denied.", "The PC’s sensors can’t be read right now.")]
    [InlineData("collector", "The collector stopped unexpectedly 5 times in 10 minutes.", "SpaceDeck’s background service keeps stopping. Restarting the PC may help.")]
    [InlineData("new", "0x80070005", "Sensor source “new” has a problem.")]
    public void ASourcesProblem_InPlainWords(string source, string message, string text) =>
        Assert.Equal(text, StatusPicker.Pick(Input() with { Sources = [new(source, SourceStatus.Error, message)] }).Line.Text);

    private static List<StatusSensor> Silent(HardwareKind kind, string name, int count = 2) =>
        [.. Enumerable.Range(0, count).Select(i => new StatusSensor($"x{i}", "lhm:/x/0", name, kind, SensorKind.Load, $"Load {i}", $"Load {i}", null, true, At(21, 0), i == 0))];

    /// <summary>Devices that may sleep or be switched off don't warn; the others do.</summary>
    [Theory]
    [InlineData(HardwareKind.Storage, "No readings from Device 1 since 9:00 PM. It may be asleep.", "Drive: no readings")]
    [InlineData(HardwareKind.Gpu, "No readings from Device 1 since 9:00 PM. It may be switched off to save power.", "GPU: no readings")]
    [InlineData(HardwareKind.Network, "No readings from Device 1 since 9:00 PM.", "Network: no readings")]
    [InlineData(HardwareKind.Battery, "No readings from Device 1 since 9:00 PM.", "1 missing")]
    [InlineData(HardwareKind.Other, "No readings from Device 1 since 9:00 PM.", "1 missing")]
    public void ADeviceThatMaySleep_IsNoWarning(HardwareKind kind, string text, string header)
    {
        var input = Input() with { Sensors = [.. Many(3), .. Silent(kind, "Device 1")] };
        Check(input, StatusSeverity.Info, text, null, header);
        Assert.Equal(StatusSeverity.Info, StatusPicker.Pick(input).Header.Severity);

        // Nor does it hide or count towards what is really wrong.
        Check(input with { Alerts = [HotSpot()] }, StatusSeverity.Warning, "GPU hot spot is 96 °C, warns at 95 °C. Since 9:10 PM.", "Show graph", "1 warning");
    }

    [Theory]
    [InlineData(HardwareKind.Cpu)]
    [InlineData(HardwareKind.Motherboard)]
    [InlineData(HardwareKind.SuperIo)]
    [InlineData(HardwareKind.Memory)]
    [InlineData(HardwareKind.Cooler)]
    public void ADeviceThatNeverSleeps_Warns(HardwareKind kind)
    {
        var report = StatusPicker.Pick(Input() with { Sensors = [.. Many(3), .. Silent(kind, "Device 1")] });
        Assert.Equal((StatusSeverity.Warning, StatusSeverity.Warning), (report.Line.Severity, report.Header.Severity));
    }

    [Fact]
    public void TheCollectorsWordDecides()
    {
        // The reader of the graphics cards has a problem: the card isn't just asleep.
        SourceStatusEntry reader = new("gpu", SourceStatus.Error, "The GPU values stopped changing.");
        Check(Input() with { Sensors = [.. Many(3), .. Silent(HardwareKind.Gpu, "RTX")], Sources = [reader] }, StatusSeverity.Warning,
            "No readings from RTX since 9:00 PM.", "Show checks", "GPU: no readings");

        // FanControl was closed: the cooler is fine.
        SourceStatusEntry closed = new("lianli", SourceStatus.DeviceNotFound, "FanControl isn't running.");
        Check(Input() with { Sensors = [.. LostCooler(At(22, 16)), Pump], Sources = [closed] }, StatusSeverity.Info,
            "No coolant reading since 10:16 PM. The motherboard’s Pump Fan header reads 2,910 RPM.", "Show checks", "Coolant: no reading");
    }

    [Fact]
    public void AfterAStartOrWake_NothingIsMissingYet()
    {
        var input = Input() with { IsSettling = true, Sensors = [.. Many(3), .. Silent(HardwareKind.Cpu, "Intel Core i9-14900K")], Missing = [new("RTX 3060 Ti", "main")] };
        Check(input, StatusSeverity.Waiting, "Waiting for Core i9-14900K and RTX 3060 Ti.", null, "Waiting for readings");
        Check(Input() with { IsSettling = true }, StatusSeverity.Calm, "All 270 sensors reading, the one with a limit is within it.", null, "All within limits");
        Check(input with { Alerts = [HotSpot()] }, StatusSeverity.Warning, "GPU hot spot is 96 °C, warns at 95 °C. Since 9:10 PM.", "Show graph", "1 warning");
    }

    [Fact]
    public void WhatIsNotFound_BlocksTheCalmLineAndIsNamed()
    {
        var one = Input() with { Missing = [new("RTX 3060 Ti", "side"), new("RTX 3060 Ti", "main")] };
        Check(one, StatusSeverity.Info, "Not found: RTX 3060 Ti.", "Show dashboard", "Not found: RTX 3060 Ti");
        Assert.Equal("side", StatusPicker.Pick(one).Line.Action?.DashboardId);
        Check(one with { Missing = [.. one.Missing, new("System Fan #5", "main")] }, StatusSeverity.Info,
            "Not found: RTX 3060 Ti and System Fan #5.", "Show dashboard", "2 not found");
        Check(one with { Missing = [.. one.Missing, new("System Fan #5", "main"), new("a", "main"), new("b", "main")] }, StatusSeverity.Info,
            "Not found: RTX 3060 Ti, System Fan #5 and 2 more.", "Show dashboard", "4 not found");

        // While that dashboard is open there is no button to it; from another dashboard there is.
        Check(one with { OpenDashboardId = "main" }, StatusSeverity.Info, "Not found: RTX 3060 Ti.", null, "Not found: RTX 3060 Ti");
        var card = one with { Missing = [new("System Fan #5", "main"), new("RTX 3060 Ti", "main", HardwareKind.Gpu)], OpenDashboardId = "main" };
        Check(card, StatusSeverity.Info, "Not found: System Fan #5 and RTX 3060 Ti.", "Choose card…", "2 not found"); // another one is there to choose
        Assert.Equal((StatusActionKind.ChooseDevice, "main", true), (StatusPicker.Pick(card).Line.Action!.Kind, StatusPicker.Pick(card).Line.Action!.DashboardId, StatusPicker.Pick(card).Line.Action!.LeadsToAPage));
        Check(card with { Missing = [new("Ryzen 5 7600", "main", HardwareKind.Cpu)] }, StatusSeverity.Info, "Not found: Ryzen 5 7600.", "Choose processor…", "Not found: Ryzen 5 7600");
        Check(card with { OpenDashboardId = "other" }, StatusSeverity.Info, "Not found: System Fan #5 and RTX 3060 Ti.", "Show dashboard", "2 not found");
        Check(one with { OpenDashboardId = "other" }, StatusSeverity.Info, "Not found: RTX 3060 Ti.", "Show dashboard", "Not found: RTX 3060 Ti");

        // Named also behind what the user started himself, and counted beside alerts.
        Check(one with { Recording = ("Heaven", At(21, 40)) }, StatusSeverity.Info,
            "Recording “Heaven” since 9:40 PM. Not found: RTX 3060 Ti.", "Stop recording", "Not found: RTX 3060 Ti");
        Check(one with { Alerts = [HotSpot()] }, StatusSeverity.Warning, "GPU hot spot is 96 °C, warns at 95 °C. Since 9:10 PM.", "Show graph", "1 warning, 1 missing");
    }

    private static StatusMissing Card(string tile, string dashboard = "main", HardwareKind? another = null, bool whole = true) =>
        new("RTX 3060 Ti", dashboard, another) { TileId = tile, CardId = "gpu/0", IsWholeTile = whole };

    /// <summary>A card that vanishes by itself is a fault worth seeing; everything else that is gone stays information.</summary>
    [Fact]
    public void AGoneGraphicsCard_IsAWarning_WithTheButtonsForAllItsTiles()
    {
        const string text = "Graphics card not found: RTX 3060 Ti. ";
        var one = Input() with { OpenDashboardId = "main", Missing = [Card("a"), Card("b"), Card("b"), Card("c", "side")] };
        Check(one, StatusSeverity.Warning, text + "2 tiles have no readings.", "Remove its tiles…", "Not found: RTX 3060 Ti"); // no other card in the PC
        var report = StatusPicker.Pick(one);
        Assert.Null(report.Line.Second);
        Assert.Equal((StatusActionKind.RemoveTiles, "main", "gpu/0", true), (report.Line.Action!.Kind, report.Line.Action.DashboardId, report.Line.Action.Device, report.Line.Action.LeadsToAPage));
        Assert.Equal((StatusSeverity.Warning, null), (report.Header.Severity, report.Badge)); // no badge: it is no alert
        Assert.Equal((StatusSeverity.Warning, report.Line.Text), (Assert.Single(report.Alerts).Mark, report.Alerts[0].Text));

        report = StatusPicker.Pick(one with { Missing = [Card("a", another: HardwareKind.Gpu)] });
        Assert.Equal(text + "1 tile has no readings.", report.Line.Text);
        Assert.Equal((StatusActionKind.ChooseDevice, "Choose card…", "gpu/0"), (report.Line.Action!.Kind, report.Line.Action.Text, report.Line.Action.Device));
        Assert.Equal("Remove its tiles…", report.Line.Second?.Text);
        Assert.Equal("RTX 3060 Ti not found. 1 tile empty.", report.Line.ShortText);

        // From another page or dashboard: all of them, and the way there.
        Check(one with { OpenDashboardId = null }, StatusSeverity.Warning, text + "3 tiles have no readings.", "Show dashboard", "Not found: RTX 3060 Ti");

        // To where they can be removed, not to a tile that shows others too.
        var elsewhere = StatusPicker.Pick(one with { OpenDashboardId = null, Missing = [Card("a", "mixed", whole: false), Card("b", "side")] });
        Assert.Equal((StatusActionKind.ShowDashboard, "side"), (elsewhere.Line.Action!.Kind, elsewhere.Line.Action.DashboardId));

        // Tiles that show others too are never removed.
        Check(one with { Missing = [Card("a", whole: false)] }, StatusSeverity.Warning, text + "Readings are missing in 1 tile. Change that in “Edit layout”.", null, "Not found: RTX 3060 Ti");

        // Another thing that is gone keeps its line, behind it.
        var fan = one with { Missing = [.. one.Missing, new("System Fan #5", "main")] };
        Check(fan, StatusSeverity.Warning, text + "2 tiles have no readings.", "Remove its tiles…", "2 not found");
        Assert.Equal([StatusSeverity.Warning, StatusSeverity.Info], StatusPicker.Pick(fan).Alerts.Select(a => a.Mark));
        Assert.Equal("Not found: System Fan #5.", StatusPicker.Pick(fan).Alerts[1].Text);
    }

    [Fact]
    public void AGoneGraphicsCard_IsOnlyNamedBehindAnAlert()
    {
        var gone = Input() with { OpenDashboardId = "main", Missing = [Card("a")] };
        var returned = HotSpot(94) with { IsHeld = true, Raised = AlertLevel.Warning };
        foreach (var alerts in new StatusAlert[][] { [Package()], [HotSpot()], [Package(), HotSpot()], [returned], [HotSpot(), returned] })
        {
            // The line and button there would be without the card; that line is also what stays where there is little room.
            var (alone, line) = (StatusPicker.Pick(gone with { Missing = [], Alerts = alerts }).Line, StatusPicker.Pick(gone with { Alerts = alerts }).Line);
            Assert.Equal(alone with { Text = alone.Text + " Graphics card not found: RTX 3060 Ti.", ShortText = alone.Text }, line);
        }

        Check(gone with { Alerts = [HotSpot()] }, StatusSeverity.Warning,
            "GPU hot spot is 96 °C, warns at 95 °C. Since 9:10 PM. Graphics card not found: RTX 3060 Ti.", "Show graph", "1 warning, 1 missing");
        Assert.Equal(2, StatusPicker.Pick(gone with { Alerts = [HotSpot()] }).Alerts.Count); // the card keeps its row and button

        // A full drive stays so for months too: behind the card, as behind everything that isn't found.
        Check(gone with { Alerts = [FullDrive()] }, StatusSeverity.Warning, "Graphics card not found: RTX 3060 Ti. 1 tile has no readings. Also 1 alert.", "Remove its tiles…", "1 critical, 1 missing");
        Check(gone with { Swapped = "Settings go by another reading." }, StatusSeverity.Warning,
            "Settings go by another reading. 1 more problem.", "Check…", "Check your settings");
    }

    /// <summary>It can stay away for months: the way to stop a recording or to resume the rules is never behind it.</summary>
    [Fact]
    public void AGoneGraphicsCard_IsNamedBehindWhatTheUserStarted()
    {
        var gone = Input() with { OpenDashboardId = "main", Missing = [Card("a")] };
        const string also = " Graphics card not found: RTX 3060 Ti.", header = "Not found: RTX 3060 Ti";
        var recording = gone with { Recording = ("Heaven", At(21, 40)) };
        Check(recording, StatusSeverity.Info, "Recording “Heaven” since 9:40 PM." + also, "Stop recording", header);
        Assert.Equal(StatusSeverity.Warning, StatusPicker.Pick(recording).Header.Severity);
        Assert.Equal("Remove its tiles…", Assert.Single(StatusPicker.Pick(recording).Alerts).Action?.Text);
        Check(gone with { RulesPaused = true }, StatusSeverity.Info, "Automatic fan switching is paused." + also, "Resume", header);
        Check(gone with { NewLimits = "2 new limits." }, StatusSeverity.Info, "2 new limits." + also, "Show limits", header);

        // What is worse still goes first.
        Assert.Equal(StatusSeverity.Critical, StatusPicker.Pick(recording with { Alerts = [Package()] }).Line.Severity);
        Assert.StartsWith("Settings", StatusPicker.Pick(recording with { Swapped = "Settings go by another reading." }).Line.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void OfTwoGoneGraphicsCards_TheOneOnTheOpenDashboardComesFirst()
    {
        var other = new StatusMissing("GT 1030", "side") { TileId = "x", CardId = "gpu/1", IsWholeTile = true };
        var input = Input() with { OpenDashboardId = "main", Missing = [other, Card("a")] };
        Check(input, StatusSeverity.Warning, "Graphics card not found: RTX 3060 Ti. 1 tile has no readings. 1 more problem.", "Remove its tiles…", "2 not found");
        Check(input with { OpenDashboardId = "side" }, StatusSeverity.Warning, "Graphics card not found: GT 1030. 1 tile has no readings. 1 more problem.", "Remove its tiles…", "2 not found");

        // Two of the same model are two.
        var twins = StatusPicker.Pick(input with { Missing = [Card("a"), Card("b") with { CardId = "gpu/1" }] });
        Assert.Equal(2, twins.Alerts.Count);
        Assert.Equal(["gpu/0", "gpu/1"], twins.Alerts.Select(a => a.Action?.Device));
    }

    [Fact]
    public void AGraphicsCardThatIsLateSwitchedOffOrOutForAMoment_IsNoWarning()
    {
        var gone = Input() with { OpenDashboardId = "main", Missing = [Card("a")] };
        Check(gone with { IsSettling = true }, StatusSeverity.Waiting, "Waiting for RTX 3060 Ti.", null, "Waiting for readings");
        Check(gone with { Missing = [Card("a") with { SwitchedOff = "graphics cards" }] }, StatusSeverity.Info,
            "Not read, because graphics cards are switched off: RTX 3060 Ti.", "Show checks", "Switched off: RTX 3060 Ti");
        var moment = gone with { Missing = [Card("a") with { IsJustGone = true }] };
        Check(moment, StatusSeverity.Info, "Not found: RTX 3060 Ti.", null, "Not found: RTX 3060 Ti");
        Assert.Equal(StatusSeverity.Info, StatusPicker.Pick(moment).Header.Severity);
    }

    [Fact]
    public void AlertRows()
    {
        var alerts = StatusPicker.Pick(Input() with { Alerts = [HotSpot(), Package() with { SensorId = "p5", Name = "P-Core 5", IsSilenced = true, Since = At(21, 13) }, Package()] }).Alerts;

        Assert.Equal(
            [
                new("pkg", AlertLevel.Critical, "CPU package is 97 °C, critical from 95 °C.", "Since 9:12 PM. Silencing stops reminders. The mark stays.",
                    new(StatusActionKind.Silence, "Silence until it clears", "pkg"), null) { Since = "Since 9:12 PM.", Graph = new(StatusActionKind.ShowGraph, "Show graph", "pkg") },
                new("p5", AlertLevel.Critical, "P-Core 5 is 97 °C, critical from 95 °C.", "Since 9:13 PM.", null, "Silenced until it clears") { Since = "Since 9:13 PM.", Graph = new(StatusActionKind.ShowGraph, "Show graph", "p5") },
                new("hot", AlertLevel.Warning, "GPU hot spot is 96 °C, warns at 95 °C.", "Since 9:10 PM. Warnings send no reminders.",
                    new(StatusActionKind.ShowGraph, "Show graph", "hot"), null) { Since = "Since 9:10 PM." },
            ],
            alerts);
    }

    [Fact]
    public void AlertRow_MonitoringStopped()
    {
        var stopped = new StatusAlert("app:monitoring", "Monitoring stopped", SensorKind.Other, AlertLevel.Critical, null, null, At(21, 15), IsMonitoring: true);
        var row = StatusPicker.Pick(Input() with { IsStale = true, StaleSince = At(21, 14), Alerts = [stopped] }).Alerts[0];

        Assert.Equal("No readings since 9:14 PM.", row.Text);
        Assert.Equal("Silencing stops reminders. The mark stays.", row.Detail);
        Assert.Equal(StatusSeverity.Calm, StatusPicker.Pick(Input() with { Alerts = [stopped] }).Line.Severity);
    }

    /// <summary>"Show all" leads here: what the line counts must be in the list, with its button.</summary>
    [Fact]
    public void ShowAll_ListsEveryProblemWithItsButton()
    {
        var input = Input() with
        {
            Sensors = [.. Many(3), Processor, .. LostCooler(At(22, 16)), Pump],
            Alerts = [HotSpot(), Package()],
            Missing = [new("RTX 3060 Ti", "main")],
            Storage = "The settings couldn’t be read.",
        };
        var report = StatusPicker.Pick(input);

        Assert.Equal(("CPU package is 97 °C, critical from 95 °C. Since 9:12 PM. No coolant reading since 10:16 PM. 2 more problems.", "Show all"), (report.Line.Text, report.Line.Action?.Text));
        Assert.Equal(
            [
                (StatusSeverity.Critical, "CPU package is 97 °C, critical from 95 °C.", "Silence until it clears"),
                (StatusSeverity.Warning, "The settings couldn’t be read.", "OK"),
                (StatusSeverity.Warning, "No coolant reading since 10:16 PM. The motherboard’s Pump Fan header reads 2,910 RPM.", "Fix…"),
                (StatusSeverity.Warning, "GPU hot spot is 96 °C, warns at 95 °C.", "Show graph"),
                (StatusSeverity.Info, "Not found: RTX 3060 Ti.", "Show dashboard"),
            ],
            report.Alerts.Select(a => (a.Mark, a.Text, a.Action?.Text)));
        Assert.Equal(report.Alerts.Count, report.Alerts.Select(a => a.SensorId).Distinct().Count());

        Assert.Equal("No coolant reading since 10:16 PM. The motherboard’s Pump Fan header reads 2,910 RPM.", Assert.Single(StatusPicker.Pick(input with { Alerts = [], Missing = [], Storage = null }).Alerts).Text);
        Assert.Empty(StatusPicker.Pick(Input()).Alerts);
        Assert.Equal("Start service", Assert.Single(StatusPicker.Pick(Input() with { IsStale = true, Service = StatusService.Stopped, IsConnected = false }).Alerts).Action?.Text);
    }

    [Fact]
    public void AnAlertOnTheCoolantItself_StillLeadsToTheRepair()
    {
        var coolant = Cooler("Coolant", SensorKind.Temperature, At(22, 16));
        var alert = new StatusAlert(coolant.Id, "Coolant", SensorKind.Temperature, AlertLevel.Critical, 61, new AlertRule { CriticalAbove = 60 }, At(22, 15), IsLost: true, LastReading: At(22, 16));
        Check(Input() with { Sensors = [.. Many(3), coolant], Alerts = [alert] }, StatusSeverity.Critical,
            "No Coolant reading since 10:16 PM. It was 61 °C, critical from 60 °C.", "Fix…", "1 critical");
    }

    [Fact]
    public void Names_AsASentenceUsesThem()
    {
        Assert.Equal("CPU package", StatusNames.For("CPU Package", SensorKind.Temperature, HardwareKind.Cpu, "Core i9"));
        Assert.Equal("Samsung 990 PRO temperature", StatusNames.For("Composite Temperature", SensorKind.Temperature, HardwareKind.Storage, "Samsung 990 PRO"));
        Assert.Equal("P-Core 5", StatusNames.For("P-Core #5", SensorKind.Temperature, HardwareKind.Cpu, "Core i9"));
        Assert.Equal("RAM used", StatusNames.For("Memory", SensorKind.Load, HardwareKind.Memory, "Generic Memory"));
        Assert.Equal("Memory", StatusNames.For("Memory", SensorKind.Load, HardwareKind.Memory, "Virtual Memory"));
        Assert.Equal("Samsung 990 PRO used space", StatusNames.For("Used Space", SensorKind.Load, HardwareKind.Storage, "Samsung 990 PRO"));
        Assert.Equal("System Fan #5", StatusNames.For("System Fan #5", SensorKind.Fan, HardwareKind.SuperIo, "Board"));
    }

    /// <summary>The hardware gives different readings the same name.</summary>
    [Theory]
    [InlineData("GPU Core", SensorKind.Temperature, HardwareKind.Gpu, "GPU core")]
    [InlineData("GPU Core", SensorKind.Load, HardwareKind.Gpu, "GPU load")]
    [InlineData("GPU Core", SensorKind.Clock, HardwareKind.Gpu, "GPU core clock")]
    [InlineData("GPU Package", SensorKind.Power, HardwareKind.Gpu, "GPU power")]
    [InlineData("GPU Memory", SensorKind.Load, HardwareKind.Gpu, "GPU memory")]
    [InlineData("GPU Memory", SensorKind.Clock, HardwareKind.Gpu, "GPU memory clock")]
    [InlineData("CPU Package", SensorKind.Power, HardwareKind.Cpu, "CPU power")]
    [InlineData("Pump", SensorKind.Fan, HardwareKind.Cooler, "Cooler pump")]
    [InlineData("Pump Fan", SensorKind.Fan, HardwareKind.SuperIo, "Board pump")]
    [InlineData("Pump Fan #2", SensorKind.Fan, HardwareKind.SuperIo, "Pump Fan #2")]
    [InlineData("Pump Fan", SensorKind.Control, HardwareKind.SuperIo, "Pump Fan")]
    public void Names_SayWhichReadingItIs(string original, SensorKind kind, HardwareKind hardware, string expected)
    {
        Assert.Equal(expected, StatusNames.For(original, kind, hardware, "Device"));
    }

    [Fact]
    public void Calm_SaysHowManyHaveALimit()
    {
        string Text(params bool[] limits) => StatusPicker.Pick(Input() with { Sensors = [.. limits.Select((has, i) => Many(1)[0] with { Id = $"s{i}", HasLimit = has })] }).Line.Text;
        Assert.Equal("All 2 sensors reading, none past a limit.", Text(true, true));
        Assert.Equal("All 3 sensors reading, none of the 2 with a limit is past it.", Text(true, false, true));
        Assert.Equal("All 2 sensors reading.", Text(false, false));
    }

    [Fact]
    public void AHotProcessor_AndASilentCooler_AreSaidTogether()
    {
        var input = Input() with { Sensors = [Processor, .. LostCooler(At(22, 16))], Alerts = [Package()] };
        Check(input, StatusSeverity.Critical, "CPU package is 97 °C, critical from 95 °C. Since 9:12 PM. No coolant reading since 10:16 PM.", "Fix…", "1 critical, 1 missing");
        Check(input with { Alerts = [Package(), HotSpot()] }, StatusSeverity.Critical,
            "CPU package is 97 °C, critical from 95 °C. Since 9:12 PM. No coolant reading since 10:16 PM. 1 more problem.", "Show all", "1 critical, 1 warning, 1 missing");
    }

    /// <summary>Hot coolant has an alert of its own (45 and 50 °C by default), and it stays when the cooler goes silent.</summary>
    [Theory]
    [InlineData(AlertLevel.Warning, 20, "1 critical, 1 warning, 1 missing")]
    [InlineData(AlertLevel.Critical, 20, "2 critical, 1 missing")] // also when the coolant was critical first
    [InlineData(AlertLevel.Critical, 22, "2 critical, 1 missing")]
    public void AHotProcessor_AndACoolantAlertWithoutReading_AreSaidTogether(AlertLevel level, int sinceHour, string header)
    {
        var cooler = LostCooler(At(22, 16));
        var coolant = new StatusAlert(cooler[1].Id, "Coolant", SensorKind.Temperature, level, 51, new AlertRule { WarningAbove = 45, CriticalAbove = 50 },
            At(sinceHour, 0), IsLost: true, LastReading: At(22, 16));
        var input = Input() with { Sensors = [Processor, .. cooler], Alerts = [coolant, Package()] };
        const string Both = "CPU package is 97 °C, critical from 95 °C. Since 9:12 PM. No coolant reading since 10:16 PM.";
        Check(input, StatusSeverity.Critical, Both, "Fix…", header);
        Assert.Equal("pkg", StatusPicker.Pick(input).Alerts[0].SensorId);
        Assert.Equal(Both + " 1 more problem.", StatusPicker.Pick(input with { Alerts = [coolant, Package(), HotSpot()] }).Line.Text);
    }

    [Fact]
    public void TheHeaderAndTheBadge_ClaimNoMoreThanTheLine()
    {
        // One is back, another has a mark that isn't counted yet.
        var back = Input() with { Alerts = [HotSpot(94) with { IsHeld = true }] };
        Assert.Equal("Back within limits", StatusPicker.Pick(back).Header.Text);
        Assert.Equal("All sensors reading", StatusPicker.Pick(back with { HasUncountedMarks = true, HasFreshMarks = true }).Header.Text);

        // The readings are back, "Monitoring stopped" clears within seconds.
        var stopped = new StatusAlert("app:monitoring", "Monitoring stopped", SensorKind.Other, AlertLevel.Critical, null, null, At(22, 0), IsMonitoring: true);
        Assert.Null(StatusPicker.Pick(Input() with { Alerts = [stopped] }).Badge);
        Assert.NotNull(StatusPicker.Pick(Input() with { Alerts = [stopped], IsStale = true }).Badge);
    }
}

public class AlertSpellsTests
{
    private static readonly DateTime Start = new(2026, 12, 22, 21, 10, 0);

    private readonly AlertSpells _spells = new();

    private IReadOnlyList<AlertSpell> At(int seconds, AlertLevel level, int since = 0) => level == AlertLevel.Normal
        ? _spells.Update([], Start.AddSeconds(seconds))
        : _spells.Update([("a", level, Start.AddSeconds(since))], Start.AddSeconds(seconds));

    [Fact]
    public void OneAlertGoesAtOnce()
    {
        Assert.Equal([new("a", AlertLevel.Warning, Start, false)], At(0, AlertLevel.Warning));
        Assert.Empty(At(10, AlertLevel.Normal));
        Assert.Equal([new("a", AlertLevel.Warning, Start.AddSeconds(100), false)], At(100, AlertLevel.Warning, 100));
    }

    [Fact]
    public void AFlappingAlertStaysOneAlert()
    {
        At(0, AlertLevel.Warning);
        At(10, AlertLevel.Normal);
        Assert.Equal([new("a", AlertLevel.Warning, Start, false)], At(20, AlertLevel.Warning, 20));
        Assert.Equal([new("a", AlertLevel.Warning, Start, true)], At(30, AlertLevel.Normal));
        Assert.Equal([new("a", AlertLevel.Warning, Start, true)], At(89, AlertLevel.Normal));
        Assert.Empty(At(90, AlertLevel.Normal));
        Assert.Empty(At(91, AlertLevel.Normal));
    }

    [Fact]
    public void SinceFollowsTheLevel()
    {
        At(0, AlertLevel.Warning);
        Assert.Equal(Start.AddSeconds(120), At(120, AlertLevel.Critical, 120)[0].Since);
        Assert.Equal(Start, At(130, AlertLevel.Warning, 130)[0].Since);
        Assert.Equal(Start.AddSeconds(120), At(140, AlertLevel.Critical, 140)[0].Since);
        At(150, AlertLevel.Warning, 150);
        Assert.Equal(Start.AddSeconds(300), At(300, AlertLevel.Critical, 300)[0].Since);
    }

    [Fact]
    public void AClockSetBackHoldsNothing()
    {
        At(0, AlertLevel.Warning);
        At(10, AlertLevel.Normal);
        At(20, AlertLevel.Warning, 20);
        At(30, AlertLevel.Normal);
        Assert.Empty(At(-3600, AlertLevel.Normal));
    }
}
