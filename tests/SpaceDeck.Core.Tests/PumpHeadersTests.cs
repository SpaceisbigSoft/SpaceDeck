using SpaceDeck.Core.Cooling;
using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Tests;

/// <summary>What the board's pump headers say, and when they say nothing about now.</summary>
public class PumpHeadersTests
{
    /// <summary>A chip as on the owner's board: a pump header, a CPU fan, an empty header, five voltages, two temperatures.</summary>
    private static readonly SensorCatalog Board = new(1,
        [new HardwareInfo("chip", "NCT6687D", HardwareKind.SuperIo, null, "lhm"), new HardwareInfo("cpu", "CPU", HardwareKind.Cpu, null, "lhm")],
        [
            Sensor("Pump Fan", SensorKind.Fan), Sensor("CPU Fan", SensorKind.Fan), Sensor("System Fan #1", SensorKind.Fan),
            .. Enumerable.Range(1, 5).Select(i => Sensor($"Voltage #{i}", SensorKind.Voltage)),
            Sensor("System", SensorKind.Temperature), Sensor("VRM", SensorKind.Temperature),
            new SensorInfo("package", "cpu", "CPU Package", SensorKind.Temperature, "°C", "lhm", null),
        ]);

    private static SensorInfo Sensor(string name, SensorKind kind) => new("chip/" + name, "chip", name, kind, "", "lhm", null);

    private static float?[] Values(float? pump = 2910, float? cpuFan = 1480, float volts = 1.232f, float package = 41) =>
        [pump, cpuFan, 0, volts, 12.1f, 5.04f, 3.36f, 1.05f, 33, 45, package];

    private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

    private static FrozenBoardWatch Watch(SensorCatalog? catalog = null)
    {
        var watch = new FrozenBoardWatch();
        watch.SetSensors(catalog ?? Board, CoolerRestartSensors.PumpHeaders(catalog ?? Board));
        return watch;
    }

    [Fact]
    public void ASpeedThatIsHeldBack_IsNoSpeed()
    {
        var headers = new PumpHeaders();
        headers.SetSensors(Board);
        headers.Look(Values(), S(0), i => i == 1); // another fan
        Assert.Equal((2910f, false), (headers.Rpm, headers.IsHeldBack));
        headers.Look(Values(), S(1), i => i == 0);
        Assert.Equal((null, true, "Pump Fan"), (headers.Rpm, headers.IsHeldBack, headers.Name));
        headers.Look(Values(pump: null), S(2), i => i == 0); // not even an old speed
        Assert.Equal((null, false), (headers.Rpm, headers.IsHeldBack));
    }

    // ---- A board that repeats itself -----------------------------------------------------------------------------------

    [Fact]
    public void TheSameValues_ForFiveSeconds_AreOld()
    {
        var watch = Watch();
        for (var i = 0; i < 5; i++)
        {
            Assert.False(watch.Look(Values(package: 40 + i), S(i))); // the CPU goes on: it isn't of this chip
        }

        Assert.False(watch.Look(Values(), S(4.9)));
        Assert.True(watch.Look(Values(), S(5)));
        Assert.True(watch.Look(Values(), S(20)));
        Assert.False(watch.Look(Values(volts: 1.24f), S(21))); // one value moved: it is read again
        Assert.False(watch.Look(Values(volts: 1.24f), S(25)));
        Assert.True(watch.Look(Values(volts: 1.24f), S(26)));
    }

    [Fact]
    public void AtTheSlowestInterval_TwoEqualReadings_CanBeChance()
    {
        var watch = Watch();
        Assert.False(watch.Look(Values(), S(0)));
        Assert.False(watch.Look(Values(), S(5)));
        Assert.True(watch.Look(Values(), S(10)));
    }

    [Fact]
    public void ASteadyPump_WithMovingVoltages_IsFine()
    {
        var watch = Watch();
        for (var i = 0; i < 60; i++)
        {
            Assert.False(watch.Look(Values(volts: 1.232f + (i % 2 * 0.008f)), S(i)));
        }
    }

