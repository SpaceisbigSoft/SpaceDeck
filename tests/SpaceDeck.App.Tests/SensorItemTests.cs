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
