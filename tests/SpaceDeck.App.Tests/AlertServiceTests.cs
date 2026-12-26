using System.IO;
using SpaceDeck.App.Services;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Protocol;

namespace SpaceDeck.App.Tests;

/// <summary>
/// The alert service with readings as they come from the collector. A memory stick reports its own limits as sensors, so
/// they arrive with a reading, after the sensor list and the default rules were made.
/// </summary>
public sealed class AlertServiceTests
{
    private const string Stick = "lhm:/memory/dimm/0/temperature/0";

    [Fact]
    public void AStick_HasTheUsualLimits_UntilItsOwnArrive() => WpfApp.Run(() =>
    {
        using var pc = new Pc();
        Assert.Equal((55, 85), pc.Limits);
        var changes = 0;
        pc.Alerts.RulesChanged += () => changes++;

        pc.Read(60, null, null, times: 2); // one short of an alert
        Assert.Equal((55, 85), pc.Limits);
        pc.Read(60, 70, 90, times: 6);
        Assert.Equal((70, 90), pc.Limits);
        Assert.Equal(1, changes); // told once, not with every reading
        Assert.Empty(pc.Alerts.Active);
        Assert.Empty(pc.Alerts.Log);
    });

    [Fact]
    public void AStick_RaisesAtItsOwnLimits_AndClears() => WpfApp.Run(() =>
    {
        using var pc = new Pc();
        pc.Read(75, 70, 90, times: 3);
        Assert.Equal((Stick, AlertLevel.Warning), Assert.Single(pc.Alerts.Active.Select(a => (a.Sensor.Id, a.Level))));

        pc.Read(92, 70, 90, times: 6);
        Assert.Equal(AlertLevel.Critical, Assert.Single(pc.Alerts.Active).Level);
        Assert.Equal(AlertLevel.Critical, pc.Alerts.HighestLevel); // the alert fan profile goes by this

        pc.Read(45, 70, 90, times: 6);
        Assert.Empty(pc.Alerts.Active);
        Assert.Equal([AlertLevel.Normal, AlertLevel.Critical, AlertLevel.Warning], pc.Alerts.Log.Select(e => e.To)); // newest first
    });

    /// <summary>Without a reading an alert neither ends nor clears.</summary>
    [Fact]
    public void SwitchingMemoryTemperaturesOff_EndsASticksAlert_UntilTheyAreOnAgain() => WpfApp.Run(() =>
    {
        using var pc = new Pc();
        CollectorStatusMessage Switch(bool isOn) => new(1000, true, true, true, 3600, true, true, "x", null, MemoryTemperaturesEnabled: isOn, GpuEnabled: true);
        pc.Store.CollectorStatus = Switch(true);
        pc.Read(75, 70, 90, times: 3);
        Assert.Single(pc.Alerts.Active);

        pc.Store.CollectorStatus = Switch(false);
        Assert.Empty(pc.Alerts.Active);

        pc.Store.CollectorStatus = Switch(true);
        pc.Read(75, 70, 90, times: 3);
        Assert.Single(pc.Alerts.Active);
    });

    [Fact]
    public void AStickSwitchedOnAgain_IsWaitedFor_UntilItsFirstReading() => WpfApp.Run(() =>
    {
        using var pc = new Pc();
        CollectorStatusMessage Switch(bool isOn) => new(1000, true, true, true, 3600, true, true, "x", null, MemoryTemperaturesEnabled: isOn, GpuEnabled: true);
        pc.Store.CollectorStatus = Switch(true);
        pc.Read(45, 70, 90, times: 1);
        pc.Store.ShowSettling(false);
        pc.Store.CollectorStatus = Switch(false);
        for (var i = 0; i < 4; i++)
        {
            pc.Store.SensorsById[Stick].Update(null, 45, 45, 1);
        }

        Assert.Equal(ReadingStateKind.SwitchedOff, pc.Store.SensorsById[Stick].State.Kind);
        pc.Store.CollectorStatus = Switch(true);
        Assert.Equal("Waiting for the memory", pc.Store.SensorsById[Stick].State.Text);
        pc.Read(45, 70, 90, times: 1);
        Assert.Equal(ReadingStateKind.Live, pc.Store.SensorsById[Stick].State.Kind);
    });

    [Fact]
    public void SwitchingMemoryTemperaturesOff_EndsTheAlertOfACalculatedSensorFromThem() => WpfApp.Run(() =>
    {
        using var pc = new Pc(calculated: new() { Id = "sticks", Name = "Hottest stick", Operation = SpaceDeck.Core.Calculated.CalcOperation.Max, Inputs = [Stick], Kind = SensorKind.Temperature, Unit = "°C" });
        CollectorStatusMessage Switch(bool isOn) => new(1000, true, true, true, 3600, true, true, "x", null, MemoryTemperaturesEnabled: isOn, GpuEnabled: true);
        pc.Store.CollectorStatus = Switch(true);
        pc.Alerts.SetCustomRule(new AlertRule { SensorId = "calc:sticks", WarningAbove = 50 });
        pc.Read(60, 70, 90, times: 3);
        Assert.Equal("calc:sticks", Assert.Single(pc.Alerts.Active).Sensor.Id);

        pc.Store.CollectorStatus = Switch(false);
        Assert.Empty(pc.Alerts.Active);
    });

