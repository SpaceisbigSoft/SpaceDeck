using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Readings;
using SpaceDeck.Core.Screens;

namespace SpaceDeck.Core.Tests;

/// <summary>The ready-made cooler displays: what they say, and how the choice is stored.</summary>
public class PumpDisplayTests
{
    private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");

    private static readonly JsonSerializerOptions SettingsJson = new() { Converters = { new JsonStringEnumConverter() } };

    private static PumpDisplayReading Cpu(double? value, double? peak = null, string missing = "", double? warning = 85, double? critical = 95) =>
        new(new ReadingFacts("cpu", SensorKind.Temperature, HardwareKind.Cpu, "CPU Package") { Rule = new AlertRule { WarningAbove = warning, CriticalAbove = critical } },
            value, peak, missing);

    private static PumpDisplayReading Gpu(double? value) =>
        new(new ReadingFacts("gpu", SensorKind.Temperature, HardwareKind.Gpu, "GPU Core") { Rule = new AlertRule { WarningAbove = 80, CriticalAbove = 88 } }, value);

    private static PumpDisplayReading Coolant(double? value, double? warning = null) =>
        new(new ReadingFacts("coolant", SensorKind.Temperature, HardwareKind.Cooler, "Coolant") { Rule = new AlertRule { WarningAbove = warning } }, value);

    private static PumpDisplayReading Pump(double? value, double? maximum = 3620) =>
        new(new ReadingFacts("pump", SensorKind.Fan, HardwareKind.Cooler, "Pump") { Maximum = maximum, Rule = new AlertRule { CriticalBelow = 200 } }, value, 3056);

    private static PumpDisplayModel Show(PumpDisplayReading? cpu, PumpDisplayReading? gpu, PumpDisplayReading? coolant, PumpDisplayReading? pump,
        string? stopped = null, TemperatureUnit unit = TemperatureUnit.Celsius) => PumpDisplayModel.Of(cpu, gpu, coolant, pump, stopped, unit, Us)!;

    [Fact]
    public void Normal_SaysEveryReading_WithItsLimitsAndPeak()
    {
        var model = Show(Cpu(69.4, 74), Gpu(78), Coolant(28), Pump(2910));

        var cpu = model.Main;
        Assert.Equal((PumpDisplayPart.Cpu, "CPU", "°C", "69", PumpDisplayState.Normal), (cpu.Part, cpu.Name, cpu.Unit, cpu.Number, cpu.State));
        Assert.Equal((0.694, 0.74, 0.85, 0.95), (Math.Round(cpu.Fraction, 4), Math.Round(cpu.Peak!.Value, 4), cpu.Warning, cpu.Critical));
        Assert.Equal(("74°", "0", "100"), (cpu.PeakText, cpu.MinimumText, cpu.MaximumText));
        Assert.Equal("", model.Notice);
        Assert.Null(model.Alert);
        Assert.Equal([("GPU", "78", "°C"), ("Coolant", "28", "°C"), ("Pump", "2,910", "RPM")], model.Others.Select(o => (o.Name, o.Number, o.Unit)));
        Assert.Equal((0.8, 0.88), (model.Others[0].Warning, model.Others[0].Critical));
        Assert.Equal((null, null), (model.Others[1].Warning, model.Others[1].Critical));
        Assert.Equal((0.8039, "3,620", "3,056"), (Math.Round(model.Others[2].Fraction, 4), model.Others[2].MaximumText, model.Others[2].PeakText));
        Assert.Null(model.Others[2].Critical); // its limit is a lowest speed: no mark, but it counts
    }

    [Theory]
    [InlineData(84.9, PumpDisplayState.Normal, null)]
    [InlineData(88, PumpDisplayState.Warning, "Above 85 °C limit")]
    [InlineData(95, PumpDisplayState.Critical, "Critical: above 95 °C")]
    public void TheProcessor_FollowsItsLimits(double celsius, PumpDisplayState state, string? words)
    {
        var model = Show(Cpu(celsius), Gpu(78), null, null);
        Assert.Equal((state, words), (model.Main.State, model.Alert?.Text));
    }