    [Fact]
    public void ABlankOrANewCatalog_StartsOver()
    {
        var watch = Watch();
        for (var i = 0; i < 5; i++)
        {
            watch.Look(Values(), S(i));
        }

        Assert.False(watch.Look(Values(pump: null), S(5)));
        Assert.False(watch.Look(Values(), S(6)));
        Assert.False(watch.Look(Values(), S(10)));
        Assert.True(watch.Look(Values(), S(11)));
        watch.SetSensors(Board, [0]);
        Assert.False(watch.Look(Values(), S(12)));
    }

    [Fact]
    public void WithTooLittleToCompare_NobodyCanTell()
    {
        // An embedded controller with a pump and two temperatures; a pump that stands still; a board with hardly any voltages.
        Never(Watch(Board with { Sensors = [Board.Sensors[0], Board.Sensors[8], Board.Sensors[9]] }), [2910, 33, 45]);
        Never(Watch(), Values(pump: 0));
        Never(Watch(), [2910, 1480, 900, 1.2f, 12, 0, 0, 0, 33, 45, 41]);
        Never(Watch(), [2910, 1480]);

        static void Never(FrozenBoardWatch watch, float?[] values)
        {
            for (var i = 0; i < 30; i++)
            {
                Assert.False(watch.Look(values, S(i)));
            }
        }
    }

    // ---- Which header, and is the pump on it? ----------------------------------------------------------------------------

    private static PumpHeaders Headers(SensorCatalog? catalog = null)
    {
        var headers = new PumpHeaders();
        headers.SetSensors(catalog ?? Board);
        return headers;
    }

    [Fact]
    public void TheHeader_IsNamed_AndAFrozenOneHasNoSpeed()
    {
        var headers = Headers();
        for (var i = 0; i < 5; i++)
        {
            headers.Look(Values(), S(i));
            Assert.Equal((2910f, "Pump Fan", null), (headers.Rpm, headers.Name, headers.Elsewhere));
        }

        headers.Look(Values(), S(5));
        Assert.Equal((null, "Pump Fan"), (headers.Rpm, headers.Name));
        headers.Look(Values(volts: 1.24f), S(6));
        Assert.Equal(2910f, headers.Rpm);
        headers.Miss();
        Assert.Null(headers.Rpm);
    }

    [Fact]
    public void AnEmptyPumpHeader_PointsToTheOneThatTurns()
    {
        var headers = Headers();
        headers.Look(Values(pump: 0), S(0));
        Assert.Equal((0f, "Pump Fan", "CPU Fan"), (headers.Rpm, headers.Name, headers.Elsewhere));

        headers.Look(Values(pump: 0, cpuFan: 0), S(1));
        Assert.Null(headers.Elsewhere); // nothing turns
    }

    [Fact]
    public void APumpThatTurned_AndStandsStill_IsNotSomewhereElse()
    {
        var headers = Headers();
        headers.Look(Values(), S(0));
        headers.SetSensors(Board with { Version = 2 }); // the plugin connected: that doesn't forget it
        headers.Look(Values(pump: 0), S(1));
        Assert.Equal((0f, null), (headers.Rpm, headers.Elsewhere));
    }

    [Fact]
    public void ABoardWithoutAPumpHeader_NamesAnotherThatTurns()
    {
        var headers = Headers(Board with { Sensors = [Sensor("Fan #1", SensorKind.Fan), Sensor("CPU Fan", SensorKind.Fan)] });
        headers.Look([900, 1480], S(0));
        Assert.Equal((null, null, "CPU Fan"), (headers.Rpm, headers.Name, headers.Elsewhere));
    }

    [Fact]
    public void OfSeveralPumpHeaders_TheSlowestIsNamed()
    {
        var headers = Headers(Board with { Sensors = [Sensor("AIO Pump", SensorKind.Fan), Sensor("Water Pump", SensorKind.Fan), Sensor("CPU Fan", SensorKind.Fan)] });
        headers.Look([2900, 1200, 1480], S(0));
        Assert.Equal((1200f, "Water Pump"), (headers.Rpm, headers.Name));
        headers.Look([2900, null, 1480], S(1));
        Assert.Equal((null, "Water Pump"), (headers.Rpm, headers.Name)); // none may be missing
    }
}