    /// <summary>Graphics cards and drives leave the sensor list; the calculated sensor stays, without a value that could end its alert.</summary>
    [Theory]
    [InlineData("lhm:/gpu-amd/0", true)]
    [InlineData("lhm:/gpu-amd/0", false)]
    [InlineData("lhm:/nvme/0", true)]
    [InlineData("lhm:/nvme/0", false)]
    public void SwitchingADeviceOff_EndsTheAlertOfACalculatedSensorFromIt(string device, bool isToldFirst) => WpfApp.Run(() =>
    {
        var input = device + "/temperature/0";
        using var pc = new Pc(calculated: new() { Id = "hot", Name = "Above the stick", Operation = SpaceDeck.Core.Calculated.CalcOperation.Difference, Inputs = [input, Stick], Kind = SensorKind.Temperature, Unit = "°C" });
        CollectorStatusMessage Switch(bool isOn) => new(1000, isOn, true, true, 3600, true, true, "x", null, MemoryTemperaturesEnabled: true, GpuEnabled: isOn);
        void List(int version, bool hasDevice) => pc.Store.ApplyCatalog(new SensorCatalog(version,
            [new HardwareInfo("lhm:/memory/dimm/0", "Memory stick", HardwareKind.Memory, null, "lhm"), .. hasDevice ? new[] { new HardwareInfo(device, "Device", device.Contains("gpu", StringComparison.Ordinal) ? HardwareKind.Gpu : HardwareKind.Storage, null, "lhm") } : []],
            [new SensorInfo(Stick, "lhm:/memory/dimm/0", "DIMM #1", SensorKind.Temperature, "°C", "lhm", null), .. hasDevice ? new[] { new SensorInfo(input, device, "Core", SensorKind.Temperature, "°C", "lhm", null) } : []]));
        void Read(int version, params float?[] values)
        {
            for (var i = 0; i < 4; i++)
            {
                pc.Store.OnValues(new ValuesMessage(version, i, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + (version * 10000) + (i * 1000), values, values, values));
                WpfApp.Settle();
            }
        }

        pc.Store.CollectorStatus = Switch(true);
        pc.Alerts.SetCustomRule(new AlertRule { SensorId = "calc:hot", WarningAbove = 10 });
        List(2, hasDevice: true);
        Read(2, 40, 60);
        Assert.Equal("calc:hot", Assert.Single(pc.Alerts.Active).Sensor.Id);

        // A card that is only gone may be back in a moment: its alert stands.
        List(3, hasDevice: false);
        Read(3, 40);
        Assert.Single(pc.Alerts.Active);
        List(4, hasDevice: true);
        Read(4, 40, 60);

        if (isToldFirst)
        {
            pc.Store.CollectorStatus = Switch(false);
        }

        List(5, hasDevice: false);
        pc.Store.CollectorStatus = Switch(false);
        Assert.Empty(pc.Alerts.Active);
        Assert.Equal(AlertLevel.Normal, pc.Alerts.HighestLevel);

        pc.Store.CollectorStatus = Switch(true);
        List(6, hasDevice: true);
        Read(6, 40, 60);
        Assert.Single(pc.Alerts.Active);
    });

    [Fact]
    public void ARepeatedReading_RaisesAnAlert_ButEndsNone() => WpfApp.Run(() =>
    {
        using var pc = new Pc();
        pc.Read(60, 70, 90, times: 1); // the stick's own limits
        pc.Read(75, 70, 90, times: 1);
        Assert.Empty(pc.Alerts.Active);
        pc.Read(75, 70, 90, times: 1, isRepeated: true); // counts for the one the collector leaves out too
        Assert.Single(pc.Alerts.Active);

        pc.Read(45, 70, 90, times: 1);
        pc.Read(45, 70, 90, times: 8, isRepeated: true);
        Assert.Single(pc.Alerts.Active);
    });

    [Fact]
    public void AnAlertFromTheUsualLimits_EndsWhenTheSticksOwnAreHigher() => WpfApp.Run(() =>
    {
        using var pc = new Pc();
        pc.Read(60, null, null, times: 3);
        Assert.Equal(AlertLevel.Warning, Assert.Single(pc.Alerts.Active).Level);
        pc.Read(60, 70, 90, times: 6);
        Assert.Empty(pc.Alerts.Active);
    });