    [Fact]
    public void TheAlert_NamesTheWorst_AndItsRealLimit()
    {
        Assert.Equal("GPU above 80 °C limit", Show(Cpu(69), Gpu(82), Coolant(28), null).Alert!.Text);
        Assert.Equal("Coolant above 42.5 °C limit", Show(Cpu(69), Gpu(70), Coolant(45, warning: 42.5), null).Alert!.Text);
        Assert.Equal("Above 90 °C limit", Show(Cpu(91, warning: 90, critical: null), Gpu(82), null, null).Alert!.Text); // of equals the main one

        var worst = Show(Cpu(88), Gpu(90), Coolant(28), Pump(2910)).Alert!;
        Assert.Equal(("Critical: GPU above 88 °C", PumpDisplayState.Critical), (worst.Text, worst.State));
        Assert.Equal("Critical: GPU above 190.4 °F", Show(Cpu(88), Gpu(90), null, null, unit: TemperatureUnit.Fahrenheit).Alert!.Text);

        var stopped = Show(Cpu(60), null, null, Pump(0));
        Assert.Equal("Critical: pump below 200 RPM", stopped.Alert!.Text);
        Assert.Equal(("0", PumpDisplayState.Critical, 0d), (stopped.Others[0].Number, stopped.Others[0].State, stopped.Others[0].Fraction));
    }

    [Fact]
    public void OneLostReading_IsADash_AndTheOthersGoOn()
    {
        var model = Show(Cpu(69), Gpu(null), Coolant(28), Pump(2910));
        Assert.Equal((UnitFormatter.Missing, PumpDisplayState.NoReading, 0d), (model.Others[0].Number, model.Others[0].State, model.Others[0].Fraction));
        Assert.Equal("28", model.Others[1].Number);
        Assert.Equal("", model.Notice);

        model = Show(Cpu(null, 74, "No reading since 7:12 PM"), Gpu(82), Coolant(28), Pump(double.NaN));
        Assert.Equal("No reading since 7:12 PM", model.Notice);
        Assert.Equal((false, null, ""), (model.Main.HasValue, model.Main.Peak, model.Main.PeakText)); // no old numbers
        Assert.Equal("GPU above 80 °C limit", model.Alert!.Text);
        Assert.Equal(UnitFormatter.Missing, model.Others[2].Number);
        Assert.Equal("", Show(Cpu(null), null, null, null).Notice); // only a poll late
    }

    [Fact]
    public void AMissingSensor_LeavesItsPlace()
    {
        Assert.Equal(["Coolant", "Pump"], Show(Cpu(69), null, Coolant(28), Pump(2910)).Others.Select(o => o.Name));

        var model = Show(null, Gpu(82), null, Pump(2910)); // the next one takes the main place
        Assert.Equal((PumpDisplayPart.Gpu, "82", "Above 80 °C limit"), (model.Main.Part, model.Main.Number, model.Alert!.Text));
        Assert.Equal(PumpDisplayPart.Pump, Assert.Single(model.Others).Part);

        model = Show(null, null, null, Pump(2910));
        Assert.Equal(("2,910", "RPM"), (model.Main.Number, model.Main.Unit));
        Assert.Empty(model.Others);
        Assert.Null(PumpDisplayModel.Of(null, null, null, null));
    }

    [Fact]
    public void EverythingStopped_ShowsNoNumber()
    {
        var model = Show(Cpu(99, 99), Gpu(78), Coolant(28), Pump(2910), "No readings since 7:30 PM");
        Assert.Equal("No readings since 7:30 PM", model.Notice);
        Assert.Null(model.Alert);
        Assert.All([model.Main, .. model.Others],
            v => Assert.Equal((UnitFormatter.Missing, 0d, null, "", PumpDisplayState.NoReading), (v.Number, v.Fraction, v.Peak, v.PeakText, v.State)));
        Assert.Equal((0.85, "100"), (model.Main.Warning, model.Main.MaximumText)); // the scale stays
    }

    [Fact]
    public void ALostCoolantOrPump_IsSaid_UnlessALimitIsPassed()
    {
        Assert.Equal(new PumpDisplayAlert("No coolant reading", PumpDisplayState.NoReading), Show(Cpu(69), Gpu(78), Coolant(null), Pump(2910)).Alert);
        Assert.Equal("No pump reading", Show(Cpu(69), Gpu(78), Coolant(28), Pump(null)).Alert!.Text);
        Assert.Equal("No coolant or pump reading", Show(Cpu(69), Gpu(78), Coolant(null), Pump(null)).Alert!.Text);
        Assert.Equal("Above 85 °C limit", Show(Cpu(88), Gpu(78), Coolant(null), Pump(2910)).Alert!.Text);
        Assert.Null(Show(Cpu(69), Gpu(null), Coolant(28), Pump(2910)).Alert); // a sleeping graphics card is nothing wrong
        Assert.Null(Show(Cpu(69), Gpu(78), null, null).Alert); // no such sensor
        Assert.Null(Show(Cpu(null), Gpu(78), Coolant(null), null).Alert); // the notice says it then
    }

