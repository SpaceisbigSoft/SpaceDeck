using SpaceDeck.App.Services;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Model;

namespace SpaceDeck.App.Tests;

public class SensorItemTests
{
    private static SensorItem Pump()
    {
        var pump = new SensorItem(new SensorInfo("pump", "board", "Pump Fan", SensorKind.Fan, "RPM", "lhm", null), "Board", HardwareKind.SuperIo, new DisplayOptions())
        {
            Rule = new AlertRule { SensorId = "pump", CriticalBelow = 200 },
        };
        pump.Update(0, 0, 0, 1_000);
        return pump;
    }

    [Theory]
    [InlineData(true, "+0.8 %")]
    [InlineData(false, "+0.8%")] // the classic look stays as it was
    public void ADeviation_IsWrittenAsOtherPercentages(bool newLook, string expected) => WpfApp.Run(newLook, () =>
    {
        var rail = new SensorItem(new SensorInfo("rail", "board", "+12V", SensorKind.Voltage, "V", "lhm", 12), "Board", HardwareKind.SuperIo, new DisplayOptions());
        rail.Update(12.096f, 12, 12.2f, 1_000);
        Assert.Equal(expected, rail.DeviationText);
    });

    [Fact]
    public void AnEmptyHeader_IsNotArmed()
    {
        var pump = Pump();
        Assert.False(pump.IsRuleArmed);
        Assert.Equal(ValueLevel.Normal, pump.Level);
    }

    [Fact]
    public void APumpThatSpunBefore_IsArmedAtZero()
    {
        var pump = Pump();
        pump.RememberedRpm = 2800;
        Assert.True(pump.IsRuleArmed);
        Assert.Equal(ValueLevel.Critical, pump.Level);
    }

    [Fact]
    public void AFanRememberedBelowItsLimit_StaysUnarmed()
    {
        var pump = Pump();
        pump.RememberedRpm = 150;
        Assert.False(pump.IsRuleArmed);
    }
}