    [Fact]
    public void TheUsersOwnLimits_StayWhenTheSticksArrive() => WpfApp.Run(() =>
    {
        using var pc = new Pc();
        pc.Alerts.SetCustomRule(new AlertRule { SensorId = Stick, Enabled = false, WarningAbove = 40 });
        pc.Read(95, 70, 90, times: 6);
        Assert.Empty(pc.Alerts.Active);
        Assert.Equal((false, 40), (pc.Store.SensorsById[Stick].Rule?.Enabled, pc.Store.SensorsById[Stick].Rule?.WarningAbove));
    });

    [Fact]
    public void NewLimits_AreSaidOnce_WithoutTheUsersOwn() => WpfApp.Run(() =>
    {
        using var pc = new Pc(isUpdate: true);
        Assert.Null(pc.Alerts.NewLimitsText); // still waiting for what comes late
        pc.Store.ShowSettling(false);
        Assert.Contains("memory sticks 55 and 85 °C", pc.Alerts.NewLimitsText, StringComparison.Ordinal);
        Assert.Equal(true, pc.Settings.NewLimitsPending); // nobody has seen it yet

        pc.Alerts.NewLimitsSeen();
        Assert.Equal(false, pc.Settings.NewLimitsPending);
        Assert.NotNull(pc.Alerts.NewLimitsText); // it stands until the user goes there
        pc.Alerts.SetCustomRule(new AlertRule { SensorId = Stick, WarningAbove = 60 });
        Assert.Null(pc.Alerts.NewLimitsText);
        pc.Alerts.ResetRule(Stick);
        Assert.NotNull(pc.Alerts.NewLimitsText);
        pc.Alerts.CloseNewLimits();
        pc.Alerts.SetCustomRule(new AlertRule { SensorId = Stick, WarningAbove = 60 });
        pc.Alerts.ResetRule(Stick);
        Assert.Null(pc.Alerts.NewLimitsText);
    });

    [Fact]
    public void NewLimits_AreNoNewsOnANewInstallation() => WpfApp.Run(() =>
    {
        using var pc = new Pc();
        pc.Store.ShowSettling(false);
        Assert.Null(pc.Alerts.NewLimitsText);
    });

    /// <summary>One memory stick, and the alert service without notifications.</summary>
    private sealed class Pc : IDisposable
    {
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "SpaceDeck.App.Tests." + Guid.NewGuid().ToString("N"));
        private readonly string _previous = AppSettings.Directory;
        private readonly CollectorClient _client = new("SpaceDeck.App.Tests.None");
        private long _time = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        public Pc(bool isUpdate = false, SpaceDeck.Core.Calculated.CalculatedSensor? calculated = null)
        {
            AppSettings.UseDirectory(_folder); // alerts are written to a log there
            var settings = Settings = new AppSettings { AlertsEnabled = false, NewLimitsPending = isUpdate, CalculatedSensors = calculated is null ? [] : [calculated] };
            var customizations = new SensorCustomizationService();
            Store = new SensorStore(_client, settings, customizations);
            var tray = WpfApp.SilentTray();
            Alerts = new AlertService(Store, settings, tray, new SensorLinker(customizations, settings), new NtfyService(settings));
            Store.ApplyCatalog(new SensorCatalog(1, [new HardwareInfo("lhm:/memory/dimm/0", "Memory stick", HardwareKind.Memory, null, "lhm")],
            [
                S(Stick, "DIMM #1"),
                S("lhm:/memory/dimm/0/temperature/1", "Thermal Sensor High Limit"),
                S("lhm:/memory/dimm/0/temperature/2", "Thermal Sensor Critical High Limit"),
            ]));

            static SensorInfo S(string id, string name) => new(id, "lhm:/memory/dimm/0", name, SensorKind.Temperature, "°C", "lhm", null);
        }

        public AppSettings Settings { get; }

        public SensorStore Store { get; }

        public AlertService Alerts { get; }

        public (double?, double?) Limits => (Store.SensorsById[Stick].Rule?.WarningAbove, Store.SensorsById[Stick].Rule?.CriticalAbove);

        /// <summary>The same readings, a second apart.</summary>
        public void Read(float temperature, float? warning, float? critical, int times, bool isRepeated = false)
        {
            for (var i = 0; i < times; i++)
            {
                float?[] values = [temperature, warning, critical];
                Store.OnValues(new ValuesMessage(1, i, _time += 1000, values, values, values, isRepeated ? values : null));
                WpfApp.Settle();
            }
        }

        public void Dispose()
        {
            Alerts.Dispose();
            _client.Dispose();
            AppSettings.UseDirectory(_previous);
            if (Directory.Exists(_folder))
            {
                Directory.Delete(_folder, recursive: true);
            }
        }
    }
}