    [Fact]
    public void Fahrenheit_ChangesTheTexts_NotThePlaces()
    {
        var model = Show(Cpu(88, 91), Gpu(78), Coolant(28), Pump(2910), unit: TemperatureUnit.Fahrenheit);
        Assert.Equal(("°F", "190", "32", "212", "196°"), (model.Main.Unit, model.Main.Number, model.Main.MinimumText, model.Main.MaximumText, model.Main.PeakText));
        Assert.Equal((0.88, 0.85, "Above 185 °F limit"), (Math.Round(model.Main.Fraction, 4), model.Main.Warning, model.Alert!.Text));
        Assert.Equal(["172", "82", "2,910"], model.Others.Select(o => o.Number));
    }

    [Fact]
    public void AHundredAndMore_StaysInsideTheScale()
    {
        var model = Show(Cpu(104, 107), Gpu(100), Coolant(100), Pump(3700));
        Assert.Equal(("104", 1d, 1d), (model.Main.Number, model.Main.Fraction, model.Main.Peak));
        Assert.Equal(["100", "100", "3,700"], model.Others.Select(o => o.Number));
        Assert.Equal(1, model.Others[2].Fraction);

        // Limits of 100 and more get a longer scale, so they stay in sight (Ryzen: 100 and 105).
        var ryzen = Show(Cpu(99, warning: 100, critical: 105), null, null, null).Main;
        Assert.Equal(("110", 0.9), (ryzen.MaximumText, Math.Round(ryzen.Fraction, 4)));
        Assert.True(ryzen.Warning < ryzen.Critical && ryzen.Critical < 1);
    }

    [Fact]
    public void WithoutLimitsOrAMaximum_ThereIsNothingToMark()
    {
        var cpu = Show(Cpu(97, warning: null, critical: null), null, null, null);
        Assert.Equal((null, null, PumpDisplayState.Normal, null), (cpu.Main.Warning, cpu.Main.Critical, cpu.Main.State, cpu.Alert));
        Assert.Equal(0.8, Show(Cpu(80, 74), null, null, null).Main.Peak); // never below the reading
        var pump = Show(Cpu(80), null, null, Pump(2910, maximum: null)).Others[0];
        Assert.Equal((false, 0d, "2,910"), (pump.HasScale, pump.Fraction, pump.Number));
    }

    // ---- Settings ---------------------------------------------------------------------------------------------------

    [Fact]
    public void TheChoice_RoundTrips_InAFileAnOlderSpaceDeckCanRead()
    {
        var settings = new CoolerScreenSettings { HardwareId = "lcd", DashboardId = "abc", Content = ScreenContentMode.Display, DisplayId = "grey-ring" };
        var json = JsonSerializer.Serialize(settings, SettingsJson);

        // 0.2.3 knows four words here and can't read the whole file with any other.
        Assert.Equal("Dashboard", JsonDocument.Parse(json).RootElement.GetProperty("Content").GetString());
        var loaded = Load(json);
        Assert.Equal((ScreenContentMode.Display, "grey-ring", "abc"), (loaded.Content, loaded.DisplayId, loaded.DashboardId));
    }

    [Fact]
    public void AnotherChoice_TurnsTheDisplayOff_AndRemembersWhichItWas()
    {
        var settings = new CoolerScreenSettings { Content = ScreenContentMode.Display, DisplayId = "grey-ring" };
        settings.Content = ScreenContentMode.Dashboard;
        Assert.Equal((ScreenContentMode.Dashboard, "grey-ring"), (settings.Content, settings.DisplayId));

        // Changed to a picture by an older SpaceDeck, which leaves the keys it doesn't know as they were.
        Assert.Equal(ScreenContentMode.Picture, Load("""{"Content":"Picture","ShowsDisplay":true,"DisplayId":"grey-ring"}""").Content);
    }

    [Fact]
    public void AnUnknownDisplay_IsKept()
    {
        var loaded = Load("""{"Content":"Dashboard","ShowsDisplay":true,"DisplayId":" blue-dial "}""");
        Assert.Equal((ScreenContentMode.Display, "blue-dial"), (loaded.Content, loaded.DisplayId));
        Assert.Null(Load("""{"DisplayId":" "}""").DisplayId);
        Assert.Equal(ScreenContentMode.Display, Load("""{"Content":"Display"}""").Content); // written by hand
    }

    private static CoolerScreenSettings Load(string json)
    {
        var settings = JsonSerializer.Deserialize<CoolerScreenSettings>(json, SettingsJson)!;
        settings.Normalize();
        return settings;
    }
}
