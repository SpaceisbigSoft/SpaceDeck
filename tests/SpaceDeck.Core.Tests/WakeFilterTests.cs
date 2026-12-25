using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Tests;

public sealed class WakeFilterTests
{
    private const int Rail = 0, CoreVoltage = 1, Power = 2, Fan = 3;

    private static readonly SensorInfo[] Sensors =
    [
        new("v12", "chip", "+12V", SensorKind.Voltage, "V", "lhm", 12.0),
        new("vcore", "chip", "Vcore", SensorKind.Voltage, "V", "lhm", null),
        new("power", "cpu", "CPU Package", SensorKind.Power, "W", "lhm", null),
        new("fan", "chip", "CPU Fan", SensorKind.Fan, "RPM", "lhm", null),
    ];

    private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

    private static WakeFilter Woken()
    {
        var filter = new WakeFilter();
        filter.SetSensors(Sensors);
        filter.Resumed();
        return filter;
    }

    [Fact]
    public void WithoutAWake_EverythingPasses()
    {
        var filter = new WakeFilter();
        filter.SetSensors(Sensors);
        Assert.Equal(0f, filter.Filter(Rail, 0, S(1)));
        Assert.Equal(9000f, filter.Filter(Power, 9000, S(1)));
    }

    [Fact]
    public void AFixedVoltageAtZero_IsBlank_UntilItReadsSomething()
    {
        var filter = Woken();
        Assert.Null(filter.Filter(Rail, 0, S(6)));
        Assert.Null(filter.Filter(Rail, 0, S(18)));
        Assert.Equal(12.1f, filter.Filter(Rail, 12.1f, S(19)));
        Assert.Equal(0f, filter.Filter(Rail, 0, S(20))); // awake, and really gone
        Assert.Equal(0f, filter.Filter(CoreVoltage, 0, S(6))); // no fixed voltage: may be 0
        Assert.Equal(0f, filter.Filter(Fan, 0, S(6)));
    }

    [Fact]
    public void AVoltageThatStaysAtZero_IsShownAfterHalfAMinute()
    {
        var filter = Woken();
        Assert.Null(filter.Filter(Rail, 0, S(29.9)));
        Assert.Equal(0f, filter.Filter(Rail, 0, S(30)));
    }

    [Fact]
    public void TheFirstPowerReading_IsLeftOut_HoweverOftenItIsHandedOut()
    {
        var filter = Woken();
        Assert.Null(filter.Filter(Power, null, S(5)));
        Assert.Null(filter.Filter(Power, 65535, S(6)));
        Assert.Null(filter.Filter(Power, 65535, S(7))); // the same read again: a slow device
        Assert.Equal(45f, filter.Filter(Power, 45, S(8)));
        Assert.Equal(45f, filter.Filter(Power, 45, S(9)));

        filter.Resumed();
        Assert.Null(filter.Filter(Power, 0, S(5)));
        Assert.Null(filter.Filter(Power, 0, S(29))); // a graphics card at rest: the same number again and again
        Assert.Equal(0f, filter.Filter(Power, 0, S(30)));
    }
}
